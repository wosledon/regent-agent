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
    public async Task Seeded_no_data_slos_are_unknown_and_do_not_create_l3_alerts()
    {
        using var factory = new OperationsWebApplicationFactory("Development", true);
        var service = factory.Services.GetRequiredService<ObservabilityService>();

        var evaluations = await service.EvaluateAsync(CancellationToken.None);

        Assert.Equal(4, evaluations.Count);
        Assert.All(evaluations, evaluation =>
        {
            Assert.Equal("Unknown", evaluation.Status);
            Assert.Null(evaluation.Actual);
            Assert.Null(evaluation.Passed);
            Assert.Null(evaluation.ErrorBudgetRemaining);
            Assert.False(evaluation.WindowSatisfied);
            Assert.Equal("Unknown", evaluation.Level);
            Assert.Null(evaluation.AlertId);
            Assert.False(evaluation.AlertSynchronized);
        });
        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>()
            .GetAllAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Tenant_service_slos_keep_stable_dimensions_and_do_not_mix_results()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        var service = factory.Services.GetRequiredService<ObservabilityService>();
        await service.SaveSloAsync(new SloUpsertRequest
        {
            Name = "tenant_a_api", Metric = "api.request", Target = 0.99m, WindowDays = 30,
            MinimumSampleCount = 1, Dimension = "TenantService", TenantId = "tenant-a", ServiceName = "api"
        }, "operator", null, null, CancellationToken.None);
        await service.SaveSloAsync(new SloUpsertRequest
        {
            Name = "tenant_b_api", Metric = "api.request", Target = 0.99m, WindowDays = 30,
            MinimumSampleCount = 1, Dimension = "TenantService", TenantId = "tenant-b", ServiceName = "api"
        }, "operator", null, null, CancellationToken.None);

        var unknown = await service.EvaluateAsync(CancellationToken.None);
        var fingerprints = unknown.ToDictionary(item => item.Name, item => item.Fingerprint);
        Assert.All(unknown, evaluation => Assert.Equal("Unknown", evaluation.Status));

        var samples = factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>();
        var now = DateTimeOffset.UtcNow;
        await samples.PutAsync("a1", new TelemetrySample
        {
            Id = "a1", Metric = "api.request", Success = true, TenantId = "tenant-a", ServiceName = "api",
            ObservedAt = now, TraceId = "trace-a"
        }, CancellationToken.None);
        await samples.PutAsync("b1", new TelemetrySample
        {
            Id = "b1", Metric = "api.request", Success = false, TenantId = "tenant-b", ServiceName = "api",
            ObservedAt = now, TraceId = "trace-b"
        }, CancellationToken.None);
        await samples.PutAsync("a-worker", new TelemetrySample
        {
            Id = "a-worker", Metric = "api.request", Success = false, TenantId = "tenant-a", ServiceName = "worker",
            ObservedAt = now, TraceId = "trace-worker"
        }, CancellationToken.None);

        var evaluated = await service.EvaluateAsync(CancellationToken.None);
        var tenantA = Assert.Single(evaluated, evaluation => evaluation.Name == "tenant_a_api");
        var tenantB = Assert.Single(evaluated, evaluation => evaluation.Name == "tenant_b_api");
        Assert.Equal("Healthy", tenantA.Status);
        Assert.Equal(1, tenantA.SampleCount);
        Assert.Equal("Breaching", tenantB.Status);
        Assert.Equal(fingerprints[tenantA.Name], tenantA.Fingerprint);
        Assert.Equal(fingerprints[tenantB.Name], tenantB.Fingerprint);
        Assert.NotEqual(tenantA.Fingerprint, tenantB.Fingerprint);
        Assert.Null(tenantA.AlertId);
        Assert.NotNull(tenantB.AlertId);

        var alert = await factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>()
            .GetAsync(tenantB.AlertId!.Value.ToString(), CancellationToken.None);
        Assert.NotNull(alert);
        Assert.Equal("tenant-b", alert.TenantId);
        Assert.Equal("api", alert.ServiceName);
        Assert.Equal("trace-b", alert.TraceId);
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Concurrent_evaluations_create_one_alert_and_one_create_audit()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        var service = factory.Services.GetRequiredService<ObservabilityService>();
        await service.SaveSloAsync(new SloUpsertRequest
        {
            Name = "concurrent_api", Metric = "api.request", Target = 0.99m, WindowDays = 30,
            MinimumSampleCount = 1
        }, "operator", null, null, CancellationToken.None);
        await PutTelemetrySampleAsync(factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>(),
            "sample", "api.request", false, "api");

        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => service.EvaluateAsync(CancellationToken.None)));

        Assert.Single(await factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>()
            .GetAllAsync(CancellationToken.None));
        Assert.Single(await factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>()
            .GetAllAsync(CancellationToken.None), audit => audit.Action == "observability.alert_created");
    }

    [Fact]
    public async Task Evaluation_preserves_manual_terminal_and_acknowledged_states()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        var service = factory.Services.GetRequiredService<ObservabilityService>();
        await service.SaveSloAsync(new SloUpsertRequest
        {
            Name = "manual_api", Metric = "api.request", Target = 0.99m, WindowDays = 30,
            MinimumSampleCount = 1
        }, "operator", null, null, CancellationToken.None);
        await PutTelemetrySampleAsync(factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>(),
            "sample", "api.request", false, "api");
        var first = Assert.Single(await service.EvaluateAsync(CancellationToken.None));
        var alertId = first.AlertId!.Value;

        await service.ResolveAlertAsync(alertId, new AlertResolutionRequest("Manual resolution"), "operator-1",
            "resolve-request", CancellationToken.None);
        var afterResolve = Assert.Single(await service.EvaluateAsync("evaluate-after-resolve", CancellationToken.None));
        Assert.Equal(alertId, afterResolve.AlertId);
        Assert.Equal("Resolved", afterResolve.AlertStatus);
        Assert.False(afterResolve.AlertSynchronized);
        Assert.Single(await factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>()
            .GetAllAsync(CancellationToken.None));

        await service.SaveSloAsync(new SloUpsertRequest
        {
            Name = "ack_api", Metric = "ack.request", Target = 0.99m, WindowDays = 30,
            MinimumSampleCount = 1
        }, "operator", null, null, CancellationToken.None);
        await PutTelemetrySampleAsync(factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>(),
            "ack-sample", "ack.request", false, "api");
        var acknowledgedEvaluation = Assert.Single(await service.EvaluateAsync(CancellationToken.None),
            evaluation => evaluation.Name == "ack_api");
        await service.AcknowledgeAlertAsync(acknowledgedEvaluation.AlertId!.Value, "operator-2",
            "ack-request", CancellationToken.None);
        await service.EvaluateAsync("evaluate-after-ack", CancellationToken.None);
        var acknowledged = await factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>()
            .GetAsync(acknowledgedEvaluation.AlertId.Value.ToString(), CancellationToken.None);
        Assert.NotNull(acknowledged);
        Assert.Equal("Acknowledged", acknowledged.Status);
        Assert.Equal("operator-2", acknowledged.AcknowledgedBy);
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Silence_create_and_revoke_synchronously_update_alert_history_and_audit()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        var service = factory.Services.GetRequiredService<ObservabilityService>();
        await service.SaveSloAsync(new SloUpsertRequest
        {
            Name = "silence_api", Metric = "api.request", Target = 0.99m, WindowDays = 30,
            MinimumSampleCount = 1
        }, "operator", null, null, CancellationToken.None);
        await PutTelemetrySampleAsync(factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>(),
            "sample", "api.request", false, "api");
        var evaluation = Assert.Single(await service.EvaluateAsync(CancellationToken.None));
        var alertId = evaluation.AlertId!.Value;

        var silence = await service.SilenceAlertAsync(new AlertSilenceRequest(evaluation.Fingerprint, "Maintenance", 30),
            "operator-1", "silence-create-request", CancellationToken.None);
        var silenced = await factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>()
            .GetAsync(alertId.ToString(), CancellationToken.None);
        Assert.NotNull(silenced);
        Assert.Equal("Silenced", silenced.Status);
        Assert.Equal("silence-create-request", silenced.History[^1].RequestId);

        await service.RevokeSilenceAsync(silence.Id, "operator-2", "silence-revoke-request", CancellationToken.None);
        var firing = await factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>()
            .GetAsync(alertId.ToString(), CancellationToken.None);
        Assert.NotNull(firing);
        Assert.Equal("Firing", firing.Status);
        Assert.Equal("silence-revoke-request", firing.History[^1].RequestId);

        var audits = await factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>()
            .GetAllAsync(CancellationToken.None);
        Assert.Contains(audits, audit => audit.Action == "observability.silence_created"
            && audit.OperatorId == "operator-1" && audit.RequestId == "silence-create-request");
        Assert.Contains(audits, audit => audit.Action == "observability.alert_silenced"
            && audit.RequestId == "silence-create-request");
        Assert.Contains(audits, audit => audit.Action == "observability.silence_revoked"
            && audit.OperatorId == "operator-2" && audit.RequestId == "silence-revoke-request");
        Assert.Contains(audits, audit => audit.Action == "observability.alert_unsilenced"
            && audit.RequestId == "silence-revoke-request");
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Slo_deletion_blocks_active_alerts_and_is_audited_after_resolution()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        var service = factory.Services.GetRequiredService<ObservabilityService>();
        await service.SaveSloAsync(new SloUpsertRequest
        {
            Name = "delete_api", Metric = "api.request", Target = 0.99m, WindowDays = 30,
            MinimumSampleCount = 1
        }, "operator", "slo-create-request", null, CancellationToken.None);
        await PutTelemetrySampleAsync(factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>(),
            "sample", "api.request", false, "api");
        var evaluation = Assert.Single(await service.EvaluateAsync(CancellationToken.None));

        var conflict = await Assert.ThrowsAsync<OpsRequestException>(() =>
            service.DeleteSloAsync("delete_api", "operator-1", "blocked-delete", "\"1\"", CancellationToken.None));
        Assert.Equal(StatusCodes.Status409Conflict, conflict.StatusCode);
        Assert.NotNull(await service.GetSloAsync("delete_api", CancellationToken.None));

        await service.ResolveAlertAsync(evaluation.AlertId!.Value, new AlertResolutionRequest("Recovered"),
            "operator-1", "alert-resolve-request", CancellationToken.None);
        await service.DeleteSloAsync("delete_api", "operator-1", "slo-delete-request", "\"1\"", CancellationToken.None);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => service.GetSloAsync("delete_api", CancellationToken.None));
        var audits = await factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>()
            .GetAllAsync(CancellationToken.None);
        Assert.Contains(audits, audit => audit.Action == "observability.slo_deleted"
            && audit.OperatorId == "operator-1" && audit.RequestId == "slo-delete-request");
    }

    [Fact]
    public async Task Slo_attribution_changes_require_active_alerts_to_be_resolved()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        var service = factory.Services.GetRequiredService<ObservabilityService>();
        await service.SaveSloAsync(new SloUpsertRequest
        {
            Name = "attribution_change_api", Metric = "api.request", Target = 0.99m, WindowDays = 30,
            MinimumSampleCount = 1
        }, "operator", null, null, CancellationToken.None);
        await PutTelemetrySampleAsync(factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>(),
            "sample", "api.request", false, "api");
        var evaluation = Assert.Single(await service.EvaluateAsync(CancellationToken.None));

        var conflict = await Assert.ThrowsAsync<OpsRequestException>(() => service.SaveSloAsync(new SloUpsertRequest
        {
            Name = "attribution_change_api", Metric = "other.request", Target = 0.99m, WindowDays = 30,
            MinimumSampleCount = 1, ExpectedVersion = 1
        }, "operator", null, "\"1\"", CancellationToken.None));
        Assert.Equal(StatusCodes.Status409Conflict, conflict.StatusCode);
        Assert.Equal(1, (await service.GetSloAsync("attribution_change_api", CancellationToken.None)).Version);

        await service.ResolveAlertAsync(evaluation.AlertId!.Value, new AlertResolutionRequest("Recovered"),
            "operator", null, CancellationToken.None);
        var updated = await service.SaveSloAsync(new SloUpsertRequest
        {
            Name = "attribution_change_api", Metric = "other.request", Target = 0.99m, WindowDays = 30,
            MinimumSampleCount = 1, ExpectedVersion = 1
        }, "operator", null, "\"1\"", CancellationToken.None);
        Assert.Equal(2, updated.Version);
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Incident_alert_silence_and_slo_mutations_share_authenticated_actor_and_request_id()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE", operatorId: "operator-42"));
        const string sloBody = """{"name":"attribution_api","metric":"api.request","target":0.99,"windowDays":30,"minimumSampleCount":1}""";
        using var sloCreated = await SendWriteAsync(client, "POST", "/ops/observability/slos", sloBody,
            new Dictionary<string, string> { ["X-Request-Id"] = "slo-create-request" });
        Assert.Equal(HttpStatusCode.OK, sloCreated.StatusCode);

        var observability = factory.Services.GetRequiredService<ObservabilityService>();
        await PutTelemetrySampleAsync(factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>(),
            "sample", "api.request", false, "api");
        var evaluation = Assert.Single(await observability.EvaluateAsync("evaluate-request", CancellationToken.None));
        var alertId = evaluation.AlertId!.Value;
        using var acknowledged = await SendWriteAsync(client, "POST", $"/ops/observability/alerts/{alertId}/acknowledge", null,
            new Dictionary<string, string> { ["X-Request-Id"] = "alert-ack-request" });
        using var resolved = await SendWriteAsync(client, "POST", $"/ops/observability/alerts/{alertId}/resolve",
            """{"resolution":"Recovered"}""", new Dictionary<string, string> { ["X-Request-Id"] = "alert-resolve-request" });
        Assert.Equal(HttpStatusCode.NoContent, acknowledged.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, resolved.StatusCode);

        using var silenceCreated = await SendWriteAsync(client, "POST", "/ops/observability/alerts/silence",
            """{"fingerprint":"attribution-fingerprint","reason":"Maintenance","minutes":30}""",
            new Dictionary<string, string> { ["X-Request-Id"] = "silence-create-request" });
        Assert.Equal(HttpStatusCode.OK, silenceCreated.StatusCode);
        using var silenceDocument = JsonDocument.Parse(await silenceCreated.Content.ReadAsStringAsync());
        var silenceId = silenceDocument.RootElement.GetProperty("id").GetGuid();
        using var silenceRevoked = await SendWriteAsync(client, "POST", $"/ops/observability/silences/{silenceId}/revoke", null,
            new Dictionary<string, string> { ["X-Request-Id"] = "silence-revoke-request" });
        Assert.Equal(HttpStatusCode.OK, silenceRevoked.StatusCode);

        const string incidentBody = """{"title":"Incident","message":"Impact","public_impact":"Customers may experience delays.","severity":"SEV3","commander":"SRE","owner":"Ops"}""";
        using var incidentCreated = await SendWriteAsync(client, "POST", "/ops/incidents", incidentBody,
            new Dictionary<string, string> { ["X-Request-Id"] = "incident-create-request" });
        Assert.Equal(HttpStatusCode.OK, incidentCreated.StatusCode);
        using var incidentDocument = JsonDocument.Parse(await incidentCreated.Content.ReadAsStringAsync());
        var incidentId = incidentDocument.RootElement.GetProperty("id").GetGuid();
        using var incidentAcknowledged = await SendWriteAsync(client, "POST", $"/ops/incidents/{incidentId}/acknowledge", null,
            new Dictionary<string, string> { ["X-Request-Id"] = "incident-ack-request" });
        using var incidentResolved = await SendWriteAsync(client, "POST", $"/ops/incidents/{incidentId}/resolve",
            """{"resolution":"Recovered","evidence_ref":"evidence://recovery"}""",
            new Dictionary<string, string> { ["X-Request-Id"] = "incident-resolve-request" });
        Assert.Equal(HttpStatusCode.OK, incidentAcknowledged.StatusCode);
        Assert.Equal(HttpStatusCode.OK, incidentResolved.StatusCode);

        using var sloDeleted = await SendWriteAsync(client, "DELETE", "/ops/observability/slos/attribution_api", null,
            new Dictionary<string, string>
            {
                ["X-Request-Id"] = "slo-delete-request",
                ["If-Match"] = "\"1\""
            });
        Assert.Equal(HttpStatusCode.NoContent, sloDeleted.StatusCode);

        var audits = await factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>()
            .GetAllAsync(CancellationToken.None);
        AssertAudit("observability.slo_created", "slo-create-request");
        AssertAudit("observability.alert_acknowledged", "alert-ack-request");
        AssertAudit("observability.alert_resolved", "alert-resolve-request");
        AssertAudit("observability.silence_created", "silence-create-request");
        AssertAudit("observability.silence_revoked", "silence-revoke-request");
        AssertAudit("incident.created", "incident-create-request");
        AssertAudit("incident.acknowledged", "incident-ack-request");
        AssertAudit("incident.resolved", "incident-resolve-request");
        AssertAudit("observability.slo_deleted", "slo-delete-request");

        var alert = await factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>()
            .GetAsync(alertId.ToString(), CancellationToken.None);
        Assert.NotNull(alert);
        Assert.Contains(alert.History, entry => entry.Action == "acknowledged" && entry.RequestId == "alert-ack-request");
        Assert.Contains(alert.History, entry => entry.Action == "resolved" && entry.RequestId == "alert-resolve-request");
        var incident = await factory.Services.GetRequiredService<JsonDocumentStore<PlatformIncident>>()
            .GetAsync(incidentId.ToString(), CancellationToken.None);
        Assert.NotNull(incident);
        Assert.Contains(incident.Timeline, entry => entry.Action == "created" && entry.RequestId == "incident-create-request");
        Assert.Contains(incident.Timeline, entry => entry.Action == "acknowledged" && entry.RequestId == "incident-ack-request");
        Assert.Contains(incident.Timeline, entry => entry.Action == "resolved" && entry.RequestId == "incident-resolve-request");

        void AssertAudit(string action, string requestId) =>
            Assert.Contains(audits, audit => audit.Action == action && audit.OperatorId == "operator-42"
                && audit.RequestId == requestId);
    }
}
