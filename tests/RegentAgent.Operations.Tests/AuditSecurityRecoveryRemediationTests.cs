using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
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
    public async Task Audit_projection_prevents_raw_targets_from_filters_and_cursor_payloads()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        const string rawTarget = "javascript:alert('raw-target-marker')";
        var createdAt = DateTimeOffset.UtcNow.AddMinutes(-5);
        await SeedAuditsAsync(factory,
            AuditRecord("unsafe-target", createdAt, target: rawTarget),
            AuditRecord("safe-target", createdAt, target: "tenant-b"));

        using var response = await client.GetAsync("/ops/audit?sort=target&direction=asc&limit=1");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var first = document.RootElement.GetProperty("items")[0];
        Assert.Equal("unsafe-target", first.GetProperty("id").GetString());
        Assert.Equal(JsonValueKind.Null, first.GetProperty("target").ValueKind);
        var cursor = document.RootElement.GetProperty("next_cursor").GetString()!;
        var payload = cursor.Split('.')[0].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight((payload.Length + 3) / 4 * 4, '=');
        Assert.DoesNotContain(rawTarget, Encoding.UTF8.GetString(Convert.FromBase64String(payload)), StringComparison.Ordinal);

        using var filtered = await client.GetAsync("/ops/audit?target=javascript");
        using var filteredDocument = JsonDocument.Parse(await filtered.Content.ReadAsStringAsync());
        Assert.Equal(0, filteredDocument.RootElement.GetProperty("matched_total").GetInt32());
    }

    [Theory]
    [Trait("Category", "OpsAudit")]
    [InlineData("SecurityAuditor")]
    [InlineData("BillingAdmin")]
    [InlineData("BreakGlassOperator")]
    public async Task Tenant_detail_denies_callers_without_tenants_read(string role)
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, role));
        await SeedTenantDetailAsync(factory);

        using var response = await client.GetAsync("/ops/tenants/demo");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [Trait("Category", "OpsAudit")]
    [InlineData("Ops Viewer", 1, 0)]
    [InlineData("TenantAdmin", 0, 0)]
    [InlineData("SRE", 1, 1)]
    [InlineData("OperationsAdmin", 1, 1)]
    public async Task Tenant_detail_projects_support_and_audit_fields_by_capability(string role,
        int expectedSupportGrants, int expectedAuditEvents)
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, role));
        await SeedTenantDetailAsync(factory);

        using var response = await client.GetAsync("/ops/tenants/demo");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(expectedSupportGrants,
            document.RootElement.GetProperty("supportGrants").EnumerateArray().Count());
        Assert.Equal(expectedAuditEvents,
            document.RootElement.GetProperty("recentAuditEvents").EnumerateArray().Count());
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Tenant_detail_unions_tenants_and_audit_capabilities_across_roles()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "TenantAdmin",
            roles: ["TenantAdmin", "SecurityAuditor"]));
        await SeedTenantDetailAsync(factory);

        using var response = await client.GetAsync("/ops/tenants/demo");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Single(document.RootElement.GetProperty("supportGrants").EnumerateArray());
        Assert.Equal("tenant-audit", Assert.Single(document.RootElement.GetProperty("recentAuditEvents")
            .EnumerateArray()).GetProperty("id").GetString());
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Valid_BreakGlass_tenant_detail_includes_support_and_audit_projections()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        var now = DateTimeOffset.UtcNow;
        await factory.Services.GetRequiredService<JsonDocumentStore<OperatorEmergencyGrantRecord>>()
            .PutAsync("emergency-1", new OperatorEmergencyGrantRecord("emergency-1", "test-operator",
                "Security incident", now.AddMinutes(-5), now.AddMinutes(5), "approver-1", "approver-2", true,
                "Active"), CancellationToken.None);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "BreakGlassOperator",
            emergencyGrantId: "emergency-1"));
        await SeedTenantDetailAsync(factory);

        using var response = await client.GetAsync("/ops/tenants/demo");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Single(document.RootElement.GetProperty("supportGrants").EnumerateArray());
        Assert.Single(document.RootElement.GetProperty("recentAuditEvents").EnumerateArray());
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Tenant_detail_does_not_reconcile_support_grants_without_support_read()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        await factory.Services.GetRequiredService<JsonDocumentStore<TenantAccount>>()
            .PutAsync("demo", new TenantAccount("demo", "Demo", "Active", 1, 0), CancellationToken.None);
        var service = factory.Services.GetRequiredService<OperationsService>();
        var approval = await service.IssueTenantApprovalAsync("demo", "read-only", "tenant-owner", 30,
            CancellationToken.None);
        var grant = await service.CreateGrantAsync("demo", "requester", "read-only", 30, approval.Reference,
            CancellationToken.None);
        var now = DateTimeOffset.UtcNow;
        var active = grant with { Status = "Active", ApprovedBy = "approver", ApprovedAt = now };
        await factory.Services.GetRequiredService<JsonDocumentStore<SupportGrantDecisionRecord>>()
            .PutAsync(approval.Reference, new SupportGrantDecisionRecord(approval.Reference, active, "Active",
                "approver", now), CancellationToken.None);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "TenantAdmin"));

        using var response = await client.GetAsync("/ops/tenants/demo");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Empty(document.RootElement.GetProperty("supportGrants").EnumerateArray());
        var storedGrant = await factory.Services.GetRequiredService<JsonDocumentStore<SupportGrantRecord>>()
            .GetAsync(grant.Id, CancellationToken.None);
        var storedApproval = await factory.Services.GetRequiredService<JsonDocumentStore<SupportGrantApprovalRecord>>()
            .GetAsync(approval.Reference, CancellationToken.None);
        Assert.Equal("Pending", storedGrant!.Status);
        Assert.False(storedApproval!.Used);
        Assert.DoesNotContain(await factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>()
            .GetAllAsync(CancellationToken.None), audit => audit.Action == "support_grant.approved");
    }

    private static async Task SeedTenantDetailAsync(OperationsWebApplicationFactory factory)
    {
        await factory.Services.GetRequiredService<JsonDocumentStore<TenantAccount>>()
            .PutAsync("demo", new TenantAccount("demo", "Demo", "Active", 1, 0), CancellationToken.None);
        var now = DateTimeOffset.UtcNow;
        await factory.Services.GetRequiredService<JsonDocumentStore<SupportGrantRecord>>()
            .PutAsync("grant-1", new SupportGrantRecord("grant-1", "demo", "requester", "read-only",
                now.AddMinutes(30), "Active")
            {
                CreatedAt = now.AddMinutes(-10),
                ApprovedAt = now.AddMinutes(-5),
                ApprovedBy = "approver"
            }, CancellationToken.None);
        await SeedAuditsAsync(factory, AuditRecord("tenant-audit", now.AddMinutes(-1), target: "demo"));
    }

    [Theory]
    [Trait("Category", "OpsAudit")]
    [InlineData("limit=abc")]
    [InlineData("from=bad")]
    [InlineData("to=not-a-timestamp")]
    public async Task Malformed_audit_primitives_return_ops_error_payloads(string query)
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        const string requestId = "malformed-audit-query";
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/ops/audit?{query}");
        request.Headers.Add("X-Request-Id", requestId);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(requestId, response.Headers.GetValues("X-Request-Id").Single());
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(requestId, document.RootElement.GetProperty("request_id").GetString());
        Assert.Equal(OpsErrorCodes.InvalidArgument, document.RootElement.GetProperty("error").GetProperty("code").GetString());
        Assert.False(document.RootElement.TryGetProperty("title", out _));
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Audit_snapshot_returns_a_deleted_upcoming_row_and_preserves_matched_total()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var store = factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>();
        var createdAt = DateTimeOffset.UtcNow.AddMinutes(-5);
        await SeedAuditsAsync(factory,
            AuditRecord("a", createdAt), AuditRecord("b", createdAt), AuditRecord("c", createdAt));

        using var first = await client.GetAsync("/ops/audit?sort=createdAt&direction=asc&limit=1");
        using var firstDocument = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        var cursor = firstDocument.RootElement.GetProperty("next_cursor").GetString()!;
        Assert.True(await store.DeleteAsync("b", CancellationToken.None));

        using var second = await client.GetAsync($"/ops/audit?sort=createdAt&direction=asc&limit=1&cursor={Uri.EscapeDataString(cursor)}");
        using var secondDocument = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
        Assert.Equal("b", secondDocument.RootElement.GetProperty("items")[0].GetProperty("id").GetString());
        Assert.Equal(3, secondDocument.RootElement.GetProperty("matched_total").GetInt32());
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public void Snapshot_cap_evicts_before_inserting_the_next_snapshot()
    {
        var clock = new MutableTimeProvider { UtcNow = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero) };
        var store = new OpsSnapshotStore(clock);
        var ids = new List<string>();
        for (var index = 0; index < 256; index++)
        {
            clock.UtcNow = clock.UtcNow.AddSeconds(1);
            ids.Add(store.Create(clock.UtcNow, [index.ToString()], 1));
        }

        clock.UtcNow = clock.UtcNow.AddSeconds(1);
        var newest = store.Create(clock.UtcNow, ["newest"], 1);

        Assert.False(store.TryGet(ids[0], out _));
        Assert.True(store.TryGet(ids[1], out _));
        Assert.True(store.TryGet(newest, out _));
    }

    [Theory]
    [Trait("Category", "OpsAudit")]
    [InlineData("https://example.test/evidence")]
    [InlineData("evidence://host/path")]
    [InlineData("postmortem://host/path")]
    [InlineData("audit://host/path")]
    [InlineData("object://host/path")]
    [InlineData("s3://bucket/path")]
    [InlineData("relative/path")]
    public void Audit_projection_allows_only_safe_reference_schemes_and_relative_paths(string reference)
    {
        var record = new OpsAuditRecord("id", "operator", "backup.restore_verified", "restore", DateTimeOffset.UtcNow)
        {
            Details = new Dictionary<string, string?> { ["report_ref"] = reference }
        };

        Assert.Equal(reference, OpsAuditProjection.Detail(record).Evidence.ReportRef);
    }

    [Theory]
    [Trait("Category", "OpsAudit")]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/plain,secret")]
    [InlineData("file:///etc/passwd")]
    [InlineData("vbscript:msgbox(1)")]
    [InlineData("ftp://example.test/file")]
    [InlineData("offsite://backup-target")]
    [InlineData("//example.test/path")]
    [InlineData("/rooted/absolute/path")]
    public void Audit_projection_rejects_unknown_or_dangerous_reference_schemes(string reference)
    {
        var record = new OpsAuditRecord("id", "operator", "backup.restore_verified", "restore", DateTimeOffset.UtcNow)
        {
            Details = new Dictionary<string, string?> { ["report_ref"] = reference }
        };

        Assert.Null(OpsAuditProjection.Detail(record).Evidence.ReportRef);
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task New_audits_minimize_reason_details_and_backup_target_references_at_rest()
    {
        var path = Path.Combine(Path.GetTempPath(), $"regent-ops-audit-minimization-{Guid.NewGuid():N}.json");
        var store = new JsonDocumentStore<OpsAuditRecord>(path);
        var clock = new MutableTimeProvider { UtcNow = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero) };
        const string rawReason = "raw-reason-marker";
        const string rawResolution = "raw-resolution-marker";
        const string rawTargetRef = "s3://bucket/raw-target-marker";
        var profile = new BackupProfileRecord("default", "local", true, "rustfs,offsite", 35)
        {
            RustFs = true,
            Offsite = true,
            Schedule = "daily",
            TargetRef = rawTargetRef
        };
        var details = new Dictionary<string, string?>
        {
            ["resolution"] = rawResolution,
            ["message"] = "raw-message-marker",
            ["reason"] = rawReason,
            ["error"] = "raw-error-marker",
            ["raw"] = "raw-field-marker",
            ["title"] = "raw-title-marker",
            ["public_impact"] = "raw-impact-marker",
            ["description"] = "raw-description-marker",
            ["payload"] = "raw-payload-marker",
            ["credential"] = "raw-credential-marker",
            ["token"] = "raw-token-marker",
            ["secret"] = "raw-secret-marker",
            ["password"] = "raw-password-marker",
            ["target_ref"] = rawTargetRef,
            ["report_ref"] = "evidence://report/ok",
            ["evidence_refs"] = "evidence://one/ok,javascript:alert(1)"
        };
        try
        {
            var audit = OpsAuditWriter.Create(clock, "operator", "backup.profile_updated", "default", "request",
                rawReason, afterState: BackupProfileRules.AuditState(profile), details: details);
            await OpsAuditWriter.WriteAsync(store, audit, CancellationToken.None);

            var json = await File.ReadAllTextAsync(path);
            Assert.DoesNotContain(rawReason, json, StringComparison.Ordinal);
            Assert.DoesNotContain(rawResolution, json, StringComparison.Ordinal);
            Assert.DoesNotContain(rawTargetRef, json, StringComparison.Ordinal);
            Assert.DoesNotContain("\"TargetRef\"", json, StringComparison.Ordinal);
            Assert.DoesNotContain("\"target_ref\":", json, StringComparison.Ordinal);
            var stored = await store.GetAsync(audit.Id, CancellationToken.None);
            Assert.NotNull(stored);
            Assert.Null(stored.Reason);
            Assert.True(stored.ReasonRecorded);
            Assert.Equal(ReasonHash(rawReason), stored.ReasonSha256);
            Assert.NotNull(stored.Details);
            Assert.DoesNotContain(stored.Details.Keys, key => key.Equals("target_ref", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(ReasonHash(rawTargetRef), stored.Details["target_ref_sha256"]);
            Assert.Equal("evidence://report/ok", stored.Details["report_ref"]);
            Assert.Equal("evidence://one/ok", stored.Details["evidence_refs"]);
            Assert.NotNull(stored.AfterState);
            Assert.Null(stored.AfterState.TargetRef);
            Assert.Equal(ReasonHash(rawTargetRef), stored.AfterState.TargetRefSha256);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public void Audit_projection_reads_legacy_backup_target_refs_without_returning_them()
    {
        const string legacyTargetRef = "s3://bucket/legacy-target";
        var record = new OpsAuditRecord("id", "operator", "backup.profile_updated", "default", DateTimeOffset.UtcNow)
        {
            AfterState = new BackupProfileAuditState(true, "rustfs", 35, "daily", legacyTargetRef)
        };

        var detail = OpsAuditProjection.Detail(record);

        Assert.Equal(new[] { "rustfs" }, detail.Evidence.Components);
        Assert.Equal(ReasonHash(legacyTargetRef), detail.Evidence.BackupTargetSha256);
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Revoked_grant_audit_reconciliation_preserves_revocation_request_and_timestamp()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        await factory.Services.GetRequiredService<JsonDocumentStore<TenantAccount>>()
            .PutAsync("demo", new TenantAccount("demo", "Demo", "Active", 1, 0), CancellationToken.None);
        var service = factory.Services.GetRequiredService<OperationsService>();
        var approval = await service.IssueTenantApprovalAsync("demo", "read-only", "tenant-owner", 30,
            CancellationToken.None);
        var grant = await service.CreateGrantAsync("demo", "requester", "read-only", 30, approval.Reference,
            CancellationToken.None, requestId: "approval-request");
        await service.ApproveGrantAsync(grant.Id, "approver", CancellationToken.None, requestId: "approval-request");
        await service.RevokeGrantAsync(grant.Id, "revoker", CancellationToken.None, requestId: "revocation-request");
        var decisions = factory.Services.GetRequiredService<JsonDocumentStore<SupportGrantDecisionRecord>>();
        var decision = Assert.Single(await decisions.GetAllAsync(CancellationToken.None));
        Assert.Equal("approval-request", decision.RequestId);
        Assert.Equal("revocation-request", decision.RevocationRequestId);
        var audits = factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>();
        var approved = Assert.Single(await audits.GetAllAsync(CancellationToken.None),
            audit => audit.Action == "support_grant.approved");
        Assert.Equal(decision.ApprovedAt, approved.CreatedAt);
        var revoked = Assert.Single(await audits.GetAllAsync(CancellationToken.None),
            audit => audit.Action == "support_grant.revoked");
        Assert.Equal(decision.RevokedAt, revoked.CreatedAt);
        Assert.True(await audits.DeleteAsync(revoked.Id, CancellationToken.None));

        await service.GrantsAsync(new OpsListQuery(), "reader", CancellationToken.None,
            requestId: "different-reconciliation-request");

        var reconciled = await audits.GetAsync(revoked.Id, CancellationToken.None);
        Assert.NotNull(reconciled);
        Assert.Equal("revocation-request", reconciled.RequestId);
        Assert.Equal(decision.RevokedAt, reconciled.CreatedAt);
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Skipped_audit_replay_after_journal_restart_is_idempotent()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true, useMutableClock: true);
        var alertId = Guid.NewGuid();
        var alerts = factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>();
        await alerts.PutAsync(alertId.ToString(), new AlertRecord
        {
            Id = alertId,
            Fingerprint = "skip-replay",
            SloName = "api",
            Status = "Acknowledged",
            Level = "L1",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
            Revision = 2
        }, CancellationToken.None);
        var incoming = new AlertRecord
        {
            Id = alertId,
            Fingerprint = "skip-replay",
            SloName = "api",
            Status = "Firing",
            Level = "L1",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
            Revision = 1
        };
        var sourceAudit = OpsAuditWriter.Create(factory.Clock, "operator", "observability.alert_updated",
            alertId.ToString(), "source-request", id: "source-audit",
            createdAt: new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var state = OpsMutationJournal.State("alert.put", alertId.ToString(), 1, incoming, auditIds: [sourceAudit.Id]);
        var mutation = new OpsMutationRecord
        {
            Id = "pending-skip-replay",
            CreatedAt = new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero),
            PayloadHash = OpsMutationJournal.MutationId("pending-skip-replay", [state], [sourceAudit]).Split(':').Last(),
            States = [state],
            Audits = [sourceAudit]
        };
        var mutations = factory.Services.GetRequiredService<JsonDocumentStore<OpsMutationRecord>>();
        var audits = factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>();
        await mutations.PutAsync(mutation.Id, mutation, CancellationToken.None);
        var journal = factory.Services.GetRequiredService<OpsMutationJournal>();

        await journal.ReconcileAsync(CancellationToken.None);
        var first = Assert.Single(await audits.GetAllAsync(CancellationToken.None),
            audit => audit.Action == "ops.state_skipped");
        var firstJson = JsonSerializer.Serialize(first);
        factory.Clock.UtcNow = factory.Clock.UtcNow.AddMinutes(1);
        await mutations.PutAsync(mutation.Id, mutation, CancellationToken.None);

        await journal.ReconcileAsync(CancellationToken.None);
        var replayed = await audits.GetAsync(first.Id, CancellationToken.None);

        Assert.NotNull(replayed);
        Assert.Equal(firstJson, JsonSerializer.Serialize(replayed));
        Assert.Equal(sourceAudit.CreatedAt, replayed.CreatedAt);
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Audit_get_recovers_a_journaled_audit_outage_without_manual_reconciliation()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var alertId = Guid.NewGuid();
        await factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>().PutAsync(alertId.ToString(),
            new AlertRecord
            {
                Id = alertId,
                Fingerprint = "audit-read-recovery",
                SloName = "api",
                Status = "Firing",
                Level = "L1",
                Message = "Impact",
                CreatedAt = DateTimeOffset.UtcNow,
                UpdatedAt = DateTimeOffset.UtcNow,
                Revision = 1
            }, CancellationToken.None);
        var auditPath = Path.Combine(factory.DataPath, "audit.json");
        var backupPath = $"{auditPath}.audit-read-recovery-backup";
        if (File.Exists(auditPath)) File.Move(auditPath, backupPath);
        Directory.CreateDirectory(auditPath);
        try
        {
            await Assert.ThrowsAsync<JsonStorageException>(() => factory.Services.GetRequiredService<ObservabilityService>()
                .ResolveAlertAsync(alertId, new AlertResolutionRequest("Recovered"), "operator-42",
                    "audit-read-recovery-request", CancellationToken.None));
        }
        finally
        {
            Directory.Delete(auditPath);
            if (File.Exists(backupPath)) File.Move(backupPath, auditPath);
        }

        using var response = await client.GetAsync("/ops/audit?requestId=audit-read-recovery-request");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var audit = Assert.Single(document.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal("observability.alert_resolved", audit.GetProperty("action").GetString());
        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<OpsMutationRecord>>()
            .GetAllAsync(CancellationToken.None));
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Tenant_detail_associates_grant_audits_beyond_the_newest_one_hundred_grants()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        await factory.Services.GetRequiredService<JsonDocumentStore<TenantAccount>>()
            .PutAsync("demo", new TenantAccount("demo", "Demo", "Active", 1, 0), CancellationToken.None);
        var grants = factory.Services.GetRequiredService<JsonDocumentStore<SupportGrantRecord>>();
        var now = DateTimeOffset.UtcNow;
        for (var index = 0; index < 101; index++)
        {
            var id = $"grant-{index:000}";
            await grants.PutAsync(id, new SupportGrantRecord(id, "demo", "operator", "read-only",
                now.AddMinutes(30), "Active") { CreatedAt = now.AddSeconds(-index) }, CancellationToken.None);
        }
        await SeedAuditsAsync(factory, AuditRecord("old-grant-audit", now.AddMinutes(-1),
            action: "support_grant.approved", target: "grant-000"));

        using var response = await client.GetAsync("/ops/tenants/demo");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(100, document.RootElement.GetProperty("supportGrants").EnumerateArray().Count());
        Assert.Equal("old-grant-audit", Assert.Single(document.RootElement.GetProperty("recentAuditEvents")
            .EnumerateArray()).GetProperty("id").GetString());
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Slo_delete_and_backup_profile_update_audits_include_complete_evidence()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        var observability = factory.Services.GetRequiredService<ObservabilityService>();
        await observability.SaveSloAsync(new SloUpsertRequest
        {
            Name = "evidence_slo",
            Metric = "api.request",
            Target = 0.99m,
            MinimumSampleCount = 1,
            Dimension = "TenantService",
            TenantId = "tenant-a",
            ServiceName = "api"
        }, "operator", null, null, CancellationToken.None);
        await observability.DeleteSloAsync("evidence_slo", "operator", null, "\"1\"", CancellationToken.None);
        var audits = factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>();
        var deletedSlo = Assert.Single(await audits.GetAllAsync(CancellationToken.None),
            audit => audit.Action == "observability.slo_deleted");
        Assert.Equal("tenant-a", deletedSlo.Details!["tenant_id"]);
        Assert.Equal("api", deletedSlo.Details["service_name"]);

        await factory.Services.GetRequiredService<JsonDocumentStore<BackupProfileRecord>>()
            .PutAsync("default", new BackupProfileRecord("default", "local", false, "none", 0)
            {
                Schedule = "daily",
                Version = 1
            }, CancellationToken.None);
        var operations = factory.Services.GetRequiredService<OperationsService>();
        var updated = await operations.ConfigureBackupAsync(new BackupProfileUpdateRequest(
            new BackupProfileRecord("default", "local", true, "rustfs,offsite", 35)
            {
                RustFs = true,
                Offsite = true,
                Schedule = "daily",
                TargetRef = "s3://bucket/evidence-target"
            }, 1, "raw-reason-marker"), "\"1\"", "operator", CancellationToken.None,
            requestId: "backup-profile-evidence");
        var profileAudit = Assert.Single(await audits.GetAllAsync(CancellationToken.None),
            audit => audit.Action == "backup.profile_updated");
        Assert.Equal(updated.Version.ToString(), profileAudit.Details!["profile_version"]);
        Assert.Equal(updated.Components, profileAudit.Details["components"]);
        var detail = await factory.Services.GetRequiredService<OpsAuditReadService>()
            .GetAsync(profileAudit.Id, CancellationToken.None);
        Assert.Equal(new[] { "rustfs", "offsite" }, detail.Evidence.Components);
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Restore_verified_audit_includes_backup_set_components_and_scope()
    {
        using var factory = new OperationsWebApplicationFactory("Development", true);
        using var requester = factory.CreateClient();
        requester.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var backup = Assert.Single(await CreateCompletedBackupSetAsync(factory, requester, includeKeyVault: false));
        var restoreId = await CreatePendingRestoreAsync(requester, backup.Id);
        using var approver = factory.CreateClient();
        approver.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE", operatorId: "second-operator"));
        using var approval = await SendWriteAsync(approver, "POST", $"/ops/restores/{restoreId}/approve",
            """{"resolution":"Isolated verification","evidenceRef":"evidence://restore/manifest-1","verificationMode":"isolated-manifest"}""");
        Assert.Equal(HttpStatusCode.OK, approval.StatusCode);

        var audits = factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>();
        var audit = Assert.Single(await audits.GetAllAsync(CancellationToken.None),
            item => item.Action == "backup.restore_verified");
        var backupJob = await factory.Services.GetRequiredService<JsonDocumentStore<BackupJobRecord>>()
            .GetAsync(backup.Id.ToString(), CancellationToken.None);
        Assert.Equal(backupJob!.BackupSetId?.ToString("N"), audit.Details!["backup_set_id"]);
        Assert.Equal("rustfs", audit.Details["components"]);
        Assert.Equal("Full", audit.Details["scope"]);
        var detail = await factory.Services.GetRequiredService<OpsAuditReadService>()
            .GetAsync(audit.Id, CancellationToken.None);
        Assert.Equal(backupJob.BackupSetId?.ToString("N"), detail.Evidence.BackupSetId);
        Assert.Equal(new[] { "rustfs" }, detail.Evidence.Components);
        Assert.Equal("Full", detail.Evidence.Scope);
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Non_audit_lists_keep_current_value_behavior_for_deleted_upcoming_rows()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var alerts = factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>();
        var now = DateTimeOffset.UtcNow;
        var ids = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        for (var index = 0; index < ids.Length; index++)
            await alerts.PutAsync(ids[index].ToString(), new AlertRecord
            {
                Id = ids[index],
                Fingerprint = $"snapshot-{index}",
                SloName = "api",
                Status = "Firing",
                Level = "L1",
                CreatedAt = now,
                UpdatedAt = now
            }, CancellationToken.None);

        using var first = await client.GetAsync("/ops/observability/alerts?limit=1&sort=updatedAt&direction=asc");
        using var firstDocument = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        var firstId = firstDocument.RootElement.GetProperty("items")[0].GetProperty("id").GetGuid();
        var upcomingId = ids.First(id => id != firstId).ToString();
        var cursor = firstDocument.RootElement.GetProperty("next_cursor").GetString()!;
        Assert.True(await alerts.DeleteAsync(upcomingId, CancellationToken.None));

        using var second = await client.GetAsync($"/ops/observability/alerts?limit=1&sort=updatedAt&direction=asc&cursor={Uri.EscapeDataString(cursor)}");
        using var secondDocument = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
        Assert.NotEqual(upcomingId, secondDocument.RootElement.GetProperty("items")[0].GetProperty("id").GetString());
        Assert.Equal(3, secondDocument.RootElement.GetProperty("matched_total").GetInt32());
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task OpenAPI_closes_audit_evidence_and_constrains_tenant_and_audit_contracts()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");
        var tenantDetail = paths.GetProperty("/ops/tenants/{id}").GetProperty("get");
        Assert.Equal("#/components/schemas/TenantDetailDto", tenantDetail.GetProperty("responses").GetProperty("200")
            .GetProperty("content").GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString());
        foreach (var status in new[] { "401", "403", "404" })
            Assert.Equal("#/components/schemas/OpsErrorResponse", tenantDetail.GetProperty("responses")
                .GetProperty(status).GetProperty("content").GetProperty("application/json")
                .GetProperty("schema").GetProperty("$ref").GetString());

        var parameters = paths.GetProperty("/ops/audit").GetProperty("get").GetProperty("parameters")
            .EnumerateArray().ToDictionary(parameter => parameter.GetProperty("name").GetString()!, parameter => parameter);
        Assert.Equal(200, parameters["operator"].GetProperty("schema").GetProperty("maxLength").GetInt32());
        Assert.Equal(500, parameters["target"].GetProperty("schema").GetProperty("maxLength").GetInt32());
        Assert.Equal(8192, parameters["cursor"].GetProperty("schema").GetProperty("maxLength").GetInt32());
        Assert.Equal(new[] { "createdAt", "operatorId", "action", "target", "id" }, parameters["sort"]
            .GetProperty("schema").GetProperty("enum").EnumerateArray().Select(value => value.GetString()!));
        Assert.Equal(new[] { "asc", "desc" }, parameters["direction"].GetProperty("schema")
            .GetProperty("enum").EnumerateArray().Select(value => value.GetString()!));
        Assert.Equal("^([1-9][0-9]?|100)$", parameters["limit"].GetProperty("schema").GetProperty("pattern").GetString());
        Assert.Contains("T", parameters["from"].GetProperty("schema").GetProperty("pattern").GetString());
        Assert.Contains("T", parameters["to"].GetProperty("schema").GetProperty("pattern").GetString());
        var kind = document.RootElement.GetProperty("components").GetProperty("schemas")
            .GetProperty("OpsAuditEvidenceDto").GetProperty("properties").GetProperty("kind");
        Assert.Equal("string", kind.GetProperty("type").GetString());
        Assert.Equal(new[] { "tenant", "grant", "backup", "incident", "observability", "mutation", "unknown" },
            kind.GetProperty("enum").EnumerateArray().Select(value => value.GetString()!));
    }
}
