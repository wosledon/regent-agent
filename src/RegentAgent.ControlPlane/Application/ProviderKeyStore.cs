using System.Net.Http.Json;

namespace RegentAgent.ControlPlane.Application;

public sealed record ProviderKeyReference(string KeyRef, int Version);

public interface IProviderKeyStore
{
    Task<ProviderKeyReference> SaveAsync(Guid tenantId, string provider, string? existingKeyRef, string apiKey,
        CancellationToken cancellationToken);

    Task DeleteAsync(Guid tenantId, string keyRef, CancellationToken cancellationToken);
}

public sealed class GatewayKeyOptions
{
    public string BaseUrl { get; set; } = string.Empty;
    public string AdminToken { get; set; } = string.Empty;

    public Uri Endpoint(string path)
    {
        if (!Uri.TryCreate(BaseUrl, UriKind.Absolute, out var baseUri)
            || baseUri.Scheme is not ("http" or "https") || string.IsNullOrWhiteSpace(baseUri.Host)
            || !string.IsNullOrEmpty(baseUri.UserInfo) || !string.IsNullOrEmpty(baseUri.Query)
            || !string.IsNullOrEmpty(baseUri.Fragment))
            throw new InvalidOperationException("Gateway:BaseUrl is not configured for provider key storage.");
        return new Uri(baseUri.ToString().TrimEnd('/') + path);
    }
}

public sealed class GatewayProviderKeyStore(HttpClient http, GatewayKeyOptions options) : IProviderKeyStore
{
    public async Task<ProviderKeyReference> SaveAsync(Guid tenantId, string provider, string? existingKeyRef,
        string apiKey, CancellationToken cancellationToken)
    {
        var endpoint = options.Endpoint(
            $"/admin/tenant-keys/{tenantId:D}/{Uri.EscapeDataString(provider)}");
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(new { apiKey, rotateKeyRef = existingKeyRef })
        };
        if (!string.IsNullOrWhiteSpace(options.AdminToken))
            request.Headers.Add("X-Regent-Admin-Key", options.AdminToken);
        using var response = await http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(
                $"Gateway rejected the provider key (HTTP {(int)response.StatusCode}).");
        var result = await response.Content.ReadFromJsonAsync<GatewayKeyResponse>(cancellationToken)
            ?? throw new InvalidOperationException("Gateway returned an empty key reference.");
        if (string.IsNullOrWhiteSpace(result.KeyRef))
            throw new InvalidOperationException("Gateway returned an empty key reference.");
        return new ProviderKeyReference(result.KeyRef, result.Version);
    }

    public async Task DeleteAsync(Guid tenantId, string keyRef, CancellationToken cancellationToken)
    {
        var endpoint = options.Endpoint(
            $"/admin/tenant-keys/{tenantId:D}/{Uri.EscapeDataString(keyRef)}");
        using var request = new HttpRequestMessage(HttpMethod.Delete, endpoint);
        if (!string.IsNullOrWhiteSpace(options.AdminToken))
            request.Headers.Add("X-Regent-Admin-Key", options.AdminToken);
        using var response = await http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(
                $"Gateway rejected provider key deletion (HTTP {(int)response.StatusCode}).");
    }

    private sealed record GatewayKeyResponse(string KeyRef, int Version);
}
