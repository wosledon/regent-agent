using RegentAgent.Contracts.Models;
using RegentAgent.ControlPlane.Application;
using RegentAgent.Providers;
using RegentAgent.Storage;
using Xunit;

namespace RegentAgent.ControlPlane.Tests;

public sealed class ModelOperationsServiceTests
{
    [Fact]
    public async Task Refresh_replaces_snapshot_models_and_preserves_manual_entries()
    {
        var root = Path.Combine(Path.GetTempPath(), $"regent-models-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var tenantId = Guid.NewGuid();
            var source = new QueueCatalog("models.dev",
                Snapshot("models.dev", new DateOnly(2026, 12, 4),
                    Entry("OpenAI", "model-a", "1"), Entry("Anthropic", "model-b", "1")),
                Snapshot("models.dev", new DateOnly(2026, 12, 5),
                    Entry("OpenAI", "model-a", "2"), Entry("OpenAI", "model-d", "1")));
            var service = new ModelOperationsService(
                new JsonDocumentStore<ModelPoolState>(Path.Combine(root, "pool.json")),
                TimeProvider.System, source);

            await service.SeedAsync(tenantId, CancellationToken.None);
            await service.AddModelAsync(tenantId, new ModelCatalogEntry
            {
                Provider = "OpenAI", ModelId = "manual-c", Version = "1", Protocol = "OpenAI"
            }, CancellationToken.None);
            await service.SetManualPriceAsync(tenantId, new ManualModelPrice
            {
                Provider = "OpenAI", ModelId = "manual-c", InputPricePerMillion = 3,
                OutputPricePerMillion = 4, Currency = "USD", Reason = "Synthetic test"
            }, CancellationToken.None);

            var refreshed = await service.RefreshSnapshotAsync(tenantId, new DateOnly(2026, 12, 5),
                CancellationToken.None);

            Assert.Contains(refreshed.Catalog, entry => entry.ModelId == "model-a" && entry.Version == "2");
            Assert.Contains(refreshed.Catalog, entry => entry.ModelId == "model-d");
            Assert.DoesNotContain(refreshed.Catalog, entry => entry.ModelId == "model-b");
            var manual = Assert.Single(refreshed.Catalog, entry => entry.ModelId == "manual-c");
            Assert.Equal(3, manual.InputPricePerMillion);
            Assert.Equal(4, manual.OutputPricePerMillion);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Connect_provider_stores_an_opaque_key_reference_and_imports_catalog_models()
    {
        var root = Path.Combine(Path.GetTempPath(), $"regent-models-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var tenantId = Guid.NewGuid();
            var source = new QueueCatalog("models.dev",
                Snapshot("models.dev", DateOnly.FromDateTime(DateTime.UtcNow),
                    Entry("OpenAI", "gpt-a", "2026-11"), Entry("OpenAI", "gpt-b", "2026-11"),
                    Entry("Anthropic", "claude-a", "2026-11")));
            var keys = new RecordingProviderKeyStore();
            var service = new ModelOperationsService(
                new JsonDocumentStore<ModelPoolState>(Path.Combine(root, "pool.json")),
                TimeProvider.System, source, keys);

            var pool = await service.ConnectProviderAsync(tenantId,
                new ConnectProviderRequest("OpenAI", "sk-test-provider-key"), CancellationToken.None);

            var connection = Assert.Single(pool.Providers);
            Assert.Equal("OpenAI", connection.Provider);
            Assert.Equal("key-ref-1", connection.KeyRef);
            Assert.Equal(2, connection.ModelCount);
            Assert.Equal("Ready", connection.Status);
            Assert.Equal("sk-test-provider-key", Assert.Single(keys.Saved).ApiKey);
            Assert.DoesNotContain("sk-test-provider-key",
                await File.ReadAllTextAsync(Path.Combine(root, "pool.json")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Connect_provider_rejects_unsupported_providers_and_short_keys()
    {
        var root = Path.Combine(Path.GetTempPath(), $"regent-models-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var service = new ModelOperationsService(
                new JsonDocumentStore<ModelPoolState>(Path.Combine(root, "pool.json")),
                TimeProvider.System, new QueueCatalog("models.dev", Snapshot("models.dev",
                    DateOnly.FromDateTime(DateTime.UtcNow), Entry("OpenAI", "gpt-a", "2026-11"))),
                new RecordingProviderKeyStore());

            await Assert.ThrowsAsync<InvalidOperationException>(() => service.ConnectProviderAsync(
                Guid.NewGuid(), new ConnectProviderRequest("Google", "sk-test-provider-key"), CancellationToken.None));
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.ConnectProviderAsync(
                Guid.NewGuid(), new ConnectProviderRequest("OpenAI", "short"), CancellationToken.None));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static ModelCatalogEntry Entry(string provider, string modelId, string version) => new()
    {
        Provider = provider, ModelId = modelId, Version = version, Protocol = provider,
        PriceState = "Priced", InputPricePerMillion = 1, OutputPricePerMillion = 2, Currency = "USD"
    };

    [Fact]
    public async Task Refresh_same_date_with_a_new_source_fetches_the_new_catalog()
    {
        var root = Path.Combine(Path.GetTempPath(), $"regent-models-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var tenantId = Guid.NewGuid();
            var store = new JsonDocumentStore<ModelPoolState>(Path.Combine(root, "pool.json"));
            var local = new QueueCatalog("local-deterministic-catalog",
                Snapshot("local-deterministic-catalog", new DateOnly(2026, 12, 5),
                    Entry("OpenAI", "local-model", "1")));
            var remote = new QueueCatalog("models.dev",
                Snapshot("models.dev", new DateOnly(2026, 12, 5),
                    Entry("OpenAI", "remote-model", "1")));
            await new ModelOperationsService(store, TimeProvider.System, local)
                .SeedAsync(tenantId, CancellationToken.None);

            var refreshed = await new ModelOperationsService(store, TimeProvider.System, remote)
                .RefreshSnapshotAsync(tenantId, new DateOnly(2026, 12, 5), CancellationToken.None);

            Assert.Equal("models.dev", refreshed.Snapshots[^1].Source);
            Assert.Contains(refreshed.Catalog, entry => entry.ModelId == "remote-model");
            Assert.DoesNotContain(refreshed.Catalog, entry => entry.ModelId == "local-model");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static ModelCatalogSnapshot Snapshot(string source, DateOnly date, params ModelCatalogEntry[] entries) =>
        new(new ModelSnapshot($"catalog-{date:yyyyMMdd}", date, source, true),
            entries, "{}", new string('a', 64), DateTimeOffset.UtcNow);

    private sealed class RecordingProviderKeyStore : IProviderKeyStore
    {
        public List<(Guid TenantId, string Provider, string ApiKey)> Saved { get; } = [];

        public Task<ProviderKeyReference> SaveAsync(Guid tenantId, string provider, string? existingKeyRef,
            string apiKey, CancellationToken cancellationToken)
        {
            Saved.Add((tenantId, provider, apiKey));
            return Task.FromResult(new ProviderKeyReference("key-ref-1", existingKeyRef is null ? 1 : 2));
        }
    }

    private sealed class QueueCatalog(string sourceId, params ModelCatalogSnapshot[] snapshots) : IModelCatalogSource
    {
        private int index;

        public string SourceId => sourceId;

        public Task<ModelCatalogSnapshot> FetchAsync(DateOnly snapshotDate, CancellationToken cancellationToken)
        {
            var snapshot = snapshots[Math.Min(index++, snapshots.Length - 1)];
            return Task.FromResult(snapshot);
        }
    }
}