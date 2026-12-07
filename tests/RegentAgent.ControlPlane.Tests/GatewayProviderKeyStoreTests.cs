using System.Net;
using System.Text;
using RegentAgent.ControlPlane.Application;
using Xunit;

namespace RegentAgent.ControlPlane.Tests;

public sealed class GatewayProviderKeyStoreTests
{
    [Fact]
    public async Task Sends_the_key_to_the_tenant_scoped_gateway_endpoint_and_returns_the_reference()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK,
            """{"keyRef":"key-ref-9","version":2,"state":"Active"}""");
        var store = new GatewayProviderKeyStore(new HttpClient(handler),
            new GatewayKeyOptions { BaseUrl = "http://gateway:8080", AdminToken = "admin-token" });
        var tenantId = Guid.NewGuid();

        var result = await store.SaveAsync(tenantId, "OpenAI", "key-ref-9", "sk-provider-secret", CancellationToken.None);

        Assert.Equal("key-ref-9", result.KeyRef);
        Assert.Equal(2, result.Version);
        var request = Assert.Single(handler.Requests);
        Assert.Equal($"/admin/tenant-keys/{tenantId:D}/OpenAI", request.Path);
        Assert.Equal("admin-token", request.AdminToken);
        Assert.Contains("sk-provider-secret", request.Body);
        Assert.Contains("key-ref-9", request.Body);
    }

    [Fact]
    public async Task Deletes_the_tenant_scoped_key_by_reference()
    {
        var handler = new RecordingHandler(HttpStatusCode.NoContent, string.Empty);
        var store = new GatewayProviderKeyStore(new HttpClient(handler),
            new GatewayKeyOptions { BaseUrl = "http://gateway:8080", AdminToken = "admin-token" });
        var tenantId = Guid.NewGuid();

        await store.DeleteAsync(tenantId, "key-ref-9", CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal("DELETE", request.Method);
        Assert.Equal($"/admin/tenant-keys/{tenantId:D}/key-ref-9", request.Path);
        Assert.Equal("admin-token", request.AdminToken);
    }

    [Fact]
    public async Task Maps_gateway_failures_to_a_safe_error()
    {
        var handler = new RecordingHandler(HttpStatusCode.Unauthorized, """{"error":"nope"}""");
        var store = new GatewayProviderKeyStore(new HttpClient(handler),
            new GatewayKeyOptions { BaseUrl = "http://gateway:8080", AdminToken = "bad-token" });

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.SaveAsync(Guid.NewGuid(), "Anthropic", null, "sk-provider-secret", CancellationToken.None));

        Assert.Equal("Gateway rejected the provider key (HTTP 401).", exception.Message);
        Assert.DoesNotContain("sk-provider-secret", exception.Message);
    }

    private sealed class RecordingHandler(HttpStatusCode status, string response) : HttpMessageHandler
    {
        public List<(string Method, string Path, string? AdminToken, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Add((request.Method.Method, request.RequestUri?.AbsolutePath ?? string.Empty,
                request.Headers.TryGetValues("X-Regent-Admin-Key", out var values) ? values.Single() : null,
                request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken)));
            return new HttpResponseMessage(status)
            {
                Content = new StringContent(response, Encoding.UTF8, "application/json")
            };
        }
    }
}
