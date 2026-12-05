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
            var source = new QueueCatalog(
                Snapshot(new DateOnly(2026, 12, 4),
                    Entry("OpenAI", "model-a", "1"), Entry("Anthropic", "model-b", "1")),
                Snapshot(new DateOnly(2026, 12, 5),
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

    private static ModelCatalogEntry Entry(string provider, string modelId, string version) => new()
    {
        Provider = provider, ModelId = modelId, Version = version, Protocol = provider,
        PriceState = "Priced", InputPricePerMillion = 1, OutputPricePerMillion = 2, Currency = "USD"
    };

    private static ModelCatalogSnapshot Snapshot(DateOnly date, params ModelCatalogEntry[] entries) =>
        new(new ModelSnapshot($"catalog-{date:yyyyMMdd}", date, "models.dev", true),
            entries, "{}", new string('a', 64), DateTimeOffset.UtcNow);

    private sealed class QueueCatalog(params ModelCatalogSnapshot[] snapshots) : IModelCatalogSource
    {
        private int index;

        public string SourceId => "models.dev";

        public Task<ModelCatalogSnapshot> FetchAsync(DateOnly snapshotDate, CancellationToken cancellationToken)
        {
            var snapshot = snapshots[Math.Min(index++, snapshots.Length - 1)];
            return Task.FromResult(snapshot);
        }
    }
}