using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RegentAgent.Contracts.Models;

namespace RegentAgent.Providers;

public sealed class LocalModelCatalogSource(TimeProvider? clock = null) : IModelCatalogSource
{
    public const string SourceName = "local-deterministic-catalog";
    private readonly TimeProvider clock = clock ?? TimeProvider.System;
    public string SourceId => SourceName;

    public Task<ModelCatalogSnapshot> FetchAsync(DateOnly snapshotDate, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (snapshot, entries) = LocalModelCatalog.CreateSnapshot(snapshotDate);
        var raw = JsonSerializer.Serialize(entries);
        var checksum = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw))).ToLowerInvariant();
        var fetchedAt = clock.GetUtcNow();
        snapshot = snapshot with { RawJson = raw, Checksum = checksum, FetchedAt = fetchedAt };
        var providers = new[]
        {
            Provider("local", "Local", "Local", entries.Count(entry => entry.ProviderId == "local"), null,
                "Local models do not require a provider key."),
            Provider("openai", "OpenAI", "OpenAI", entries.Count(entry => entry.ProviderId == "openai"),
                "https://api.openai.com/v1", null),
            Provider("anthropic", "Anthropic", "Anthropic", entries.Count(entry => entry.ProviderId == "anthropic"),
                "https://api.anthropic.com/v1", null)
        };
        return Task.FromResult(new ModelCatalogSnapshot(snapshot, entries, raw, checksum, fetchedAt, providers));
    }

    private static ModelProviderCatalogEntry Provider(string id, string name, string protocol, int modelCount,
        string? baseUrl, string? unsupportedReason) => new()
    {
        Id = id, Name = name, Protocol = protocol, ModelCount = modelCount, BaseUrl = baseUrl ?? string.Empty,
        SupportsOnboarding = baseUrl is not null, UnsupportedReason = unsupportedReason
    };
}
