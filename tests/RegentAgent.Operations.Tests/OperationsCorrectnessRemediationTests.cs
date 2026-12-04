using System.Net;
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
    public async Task Healthy_transition_starts_a_new_alert_episode_without_mutating_resolved_history()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        var service = factory.Services.GetRequiredService<ObservabilityService>();
        await service.SaveSloAsync(new SloUpsertRequest
        {
            Name = "episode_api", Metric = "episode.request", Target = 0.99m, MinimumSampleCount = 1
        }, "operator", null, null, CancellationToken.None);
        var samples = factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>();
        await samples.PutAsync("failure-1", new TelemetrySample
        {
            Id = "failure-1", Metric = "episode.request", Success = false, ObservedAt = DateTimeOffset.UtcNow
        }, CancellationToken.None);
        var first = Assert.Single(await service.EvaluateAsync(CancellationToken.None));
        var firstAlertId = first.AlertId!.Value;

        await samples.DeleteAsync("failure-1", CancellationToken.None);
        await samples.PutAsync("success-1", new TelemetrySample
        {
            Id = "success-1", Metric = "episode.request", Success = true, ObservedAt = DateTimeOffset.UtcNow
        }, CancellationToken.None);
        var healthy = Assert.Single(await service.EvaluateAsync(CancellationToken.None));
        Assert.Equal("Healthy", healthy.Status);
        var alerts = factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>();
        var resolved = (await alerts.GetAsync(firstAlertId.ToString(), CancellationToken.None))!;
        Assert.Equal("Resolved", resolved.Status);
        Assert.True(resolved.RecoveryObserved);
        var resolvedJson = JsonSerializer.Serialize(resolved);

        await samples.DeleteAsync("success-1", CancellationToken.None);
        await samples.PutAsync("failure-2", new TelemetrySample
        {
            Id = "failure-2", Metric = "episode.request", Success = false, ObservedAt = DateTimeOffset.UtcNow
        }, CancellationToken.None);
        var second = Assert.Single(await service.EvaluateAsync(CancellationToken.None));
        Assert.NotNull(second.AlertId);
        Assert.NotEqual(firstAlertId, second.AlertId);
        Assert.Equal(JsonSerializer.Serialize(resolved), JsonSerializer.Serialize(
            (await alerts.GetAsync(firstAlertId.ToString(), CancellationToken.None))!));
        Assert.Equal(2, (await alerts.GetAllAsync(CancellationToken.None)).Count);
    }

    [Fact]
    public async Task Slo_generation_change_starts_a_new_episode_after_manual_resolution()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        var service = factory.Services.GetRequiredService<ObservabilityService>();
        await service.SaveSloAsync(new SloUpsertRequest
        {
            Name = "generation_api", Metric = "generation.request", Target = 0.99m, MinimumSampleCount = 1
        }, "operator", null, null, CancellationToken.None);
        await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>().PutAsync("failure",
            new TelemetrySample { Id = "failure", Metric = "generation.request", Success = false, ObservedAt = DateTimeOffset.UtcNow },
            CancellationToken.None);
        var first = Assert.Single(await service.EvaluateAsync(CancellationToken.None));
        await service.ResolveAlertAsync(first.AlertId!.Value, new AlertResolutionRequest("Manual resolution"),
            "operator", null, CancellationToken.None);
        await service.SaveSloAsync(new SloUpsertRequest
        {
            Name = "generation_api", Metric = "generation.request", Target = 0.9m, MinimumSampleCount = 1,
            ExpectedVersion = 1
        }, "operator", null, "\"1\"", CancellationToken.None);

        var second = Assert.Single(await service.EvaluateAsync(CancellationToken.None));

        Assert.NotNull(second.AlertId);
        Assert.NotEqual(first.AlertId, second.AlertId);
        Assert.Equal(2, (await service.ListAlertsAsync(CancellationToken.None)).Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Stale_evaluation_work_is_discarded_after_update_or_delete(bool delete)
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        var service = factory.Services.GetRequiredService<ObservabilityService>();
        await service.SaveSloAsync(new SloUpsertRequest
        {
            Name = "stale_api", Metric = "stale.request", Target = 0.99m, MinimumSampleCount = 1
        }, "operator", null, null, CancellationToken.None);
        await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>().PutAsync("failure",
            new TelemetrySample { Id = "failure", Metric = "stale.request", Success = false, ObservedAt = DateTimeOffset.UtcNow },
            CancellationToken.None);
        var now = DateTimeOffset.UtcNow;
        var stale = Assert.Single(await service.CalculateEvaluationsAsync(now, CancellationToken.None));
        if (delete)
            await service.DeleteSloAsync("stale_api", "operator", null, "\"1\"", CancellationToken.None);
        else
            await service.SaveSloAsync(new SloUpsertRequest
            {
                Name = "stale_api", Metric = "stale.request", Target = 0.5m, MinimumSampleCount = 1,
                ExpectedVersion = 1
            }, "operator", null, "\"1\"", CancellationToken.None);

        var result = await service.SyncAlertAsync(stale, now, "operator", null, CancellationToken.None);

        Assert.Null(result);
        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>()
            .GetAllAsync(CancellationToken.None));
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Mutation_journal_rejects_payload_collisions_and_ids_include_payload_hashes()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        var journal = factory.Services.GetRequiredService<OpsMutationJournal>();
        var alertId = Guid.NewGuid();
        var firstAlert = new AlertRecord
        {
            Id = alertId, Fingerprint = "collision", SloName = "api", Status = "Firing", Revision = 1
        };
        var secondAlert = JsonSerializer.Deserialize<AlertRecord>(JsonSerializer.Serialize(firstAlert))!;
        secondAlert.Message = "Different payload";
        var firstState = OpsMutationJournal.State("alert.put", alertId.ToString(), 1, firstAlert);
        var secondState = OpsMutationJournal.State("alert.put", alertId.ToString(), 1, secondAlert);
        var mutations = factory.Services.GetRequiredService<JsonDocumentStore<OpsMutationRecord>>();
        await mutations.PutAsync("collision", new OpsMutationRecord
        {
            Id = "collision",
            CreatedAt = DateTimeOffset.UtcNow,
            PayloadHash = OpsMutationJournal.MutationId("collision", [firstState], []).Split(':').Last(),
            States = [firstState],
            Audits = []
        }, CancellationToken.None);

        var conflict = await Assert.ThrowsAsync<OpsRequestException>(() =>
            journal.CommitAsync("collision", [secondState], [], CancellationToken.None));

        Assert.Equal(OpsErrorCodes.MutationConflict, conflict.Code);
        Assert.NotEqual(OpsMutationJournal.MutationId("operation", [firstState], []),
            OpsMutationJournal.MutationId("operation", [secondState], []));
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Pending_ack_is_reconciled_before_a_different_manual_resolution()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        var alertId = Guid.NewGuid();
        var alerts = factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>();
        await alerts.PutAsync(alertId.ToString(), new AlertRecord
        {
            Id = alertId, Fingerprint = "fault-fingerprint", SloName = "api", Status = "Firing", Level = "L1",
            Message = "Impact", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow, Revision = 1
        }, CancellationToken.None);
        var acknowledged = JsonSerializer.Deserialize<AlertRecord>(JsonSerializer.Serialize(
            (await alerts.GetAsync(alertId.ToString(), CancellationToken.None))!))!;
        acknowledged.Status = "Acknowledged";
        acknowledged.AcknowledgedBy = "operator-1";
        acknowledged.AcknowledgedAt = DateTimeOffset.UtcNow;
        acknowledged.Revision = 2;
        var state = OpsMutationJournal.State("alert.put", alertId.ToString(), 2, acknowledged);
        var audit = OpsAuditWriter.Create(TimeProvider.System, "operator-1", "observability.alert_acknowledged",
            alertId.ToString(), "ack-request", "Alert acknowledged.", "Firing", "Acknowledged",
            $"observability.alert_acknowledged:{alertId:N}:2");
        await factory.Services.GetRequiredService<JsonDocumentStore<OpsMutationRecord>>().PutAsync("pending-ack",
            new OpsMutationRecord
            {
                Id = "pending-ack",
                CreatedAt = DateTimeOffset.UtcNow,
                PayloadHash = OpsMutationJournal.MutationId("pending-ack", [state], [audit]).Split(':').Last(),
                States = [state],
                Audits = [audit]
            }, CancellationToken.None);

        await factory.Services.GetRequiredService<ObservabilityService>().ResolveAlertAsync(alertId,
            new AlertResolutionRequest("Manual resolution"), "operator-2", "resolve-request", CancellationToken.None);

        var resolved = (await alerts.GetAsync(alertId.ToString(), CancellationToken.None))!;
        Assert.Equal("Resolved", resolved.Status);
        Assert.Equal("Manual resolution", resolved.Resolution);
        var audits = await factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>()
            .GetAllAsync(CancellationToken.None);
        Assert.Contains(audits, audit => audit.Action == "observability.alert_acknowledged"
            && audit.OperatorId == "operator-1" && audit.RequestId == "ack-request");
        Assert.Contains(audits, audit => audit.Action == "observability.alert_resolved"
            && audit.OperatorId == "operator-2" && audit.RequestId == "resolve-request");
        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<OpsMutationRecord>>()
            .GetAllAsync(CancellationToken.None));
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Equal_revision_silence_replay_preserves_manual_acknowledgement()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        var alertId = Guid.NewGuid();
        var alerts = factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>();
        await alerts.PutAsync(alertId.ToString(), new AlertRecord
        {
            Id = alertId, Fingerprint = "equal-revision", SloName = "api", Status = "Firing", Level = "L1",
            Message = "Impact", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow, Revision = 1
        }, CancellationToken.None);
        var silenced = JsonSerializer.Deserialize<AlertRecord>(JsonSerializer.Serialize(
            (await alerts.GetAsync(alertId.ToString(), CancellationToken.None))!))!;
        silenced.Status = "Silenced";
        silenced.Revision = 2;
        var silence = new AlertSilenceRecord
        {
            Fingerprint = "equal-revision", Reason = "Maintenance", ApprovedBy = "operator-1",
            CreatedAt = DateTimeOffset.UtcNow, ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(30), Revision = 1
        };
        var silenceState = OpsMutationJournal.State("silence.put", silence.Id.ToString(), 1, silence, true);
        var alertState = OpsMutationJournal.State("alert.put", alertId.ToString(), 2, silenced);
        var silenceAudit = OpsAuditWriter.Create(TimeProvider.System, "operator-1", "observability.silence_created",
            silence.Id.ToString(), "silence-request", "Maintenance", afterStatus: null,
            id: $"observability.silence:{silence.Id:N}:1");
        var alertAudit = OpsAuditWriter.Create(TimeProvider.System, "operator-1", "observability.alert_silenced",
            alertId.ToString(), "silence-request", "Maintenance", "Firing", "Silenced",
            $"observability.alert_silenced:{alertId:N}:2");
        var states = new[] { silenceState, alertState };
        var auditRecords = new[] { silenceAudit, alertAudit };
        await factory.Services.GetRequiredService<JsonDocumentStore<OpsMutationRecord>>().PutAsync("pending-silence",
            new OpsMutationRecord
            {
                Id = "pending-silence",
                CreatedAt = DateTimeOffset.UtcNow,
                PayloadHash = OpsMutationJournal.MutationId("pending-silence", states, auditRecords).Split(':').Last(),
                States = states,
                Audits = auditRecords
            }, CancellationToken.None);

        var manual = (await alerts.GetAsync(alertId.ToString(), CancellationToken.None))!;
        manual.Status = "Acknowledged";
        manual.AcknowledgedBy = "operator-2";
        manual.AcknowledgedAt = DateTimeOffset.UtcNow;
        manual.Revision = 2;
        await alerts.PutAsync(alertId.ToString(), manual, CancellationToken.None);
        await factory.Services.GetRequiredService<OpsMutationJournal>().ReconcileAsync(CancellationToken.None);

        var reconciled = (await alerts.GetAsync(alertId.ToString(), CancellationToken.None))!;
        Assert.Equal("Acknowledged", reconciled.Status);
        Assert.Equal("operator-2", reconciled.AcknowledgedBy);
        Assert.Equal(2, reconciled.Revision);
        var audits = await factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>()
            .GetAllAsync(CancellationToken.None);
        Assert.DoesNotContain(audits, audit => audit.Action == "observability.alert_silenced");
        Assert.Contains(audits, audit => audit.Action == "ops.state_skipped"
            && audit.Target == alertId.ToString() && audit.Details!["outcome"] == "skipped");
        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<OpsMutationRecord>>()
            .GetAllAsync(CancellationToken.None));
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Conflicting_alert_mutation_is_quarantined_and_keeps_the_journal()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        var alertId = Guid.NewGuid();
        var alerts = factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>();
        await alerts.PutAsync(alertId.ToString(), new AlertRecord
        {
            Id = alertId, Fingerprint = "conflict-revision", SloName = "api", Status = "Resolved", Level = "L3",
            Message = "Impact", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow, Revision = 2
        }, CancellationToken.None);
        var incoming = JsonSerializer.Deserialize<AlertRecord>(JsonSerializer.Serialize(
            (await alerts.GetAsync(alertId.ToString(), CancellationToken.None))!))!;
        incoming.Status = "Acknowledged";
        incoming.Revision = 3;
        var audit = OpsAuditWriter.Create(TimeProvider.System, "operator-1", "observability.alert_acknowledged",
            alertId.ToString(), "conflict-request", "Acknowledged", "Resolved", "Acknowledged",
            $"observability.alert_acknowledged:{alertId:N}:3");
        var state = OpsMutationJournal.State("alert.put", alertId.ToString(), 3, incoming, auditIds: [audit.Id]);
        var mutations = factory.Services.GetRequiredService<JsonDocumentStore<OpsMutationRecord>>();
        await mutations.PutAsync("pending-conflict", new OpsMutationRecord
        {
            Id = "pending-conflict",
            CreatedAt = DateTimeOffset.UtcNow,
            PayloadHash = OpsMutationJournal.MutationId("pending-conflict", [state], [audit]).Split(':').Last(),
            States = [state],
            Audits = [audit]
        }, CancellationToken.None);

        await factory.Services.GetRequiredService<OpsMutationJournal>().ReconcileAsync(CancellationToken.None);

        var current = await alerts.GetAsync(alertId.ToString(), CancellationToken.None);
        Assert.NotNull(current);
        Assert.Equal("Resolved", current.Status);
        Assert.Equal(2, current.Revision);
        var audits = await factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>()
            .GetAllAsync(CancellationToken.None);
        Assert.DoesNotContain(audits, item => item.Action == "observability.alert_acknowledged");
        Assert.Contains(audits, item => item.Action == "ops.state_skipped"
                                        && item.Details!["outcome"] == "conflicting");
        var retained = Assert.Single(await mutations.GetAllAsync(CancellationToken.None));
        Assert.NotNull(retained.QuarantinedAt);
        Assert.Equal(0, retained.QuarantinedStateIndex);
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Audit_outage_recovers_on_the_next_relevant_read_without_manual_reconciliation()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        var alertId = Guid.NewGuid();
        await factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>().PutAsync(alertId.ToString(),
            new AlertRecord
            {
                Id = alertId, Fingerprint = "runtime-recovery", SloName = "api", Status = "Firing", Level = "L1",
                Message = "Impact", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow, Revision = 1
            }, CancellationToken.None);
        var auditPath = Path.Combine(factory.DataPath, "audit.json");
        var backupPath = $"{auditPath}.audit-failure-backup";
        if (File.Exists(auditPath)) File.Move(auditPath, backupPath);
        Directory.CreateDirectory(auditPath);
        try
        {
            await Assert.ThrowsAsync<JsonStorageException>(() => factory.Services.GetRequiredService<ObservabilityService>()
                .ResolveAlertAsync(alertId, new AlertResolutionRequest("Recovered"), "operator-42",
                    "runtime-recovery-request", CancellationToken.None));
        }
        finally
        {
            Directory.Delete(auditPath);
            if (File.Exists(backupPath)) File.Move(backupPath, auditPath);
        }

        var recovered = await factory.Services.GetRequiredService<ObservabilityService>()
            .GetAlertAsync(alertId, CancellationToken.None);

        Assert.Equal("Resolved", recovered.Status);
        Assert.Contains(await factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>()
            .GetAllAsync(CancellationToken.None), audit => audit.Action == "observability.alert_resolved"
                && audit.RequestId == "runtime-recovery-request");
        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<OpsMutationRecord>>()
            .GetAllAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Revoking_one_of_overlapping_silences_keeps_the_applicable_silence_in_history()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        var alertId = Guid.NewGuid();
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var alerts = factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>();
        await alerts.PutAsync(alertId.ToString(), new AlertRecord
        {
            Id = alertId, Fingerprint = "overlap", SloName = "api", Status = "Silenced", Level = "L1",
            Message = "Impact", CreatedAt = now, UpdatedAt = now, Revision = 1
        }, CancellationToken.None);
        var silences = factory.Services.GetRequiredService<JsonDocumentStore<AlertSilenceRecord>>();
        await silences.PutAsync(firstId.ToString(), new AlertSilenceRecord
        {
            Id = firstId, Fingerprint = "overlap", Reason = "First", ApprovedBy = "operator",
            CreatedAt = now, ExpiresAt = now.AddMinutes(30), Revision = 1
        }, CancellationToken.None);
        await silences.PutAsync(secondId.ToString(), new AlertSilenceRecord
        {
            Id = secondId, Fingerprint = "overlap", Reason = "Second", ApprovedBy = "operator",
            CreatedAt = now, ExpiresAt = now.AddMinutes(60), Revision = 1
        }, CancellationToken.None);
        var service = factory.Services.GetRequiredService<ObservabilityService>();

        await service.RevokeSilenceAsync(firstId, "operator-1", "revoke-first", CancellationToken.None);
        var retained = (await alerts.GetAsync(alertId.ToString(), CancellationToken.None))!;
        Assert.Equal("Silenced", retained.Status);
        Assert.Equal(secondId, retained.History[^1].SilenceId);
        Assert.Contains("remains active", retained.History[^1].Message);

        await service.RevokeSilenceAsync(secondId, "operator-2", "revoke-second", CancellationToken.None);
        var firing = (await alerts.GetAsync(alertId.ToString(), CancellationToken.None))!;
        Assert.Equal("Firing", firing.Status);
        Assert.Null(firing.History[^1].SilenceId);
    }

    [Fact]
    public async Task Expired_silence_is_not_effective_for_evaluation_or_read_projection()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true, useMutableClock: true);
        var service = factory.Services.GetRequiredService<ObservabilityService>();
        await service.SaveSloAsync(new SloUpsertRequest
        {
            Name = "expiry_api", Metric = "expiry.request", Target = 0.99m, MinimumSampleCount = 1
        }, "operator", null, null, CancellationToken.None);
        await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>().PutAsync("failure",
            new TelemetrySample { Id = "failure", Metric = "expiry.request", Success = false, ObservedAt = factory.Clock.UtcNow },
            CancellationToken.None);
        var evaluation = Assert.Single(await service.EvaluateAsync(CancellationToken.None));
        await service.SilenceAlertAsync(new AlertSilenceRequest(evaluation.Fingerprint, "Maintenance", 1),
            "operator", null, CancellationToken.None);
        factory.Clock.UtcNow = factory.Clock.UtcNow.AddMinutes(2);

        var projected = Assert.Single((await service.GetEvaluationSnapshotAsync(new OpsListQuery(), "operator",
            CancellationToken.None)).Items);
        Assert.Equal("Silenced", projected.AlertStatus);
        Assert.False(projected.AlertSynchronized);

        var synchronized = Assert.Single(await service.EvaluateAsync(CancellationToken.None));
        Assert.Equal("Firing", synchronized.AlertStatus);
        Assert.True(synchronized.AlertSynchronized);
    }

    [Fact]
    public async Task Read_projection_marks_stale_alert_level_as_unsynchronized()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        var service = factory.Services.GetRequiredService<ObservabilityService>();
        await service.SaveSloAsync(new SloUpsertRequest
        {
            Name = "projection_api", Metric = "projection.request", Target = 0.99m, MinimumSampleCount = 1
        }, "operator", null, null, CancellationToken.None);
        await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>().PutAsync("failure",
            new TelemetrySample
            {
                Id = "failure", Metric = "projection.request", Success = false,
                ObservedAt = DateTimeOffset.UtcNow, TraceId = "trace-projection"
            }, CancellationToken.None);
        var initial = Assert.Single(await service.EvaluateAsync(CancellationToken.None));
        Assert.Equal("Breaching", initial.Status);
        Assert.Equal("L3", initial.Level);
        Assert.True(initial.AlertSynchronized);
        var alerts = factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>();
        var stale = (await alerts.GetAsync(initial.AlertId!.Value.ToString(), CancellationToken.None))!;
        stale.Level = "L1";
        await alerts.PutAsync(stale.Id.ToString(), stale, CancellationToken.None);

        var projected = Assert.Single((await service.GetEvaluationSnapshotAsync(new OpsListQuery(), "operator",
            CancellationToken.None)).Items);

        Assert.Equal("Breaching", projected.Status);
        Assert.Equal("L1", projected.Level);
        Assert.Equal(initial.AlertId, projected.AlertId);
        Assert.False(projected.AlertSynchronized);
    }

    [Fact]
    public async Task Read_projection_marks_healthy_with_active_alert_as_unsynchronized()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        var service = factory.Services.GetRequiredService<ObservabilityService>();
        await service.SaveSloAsync(new SloUpsertRequest
        {
            Name = "healthy_projection_api", Metric = "healthy.projection", Target = 0.61m, MinimumSampleCount = 5
        }, "operator", null, null, CancellationToken.None);
        var samples = factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>();
        for (var index = 0; index < 5; index++)
            await samples.PutAsync($"sample-{index}", new TelemetrySample
            {
                Id = $"sample-{index}", Metric = "healthy.projection", Success = index < 3,
                ObservedAt = DateTimeOffset.UtcNow
            }, CancellationToken.None);
        var initial = Assert.Single(await service.EvaluateAsync(CancellationToken.None));
        Assert.Equal("Breaching", initial.Status);
        Assert.Equal("L3", initial.Level);
        Assert.True(initial.AlertSynchronized);
        for (var index = 5; index < 15; index++)
            await samples.PutAsync($"sample-{index}", new TelemetrySample
            {
                Id = $"sample-{index}", Metric = "healthy.projection", Success = true,
                ObservedAt = DateTimeOffset.UtcNow
            }, CancellationToken.None);

        var projected = Assert.Single((await service.GetEvaluationSnapshotAsync(new OpsListQuery(), "operator",
            CancellationToken.None)).Items);

        Assert.Equal("Healthy", projected.Status);
        Assert.Equal("Firing", projected.AlertStatus);
        Assert.Equal(initial.AlertId, projected.AlertId);
        Assert.False(projected.AlertSynchronized);
    }

    [Fact]
    public async Task Read_projection_marks_slo_version_mismatch_as_unsynchronized()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        var service = factory.Services.GetRequiredService<ObservabilityService>();
        await service.SaveSloAsync(new SloUpsertRequest
        {
            Name = "version_projection_api", Metric = "version.projection", Target = 0.99m,
            MinimumSampleCount = 1
        }, "operator", null, null, CancellationToken.None);
        await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>().PutAsync("failure",
            new TelemetrySample
            {
                Id = "failure", Metric = "version.projection", Success = false,
                ObservedAt = DateTimeOffset.UtcNow, TraceId = "trace-version"
            }, CancellationToken.None);
        var initial = Assert.Single(await service.EvaluateAsync(CancellationToken.None));
        Assert.True(initial.AlertSynchronized);

        await service.SaveSloAsync(new SloUpsertRequest
        {
            Name = "version_projection_api", Metric = "version.projection", Target = 0.9m,
            MinimumSampleCount = 1, ExpectedVersion = 1
        }, "operator", null, "\"1\"", CancellationToken.None);

        var projected = Assert.Single((await service.GetEvaluationSnapshotAsync(new OpsListQuery(), "operator",
            CancellationToken.None)).Items);
        Assert.Equal("Breaching", projected.Status);
        Assert.Equal(initial.Level, projected.Level);
        Assert.Equal(initial.AlertStatus, projected.AlertStatus);
        Assert.False(projected.AlertSynchronized);

        var synchronized = Assert.Single(await service.EvaluateAsync(CancellationToken.None));
        Assert.True(synchronized.AlertSynchronized);
        var alert = await factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>()
            .GetAsync(initial.AlertId!.Value.ToString(), CancellationToken.None);
        Assert.NotNull(alert);
        Assert.Equal(2, alert.SloVersion);
    }

    [Fact]
    public async Task Read_projection_marks_newer_trace_as_unsynchronized_without_severity_change()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        var service = factory.Services.GetRequiredService<ObservabilityService>();
        await service.SaveSloAsync(new SloUpsertRequest
        {
            Name = "trace_projection_api", Metric = "trace.projection", Target = 0.99m,
            MinimumSampleCount = 1
        }, "operator", null, null, CancellationToken.None);
        var samples = factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>();
        var observedAt = DateTimeOffset.UtcNow;
        await samples.PutAsync("sample-a", new TelemetrySample
        {
            Id = "sample-a", Metric = "trace.projection", Success = false,
            ObservedAt = observedAt, TraceId = "trace-old"
        }, CancellationToken.None);
        var initial = Assert.Single(await service.EvaluateAsync(CancellationToken.None));
        Assert.True(initial.AlertSynchronized);
        await samples.PutAsync("sample-z", new TelemetrySample
        {
            Id = "sample-z", Metric = "trace.projection", Success = false,
            ObservedAt = observedAt, TraceId = "trace-new"
        }, CancellationToken.None);

        var projected = Assert.Single((await service.GetEvaluationSnapshotAsync(new OpsListQuery(), "operator",
            CancellationToken.None)).Items);
        Assert.Equal("Breaching", projected.Status);
        Assert.Equal(initial.Level, projected.Level);
        Assert.Equal(initial.AlertStatus, projected.AlertStatus);
        Assert.False(projected.AlertSynchronized);
        var beforeSync = await factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>()
            .GetAsync(initial.AlertId!.Value.ToString(), CancellationToken.None);
        Assert.NotNull(beforeSync);
        Assert.Equal("trace-old", beforeSync.TraceId);

        var synchronized = Assert.Single(await service.EvaluateAsync(CancellationToken.None));
        Assert.True(synchronized.AlertSynchronized);
        var afterSync = await factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>()
            .GetAsync(initial.AlertId.Value.ToString(), CancellationToken.None);
        Assert.NotNull(afterSync);
        Assert.Equal("trace-new", afterSync.TraceId);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Actual_remains_null_below_minimum_sample_count(int sampleCount)
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        var service = factory.Services.GetRequiredService<ObservabilityService>();
        await service.SaveSloAsync(new SloUpsertRequest
        {
            Name = "nodata_api", Metric = "nodata.request", Target = 0.99m, MinimumSampleCount = 4
        }, "operator", null, null, CancellationToken.None);
        var samples = factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>();
        for (var index = 0; index < sampleCount; index++)
            await samples.PutAsync($"sample-{index}", new TelemetrySample
            {
                Id = $"sample-{index}", Metric = "nodata.request", Success = false,
                ObservedAt = DateTimeOffset.UtcNow
            }, CancellationToken.None);

        var evaluation = Assert.Single(await service.EvaluateAsync(CancellationToken.None));

        Assert.Equal("Unknown", evaluation.Status);
        Assert.Null(evaluation.Actual);
        Assert.Null(evaluation.Passed);
        Assert.Null(evaluation.ErrorBudgetRemaining);
        Assert.Equal(sampleCount, evaluation.SampleCount);
        Assert.False(evaluation.WindowSatisfied);
        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>()
            .GetAllAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Slo_upsert_and_delete_require_matching_strong_versions()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        const string createBody = """{"name":"strict_slo","metric":"strict.request","target":0.99}""";
        const string mismatchedBody = """{"name":"strict_slo","metric":"strict.request","target":0.99,"expectedVersion":2}""";
        using var created = await SendWriteAsync(client, "POST", "/ops/observability/slos", createBody);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);

        using var mismatched = await SendWriteAsync(client, "POST", "/ops/observability/slos", mismatchedBody,
            new Dictionary<string, string> { ["If-Match"] = "\"1\"" });
        Assert.Equal(HttpStatusCode.PreconditionFailed, mismatched.StatusCode);
        using var weak = await SendWriteAsync(client, "POST", "/ops/observability/slos", createBody,
            new Dictionary<string, string> { ["If-Match"] = "W/\"1\"" });
        Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);
        using var missingDeleteVersion = await SendWriteAsync(client, "DELETE", "/ops/observability/slos/strict_slo", null);
        Assert.Equal(HttpStatusCode.BadRequest, missingDeleteVersion.StatusCode);
        using var staleDelete = await SendWriteAsync(client, "DELETE", "/ops/observability/slos/strict_slo", null,
            new Dictionary<string, string> { ["If-Match"] = "\"2\"" });
        Assert.Equal(HttpStatusCode.PreconditionFailed, staleDelete.StatusCode);
        using var deleted = await SendWriteAsync(client, "DELETE", "/ops/observability/slos/strict_slo", null,
            new Dictionary<string, string> { ["If-Match"] = "\"1\"" });
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
    }

    [Fact]
    public async Task Unknown_non_resolved_incident_status_degrades_public_and_ops_status()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        var now = DateTimeOffset.UtcNow;
        await factory.Services.GetRequiredService<JsonDocumentStore<PlatformComponentStatus>>().PutAsync("api",
            new PlatformComponentStatus { Name = "api", Status = "Operational", CheckedAt = now }, CancellationToken.None);
        await factory.Services.GetRequiredService<JsonDocumentStore<PlatformIncident>>().PutAsync(Guid.NewGuid().ToString(),
            new PlatformIncident
            {
                Title = "Investigating", Message = "Impact", PublicImpact = "Customers may be affected.",
                Severity = "SEV3", Status = "Investigating", StartedAt = now
            }, CancellationToken.None);

        using var publicResponse = await client.GetAsync("/public-status");
        using var publicDocument = JsonDocument.Parse(await publicResponse.Content.ReadAsStringAsync());
        Assert.Equal("Degraded", publicDocument.RootElement.GetProperty("overall_status").GetString());
        Assert.Equal("Open", publicDocument.RootElement.GetProperty("incidents")[0].GetProperty("status").GetString());

        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        using var opsResponse = await client.GetAsync("/ops/status");
        using var opsDocument = JsonDocument.Parse(await opsResponse.Content.ReadAsStringAsync());
        Assert.Equal("Degraded", opsDocument.RootElement.GetProperty("overall_status").GetString());
        Assert.Equal("Investigating", opsDocument.RootElement.GetProperty("incidents")[0].GetProperty("status").GetString());
    }

    [Fact]
    public async Task Post_evaluate_paginates_all_slos_without_false_truncation()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var slos = factory.Services.GetRequiredService<JsonDocumentStore<SloDefinition>>();
        for (var index = 0; index < 51; index++)
        {
            var name = $"slo-{index:00}";
            await slos.PutAsync(name, new SloDefinition
            {
                Name = name, Metric = "api.request", Target = 0.99m, MinimumSampleCount = 1
            }, CancellationToken.None);
        }

        using var first = await SendWriteAsync(client, "POST",
            "/ops/observability/evaluate?limit=50&sort=name&direction=asc", null);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        using var firstDocument = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        Assert.Equal(50, firstDocument.RootElement.GetProperty("items").GetArrayLength());
        Assert.Equal(51, firstDocument.RootElement.GetProperty("matched_total").GetInt32());
        Assert.True(firstDocument.RootElement.GetProperty("truncated").GetBoolean());
        var cursor = firstDocument.RootElement.GetProperty("next_cursor").GetString()!;

        using var second = await SendWriteAsync(client, "POST",
            $"/ops/observability/evaluate?limit=50&sort=name&direction=asc&cursor={Uri.EscapeDataString(cursor)}", null);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        using var secondDocument = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
        Assert.Single(secondDocument.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal(51, secondDocument.RootElement.GetProperty("matched_total").GetInt32());
        Assert.False(secondDocument.RootElement.GetProperty("truncated").GetBoolean());
        Assert.Equal(JsonValueKind.Null, secondDocument.RootElement.GetProperty("next_cursor").ValueKind);
    }

    [Fact]
    public async Task Post_evaluate_applies_combined_status_and_search_filters_before_pagination()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        await SeedEvaluationFilterScenarioAsync(factory);
        const string path = "/ops/observability/evaluate?search=match&status=Breaching&limit=1&sort=name&direction=asc";

        using var first = await SendWriteAsync(client, "POST", path, null);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        using var firstDocument = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        Assert.Equal("match-breaching-a", firstDocument.RootElement.GetProperty("items")[0].GetProperty("name").GetString());
        Assert.Equal(2, firstDocument.RootElement.GetProperty("matched_total").GetInt32());
        Assert.True(firstDocument.RootElement.GetProperty("truncated").GetBoolean());
        var cursor = firstDocument.RootElement.GetProperty("next_cursor").GetString()!;
        Assert.False(string.IsNullOrWhiteSpace(cursor));

        using var second = await SendWriteAsync(client, "POST",
            $"{path}&cursor={Uri.EscapeDataString(cursor)}", null);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        using var secondDocument = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
        Assert.Equal("match-breaching-b", secondDocument.RootElement.GetProperty("items")[0].GetProperty("name").GetString());
        Assert.Equal(2, secondDocument.RootElement.GetProperty("matched_total").GetInt32());
        Assert.False(secondDocument.RootElement.GetProperty("truncated").GetBoolean());
        Assert.Equal(JsonValueKind.Null, secondDocument.RootElement.GetProperty("next_cursor").ValueKind);
    }

    [Fact]
    public async Task Post_evaluate_applies_search_filter_before_pagination()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        await SeedEvaluationFilterScenarioAsync(factory);
        const string path = "/ops/observability/evaluate?search=match&limit=3&sort=name&direction=asc";

        using var first = await SendWriteAsync(client, "POST", path, null);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        using var firstDocument = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        Assert.Equal(["match-breaching-a", "match-breaching-b", "match-healthy"],
            firstDocument.RootElement.GetProperty("items").EnumerateArray()
                .Select(item => item.GetProperty("name").GetString()!).ToArray());
        Assert.Equal(4, firstDocument.RootElement.GetProperty("matched_total").GetInt32());
        Assert.True(firstDocument.RootElement.GetProperty("truncated").GetBoolean());
        var cursor = firstDocument.RootElement.GetProperty("next_cursor").GetString()!;
        Assert.False(string.IsNullOrWhiteSpace(cursor));

        using var second = await SendWriteAsync(client, "POST",
            $"{path}&cursor={Uri.EscapeDataString(cursor)}", null);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        using var secondDocument = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
        Assert.Equal("match-unknown", secondDocument.RootElement.GetProperty("items")[0].GetProperty("name").GetString());
        Assert.Equal(4, secondDocument.RootElement.GetProperty("matched_total").GetInt32());
        Assert.False(secondDocument.RootElement.GetProperty("truncated").GetBoolean());
        Assert.Equal(JsonValueKind.Null, secondDocument.RootElement.GetProperty("next_cursor").ValueKind);
    }

    private static async Task SeedEvaluationFilterScenarioAsync(OperationsWebApplicationFactory factory)
    {
        var slos = factory.Services.GetRequiredService<JsonDocumentStore<SloDefinition>>();
        foreach (var name in new[] { "match-healthy", "match-breaching-a", "match-breaching-b", "other-breaching", "match-unknown" })
            await slos.PutAsync(name, new SloDefinition
            {
                Name = name, Metric = $"filter.{name}", Target = 0.99m, MinimumSampleCount = 1
            }, CancellationToken.None);
        var samples = factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>();
        var observedAt = DateTimeOffset.UtcNow;
        foreach (var (id, name, success) in new[]
                 {
                     ("healthy", "match-healthy", true),
                     ("breaching-a", "match-breaching-a", false),
                     ("breaching-b", "match-breaching-b", false),
                     ("other", "other-breaching", false)
                 })
            await samples.PutAsync(id, new TelemetrySample
            {
                Id = id, Metric = $"filter.{name}", Success = success, ObservedAt = observedAt
            }, CancellationToken.None);
    }

    [Theory]
    [InlineData("/ops/incidents")]
    [InlineData("/ops/observability/slos")]
    [InlineData("/ops/observability/alerts")]
    [InlineData("/ops/observability/silences")]
    [InlineData("/ops/observability/evaluation")]
    public async Task Role_only_operator_cookie_is_forbidden_on_all_cursor_lists(string path)
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE", operatorId: null));

        using var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Explicit_evaluate_audits_every_invocation_and_attributes_system_alert_changes()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE", operatorId: "operator-42"));
        var service = factory.Services.GetRequiredService<ObservabilityService>();
        await service.SaveSloAsync(new SloUpsertRequest
        {
            Name = "attributed_api", Metric = "attributed.request", Target = 0.99m, MinimumSampleCount = 1
        }, "operator-42", null, null, CancellationToken.None);
        await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>().PutAsync("failure",
            new TelemetrySample { Id = "failure", Metric = "attributed.request", Success = false, ObservedAt = DateTimeOffset.UtcNow },
            CancellationToken.None);

        using var first = await SendWriteAsync(client, "POST", "/ops/observability/evaluate", null,
            new Dictionary<string, string> { ["X-Request-Id"] = "evaluate-create-request" });
        using var second = await SendWriteAsync(client, "POST", "/ops/observability/evaluate", null,
            new Dictionary<string, string> { ["X-Request-Id"] = "evaluate-noop-request" });
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);

        var alert = Assert.Single(await service.ListAlertsAsync(CancellationToken.None));
        Assert.Equal("operator-42", alert.History[^1].Actor);
        Assert.Equal("system_alert_created", alert.History[^1].SubAction);
        var audits = await factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>()
            .GetAllAsync(CancellationToken.None);
        var createdAudit = Assert.Single(audits, audit => audit.Action == "observability.alert_created");
        Assert.Equal("operator-42", createdAudit.OperatorId);
        Assert.Equal("evaluate-create-request", createdAudit.RequestId);
        Assert.Equal("system_alert_created", createdAudit.Details!["sub_action"]);
        var invocationAudits = audits.Where(audit => audit.Action == "observability.evaluated"
            && audit.OperatorId == "operator-42").ToArray();
        Assert.Equal(["evaluate-create-request", "evaluate-noop-request"],
            invocationAudits.Select(audit => audit.RequestId).OrderBy(value => value, StringComparer.Ordinal));
    }
}
