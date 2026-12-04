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
    public async Task Alert_audit_failure_leaves_durable_mutation_that_reconciles_exactly_once()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        var alertId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        await factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>().PutAsync(alertId.ToString(),
            new AlertRecord
            {
                Id = alertId, Fingerprint = "audit-fingerprint", SloName = "api", Status = "Firing", Level = "L1",
                Message = "Impact", CreatedAt = now, UpdatedAt = now, Revision = 1
            }, CancellationToken.None);
        var auditPath = Path.Combine(factory.DataPath, "audit.json");
        var backupPath = $"{auditPath}.audit-failure-backup";
        if (File.Exists(auditPath)) File.Move(auditPath, backupPath);
        Directory.CreateDirectory(auditPath);
        IOException? failure = null;
        try
        {
            await factory.Services.GetRequiredService<ObservabilityService>().ResolveAlertAsync(alertId,
                new AlertResolutionRequest("Recovered"), "operator-42", "resolve-request", CancellationToken.None);
        }
        catch (IOException exception)
        {
            failure = exception;
        }
        finally
        {
            Directory.Delete(auditPath);
            if (File.Exists(backupPath)) File.Move(backupPath, auditPath);
        }

        Assert.NotNull(failure);
        var alerts = factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>();
        Assert.Equal("Resolved", (await alerts.GetAsync(alertId.ToString(), CancellationToken.None))!.Status);
        Assert.Single(await factory.Services.GetRequiredService<JsonDocumentStore<OpsMutationRecord>>()
            .GetAllAsync(CancellationToken.None));

        await factory.Services.GetRequiredService<OpsMutationJournal>().ReconcileAsync(CancellationToken.None);
        await factory.Services.GetRequiredService<OpsMutationJournal>().ReconcileAsync(CancellationToken.None);

        var audits = await factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>()
            .GetAllAsync(CancellationToken.None);
        var audit = Assert.Single(audits, item => item.Action == "observability.alert_resolved");
        Assert.Equal("operator-42", audit.OperatorId);
        Assert.Equal("resolve-request", audit.RequestId);
        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<OpsMutationRecord>>()
            .GetAllAsync(CancellationToken.None));
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Silence_and_alert_state_changes_recover_together_after_audit_failure()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        var service = factory.Services.GetRequiredService<ObservabilityService>();
        await service.SaveSloAsync(new SloUpsertRequest
        {
            Name = "atomic_silence_api", Metric = "api.request", Target = 0.99m, WindowDays = 30,
            MinimumSampleCount = 1
        }, "operator", null, null, CancellationToken.None);
        await PutTelemetrySampleAsync(factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>(),
            "sample", "api.request", false, "api");
        var evaluation = Assert.Single(await service.EvaluateAsync(CancellationToken.None));
        var alertId = evaluation.AlertId!.Value;
        var auditPath = Path.Combine(factory.DataPath, "audit.json");
        var backupPath = $"{auditPath}.audit-failure-backup";
        if (File.Exists(auditPath)) File.Move(auditPath, backupPath);
        Directory.CreateDirectory(auditPath);
        IOException? failure = null;
        try
        {
            await service.SilenceAlertAsync(new AlertSilenceRequest(evaluation.Fingerprint, "Maintenance", 30),
                "operator-42", "silence-request", CancellationToken.None);
        }
        catch (IOException exception)
        {
            failure = exception;
        }
        finally
        {
            Directory.Delete(auditPath);
            if (File.Exists(backupPath)) File.Move(backupPath, auditPath);
        }

        Assert.NotNull(failure);
        Assert.Equal("Silenced", (await factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>()
            .GetAsync(alertId.ToString(), CancellationToken.None))!.Status);
        Assert.Single(await factory.Services.GetRequiredService<JsonDocumentStore<AlertSilenceRecord>>()
            .GetAllAsync(CancellationToken.None));
        Assert.Single(await factory.Services.GetRequiredService<JsonDocumentStore<OpsMutationRecord>>()
            .GetAllAsync(CancellationToken.None));

        await factory.Services.GetRequiredService<OpsMutationJournal>().ReconcileAsync(CancellationToken.None);
        var audits = await factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>()
            .GetAllAsync(CancellationToken.None);
        Assert.Contains(audits, audit => audit.Action == "observability.silence_created"
            && audit.OperatorId == "operator-42" && audit.RequestId == "silence-request");
        Assert.Contains(audits, audit => audit.Action == "observability.alert_silenced"
            && audit.RequestId == "silence-request");
        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<OpsMutationRecord>>()
            .GetAllAsync(CancellationToken.None));
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Incident_audit_failure_leaves_recoverable_incident_and_audit()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        _ = factory.Services;
        var auditPath = Path.Combine(factory.DataPath, "audit.json");
        var backupPath = $"{auditPath}.audit-failure-backup";
        if (File.Exists(auditPath)) File.Move(auditPath, backupPath);
        Directory.CreateDirectory(auditPath);
        IOException? failure = null;
        try
        {
            await factory.Services.GetRequiredService<PlatformStatusService>().CreateIncidentAsync(
                new CreatePlatformIncidentRequest("Incident", "Impact", "Customers may experience delays.",
                    "SEV3", "SRE", "Ops"), "operator-42", "incident-request", CancellationToken.None);
        }
        catch (IOException exception)
        {
            failure = exception;
        }
        finally
        {
            Directory.Delete(auditPath);
            if (File.Exists(backupPath)) File.Move(backupPath, auditPath);
        }

        Assert.NotNull(failure);
        var incident = Assert.Single(await factory.Services.GetRequiredService<JsonDocumentStore<PlatformIncident>>()
            .GetAllAsync(CancellationToken.None));
        Assert.Single(await factory.Services.GetRequiredService<JsonDocumentStore<OpsMutationRecord>>()
            .GetAllAsync(CancellationToken.None));
        await factory.Services.GetRequiredService<OpsMutationJournal>().ReconcileAsync(CancellationToken.None);
        var audits = await factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>()
            .GetAllAsync(CancellationToken.None);
        Assert.Contains(audits, audit => audit.Action == "incident.created" && audit.Target == incident.Id.ToString()
            && audit.OperatorId == "operator-42" && audit.RequestId == "incident-request");
        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<OpsMutationRecord>>()
            .GetAllAsync(CancellationToken.None));
    }
}
