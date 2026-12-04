using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using RegentAgent.Contracts.Operations;
using RegentAgent.Operations;
using RegentAgent.Storage;
using Xunit;

namespace RegentAgent.Operations.Tests;

public sealed partial class OperationsApiTests
{
    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Multi_state_conflict_preflights_every_state_before_applying_any()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        var alertId = Guid.NewGuid();
        var alerts = factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>();
        await alerts.PutAsync(alertId.ToString(), new AlertRecord
        {
            Id = alertId,
            Fingerprint = "multi-state-conflict",
            SloName = "api",
            Status = "Resolved",
            Revision = 1
        }, CancellationToken.None);
        var incomingAlert = JsonSerializer.Deserialize<AlertRecord>(JsonSerializer.Serialize(
            (await alerts.GetAsync(alertId.ToString(), CancellationToken.None))!))!;
        incomingAlert.Status = "Acknowledged";
        incomingAlert.Revision = 2;
        var silence = new AlertSilenceRecord
        {
            Fingerprint = "multi-state-conflict",
            Reason = "Maintenance",
            ApprovedBy = "operator",
            CreatedAt = DateTimeOffset.UtcNow,
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(30),
            Revision = 1
        };
        var silenceAudit = OpsAuditWriter.Create(factory.Clock, "operator", "observability.silence_created",
            silence.Id.ToString(), "multi-state-request", id: "multi-state-silence-audit");
        var alertAudit = OpsAuditWriter.Create(factory.Clock, "operator", "observability.alert_acknowledged",
            alertId.ToString(), "multi-state-request", id: "multi-state-alert-audit");
        var states = new[]
        {
            OpsMutationJournal.State("silence.put", silence.Id.ToString(), 1, silence, true, [silenceAudit.Id]),
            OpsMutationJournal.State("alert.put", alertId.ToString(), 2, incomingAlert, auditIds: [alertAudit.Id])
        };
        var audits = new[] { silenceAudit, alertAudit };
        var journal = factory.Services.GetRequiredService<OpsMutationJournal>();

        var conflict = await Assert.ThrowsAsync<OpsRequestException>(() =>
            journal.CommitAsync("multi-state-conflict", states, audits, CancellationToken.None));

