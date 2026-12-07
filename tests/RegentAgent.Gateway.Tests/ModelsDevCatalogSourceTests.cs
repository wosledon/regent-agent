using System.Net;
using RegentAgent.Providers;
using Xunit;

namespace RegentAgent.Gateway.Tests;

public sealed class ModelsDevCatalogSourceTests
{
    [Fact]
    public async Task Models_dev_snapshot_is_checksummed_and_lists_compatible_providers()
    {
        const string catalog = """
        {
          "openai": { "name": "OpenAI", "npm": "@ai-sdk/openai", "models": { "gpt-test": { "id": "gpt-test", "version": "1", "cost": { "input": 0.5, "output": 1.5 } } } },
          "anthropic": { "name": "Anthropic", "npm": "@ai-sdk/anthropic", "models": { "claude-test": { "id": "claude-test", "last_updated": "2026-11", "cost": { "input": 1 } } } },
          "google": { "name": "Google", "npm": "@ai-sdk/google", "models": { "gemini-test": { "id": "gemini-test", "cost": { "input": 1, "output": 2 } } } },
          "deepseek": { "name": "DeepSeek", "npm": "@ai-sdk/openai-compatible", "api": "https://api.deepseek.com", "env": ["DEEPSEEK_API_KEY"], "models": { "deepseek-chat": { "id": "deepseek-chat", "cost": { "input": 0.2, "output": 0.8 } } } },
          "bedrock": { "name": "Bedrock", "npm": "@ai-sdk/amazon-bedrock", "models": { "bedrock-model": { "id": "bedrock-model" } } }
        }
        """;
        var handler = new FakeHttpMessageHandler((_, _) => Task.FromResult(FakeHttpMessageHandler.Json(catalog)));
        using var http = new HttpClient(handler);
        var source = new ModelsDevCatalogSource(http, new ModelsDevCatalogOptions
        {
            Url = "http://localhost/api.json"
        });

        var snapshot = await source.FetchAsync(new DateOnly(2026, 11, 24), CancellationToken.None);

        Assert.Equal(4, snapshot.Entries.Count);
        Assert.Contains(snapshot.Entries, entry => entry.ProviderId == "openai" && entry.Provider == "OpenAI"
            && entry.PriceState == "Priced" && entry.InputPricePerMillion == 0.5m && entry.OutputPricePerMillion == 1.5m);
        Assert.Contains(snapshot.Entries, entry => entry.ProviderId == "anthropic" && entry.PriceState == "Unpriced");
        Assert.Contains(snapshot.Entries, entry => entry.ProviderId == "google" && entry.Protocol == "OpenAI");
        Assert.Contains(snapshot.Entries, entry => entry.ProviderId == "deepseek" && entry.Protocol == "OpenAI");
        Assert.DoesNotContain(snapshot.Entries, entry => entry.ProviderId == "bedrock");

        var providers = Assert.IsAssignableFrom<IReadOnlyList<RegentAgent.Contracts.Models.ModelProviderCatalogEntry>>(snapshot.Providers);
        Assert.Equal(5, providers.Count);
        var deepseek = Assert.Single(providers, provider => provider.Id == "deepseek");
        Assert.True(deepseek.SupportsOnboarding);
        Assert.Equal("https://api.deepseek.com", deepseek.BaseUrl);
        Assert.Equal("DEEPSEEK_API_KEY", deepseek.EnvironmentVariable);
        var google = Assert.Single(providers, provider => provider.Id == "google");
        Assert.Equal("https://generativelanguage.googleapis.com/v1beta/openai", google.BaseUrl);
        var bedrock = Assert.Single(providers, provider => provider.Id == "bedrock");
        Assert.False(bedrock.SupportsOnboarding);
        Assert.NotNull(bedrock.UnsupportedReason);

        Assert.Equal(catalog, snapshot.RawJson);
        Assert.Equal(64, snapshot.Checksum.Length);
        Assert.Equal(catalog, snapshot.Snapshot.RawJson);
        Assert.Equal(snapshot.Checksum, snapshot.Snapshot.Checksum);
        Assert.Equal("models.dev", snapshot.Snapshot.Source);
    }

    [Fact]
    public async Task Invalid_catalog_json_is_rejected_without_publishing_a_snapshot()
    {
        var handler = new FakeHttpMessageHandler((_, _) =>
            Task.FromResult(FakeHttpMessageHandler.Json("not-json")));
        using var http = new HttpClient(handler);
        var source = new ModelsDevCatalogSource(http, new ModelsDevCatalogOptions
        {
            Url = "http://localhost/api.json"
        });

        var error = await Assert.ThrowsAsync<ModelCatalogSourceException>(() =>
            source.FetchAsync(new DateOnly(2026, 11, 24), CancellationToken.None));

        Assert.Contains("invalid JSON", error.Message);
        Assert.NotNull(error.InnerException);
    }

    [Fact]
    public async Task Remote_catalog_requires_https_unless_loopback()
    {
        var source = new ModelsDevCatalogSource(new HttpClient(), new ModelsDevCatalogOptions
        {
            Url = "http://catalog.example.test/api.json"
        });

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            source.FetchAsync(new DateOnly(2026, 11, 24), CancellationToken.None));
    }
}
