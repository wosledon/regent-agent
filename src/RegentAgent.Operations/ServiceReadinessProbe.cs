using System.Diagnostics;
using System.Runtime.CompilerServices;
using RegentAgent.Contracts.Operations;

[assembly: InternalsVisibleTo("RegentAgent.Operations.Tests")]

namespace RegentAgent.Operations;

internal static class ServiceReadinessUrl
{
    public const int MaximumLength = 2048;

    public static bool TryParse(string? value, out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(value)) return true;
        if (value.Length > MaximumLength || value.Any(char.IsControl)) return false;

        var candidate = value.Trim();
        if (candidate.Length == 0) return true;
        if (candidate.Length > MaximumLength || candidate.Contains('?') || candidate.Contains('#')) return false;
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var parsed) || !parsed.IsWellFormedOriginalString())
            return false;
        if (!string.Equals(parsed.Scheme, "http", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(parsed.Scheme, "https", StringComparison.OrdinalIgnoreCase)) return false;
        if (parsed.UserInfo.Length != 0 || string.IsNullOrEmpty(parsed.Host)) return false;
        var authorityStart = candidate.IndexOf("://", StringComparison.Ordinal) + 3;
        var authorityEnd = candidate.IndexOfAny(['/', '?', '#'], authorityStart);
        if (authorityEnd < 0) authorityEnd = candidate.Length;
        if (candidate.AsSpan(authorityStart, authorityEnd - authorityStart).Contains('@')) return false;

        uri = parsed;
        return true;
    }
}

public sealed class ServiceReadinessProbe(IHttpClientFactory httpClientFactory, TimeProvider clock)
{
    public static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(3);

    public static void ValidateConfiguration(IConfiguration configuration)
    {
        Validate(configuration["Services:ControlPlane"], "Services:ControlPlane");
        Validate(configuration["Services:Gateway"], "Services:Gateway");
    }

    public async Task<PlatformComponentStatus> CheckAsync(string name, string? configuredBaseUrl,
        CancellationToken cancellationToken)
    {
        if (!ServiceReadinessUrl.TryParse(configuredBaseUrl, out var baseUri))
            return Unknown(name, "Service readiness configuration is invalid.");
        if (baseUri is null)
            return Unknown(name, "Service is not configured.");

        return await CheckConfiguredAsync(name, baseUri, cancellationToken);
    }

    private async Task<PlatformComponentStatus> CheckConfiguredAsync(string name, Uri baseUri,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        PlatformComponentStatus Result(string status, string message) => new()
        {
            Name = name,
            Status = status,
            LatencyMs = (int)stopwatch.ElapsedMilliseconds,
            CheckedAt = clock.GetUtcNow(),
            Message = message
        };

        try
        {
            using var client = httpClientFactory.CreateClient($"status-{name}");
            client.Timeout = ProbeTimeout;
            var readinessUri = new Uri(baseUri.AbsoluteUri.TrimEnd('/') + "/health/ready", UriKind.Absolute);
            using var request = new HttpRequestMessage(HttpMethod.Get, readinessUri);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            return response.IsSuccessStatusCode
                ? Result("Operational", "Health check passed.")
                : Result("Degraded", "Health check returned a non-success status.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Result("Down", "Health check timed out.");
        }
        catch (HttpRequestException)
        {
            return Result("Down", "Health check failed.");
        }
    }

    private static PlatformComponentStatus Unknown(string name, string message) => new()
    {
        Name = name,
        Status = "Unknown",
        LatencyMs = null,
        CheckedAt = null,
        Message = message
    };

    private static void Validate(string? value, string key)
    {
        if (ServiceReadinessUrl.TryParse(value, out _)) return;
        throw new InvalidOperationException(
            $"{key} must be an absolute HTTP(S) URL of at most {ServiceReadinessUrl.MaximumLength} characters without user information, query, fragment, or control characters.");
    }
}
