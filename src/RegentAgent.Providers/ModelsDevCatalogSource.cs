using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RegentAgent.Contracts.Models;

namespace RegentAgent.Providers;

public sealed class ModelsDevCatalogOptions
{
    public string Url { get; set; } = "https://models.dev/api.json";
    public int TimeoutSeconds { get; set; } = 30;
    public int MaxResponseBytes { get; set; } = 16 * 1024 * 1024;
    public int MaxRetries { get; set; } = 2;
    public int BaseDelayMilliseconds { get; set; } = 200;

    public void Validate()
    {
        if (!Uri.TryCreate(Url, UriKind.Absolute, out var uri) || string.IsNullOrWhiteSpace(uri.Host)
            || !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
            throw new InvalidOperationException("models.dev URL is invalid.");
        var loopback = uri.IsLoopback || uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase);
        if (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && loopback))
            throw new InvalidOperationException("models.dev URL must use HTTPS or loopback HTTP for tests.");
        if (TimeoutSeconds is < 1 or > 300 || MaxResponseBytes is < 1024 or > 64 * 1024 * 1024
            || MaxRetries is < 0 or > 5 || BaseDelayMilliseconds is < 0 or > 10_000)
            throw new InvalidOperationException("models.dev HTTP limits are invalid.");
    }
}

