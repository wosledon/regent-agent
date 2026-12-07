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
                TimeProvider.System, source, new RecordingProviderKeyStore());

            await service.SeedAsync(tenantId, CancellationToken.None);
            await service.ConnectProviderAsync(tenantId,
                new ConnectProviderRequest("openai", "sk-test-provider-key"), CancellationToken.None);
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
            Assert.Equal("openai", connection.ProviderId);
            Assert.Equal("OpenAI", connection.Provider);
            Assert.Equal("OpenAI", connection.Protocol);
            Assert.Equal("https://api.openai.com/v1", connection.BaseUrl);
            Assert.Equal("key-ref-1", connection.KeyRef);
            Assert.Equal(2, connection.ModelCount);
            Assert.Equal("Ready", connection.Status);
            Assert.DoesNotContain(pool.Catalog, entry => entry.ProviderId == "anthropic");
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
    public async Task Disconnect_provider_is_blocked_by_bindings_and_removes_models_and_keys()
    {
        var root = Path.Combine(Path.GetTempPath(), $"regent-models-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var tenantId = Guid.NewGuid();
            var employeeId = Guid.NewGuid();
            var providers = new[]
            {
                Provider("openai", "OpenAI", "OpenAI", "https://api.openai.com/v1", 1),
                Provider("deepseek", "DeepSeek", "OpenAI", "https://api.deepseek.com", 1)
            };
            var source = new QueueCatalog("models.dev",
                Snapshot("models.dev", DateOnly.FromDateTime(DateTime.UtcNow), providers,
                    Entry("OpenAI", "gpt-a", "1"), Entry("DeepSeek", "deepseek-chat", "1", "OpenAI")));
            var keys = new RecordingProviderKeyStore();
            var service = new ModelOperationsService(
                new JsonDocumentStore<ModelPoolState>(Path.Combine(root, "pool.json")),
                TimeProvider.System, source, keys);
            await service.SeedAsync(tenantId, CancellationToken.None);
            await service.ConnectProviderAsync(tenantId,
                new ConnectProviderRequest("deepseek", "sk-deepseek-provider-key"), CancellationToken.None);

            await service.BindEmployeeAsync(tenantId, new EmployeeModelBinding
            {
                EmployeeId = employeeId, Provider = "DeepSeek", ModelId = "deepseek-chat",
                Version = "1", Protocol = "OpenAI", ReasoningEffort = "medium"
            }, CancellationToken.None);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.DisconnectProviderAsync(tenantId, "deepseek", CancellationToken.None));
            Assert.Empty(keys.Deleted);

            await service.UnbindEmployeeAsync(tenantId, employeeId, CancellationToken.None);
            var pool = await service.DisconnectProviderAsync(tenantId, "deepseek", CancellationToken.None);

            Assert.Empty(pool.Catalog);
            Assert.Empty(pool.Providers);
            Assert.Equal(new[] { "key-ref-1" }, keys.Deleted);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Remove_provider_models_cleans_unconnected_catalog_entries()
    {
        var root = Path.Combine(Path.GetTempPath(), $"regent-models-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var tenantId = Guid.NewGuid();
            var service = new ModelOperationsService(
                new JsonDocumentStore<ModelPoolState>(Path.Combine(root, "pool.json")), TimeProvider.System);
            await service.AddModelAsync(tenantId, new ModelCatalogEntry
            {
                Provider = "OpenAI", ModelId = "old-openai", Version = "1", Protocol = "OpenAI"
            }, CancellationToken.None);
            await service.AddModelAsync(tenantId, new ModelCatalogEntry
            {
                Provider = "Anthropic", ModelId = "old-claude", Version = "1", Protocol = "Anthropic"
            }, CancellationToken.None);

            var pool = await service.RemoveProviderModelsAsync(tenantId, "OpenAI", CancellationToken.None);

            Assert.DoesNotContain(pool.Catalog, entry => entry.ModelId == "old-openai");
            Assert.Contains(pool.Catalog, entry => entry.ModelId == "old-claude");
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

    [Fact]
    public async Task Connecting_an_openai_compatible_provider_imports_only_that_providers_models()
    {
        var root = Path.Combine(Path.GetTempPath(), $"regent-models-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var tenantId = Guid.NewGuid();
            var providers = new[]
            {
                Provider("openai", "OpenAI", "OpenAI", "https://api.openai.com/v1", 1),
                Provider("anthropic", "Anthropic", "Anthropic", "https://api.anthropic.com/v1", 1),
                Provider("deepseek", "DeepSeek", "OpenAI", "https://api.deepseek.com", 1)
            };
            var source = new QueueCatalog("models.dev",
                Snapshot("models.dev", DateOnly.FromDateTime(DateTime.UtcNow), providers,
                    Entry("OpenAI", "gpt-a", "1"), Entry("Anthropic", "claude-a", "1"),
                    Entry("DeepSeek", "deepseek-chat", "1", "OpenAI")));
            var keys = new RecordingProviderKeyStore();
            var service = new ModelOperationsService(
                new JsonDocumentStore<ModelPoolState>(Path.Combine(root, "pool.json")),
                TimeProvider.System, source, keys);

            await service.SeedAsync(tenantId, CancellationToken.None);
            var seeded = await service.GetAsync(tenantId, CancellationToken.None);
            Assert.Empty(seeded.Catalog);
            Assert.Equal(3, seeded.ProviderCatalog.Count);

            var pool = await service.ConnectProviderAsync(tenantId,
                new ConnectProviderRequest("deepseek", "sk-deepseek-provider-key"), CancellationToken.None);

            var model = Assert.Single(pool.Catalog);
            Assert.Equal("DeepSeek", model.Provider);
            Assert.Equal("deepseek", model.ProviderId);
            Assert.Equal("OpenAI", model.Protocol);
            var connection = Assert.Single(pool.Providers);
            Assert.Equal("deepseek", connection.ProviderId);
            Assert.Equal("https://api.deepseek.com", connection.BaseUrl);
            Assert.Equal("deepseek", Assert.Single(keys.Saved).Provider);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static ModelCatalogEntry Entry(string provider, string modelId, string version, string? protocol = null) => new()
    {
        ProviderId = provider.ToLowerInvariant(), Provider = provider, ModelId = modelId, Version = version,
        Protocol = protocol ?? provider,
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
            Assert.Contains(refreshed.ProviderCatalog, provider => provider.Id == "openai");
            Assert.Contains(refreshed.Catalog, entry => entry.ModelId == "local-model");
            Assert.DoesNotContain(refreshed.Catalog, entry => entry.ModelId == "remote-model");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static ModelCatalogSnapshot Snapshot(string source, DateOnly date, params ModelCatalogEntry[] entries) =>
        Snapshot(source, date, DefaultProviders, entries);

    private static ModelCatalogSnapshot Snapshot(string source, DateOnly date,
        ModelProviderCatalogEntry[] providers, params ModelCatalogEntry[] entries) =>
        new(new ModelSnapshot($"catalog-{date:yyyyMMdd}", date, source, true),
            entries, "{}", new string('a', 64), DateTimeOffset.UtcNow, providers);

    private static readonly ModelProviderCatalogEntry[] DefaultProviders =
    [
        Provider("openai", "OpenAI", "OpenAI", "https://api.openai.com/v1", 2),
        Provider("anthropic", "Anthropic", "Anthropic", "https://api.anthropic.com/v1", 1)
    ];

    private static ModelProviderCatalogEntry Provider(string id, string name, string protocol, string baseUrl,
        int modelCount) => new()
    {
        Id = id, Name = name, Protocol = protocol, BaseUrl = baseUrl, ModelCount = modelCount,
        SupportsOnboarding = true
    };

    private sealed class RecordingProviderKeyStore : IProviderKeyStore
    {
        public List<(Guid TenantId, string Provider, string ApiKey)> Saved { get; } = [];
        public List<string> Deleted { get; } = [];

        public Task<ProviderKeyReference> SaveAsync(Guid tenantId, string provider, string? existingKeyRef,
            string apiKey, CancellationToken cancellationToken)
        {
            Saved.Add((tenantId, provider, apiKey));
            return Task.FromResult(new ProviderKeyReference("key-ref-1", existingKeyRef is null ? 1 : 2));
        }

        public Task DeleteAsync(Guid tenantId, string keyRef, CancellationToken cancellationToken)
        {
            Deleted.Add(keyRef);
            return Task.CompletedTask;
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