        Assert.Equal(StatusCodes.Status409Conflict, conflict.StatusCode);
        Assert.Equal(OpsErrorCodes.MutationConflict, conflict.Code);
        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<AlertSilenceRecord>>()
            .GetAllAsync(CancellationToken.None));
        Assert.DoesNotContain(await factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>()
            .GetAllAsync(CancellationToken.None), audit => audit.Id == silenceAudit.Id);
        Assert.Single(await factory.Services.GetRequiredService<JsonDocumentStore<OpsMutationRecord>>()
            .GetAllAsync(CancellationToken.None));
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Multi_state_duplicate_alert_creation_preflights_pending_effects()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        var first = new AlertRecord
        {
            Fingerprint = "batch-duplicate",
            Status = "Firing",
            Revision = 1
        };
        var second = new AlertRecord
        {
            Fingerprint = "batch-duplicate",
            Status = "Firing",
            Revision = 1
        };
        var firstAudit = OpsAuditWriter.Create(factory.Clock, "operator", "observability.alert_created",
            first.Id.ToString(), "batch-request", id: "batch-first-audit");
        var secondAudit = OpsAuditWriter.Create(factory.Clock, "operator", "observability.alert_created",
            second.Id.ToString(), "batch-request", id: "batch-second-audit");
        var states = new[]
        {
            OpsMutationJournal.State("alert.put", first.Id.ToString(), 1, first, true, [firstAudit.Id]),
            OpsMutationJournal.State("alert.put", second.Id.ToString(), 1, second, true, [secondAudit.Id])
        };

        var conflict = await Assert.ThrowsAsync<OpsRequestException>(() =>
            factory.Services.GetRequiredService<OpsMutationJournal>().CommitAsync("batch-duplicate", states,
                [firstAudit, secondAudit], CancellationToken.None));

        Assert.Equal(OpsErrorCodes.MutationConflict, conflict.Code);
        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>()
            .GetAllAsync(CancellationToken.None));
        Assert.DoesNotContain(await factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>()
            .GetAllAsync(CancellationToken.None), audit => audit.Id == firstAudit.Id || audit.Id == secondAudit.Id);
        Assert.Single(await factory.Services.GetRequiredService<JsonDocumentStore<OpsMutationRecord>>()
            .GetAllAsync(CancellationToken.None));
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Retained_conflict_does_not_block_restart_reconciliation_or_audit_reads()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        var alertId = Guid.NewGuid();
        var alerts = factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>();
        await alerts.PutAsync(alertId.ToString(), new AlertRecord
        {
            Id = alertId,
            Fingerprint = "restart-conflict",
            Status = "Resolved",
            Revision = 1
        }, CancellationToken.None);
        var incoming = JsonSerializer.Deserialize<AlertRecord>(JsonSerializer.Serialize(
            (await alerts.GetAsync(alertId.ToString(), CancellationToken.None))!))!;
        incoming.Status = "Acknowledged";
        incoming.Revision = 2;
        var conflictAudit = OpsAuditWriter.Create(factory.Clock, "operator", "observability.alert_acknowledged",
            alertId.ToString(), "conflict-request", id: "restart-conflict-audit");
        var conflictState = OpsMutationJournal.State("alert.put", alertId.ToString(), 2, incoming,
            auditIds: [conflictAudit.Id]);
        var slo = new SloDefinition
        {
            Name = "restart_pending_slo",
            Metric = "api.request",
            Target = 0.99m,
            MinimumSampleCount = 1,
            Version = 1
        };
        var pendingAudit = OpsAuditWriter.Create(factory.Clock, "operator", "observability.slo_created",
            slo.Name, "pending-request", id: "restart-pending-audit");
        var pendingState = OpsMutationJournal.State("slo.put", slo.Name, 1, slo, true, [pendingAudit.Id]);
        var mutations = factory.Services.GetRequiredService<JsonDocumentStore<OpsMutationRecord>>();
        await mutations.PutAsync("a-conflict", new OpsMutationRecord
        {
            Id = "a-conflict",
            CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-2),
            PayloadHash = OpsMutationJournal.MutationId("a-conflict", [conflictState], [conflictAudit]).Split(':').Last(),
            States = [conflictState],
            Audits = [conflictAudit]
        }, CancellationToken.None);
        await mutations.PutAsync("b-pending", new OpsMutationRecord
        {
            Id = "b-pending",
            CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            PayloadHash = OpsMutationJournal.MutationId("b-pending", [pendingState], [pendingAudit]).Split(':').Last(),
            States = [pendingState],
            Audits = [pendingAudit]
        }, CancellationToken.None);
        using var restarted = factory.WithWebHostBuilder(_ => { });
        using var client = restarted.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(restarted, "SRE"));

        using var response = await client.GetAsync("/ops/audit");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var items = document.RootElement.GetProperty("items").EnumerateArray().ToArray();
        Assert.Contains(items, item => item.GetProperty("id").GetString() == pendingAudit.Id);
        Assert.Contains(items, item => item.GetProperty("action").GetString() == "ops.state_skipped");
        Assert.NotNull(await restarted.Services.GetRequiredService<JsonDocumentStore<SloDefinition>>()
            .GetAsync(slo.Name, CancellationToken.None));
        var retained = Assert.Single(await restarted.Services.GetRequiredService<JsonDocumentStore<OpsMutationRecord>>()
            .GetAllAsync(CancellationToken.None));
        Assert.Equal("a-conflict", retained.Id);
        Assert.NotNull(retained.QuarantinedAt);
    }

    [Theory]
    [Trait("Category", "OpsAudit")]
    [InlineData("alert")]
    [InlineData("silence")]
    [InlineData("incident")]
    public async Task Failed_audit_leaves_no_raw_sensitive_state_in_mutation_journal(string kind)
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        _ = factory.Services;
        var auditPath = Path.Combine(factory.DataPath, "audit.json");
        var backupPath = $"{auditPath}.independent-review-backup";
        if (File.Exists(auditPath)) File.Move(auditPath, backupPath);
        Directory.CreateDirectory(auditPath);
        try
        {
            switch (kind)
            {
                case "alert":
                    var alertId = Guid.NewGuid();
                    await factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>().PutAsync(alertId.ToString(),
                        new AlertRecord
                        {
                            Id = alertId,
                            Fingerprint = "journal-minimization",
                            Status = "Firing",
                            Message = "raw-alert-message-marker",
                            Revision = 1
                        }, CancellationToken.None);
                    await Assert.ThrowsAsync<JsonStorageException>(() => factory.Services.GetRequiredService<ObservabilityService>()
                        .ResolveAlertAsync(alertId, new AlertResolutionRequest("raw-resolution-marker"), "operator",
                            "journal-minimization-request", CancellationToken.None));
                    break;
                case "silence":
                    await Assert.ThrowsAsync<JsonStorageException>(() => factory.Services.GetRequiredService<ObservabilityService>()
                        .SilenceAlertAsync(new AlertSilenceRequest("journal-minimization-silence",
                            "raw-silence-reason-marker", 30), "operator", "journal-minimization-request",
                            CancellationToken.None));
                    break;
                case "incident":
                    await Assert.ThrowsAsync<JsonStorageException>(() => factory.Services.GetRequiredService<PlatformStatusService>()
                        .CreateIncidentAsync(new CreatePlatformIncidentRequest("raw-incident-title-marker",
                            "raw-incident-message-marker", "Customers may be affected.", "SEV3", "SRE", "Ops"),
                            "operator", "journal-minimization-request", CancellationToken.None));
                    break;
            }
        }
        finally
        {
            Directory.Delete(auditPath);
            if (File.Exists(backupPath)) File.Move(backupPath, auditPath);
        }

        var journalJson = await File.ReadAllTextAsync(Path.Combine(factory.DataPath, "ops-mutations.json"));
        Assert.DoesNotContain("raw-alert-message-marker", journalJson, StringComparison.Ordinal);
        Assert.DoesNotContain("raw-resolution-marker", journalJson, StringComparison.Ordinal);
        Assert.DoesNotContain("raw-silence-reason-marker", journalJson, StringComparison.Ordinal);
        Assert.DoesNotContain("raw-incident-title-marker", journalJson, StringComparison.Ordinal);
        Assert.DoesNotContain("raw-incident-message-marker", journalJson, StringComparison.Ordinal);

        await factory.Services.GetRequiredService<OpsMutationJournal>().ReconcileAsync(CancellationToken.None);

        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<OpsMutationRecord>>()
            .GetAllAsync(CancellationToken.None));
        Assert.Contains(await factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>()
            .GetAllAsync(CancellationToken.None), audit => audit.RequestId == "journal-minimization-request");
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Audit_writer_allowlists_evidence_details_and_drops_unknown_free_text()
    {
        var path = Path.Combine(Path.GetTempPath(), $"regent-ops-audit-allowlist-{Guid.NewGuid():N}.json");
        var store = new JsonDocumentStore<OpsAuditRecord>(path);
        var clock = new MutableTimeProvider { UtcNow = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero) };
        var audit = OpsAuditWriter.Create(clock, "operator", "incident.resolved", "incident", "request",
            reason: "raw-reason-marker", details: new Dictionary<string, string?>
            {
                ["tenant_id"] = "tenant-a",
                ["severity"] = "SEV2",
                ["evidence_ref"] = "evidence://incident/one",
                ["evidence_refs"] = "evidence://incident/one,javascript:alert(1)",
                ["postmortem_ref"] = "postmortem://incident/review",
                ["commander"] = "raw-commander-marker",
                ["owner"] = "raw-owner-marker",
                ["unknown_key"] = "raw-unknown-marker"
            });
        try
        {
            await OpsAuditWriter.WriteAsync(store, audit, CancellationToken.None);

            var stored = await store.GetAsync(audit.Id, CancellationToken.None);
            Assert.NotNull(stored?.Details);
            Assert.Equal("tenant-a", stored.Details["tenant_id"]);
            Assert.Equal("SEV2", stored.Details["severity"]);
            Assert.Equal("evidence://incident/one", stored.Details["evidence_ref"]);
            Assert.Equal("evidence://incident/one", stored.Details["evidence_refs"]);
            Assert.Equal("postmortem://incident/review", stored.Details["postmortem_ref"]);
            Assert.Equal(new[]
            {
                "evidence_ref", "evidence_refs", "postmortem_ref", "severity", "tenant_id"
            }, stored.Details.Keys.Order(StringComparer.Ordinal));
            var json = await File.ReadAllTextAsync(path);
            Assert.DoesNotContain("raw-commander-marker", json, StringComparison.Ordinal);
            Assert.DoesNotContain("raw-owner-marker", json, StringComparison.Ordinal);
            Assert.DoesNotContain("raw-unknown-marker", json, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Idempotent_replay_scrubs_a_legacy_raw_audit_record()
    {
        var path = Path.Combine(Path.GetTempPath(), $"regent-ops-audit-legacy-{Guid.NewGuid():N}.json");
        var store = new JsonDocumentStore<OpsAuditRecord>(path);
        var createdAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var legacy = new OpsAuditRecord("legacy", "operator", "backup.profile_updated", "default", createdAt)
        {
            Reason = "raw-legacy-reason-marker",
            Details = new Dictionary<string, string?>
            {
                ["profile_id"] = "default",
                ["components"] = "rustfs",
                ["commander"] = "raw-legacy-commander-marker",
                ["unknown_key"] = "raw-legacy-unknown-marker",
                ["target_ref"] = "s3://bucket/raw-legacy-target-marker"
            },
            AfterState = new BackupProfileAuditState(true, "rustfs", 35, "daily",
                "s3://bucket/raw-legacy-target-marker")
        };
        try
        {
            await store.PutAsync(legacy.Id, legacy, CancellationToken.None);
            var replay = OpsAuditWriter.Create(new MutableTimeProvider { UtcNow = createdAt }, "operator",
                "backup.profile_updated", "default", null, "raw-legacy-reason-marker", id: legacy.Id,
                afterState: legacy.AfterState, details: legacy.Details, createdAt: createdAt);

            await OpsAuditWriter.WriteAsync(store, replay, CancellationToken.None);

            var stored = await store.GetAsync(legacy.Id, CancellationToken.None);
            Assert.NotNull(stored);
            Assert.Null(stored.Reason);
            Assert.NotNull(stored.Details);
            Assert.DoesNotContain("commander", stored.Details.Keys, StringComparer.OrdinalIgnoreCase);
            Assert.DoesNotContain("unknown_key", stored.Details.Keys, StringComparer.OrdinalIgnoreCase);
            Assert.False(stored.Details.ContainsKey("target_ref"));
            Assert.Equal(ReasonHash("s3://bucket/raw-legacy-target-marker"), stored.Details["target_ref_sha256"]);
            Assert.Null(stored.AfterState?.TargetRef);
            var json = await File.ReadAllTextAsync(path);
            Assert.DoesNotContain("raw-legacy-reason-marker", json, StringComparison.Ordinal);
            Assert.DoesNotContain("raw-legacy-commander-marker", json, StringComparison.Ordinal);
            Assert.DoesNotContain("raw-legacy-unknown-marker", json, StringComparison.Ordinal);
            Assert.DoesNotContain("raw-legacy-target-marker", json, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public void Audit_projection_accepts_shared_boundaries_and_rejects_one_past_them()
    {
        var fingerprint = new string('f', 256);
        var evidenceRef = $"evidence://host/{new string('r', 1000 - "evidence://host/".Length)}";
        Assert.Equal(1000, evidenceRef.Length);
        var record = new OpsAuditRecord("id", "operator", "observability.alert_updated", Guid.NewGuid().ToString(),
            DateTimeOffset.UtcNow)
        {
            Details = new Dictionary<string, string?>
            {
                ["fingerprint"] = fingerprint,
                ["evidence_ref"] = evidenceRef
            }
        };
        var references = string.Join(',', Enumerable.Range(0, 32)
            .Select(index => $"evidence://host/ref-{index}"));
        var incident = new OpsAuditRecord("incident", "operator", "incident.resolved", Guid.NewGuid().ToString(),
            DateTimeOffset.UtcNow)
        {
            Details = new Dictionary<string, string?> { ["evidence_refs"] = references }
        };

        var detail = OpsAuditProjection.Detail(record);
        var incidentDetail = OpsAuditProjection.Detail(incident);

        Assert.Equal(fingerprint, detail.Evidence.Fingerprint);
        Assert.Equal(evidenceRef, detail.Evidence.EvidenceRef);
        Assert.Equal(32, incidentDetail.Evidence.EvidenceRefs?.Count);
        var oversized = OpsAuditProjection.Detail(record with
        {
            Details = new Dictionary<string, string?>
            {
                ["fingerprint"] = fingerprint + "f",
                ["evidence_ref"] = evidenceRef + "r"
            }
        });
        Assert.Null(oversized.Evidence.Fingerprint);
        Assert.Null(oversized.Evidence.EvidenceRef);
        var oversizedReferences = OpsAuditProjection.Detail(incident with
        {
            Details = new Dictionary<string, string?>
            {
                ["evidence_refs"] = string.Join(',', Enumerable.Range(0, 33)
                    .Select(index => $"evidence://host/ref-{index}"))
            }
        });
        Assert.Null(oversizedReferences.Evidence.EvidenceRefs);
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public void Audit_projection_enforces_backup_id_and_component_array_bounds()
    {
        var backupIds = Enumerable.Range(0, 100).Select(_ => Guid.NewGuid().ToString("N")).ToArray();
        var record = new OpsAuditRecord("id", "operator", "backup.restore_verified", "restore", DateTimeOffset.UtcNow)
        {
            Details = new Dictionary<string, string?>
            {
                ["backup_ids"] = string.Join(',', backupIds),
                ["components"] = "postgres,postgres_pitr,rustfs,keyvault,offsite,restore_drills"
            }
        };

        var detail = OpsAuditProjection.Detail(record);

        Assert.Equal(100, detail.Evidence.BackupIds?.Count);
        Assert.Equal(6, detail.Evidence.Components?.Count);
        var oversized = OpsAuditProjection.Detail(record with
        {
            Details = new Dictionary<string, string?>
            {
                ["backup_ids"] = string.Join(',', backupIds.Append(Guid.NewGuid().ToString("N"))),
                ["components"] = "postgres,postgres_pitr,rustfs,keyvault,offsite,restore_drills,extra"
            }
        });
        Assert.Null(oversized.Evidence.BackupIds);
        Assert.Null(oversized.Evidence.Components);
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public void Mixed_case_backup_components_project_as_canonical_lowercase_evidence()
    {
        var profile = new BackupProfileRecord("default", "local", true, "RustFS,KEYVAULT,Offsite", 35)
        {
            RustFs = true,
            KeyVault = true,
            Offsite = true,
            Schedule = "daily",
            TargetRef = "s3://bucket/target"
        };
        var record = new OpsAuditRecord("id", "operator", "backup.profile_updated", "default", DateTimeOffset.UtcNow)
        {
            AfterState = BackupProfileRules.AuditState(profile),
            Details = new Dictionary<string, string?> { ["components"] = profile.Components }
        };

        var detail = OpsAuditProjection.Detail(record);

        Assert.Equal(new[] { "rustfs", "keyvault", "offsite" }, detail.Evidence.Components);
        Assert.Equal("rustfs,keyvault,offsite", BackupProfileRules.AuditState(profile).Components);
    }

    [Theory]
    [Trait("Category", "OpsAudit")]
    [InlineData("from=")]
    [InlineData("from=%20")]
    [InlineData("from=%09")]
    [InlineData("from=2026-01-01T00:00:00Z%0A")]
    [InlineData("from=2026-01-01T00:00:00Z%0D%0A")]
    [InlineData("from=2026-01-01T00:00:00")]
    [InlineData("from=2026-01-01T00:00:00.000")]
    [InlineData("from=2026-01-01T00:00:00%2B01:00")]
    [InlineData("to=")]
    [InlineData("to=%20")]
    [InlineData("to=2026-01-01T00:00:00Z%0A")]
    [InlineData("to=2026-01-01T00:00:00")]
    [InlineData("limit=01")]
    [InlineData("limit=000")]
    [InlineData("limit=0")]
    [InlineData("limit=101")]
    public async Task Audit_query_rejects_implicit_timezones_and_noncanonical_limits(string query)
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));

        using var response = await client.GetAsync($"/ops/audit?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [Trait("Category", "OpsAudit")]
    [InlineData("from=2026-01-01T00:00:00Z&limit=1")]
    [InlineData("from=2026-01-01T00:00:00%2B00:00&limit=100")]
    public async Task Audit_query_accepts_explicit_utc_and_canonical_limit_boundaries(string query)
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));

        using var response = await client.GetAsync($"/ops/audit?{query}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task OpenAPI_audit_contracts_match_strict_queries_and_evidence_bounds()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");
        var auditList = paths.GetProperty("/ops/audit").GetProperty("get");
        var auditDetail = paths.GetProperty("/ops/audit/{id}").GetProperty("get");
        Assert.True(auditList.GetProperty("responses").TryGetProperty("409", out _));
        Assert.True(auditDetail.GetProperty("responses").TryGetProperty("409", out _));
        var parameters = auditList.GetProperty("parameters").EnumerateArray()
            .ToDictionary(parameter => parameter.GetProperty("name").GetString()!, parameter => parameter);
        Assert.Equal("^([1-9][0-9]?|100)$", parameters["limit"].GetProperty("schema").GetProperty("pattern").GetString());
        Assert.Equal(OpsAuditContractLimits.UtcTimestampPattern,
            parameters["from"].GetProperty("schema").GetProperty("pattern").GetString());
        Assert.Equal(OpsAuditContractLimits.UtcTimestampPattern,
            parameters["to"].GetProperty("schema").GetProperty("pattern").GetString());

        var properties = document.RootElement.GetProperty("components").GetProperty("schemas")
            .GetProperty("OpsAuditEvidenceDto").GetProperty("properties");
        Assert.Equal(256, properties.GetProperty("fingerprint").GetProperty("maxLength").GetInt32());
        Assert.Equal(OpsAuditContractLimits.SafeIdentifierPattern,
            properties.GetProperty("fingerprint").GetProperty("pattern").GetString());
        Assert.Equal(OpsAuditContractLimits.SafeReferencePattern,
            properties.GetProperty("evidence_ref").GetProperty("pattern").GetString());
        Assert.Equal(1000, properties.GetProperty("evidence_ref").GetProperty("maxLength").GetInt32());
        Assert.Equal(1000, properties.GetProperty("evidence_refs").GetProperty("items").GetProperty("maxLength").GetInt32());
        Assert.Equal(32, properties.GetProperty("evidence_refs").GetProperty("maxItems").GetInt32());
        Assert.Equal(100, properties.GetProperty("backup_ids").GetProperty("maxItems").GetInt32());
        Assert.Equal(6, properties.GetProperty("components").GetProperty("maxItems").GetInt32());
        Assert.Equal(new[] { "postgres", "postgres_pitr", "rustfs", "keyvault", "offsite", "restore_drills" },
            properties.GetProperty("components").GetProperty("items").GetProperty("enum").EnumerateArray()
                .Select(value => value.GetString()!));
        Assert.Equal(new[] { "read-only", "diagnostics", "Full", "Tenant", null }, properties.GetProperty("scope")
            .GetProperty("enum").EnumerateArray().Select(value => value.GetString()).ToArray());
        Assert.Equal(new[] { "created", "approved", "revoked", null }, properties.GetProperty("decision")
            .GetProperty("enum").EnumerateArray().Select(value => value.GetString()).ToArray());
        Assert.Equal(new[] { "SEV1", "SEV2", "SEV3", "SEV4", null }, properties.GetProperty("severity")
            .GetProperty("enum").EnumerateArray().Select(value => value.GetString()).ToArray());
        Assert.Equal(new[] { "L1", "L2", "L3", null }, properties.GetProperty("level")
            .GetProperty("enum").EnumerateArray().Select(value => value.GetString()).ToArray());
        Assert.Equal(new[] { "applied", "skipped", "conflicting", null }, properties.GetProperty("outcome")
            .GetProperty("enum").EnumerateArray().Select(value => value.GetString()).ToArray());
        Assert.Equal(new[] { "isolated-manifest", null }, properties.GetProperty("verification_mode")
            .GetProperty("enum").EnumerateArray().Select(value => value.GetString()).ToArray());
        Assert.Equal(OpsAuditContractLimits.Sha256Pattern,
            properties.GetProperty("evidence_sha256").GetProperty("pattern").GetString());
        Assert.Equal(OpsAuditContractLimits.Sha256Pattern,
            properties.GetProperty("backup_target_sha256").GetProperty("pattern").GetString());
        Assert.Equal(JsonValueKind.Number, properties.GetProperty("profile_version").GetProperty("minimum").ValueKind);
        Assert.Equal(1M, properties.GetProperty("profile_version").GetProperty("minimum").GetDecimal());
        var detailSchema = document.RootElement.GetProperty("components").GetProperty("schemas")
            .GetProperty("OpsAuditDetailDto").GetProperty("properties");
        Assert.Equal(JsonValueKind.Number, detailSchema.GetProperty("schema_version").GetProperty("minimum").ValueKind);
        Assert.Equal(1M, detailSchema.GetProperty("schema_version").GetProperty("maximum").GetDecimal());
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Audit_list_and_detail_accept_generated_colon_ids_and_identifier_evidence()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var incidentId = Guid.NewGuid();
        var approvalRef = Guid.NewGuid().ToString("N");
        var mutationId = $"alert.put:{new string('a', 64)}";
        var incidentAuditId = $"incident.created:{incidentId:N}:1";
        var grantAuditId = $"support-grant-approved:{approvalRef}";
        var mutationAuditId = $"ops.state_skipped:{mutationId}:0";
        var createdAt = DateTimeOffset.UtcNow.AddMinutes(-5);
        await SeedAuditsAsync(factory,
            new OpsAuditRecord(incidentAuditId, "operator:one", "incident.created", incidentId.ToString(),
                createdAt.AddSeconds(1))
            {
                Details = new Dictionary<string, string?>
                {
                    ["tenant_id"] = "tenant:alpha",
                    ["severity"] = "SEV2"
                }
            },
            new OpsAuditRecord(grantAuditId, "operator:one", "support_grant.approved", "grant:alpha",
                createdAt.AddSeconds(2))
            {
                Details = new Dictionary<string, string?>
                {
                    ["tenant_id"] = "tenant:alpha",
                    ["grant_id"] = "grant:alpha",
                    ["approval_ref"] = approvalRef,
                    ["scope"] = "read-only"
                }
            },
            new OpsAuditRecord(mutationAuditId, "operator:one", "ops.state_skipped", incidentId.ToString(),
                createdAt.AddSeconds(3))
            {
                Details = new Dictionary<string, string?>
                {
                    ["outcome"] = "skipped",
                    ["state_kind"] = "alert.put",
                    ["source_audit_id"] = incidentAuditId,
                    ["source_action"] = "incident.created"
                }
            });

        using var list = await client.GetAsync("/ops/audit?limit=100&sort=createdAt&direction=asc");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        using var listDocument = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
        Assert.Equal(new[] { incidentAuditId, grantAuditId, mutationAuditId },
            listDocument.RootElement.GetProperty("items").EnumerateArray()
                .Select(item => item.GetProperty("id").GetString()!));

        using var incident = await client.GetAsync($"/ops/audit/{Uri.EscapeDataString(incidentAuditId)}");
        using var grant = await client.GetAsync($"/ops/audit/{Uri.EscapeDataString(grantAuditId)}");
        using var mutation = await client.GetAsync($"/ops/audit/{Uri.EscapeDataString(mutationAuditId)}");
        Assert.All(new[] { incident, grant, mutation }, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        using var incidentDocument = JsonDocument.Parse(await incident.Content.ReadAsStringAsync());
        using var grantDocument = JsonDocument.Parse(await grant.Content.ReadAsStringAsync());
        using var mutationDocument = JsonDocument.Parse(await mutation.Content.ReadAsStringAsync());
        Assert.Equal(incidentId.ToString(), incidentDocument.RootElement.GetProperty("evidence")
            .GetProperty("incident_id").GetString());
        var grantEvidence = grantDocument.RootElement.GetProperty("evidence");
        Assert.Equal("tenant:alpha", grantEvidence.GetProperty("tenant_id").GetString());
        Assert.Equal("grant:alpha", grantEvidence.GetProperty("grant_id").GetString());
        Assert.Equal(approvalRef, grantEvidence.GetProperty("approval_ref").GetString());
        var mutationEvidence = mutationDocument.RootElement.GetProperty("evidence");
        Assert.Equal(mutationId, mutationEvidence.GetProperty("mutation_id").GetString());
        Assert.Equal(incidentAuditId, mutationEvidence.GetProperty("source_audit_id").GetString());
        Assert.Equal("alert.put", mutationEvidence.GetProperty("state_kind").GetString());
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Repeated_broad_audit_lists_keep_snapshots_within_global_row_and_byte_budgets()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        var createdAt = DateTimeOffset.UtcNow.AddMinutes(-5);
        var records = Enumerable.Range(0, 96).Select(index => AuditRecord(
            $"broad-audit-{index:D3}", createdAt.AddMilliseconds(index), target: new string('x', 200))).ToArray();
        await SeedAuditsAsync(factory, records);
        var service = factory.Services.GetRequiredService<OpsAuditReadService>();
        var snapshots = factory.Services.GetRequiredService<OpsSnapshotStore>();
        const int requestCount = 220;

        for (var index = 0; index < requestCount; index++)
            await service.ListAsync(new OpsAuditQuery(Limit: 1), "operator", CancellationToken.None);

        Assert.InRange(snapshots.SnapshotCount, 1, requestCount - 1);
        Assert.True(snapshots.SnapshotRowCount <= OpsSnapshotStore.MaximumSnapshotRows);
        Assert.True(snapshots.SnapshotByteCount <= OpsSnapshotStore.MaximumSnapshotBytes);
        Assert.True(snapshots.SnapshotRowCount < requestCount * records.Length * 3);
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Reported_quarantine_is_not_rewritten_by_reconciliation_or_reads()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        var sourceAudit = OpsAuditWriter.Create(factory.Clock, "operator", "observability.alert_updated",
            Guid.NewGuid().ToString(), "source-request", id: "source:audit");
        var state = OpsMutationJournal.State("alert.put", Guid.NewGuid().ToString(), 1, new AlertRecord
        {
            Fingerprint = "quarantine-read",
            Status = "Firing",
            Revision = 1
        }, auditIds: [sourceAudit.Id]);
        var mutation = new OpsMutationRecord
        {
            Id = "quarantine:mutation",
            CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-2),
            PayloadHash = "quarantine-payload",
            States = [state],
            Audits = [sourceAudit],
            QuarantinedAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            QuarantineReason = "State conflicts with the retained revision.",
            QuarantinedStateIndex = 0
        };
        var mutations = factory.Services.GetRequiredService<JsonDocumentStore<OpsMutationRecord>>();
        var audits = factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>();
        await mutations.PutAsync(mutation.Id, mutation, CancellationToken.None);
        var journal = factory.Services.GetRequiredService<OpsMutationJournal>();
        await journal.ReconcileAsync(CancellationToken.None);
        var quarantineAuditId = $"ops.state_skipped:{mutation.Id}:0";
        Assert.NotNull(await audits.GetAsync(quarantineAuditId, CancellationToken.None));
        var auditPath = Path.Combine(factory.DataPath, "audit.json");
        var before = await File.ReadAllBytesAsync(auditPath);
        var unchangedTimestamp = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(auditPath, unchangedTimestamp);

        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        using var list = await client.GetAsync("/ops/audit");
        using var detail = await client.GetAsync($"/ops/audit/{Uri.EscapeDataString(quarantineAuditId)}");
        using var anonymous = factory.CreateClient();
        using var publicStatus = await anonymous.GetAsync("/public-status");
        using var anonymousAudit = await anonymous.GetAsync("/ops/audit");
        await journal.ReconcileAsync(CancellationToken.None);

        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        Assert.Equal(HttpStatusCode.OK, publicStatus.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousAudit.StatusCode);
        Assert.Equal(before, await File.ReadAllBytesAsync(auditPath));
        Assert.Equal(unchangedTimestamp, File.GetLastWriteTimeUtc(auditPath));
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Startup_migration_scrubs_legacy_audits_and_is_idempotent()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        const string rawReason = "raw-legacy-reason-marker";
        const string rawTargetRef = "s3://bucket/raw-legacy-target-marker";
        var legacy = new OpsAuditRecord("legacy:migration", "operator", "backup.profile_updated", "default",
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero))
        {
            Reason = rawReason,
            Details = new Dictionary<string, string?>
            {
                ["profile_id"] = "profile:alpha",
                ["components"] = "RustFS,KEYVAULT",
                ["target_ref"] = rawTargetRef,
                ["commander"] = "raw-legacy-commander-marker"
            },
            BeforeState = new BackupProfileAuditState(true, "rustfs", 35, "hourly", rawTargetRef),
            AfterState = new BackupProfileAuditState(true, "RustFS,KEYVAULT", 35, "DAILY", rawTargetRef)
        };
        var auditPath = Path.Combine(factory.DataPath, "audit.json");
        await File.WriteAllTextAsync(auditPath,
            JsonSerializer.Serialize(new Dictionary<string, OpsAuditRecord> { [legacy.Id] = legacy }));

        using var client = factory.CreateClient();
        using var health = await client.GetAsync("/health/live");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        var stored = await factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>()
            .GetAsync(legacy.Id, CancellationToken.None);

        Assert.NotNull(stored);
        Assert.Null(stored.Reason);
        Assert.Equal(ReasonHash(rawReason), stored.ReasonSha256);
        Assert.NotNull(stored.Details);
        Assert.Equal("profile:alpha", stored.Details["profile_id"]);
        Assert.Equal("rustfs,keyvault", stored.Details["components"]);
        Assert.Equal(ReasonHash(rawTargetRef), stored.Details["target_ref_sha256"]);
        Assert.False(stored.Details.ContainsKey("commander"));
        Assert.Null(stored.BeforeState);
        Assert.NotNull(stored.AfterState);
        Assert.Equal("rustfs,keyvault", stored.AfterState.Components);
        Assert.Equal("daily", stored.AfterState.Schedule);
        Assert.Equal(35, stored.AfterState.RetentionDays);
        Assert.Null(stored.AfterState.TargetRef);
        Assert.Equal(ReasonHash(rawTargetRef), stored.AfterState.TargetRefSha256);
        var migratedJson = await File.ReadAllTextAsync(auditPath);
        Assert.DoesNotContain(rawReason, migratedJson, StringComparison.Ordinal);
        Assert.DoesNotContain(rawTargetRef, migratedJson, StringComparison.Ordinal);
        Assert.DoesNotContain("raw-legacy-commander-marker", migratedJson, StringComparison.Ordinal);

        var unchangedTimestamp = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(auditPath, unchangedTimestamp);
        var changed = await OpsAuditWriter.MinimizeStoreAsync(
            factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>(), CancellationToken.None);

        Assert.Equal(0, changed);
        Assert.Equal(unchangedTimestamp, File.GetLastWriteTimeUtc(auditPath));
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public void Audit_projection_uses_identifier_rules_for_colon_evidence_and_rejects_separators()
    {
        var record = new OpsAuditRecord("observability:audit", "operator:one", "observability.alert_updated",
            Guid.NewGuid().ToString(), DateTimeOffset.UtcNow)
        {
            Details = new Dictionary<string, string?>
            {
                ["tenant_id"] = "tenant:alpha",
                ["fingerprint"] = "fingerprint:alpha",
                ["service_name"] = "service:alpha",
                ["sub_action"] = "ack:done"
            }
        };

        var evidence = OpsAuditProjection.Detail(record).Evidence;
        Assert.Equal("tenant:alpha", evidence.TenantId);
        Assert.Equal("fingerprint:alpha", evidence.Fingerprint);
        Assert.Equal("service:alpha", evidence.ServiceName);
        Assert.Equal("ack:done", evidence.SubAction);

        var invalid = OpsAuditProjection.Detail(record with
        {
            Details = new Dictionary<string, string?>
            {
                ["tenant_id"] = "tenant/alpha",
                ["fingerprint"] = "fingerprint\\alpha",
                ["service_name"] = "service?alpha",
                ["sub_action"] = "ack\ninvalid"
            }
        }).Evidence;
        Assert.Null(invalid.TenantId);
        Assert.Null(invalid.Fingerprint);
        Assert.Null(invalid.ServiceName);
        Assert.Null(invalid.SubAction);
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public void Audit_backup_ids_are_canonical_unique_and_reject_parenthesized_guids()
    {
        var guid = Guid.NewGuid();
        var record = new OpsAuditRecord("", "operator", "backup.restore_verified", "restore", DateTimeOffset.UtcNow)
        {
            Details = new Dictionary<string, string?>
            {
                ["backup_ids"] = $"{guid.ToString("N").ToUpperInvariant()},{guid.ToString("D").ToUpperInvariant()}"
            }
        };

        var detail = OpsAuditProjection.Detail(record);
        Assert.NotEmpty(detail.Id);
        Assert.Equal(new[] { guid.ToString("N") }, detail.Evidence.BackupIds);

        var parenthesized = OpsAuditProjection.Detail(record with
        {
            Details = new Dictionary<string, string?> { ["backup_ids"] = $"({guid})" }
        });
        Assert.Null(parenthesized.Evidence.BackupIds);
    }

    [Theory]
    [Trait("Category", "OpsAudit")]
    [InlineData("HTTPS://example.test/evidence", false)]
    [InlineData("relative/path@segment", false)]
    [InlineData("relative//path", false)]
    [InlineData("evidence://host/path", true)]
    [InlineData("https://example.test/evidence", true)]
    [InlineData("relative/path", true)]
    public void Safe_reference_runtime_matches_the_openapi_pattern(string reference, bool allowed)
    {
        Assert.Equal(allowed, Regex.IsMatch(reference, OpsAuditContractLimits.SafeReferencePattern));
        Assert.Equal(allowed ? reference : null, OpsAuditProjection.SafeReference(reference));
    }
}
