using RegentAgent.Contracts.Operations;
using RegentAgent.Observability;
using RegentAgent.Operations;
using RegentAgent.Storage;
using Xunit;

namespace RegentAgent.ControlPlane.Tests;

public sealed class ObservabilityAlertTests
{
    [Fact]
    public async Task Slo_failure_deduplicates_acknowledges_and_recovers()
    {
        var root = NewRoot();
        try
        {
            var service = CreateService(root);
            await service.SaveSloAsync(new SloUpsertRequest
            {
                Name = "api", Metric = "api.request", Target = 0.75m, MinimumSampleCount = 5
            }, "SRE", null, null, CancellationToken.None);
            for (var i = 0; i < 5; i++)
                await service.RecordSampleAsync(new TelemetrySample
                {
                    Metric = "api.request", Success = false, ServiceName = "tenant-dashboard"
                }, CancellationToken.None);
            var failed = Assert.Single(await service.EvaluateAsync(CancellationToken.None));
            Assert.False(failed.Passed);
            Assert.Equal("L3", failed.Level);
            Assert.NotNull(failed.AlertId);
            var alert = Assert.Single(await service.ListAlertsAsync(CancellationToken.None));
            await service.AcknowledgeAlertAsync(alert.Id, "SRE", "ack-request", CancellationToken.None);
            Assert.Equal("Acknowledged", (await service.ListAlertsAsync(CancellationToken.None))[0].Status);
            for (var i = 0; i < 20; i++)
                await service.RecordSampleAsync(new TelemetrySample
                {
                    Metric = "api.request", Success = true, ServiceName = "tenant-dashboard"
                }, CancellationToken.None);
            var recovered = Assert.Single(await service.EvaluateAsync(CancellationToken.None));
            Assert.True(recovered.Passed);
            Assert.Null(recovered.AlertId);
            Assert.Equal("Resolved", (await service.ListAlertsAsync(CancellationToken.None))[0].Status);
        }
        finally { Delete(root); }
    }

    [Fact]
    public async Task Approved_silence_suppresses_new_alerts_until_expiry()
    {
        var root = NewRoot();
        try
        {
            var service = CreateService(root);
            await service.SaveSloAsync(new SloUpsertRequest
            {
                Name = "lcp", Metric = "web.vital.lcp", Target = 0.95m, MinimumSampleCount = 1
            }, "SRE", null, null, CancellationToken.None);
            await service.RecordSampleAsync(new TelemetrySample
            {
                Metric = "web.vital.lcp", Success = false, ServiceName = "tenant-dashboard"
            }, CancellationToken.None);
            var alert = Assert.Single(await service.ListAlertsAsync(CancellationToken.None));
            await service.ResolveAlertAsync(alert.Id, new AlertResolutionRequest("Test reset"), "SRE",
                "resolve-request", CancellationToken.None);
            await service.SaveSloAsync(new SloUpsertRequest
            {
                Name = "lcp", Metric = "web.vital.lcp", Target = 0.95m, MinimumSampleCount = 1,
                ExpectedVersion = 1
            }, "SRE", null, "\"1\"", CancellationToken.None);
            await service.SilenceAlertAsync(new AlertSilenceRequest(alert.Fingerprint, "Approved maintenance", 60),
                "SRE", CancellationToken.None);
            await service.RecordSampleAsync(new TelemetrySample
            {
                Metric = "web.vital.lcp", Success = false, ServiceName = "tenant-dashboard"
            }, CancellationToken.None);
            var alerts = await service.ListAlertsAsync(CancellationToken.None);
            Assert.Equal(2, alerts.Count);
            Assert.Equal("Silenced", alerts[0].Status);
            Assert.NotEqual(alert.Id, alerts[0].Id);
        }
        finally { Delete(root); }
    }

    [Fact]
    public async Task Manual_resolution_is_not_resurrected_without_recovery_or_generation_change()
    {
        var root = NewRoot();
        try
        {
            var service = CreateService(root);
            await service.SaveSloAsync(new SloUpsertRequest
            {
                Name = "manual", Metric = "manual.request", Target = 0.99m, MinimumSampleCount = 1
            }, "SRE", null, null, CancellationToken.None);
            await service.RecordSampleAsync(new TelemetrySample
            {
                Metric = "manual.request", Success = false, ServiceName = "tenant-dashboard"
            }, CancellationToken.None);
            var first = Assert.Single(await service.EvaluateAsync(CancellationToken.None));
            await service.ResolveAlertAsync(first.AlertId!.Value, new AlertResolutionRequest("Manual resolution"),
                "SRE", null, CancellationToken.None);
            var replay = Assert.Single(await service.EvaluateAsync(CancellationToken.None));
            Assert.Equal(first.AlertId, replay.AlertId);
            Assert.False(replay.AlertSynchronized);
            Assert.Single(await service.ListAlertsAsync(CancellationToken.None));
        }
        finally { Delete(root); }
    }

    [Fact]
    public async Task Profile_reflects_runtime_observability_configuration()
    {
        var root = NewRoot();
        try
        {
            var service = new ObservabilityService(
                new JsonDocumentStore<SloDefinition>(Path.Combine(root, "slos.json")),
                new JsonDocumentStore<TelemetrySample>(Path.Combine(root, "samples.json")),
                new JsonDocumentStore<AlertRecord>(Path.Combine(root, "alerts.json")),
                new JsonDocumentStore<AlertSilenceRecord>(Path.Combine(root, "silences.json")),
                TimeProvider.System,
                new ObservabilityOptions
                {
                    Profile = "elastic",
                    ServiceName = "regent-operations",
                    MetricIntervalSeconds = 45
                });

            var profile = service.GetProfile();

            Assert.Equal("elastic", profile.Mode);
            Assert.Equal("regent-operations", profile.ServiceName);
            Assert.True(profile.ElasticEnabled);
            Assert.Equal(45, profile.MetricIntervalSeconds);
        }
        finally { Delete(root); }
    }

    private static ObservabilityService CreateService(string root) => new(
        new JsonDocumentStore<SloDefinition>(Path.Combine(root, "slos.json")),
        new JsonDocumentStore<TelemetrySample>(Path.Combine(root, "samples.json")),
        new JsonDocumentStore<AlertRecord>(Path.Combine(root, "alerts.json")),
        new JsonDocumentStore<AlertSilenceRecord>(Path.Combine(root, "silences.json")),
        TimeProvider.System);

    private static string NewRoot() => Path.Combine(Path.GetTempPath(), $"alerts-{Guid.NewGuid():N}");
    private static void Delete(string root) { if (Directory.Exists(root)) Directory.Delete(root, true); }
}
