using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Configuration;
using RegentAgent.Operations;

namespace RegentAgent.Operations.Tests;

public sealed class ServiceReadinessProbeTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("http://controlplane:8080")]
    [InlineData("https://gateway.example.test/base/")]
    [InlineData("http://127.0.0.1:5080")]
    public void Service_readiness_url_accepts_blank_and_absolute_http_urls(string? value)
    {
        var accepted = ServiceReadinessUrl.TryParse(value, out var uri);

        Assert.True(accepted);
        Assert.Equal(string.IsNullOrWhiteSpace(value), uri is null);
    }

    [Theory]
    [InlineData("controlplane:8080")]
    [InlineData("/relative")]
    [InlineData("ftp://example.test")]
    [InlineData("http://user:password@example.test")]
    [InlineData("http://@example.test")]
    [InlineData("http://example.test?secret=value")]
    [InlineData("http://example.test#fragment")]
    [InlineData("http://example.test/?")]
    [InlineData("http://example.test/#")]
    [InlineData("http://example.test/\n")]
    [InlineData("http://example.test/path with spaces")]
    [InlineData("http://example.test:bad")]
    public void Service_readiness_url_rejects_unsafe_forms_without_returning_a_uri(string value)
    {
        var accepted = ServiceReadinessUrl.TryParse(value, out var uri);

        Assert.False(accepted);
        Assert.Null(uri);
    }

    [Fact]
    public void Service_readiness_url_rejects_overlong_values()
    {
        var value = "http://example.test/" + new string('a', ServiceReadinessUrl.MaximumLength);

        Assert.False(ServiceReadinessUrl.TryParse(value, out var uri));
        Assert.Null(uri);
    }

    [Fact]
    public void Startup_validation_rejects_unsafe_urls_without_echoing_them()
    {
        const string marker = "secret-url-marker";
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["Services:ControlPlane"] = $"http://user:{marker}@example.test",
                ["Services:Gateway"] = ""
            }).Build();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            ServiceReadinessProbe.ValidateConfiguration(configuration));

        Assert.Contains("Services:ControlPlane", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(marker, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unconfigured_probe_returns_unknown_without_creating_an_http_client()
    {
        var factory = new CountingHttpClientFactory(new HealthyHandler());

        var status = await new ServiceReadinessProbe(factory, TimeProvider.System)
            .CheckAsync("ControlPlane", "   ", CancellationToken.None);

        Assert.Equal("Unknown", status.Status);
        Assert.Null(status.LatencyMs);
        Assert.Null(status.CheckedAt);
        Assert.Equal(0, factory.CreateCount);
        Assert.Equal(0, factory.Handler.CallCount);
    }

    [Fact]
    public async Task Configured_probe_appends_ready_path_and_does_not_read_the_response_body()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK, new ThrowOnReadContent());
        var factory = new CountingHttpClientFactory(handler);

        var status = await new ServiceReadinessProbe(factory, TimeProvider.System)
            .CheckAsync("Gateway", "http://example.test/base/", CancellationToken.None);

        Assert.Equal("Operational", status.Status);
        Assert.NotNull(status.LatencyMs);
        Assert.NotNull(status.CheckedAt);
        Assert.Equal("/base/health/ready", handler.RequestUri!.AbsolutePath);
        Assert.Equal(TimeSpan.FromSeconds(3), ServiceReadinessProbe.ProbeTimeout);
    }

    [Fact]
    public async Task Non_success_response_is_degraded_and_has_real_check_metadata()
    {
        var handler = new RecordingHandler(HttpStatusCode.ServiceUnavailable);
        var status = await new ServiceReadinessProbe(new CountingHttpClientFactory(handler), TimeProvider.System)
            .CheckAsync("Gateway", "http://example.test", CancellationToken.None);

        Assert.Equal("Degraded", status.Status);
        Assert.NotNull(status.LatencyMs);
        Assert.NotNull(status.CheckedAt);
        Assert.Equal("Health check returned a non-success status.", status.Message);
    }

    [Fact]
    public async Task Probe_disables_redirect_following()
    {
        using var listener = new HttpListener();
        var port = ReserveLoopbackPort();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        var requests = 0;
        var server = Task.Run(async () =>
        {
            var context = await listener.GetContextAsync();
            Interlocked.Increment(ref requests);
            context.Response.StatusCode = (int)HttpStatusCode.Redirect;
            context.Response.RedirectLocation = "/redirected";
            context.Response.Close();
        });

        var status = await new ServiceReadinessProbe(new DefaultHttpClientFactory(), TimeProvider.System)
            .CheckAsync("ControlPlane", $"http://127.0.0.1:{port}", CancellationToken.None);
        await server.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal("Degraded", status.Status);
        Assert.Equal(1, requests);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Timeout_and_connection_failures_are_safe_and_have_real_check_metadata(bool timeout)
    {
        const string marker = "sensitive-transport-marker";
        var handler = new ThrowingHandler(timeout, marker);

        var status = await new ServiceReadinessProbe(new CountingHttpClientFactory(handler), TimeProvider.System)
            .CheckAsync("ControlPlane", "http://example.test", CancellationToken.None);

        Assert.Equal("Down", status.Status);
        Assert.NotNull(status.LatencyMs);
        Assert.NotNull(status.CheckedAt);
        Assert.Equal(timeout ? "Health check timed out." : "Health check failed.", status.Message);
        Assert.DoesNotContain(marker, status.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Probe_revalidates_configuration_and_never_echoes_an_invalid_url()
    {
        const string marker = "secret-url-marker";
        var factory = new CountingHttpClientFactory(new HealthyHandler());

        var status = await new ServiceReadinessProbe(factory, TimeProvider.System)
            .CheckAsync("Gateway", $"http://user:{marker}@example.test", CancellationToken.None);

        Assert.Equal("Unknown", status.Status);
        Assert.Null(status.LatencyMs);
        Assert.Null(status.CheckedAt);
        Assert.DoesNotContain(marker, status.Message, StringComparison.Ordinal);
        Assert.Equal(0, factory.CreateCount);
    }

    private static int ReserveLoopbackPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private sealed class DefaultHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new HttpClientHandler { AllowAutoRedirect = false });
    }

    private sealed class CountingHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public RecordingHandlerBase Handler => (RecordingHandlerBase)handler;
        public int CreateCount { get; private set; }

        public HttpClient CreateClient(string name)
        {
            CreateCount++;
            return new HttpClient(handler, disposeHandler: false);
        }
    }

    private abstract class RecordingHandlerBase : HttpMessageHandler
    {
        public int CallCount { get; private set; }
        public Uri? RequestUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            CallCount++;
            RequestUri = request.RequestUri;
            return SendAsyncCore(request, cancellationToken);
        }

        protected abstract Task<HttpResponseMessage> SendAsyncCore(HttpRequestMessage request,
            CancellationToken cancellationToken);
    }

    private sealed class HealthyHandler : RecordingHandlerBase
    {
        protected override Task<HttpResponseMessage> SendAsyncCore(HttpRequestMessage request,
            CancellationToken cancellationToken) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
    }

    private sealed class RecordingHandler(HttpStatusCode statusCode, HttpContent? content = null)
        : RecordingHandlerBase
    {
        protected override Task<HttpResponseMessage> SendAsyncCore(HttpRequestMessage request,
            CancellationToken cancellationToken) => Task.FromResult(new HttpResponseMessage(statusCode)
            {
                Content = content
            });
    }

    private sealed class ThrowingHandler(bool timeout, string message) : RecordingHandlerBase
    {
        protected override Task<HttpResponseMessage> SendAsyncCore(HttpRequestMessage request,
            CancellationToken cancellationToken) => timeout
            ? Task.FromException<HttpResponseMessage>(new TaskCanceledException(message))
            : Task.FromException<HttpResponseMessage>(new HttpRequestException(message));
    }

    private sealed class ThrowOnReadContent : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            throw new InvalidOperationException("Response body must not be read.");

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}