public sealed class ModelsDevCatalogSource(HttpClient http, ModelsDevCatalogOptions options, TimeProvider? clock = null)
    : IModelCatalogSource
{
    private readonly HttpClient http = http;
    private readonly ModelsDevCatalogOptions options = options;
    private readonly TimeProvider clock = clock ?? TimeProvider.System;
    public const string SourceName = "models.dev";
    public string SourceId => SourceName;

    public async Task<ModelCatalogSnapshot> FetchAsync(DateOnly snapshotDate, CancellationToken cancellationToken)
    {
        options.Validate();
        for (var attempt = 0; ; attempt++)
        {
            TimeSpan? retryDelay = null;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, options.Url);
                using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                string raw;
                try { raw = await ProviderHttpContent.ReadBoundedAsync(response, options.MaxResponseBytes, cancellationToken); }
                catch (ProviderRequestException exception)
                {
                    throw new ModelCatalogSourceException(exception.Message, exception.StatusCode, exception.Retryable, exception);
                }
                if (!response.IsSuccessStatusCode)
                {
                    var retryable = ProviderHttpRetry.IsRetryable(response.StatusCode);
                    if (!retryable || attempt >= options.MaxRetries)
                        throw new ModelCatalogSourceException($"models.dev returned HTTP {(int)response.StatusCode}.",
                            (int)response.StatusCode, retryable);
                    retryDelay = ProviderHttpRetry.Delay(response, attempt, options.BaseDelayMilliseconds);
                    await Task.Delay(retryDelay.Value, cancellationToken);
                    continue;
                }
                JsonNode root;
                try { root = JsonNode.Parse(raw) ?? throw new JsonException("Empty catalog."); }
                catch (JsonException exception) { throw new ModelCatalogSourceException("models.dev returned invalid JSON.", innerException: exception); }
                var (entries, providers) = ParseCatalog(root, snapshotDate);
                if (entries.Count == 0) throw new ModelCatalogSourceException("models.dev catalog contains no compatible provider models.");
                var checksum = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw))).ToLowerInvariant();
                var fetchedAt = clock.GetUtcNow();
                var snapshot = new ModelSnapshot($"models-dev-{snapshotDate:yyyyMMdd}", snapshotDate, SourceId, true)
                {
                    RawJson = raw, Checksum = checksum, FetchedAt = fetchedAt
                };
                return new ModelCatalogSnapshot(snapshot, entries, raw, checksum, fetchedAt, providers);
            }
            catch (ModelCatalogSourceException) { throw; }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                if (attempt >= options.MaxRetries)
                    throw new ModelCatalogSourceException("models.dev request timed out.", retryable: true);
            }
            catch (HttpRequestException)
            {
                if (attempt >= options.MaxRetries)
                    throw new ModelCatalogSourceException("models.dev is unavailable.", retryable: true);
            }
            await Task.Delay(retryDelay ?? ProviderHttpRetry.Delay(attempt, options.BaseDelayMilliseconds), cancellationToken);
        }
    }

    private static (IReadOnlyList<ModelCatalogEntry> Entries, IReadOnlyList<ModelProviderCatalogEntry> Providers)
        ParseCatalog(JsonNode root, DateOnly snapshotDate)
    {
        if (root is not JsonObject providers) return ([], []);
        var entries = new List<ModelCatalogEntry>();
        var catalog = new List<ModelProviderCatalogEntry>();
        foreach (var provider in providers)
        {
            if (provider.Value is not JsonObject node) continue;
            var providerId = provider.Key.ToLowerInvariant();
            var name = ReadString(node["name"]) ?? providerId;
            var npm = ReadString(node["npm"]);
            var resolution = ResolveProtocol(providerId, npm, ReadString(node["api"]));
            var models = node["models"] as JsonObject;
            catalog.Add(new ModelProviderCatalogEntry
            {
                Id = providerId,
                Name = name,
                Protocol = resolution.Protocol ?? string.Empty,
                BaseUrl = resolution.BaseUrl ?? string.Empty,
                DocumentationUrl = ReadString(node["doc"]),
                EnvironmentVariable = ReadFirstString(node["env"]),
                ModelCount = models?.Count ?? 0,
                SupportsOnboarding = resolution.Protocol is not null,
                UnsupportedReason = resolution.Reason
            });
            if (resolution.Protocol is null || models is null) continue;
            foreach (var model in models)
            {
                if (model.Value is not JsonObject value) continue;
                var modelId = value["id"]?.GetValue<string>() ?? model.Key;
                if (string.IsNullOrWhiteSpace(modelId)) continue;
                var version = value["version"]?.GetValue<string>()
                    ?? value["last_updated"]?.GetValue<string>() ?? snapshotDate.ToString("yyyy-MM", CultureInfo.InvariantCulture);
                var cost = value["cost"];
                var input = ReadDecimal(cost?["input"]);
                var output = ReadDecimal(cost?["output"]);
                entries.Add(new ModelCatalogEntry
                {
                    ProviderId = providerId,
                    Provider = name,
                    ModelId = modelId,
                    Version = version,
                    Protocol = resolution.Protocol,
                    PriceState = input.HasValue && output.HasValue ? "Priced" : "Unpriced",
                    InputPricePerMillion = input,
                    OutputPricePerMillion = output,
                    Currency = cost?["currency"]?.GetValue<string>() ?? "USD",
                    Tier = "Unassigned",
                    Source = SourceName
                });
            }
        }
        catalog.Sort((left, right) => StringComparer.OrdinalIgnoreCase.Compare(left.Name, right.Name));
        return (entries, catalog);
    }

    private static (string? Protocol, string? BaseUrl, string? Reason) ResolveProtocol(string providerId,
        string? npm, string? apiBaseUrl)
    {
        string? protocol = null;
        string? baseUrl = null;
        if (KnownProviders.TryGetValue(providerId, out var known))
        {
            protocol = known.Protocol;
            baseUrl = known.BaseUrl;
        }
        else if (npm is OpenAiCompatibleSdk or "@ai-sdk/openai" or "@openrouter/ai-sdk-provider")
            protocol = "OpenAI";
        else if (npm is "@ai-sdk/anthropic")
            protocol = "Anthropic";
        if (string.IsNullOrWhiteSpace(protocol))
            return (null, null, $"The provider requires an unsupported SDK ({npm ?? "native"}).");
        if (!string.IsNullOrWhiteSpace(apiBaseUrl))
        {
            if (!TryNormalizeBaseUrl(apiBaseUrl, out var normalized))
                return (null, null, "The provider API base URL is not a secure absolute URL.");
            baseUrl = normalized;
        }
        if (string.IsNullOrWhiteSpace(baseUrl))
            return (null, null, "The provider does not publish an API base URL.");
        return (protocol, baseUrl, null);
    }

    private static bool TryNormalizeBaseUrl(string value, out string normalized)
    {
        normalized = string.Empty;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || string.IsNullOrWhiteSpace(uri.Host)
            || !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment))
            return false;
        var loopback = uri.IsLoopback || uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase);
        if (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && loopback)) return false;
        normalized = uri.ToString().TrimEnd('/');
        return true;
    }

    private static string? ReadString(JsonNode? node)
    {
        try { return node?.GetValue<string>(); }
        catch (InvalidOperationException) { return null; }
    }

    private static string? ReadFirstString(JsonNode? node)
    {
        if (node is not JsonArray array) return null;
        return array.Select(ReadString).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
    }

    private const string OpenAiCompatibleSdk = "@ai-sdk/openai-compatible";

    private static readonly Dictionary<string, (string Protocol, string BaseUrl)> KnownProviders =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["openai"] = ("OpenAI", "https://api.openai.com/v1"),
            ["anthropic"] = ("Anthropic", "https://api.anthropic.com/v1"),
            ["google"] = ("OpenAI", "https://generativelanguage.googleapis.com/v1beta/openai"),
            ["groq"] = ("OpenAI", "https://api.groq.com/openai/v1"),
            ["mistral"] = ("OpenAI", "https://api.mistral.ai/v1"),
            ["xai"] = ("OpenAI", "https://api.x.ai/v1"),
            ["togetherai"] = ("OpenAI", "https://api.together.xyz/v1"),
            ["deepinfra"] = ("OpenAI", "https://api.deepinfra.com/v1/openai"),
            ["cerebras"] = ("OpenAI", "https://api.cerebras.ai/v1"),
            ["perplexity"] = ("OpenAI", "https://api.perplexity.ai"),
            ["cohere"] = ("OpenAI", "https://api.cohere.ai/compatibility/v1"),
            ["openrouter"] = ("OpenAI", "https://openrouter.ai/api/v1")
        };

    private static decimal? ReadDecimal(JsonNode? node)
    {
        if (node is null) return null;
        return decimal.TryParse(node.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var value) ? value : null;
    }
}
