using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RegentAgent.Contracts.Operations;
using RegentAgent.Operations;
using RegentAgent.Storage;
using Xunit;

namespace RegentAgent.Operations.Tests;

public sealed partial class OperationsApiTests
{
    [Theory]
    [InlineData("null")]
    [InlineData("{\"sample\":null}")]
    [InlineData("[]")]
    [InlineData("{\"sample\":{\"Id\":123}}")]
    [InlineData("{\"sample\":{\"Id\":\"different-id\"}}")]
    [InlineData("{\"sample\":{\"Id\":\"sample\"},\"sample\":{\"Id\":\"sample\"}}")]
    public async Task Json_document_store_rejects_semantically_corrupt_valid_json(string json)
    {
        var root = NewTelemetryTestRoot();
        try
        {
            var path = Path.Combine(root, "samples.json");
            await File.WriteAllTextAsync(path, json, CancellationToken.None);
            var store = new JsonDocumentStore<TelemetrySample>(path);

            var failure = await Assert.ThrowsAsync<JsonStorageException>(() =>
                store.GetAllAsync(CancellationToken.None));

            Assert.IsAssignableFrom<JsonException>(failure.InnerException);
            Assert.DoesNotContain(path, failure.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{\"sample\":null}")]
    [InlineData("{\"sample\":{\"Id\":\"different-id\",\"Metric\":\"api.request\",\"Value\":1,\"Success\":true,\"ObservedAt\":\"2026-01-01T00:00:00Z\",\"TenantId\":\"\",\"ServiceName\":\"browser\"}}")]
    public async Task Semantically_corrupt_telemetry_storage_returns_sanitized_503(string json)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        await File.WriteAllTextAsync(Path.Combine(factory.DataPath, "telemetry-samples.json"), json,
            CancellationToken.None);
        using var request = CreateBrowserTelemetryRequest("operations-tests-only");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        await AssertStorageUnavailableAsync(response);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(factory.DataPath, body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("different-id", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("JsonException", body, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("slos.json", "null")]
    [InlineData("alerts.json", "{\"alert\":null}")]
    [InlineData("alert-silences.json", "[]")]
    public async Task Semantically_corrupt_downstream_storage_returns_sanitized_503(string fileName, string json)
    {
        using var factory = CreateFactory("Staging", true);
        using var client = factory.CreateClient();
        await File.WriteAllTextAsync(Path.Combine(factory.DataPath, fileName), json, CancellationToken.None);
        using var request = CreateBrowserTelemetryRequest("operations-tests-only");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        await AssertStorageUnavailableAsync(response);
        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
            .GetAllAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData("slos.json")]
    [InlineData("alerts.json")]
    [InlineData("alert-silences.json")]
    public async Task Downstream_storage_directory_returns_sanitized_503(string fileName)
    {
        using var factory = CreateFactory("Staging", true);
        using var client = factory.CreateClient();
        var path = Path.Combine(factory.DataPath, fileName);
        Directory.CreateDirectory(path);
        using var request = CreateBrowserTelemetryRequest("operations-tests-only");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        await AssertStorageUnavailableAsync(response);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(path, body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Json_document_store_distinguishes_missing_files_from_inaccessible_paths()
    {
        var root = NewTelemetryTestRoot();
        try
        {
            var path = Path.Combine(root, "samples.json");
            var store = new JsonDocumentStore<TelemetrySample>(path);
            Assert.Empty(await store.GetAllAsync(CancellationToken.None));

            Directory.CreateDirectory(path);
            await Assert.ThrowsAsync<JsonStorageException>(() => store.GetAllAsync(CancellationToken.None));

            var blockedParent = Path.Combine(root, "blocked-parent");
            File.WriteAllText(blockedParent, "not a directory");
            var inaccessible = new JsonDocumentStore<TelemetrySample>(Path.Combine(blockedParent, "samples.json"));
            await Assert.ThrowsAsync<JsonStorageException>(() => inaccessible.GetAllAsync(CancellationToken.None));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Recovery_record_identity_mismatch_fails_closed()
    {
        var root = NewTelemetryTestRoot();
        try
        {
            var batchPath = Path.Combine(root, "telemetry-batches.json");
            var mutationPath = Path.Combine(root, "ops-mutations.json");
            var idempotencyPath = Path.Combine(root, "idempotency.json");
            await File.WriteAllTextAsync(batchPath, "{\"storage-key\":{\"Id\":\"different-batch\"}}",
                CancellationToken.None);
            await File.WriteAllTextAsync(mutationPath, "{\"storage-key\":{\"Id\":\"different-mutation\"}}",
                CancellationToken.None);
            await File.WriteAllTextAsync(idempotencyPath, "{\"storage-key\":{\"RecordId\":\"different-record\"}}",
                CancellationToken.None);

            await Assert.ThrowsAsync<JsonStorageException>(() => new JsonDocumentStore<TelemetryBatchRecord>(batchPath)
                .GetAllAsync(CancellationToken.None));
            await Assert.ThrowsAsync<JsonStorageException>(() => new JsonDocumentStore<OpsMutationRecord>(mutationPath)
                .GetAllAsync(CancellationToken.None));
            await Assert.ThrowsAsync<JsonStorageException>(() => new JsonDocumentStore<OpsIdempotencyRecord>(idempotencyPath)
                .GetAllAsync(CancellationToken.None));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Legacy_idempotency_record_without_identity_uses_the_persisted_key()
    {
        var root = NewTelemetryTestRoot();
        try
        {
            var path = Path.Combine(root, "idempotency.json");
            await File.WriteAllTextAsync(path, "{\"legacy-record\":{\"ScopeId\":\"scope\",\"RequestHash\":\"hash\"}}",
                CancellationToken.None);
            var store = new JsonDocumentStore<OpsIdempotencyRecord>(path);

            var record = Assert.Single(await store.GetAllAsync(CancellationToken.None));

            Assert.Equal("legacy-record", record.RecordId);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Existing_operations_record_key_conventions_remain_valid()
    {
        var root = NewTelemetryTestRoot();
        try
        {
            var slos = new JsonDocumentStore<SloDefinition>(Path.Combine(root, "slos.json"));
            var alerts = new JsonDocumentStore<AlertRecord>(Path.Combine(root, "alerts.json"));
            var silences = new JsonDocumentStore<AlertSilenceRecord>(Path.Combine(root, "silences.json"));
            var alertId = Guid.NewGuid();
            var silenceId = Guid.NewGuid();

            await slos.PutAsync("availability", new SloDefinition
            {
                Name = "availability", Metric = "api.request", Target = 0.99m
            }, CancellationToken.None);
            await alerts.PutAsync(alertId.ToString(), new AlertRecord
            {
                Id = alertId, SloName = "availability", Fingerprint = "availability-fingerprint"
            }, CancellationToken.None);
            await silences.PutAsync(silenceId.ToString(), new AlertSilenceRecord
            {
                Id = silenceId, Fingerprint = "availability-fingerprint"
            }, CancellationToken.None);

            Assert.Equal("availability", (await slos.GetAsync("availability", CancellationToken.None))!.Name);
            Assert.Equal(alertId, (await alerts.GetAsync(alertId.ToString(), CancellationToken.None))!.Id);
            Assert.Equal(silenceId, (await silences.GetAsync(silenceId.ToString(), CancellationToken.None))!.Id);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Telemetry_sample_identity_mismatch_is_rejected_before_retention_can_delete_the_wrong_key()
    {
        var root = NewTelemetryTestRoot();
        try
        {
            var store = new JsonDocumentStore<TelemetrySample>(Path.Combine(root, "samples.json"));

            await Assert.ThrowsAsync<JsonStorageException>(() => store.PutAsync("storage-key",
                new TelemetrySample { Id = "sample-id", Metric = "api.request" }, CancellationToken.None));

            Assert.Empty(await store.GetAllAsync(CancellationToken.None));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Legacy_telemetry_sample_without_id_uses_the_persisted_dictionary_key()
    {
        var root = NewTelemetryTestRoot();
        try
        {
            var path = Path.Combine(root, "telemetry-samples.json");
            const string legacyJson = """
                {"legacy-sample":{"Metric":"api.request","Value":1,"Success":true,"ObservedAt":"2026-01-01T00:00:00Z","TenantId":"","ServiceName":"browser"}}
                """;
            await File.WriteAllTextAsync(path, legacyJson, CancellationToken.None);
            var store = new JsonDocumentStore<TelemetrySample>(path);

            var sample = Assert.Single(await store.GetAllAsync(CancellationToken.None));

            Assert.Equal("legacy-sample", sample.Id);
            Assert.True(sample.Untrusted);
            await store.PutAsync("next-sample", new TelemetrySample
            {
                Id = "next-sample", Metric = "api.request", Value = 1, Success = true,
                ObservedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 1, TimeSpan.Zero)
            }, CancellationToken.None);
            using var upgraded = JsonDocument.Parse(await File.ReadAllTextAsync(path, CancellationToken.None));
            Assert.Equal("legacy-sample", upgraded.RootElement.GetProperty("legacy-sample")
                .GetProperty("Id").GetString());
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Legacy_telemetry_sample_without_trust_provenance_fails_closed()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true, useMutableClock: true);
        var observedAt = factory.Clock.UtcNow;
        var legacySamples = new Dictionary<string, object>
        {
            ["legacy-sample"] = new
            {
                Metric = "api.request", Value = 1m, Success = true, ObservedAt = observedAt,
                TenantId = "", ServiceName = "browser"
            }
        };
        await File.WriteAllTextAsync(Path.Combine(factory.DataPath, "telemetry-samples.json"),
            JsonSerializer.Serialize(legacySamples), CancellationToken.None);
        await File.WriteAllTextAsync(Path.Combine(factory.DataPath, "slos.json"),
            JsonSerializer.Serialize(new Dictionary<string, SloDefinition>
            {
                ["legacy_api"] = new()
                {
                    Name = "legacy_api", Metric = "api.request", Target = 0.5m,
                    MinimumSampleCount = 1, Dimension = "Global", Version = 1
                }
            }), CancellationToken.None);

        using var client = factory.CreateClient();
        using var ready = await client.GetAsync("/health/ready");
        var service = factory.Services.GetRequiredService<ObservabilityService>();

        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        Assert.Equal("legacy_api", (await service.GetSloAsync("legacy_api", CancellationToken.None)).Name);
        var evaluation = Assert.Single((await service.GetEvaluationSnapshotAsync(new OpsListQuery(), "system",
            CancellationToken.None)).Items);
        Assert.Equal("Unknown", evaluation.Status);
        Assert.Equal(0, evaluation.SampleCount);
        Assert.Null(evaluation.Actual);
        var upgraded = Assert.Single(await factory.Services
            .GetRequiredService<JsonDocumentStore<TelemetrySample>>().GetAllAsync(CancellationToken.None));
        Assert.Equal("legacy-sample", upgraded.Id);
        Assert.True(upgraded.Untrusted);
    }

    private static Task PutTelemetrySampleAsync(JsonDocumentStore<TelemetrySample> store, string id,
        string metric, bool success, string? serviceName = null, DateTimeOffset? observedAt = null,
        CancellationToken cancellationToken = default)
    {
        var sample = new TelemetrySample
        {
            Id = id,
            Metric = metric,
            Success = success,
            ServiceName = serviceName ?? string.Empty,
            ObservedAt = observedAt ?? DateTimeOffset.UtcNow
        };
        return store.PutAsync(sample.Id, sample, cancellationToken);
    }
}
