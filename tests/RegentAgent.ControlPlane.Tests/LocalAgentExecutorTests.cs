using System.Net;
using System.Text;
using RegentAgent.Agents;
using RegentAgent.Contracts.Runtime;
using Xunit;

namespace RegentAgent.ControlPlane.Tests;

public sealed class LocalAgentExecutorTests
{
    [Fact]
    public async Task Sends_the_bound_model_key_and_provider_base_url()
    {
        var handler = new RecordingHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://gateway") };
        var executor = new LocalAgentExecutor(http);
        var task = new TaskClaim(Guid.NewGuid(), "Prepare brief", "research.execute", Guid.NewGuid(), "lease",
            DateTimeOffset.UtcNow.AddMinutes(2), Guid.NewGuid(), Guid.NewGuid(), "assignment-token",
            DateTimeOffset.UtcNow.AddMinutes(5), ["infer:employee"], "runner-1",
            new TaskModelRoute("openai", "step-5-preview", "OpenAI", "key-ref-step",
                "https://api.stepfun.com/step_plan/v1", 1m, 2m, "USD", "2026-12"));

        var result = await executor.ExecuteAsync(task, CancellationToken.None);

        Assert.Equal("Done", result.Status);
        Assert.Contains("provider:openai", result.EvidenceRefs);
        Assert.Equal("/v1/chat/completions", handler.Path);
        Assert.Equal("Bearer assignment-token", handler.Authorization);
        Assert.Equal("key-ref-step", handler.KeyRef);
        Assert.Equal("https://api.stepfun.com/step_plan/v1", handler.BaseUrl);
        Assert.Equal("1", handler.PriceInput);
        Assert.Equal("USD", handler.PriceCurrency);
        Assert.Contains("step-5-preview", handler.Body);
        Assert.Contains("max_tokens", handler.Body);
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public string Path { get; private set; } = string.Empty;
        public string? Authorization { get; private set; }
        public string? KeyRef { get; private set; }
        public string? BaseUrl { get; private set; }
        public string? PriceInput { get; private set; }
        public string? PriceCurrency { get; private set; }
        public string Body { get; private set; } = string.Empty;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Path = request.RequestUri?.AbsolutePath ?? string.Empty;
            Authorization = request.Headers.Authorization?.ToString();
            KeyRef = Header(request, "X-Regent-Key-Ref");
            BaseUrl = Header(request, "X-Regent-Provider-Base-Url");
            PriceInput = Header(request, "X-Regent-Price-Input");
            PriceCurrency = Header(request, "X-Regent-Price-Currency");
            Body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"id":"step-1","choices":[{"message":{"role":"assistant","content":"Connected."}}],"usage":{"prompt_tokens":4,"completion_tokens":2}}""",
                    Encoding.UTF8, "application/json")
            };
        }

        private static string? Header(HttpRequestMessage request, string name) =>
            request.Headers.TryGetValues(name, out var values) ? values.Single() : null;
    }
}
