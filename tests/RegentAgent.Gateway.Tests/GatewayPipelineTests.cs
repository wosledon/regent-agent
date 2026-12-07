using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using RegentAgent.AgentIdentity;
using RegentAgent.Gateway.KeyVault;
using RegentAgent.Gateway.Metering;
using Xunit;
using GatewayProgram = global::Program;

namespace RegentAgent.Gateway.Tests;

public sealed class GatewayPipelineTests
{
    [Fact]
    public async Task OpenAI_pipeline_forwards_native_json_and_records_usage()
    {
        using var factory = new GatewayPipelineFactory();
        using var client = factory.CreateClient();
        var keyRef = await SetKeyAsync(factory, "openai");
        var token = IssueToken(factory, "infer:employee");

        using var request = CreateRequest("/v1/chat/completions", token.Token, keyRef,
            """{"model":"local-cheap","messages":[{"role":"user","content":"hello"}],"max_tokens":32}""");
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("chatcmpl-native", body);
        Assert.Contains("\"content\":\"native\"", body);
        var upstream = Assert.Single(factory.OpenAI.Requests);
        Assert.Equal("/v1/chat/completions", upstream.Uri.AbsolutePath);
        Assert.Equal("Bearer test-openai-key", upstream.Headers["Authorization"]);
        Assert.Contains("\"model\":\"local-cheap\"", upstream.Body);
        var ledger = await factory.Services.GetRequiredService<LocalBudgetService>()
            .ListLedgerAsync(factory.TenantId.ToString(), null, null, CancellationToken.None);
        Assert.Single(ledger);
        Assert.Equal("charge", ledger[0].EntryType);
    }

    [Fact]
    public async Task Anthropic_pipeline_preserves_native_messages_and_headers()
    {
        using var factory = new GatewayPipelineFactory();
        using var client = factory.CreateClient();
        var keyRef = await SetKeyAsync(factory, "anthropic");
        var token = IssueToken(factory, "infer:employee");

        using var request = CreateRequest("/v1/messages", token.Token, keyRef,
            """{"model":"local-cheap","system":"policy","messages":[{"role":"user","content":"hello"}],"max_tokens":32}""");
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("msg-native", body);
        Assert.Contains("\"text\":\"anthropic\"", body);
        var upstream = Assert.Single(factory.Anthropic.Requests);
        Assert.Equal("/v1/messages", upstream.Uri.AbsolutePath);
        Assert.Equal("test-anthropic-key", upstream.Headers["x-api-key"]);
        Assert.Equal("2023-06-01", upstream.Headers["anthropic-version"]);
        Assert.Contains("\"system\":\"policy\"", upstream.Body);
    }

    [Fact]
    public async Task OpenAI_streaming_pipeline_passes_native_sse()
    {
        using var factory = new GatewayPipelineFactory();
        using var client = factory.CreateClient();
        var keyRef = await SetKeyAsync(factory, "openai");
        var token = IssueToken(factory, "infer:employee");

        using var request = CreateRequest("/v1/chat/completions", token.Token, keyRef,
            """{"model":"local-cheap","stream":true,"messages":[{"role":"user","content":"hello"}],"max_tokens":32}""");
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("stream-1", body);
        Assert.Contains("[DONE]", body);
    }

    [Fact]
    public async Task Pipeline_rejects_missing_invalid_or_out_of_scope_agent_tokens()
    {
        using var factory = new GatewayPipelineFactory();
        using var client = factory.CreateClient();
        var keyRef = await SetKeyAsync(factory, "openai");
        var body = """{"model":"local-cheap","messages":[]}""";

        using var missing = CreateRequest("/v1/chat/completions", null, keyRef, body);
        using var missingResponse = await client.SendAsync(missing);
        Assert.Equal(HttpStatusCode.Unauthorized, missingResponse.StatusCode);

        var noInference = IssueToken(factory, "tasks:execute");
        using var scoped = CreateRequest("/v1/chat/completions", noInference.Token, keyRef, body);
        using var scopedResponse = await client.SendAsync(scoped);
        Assert.Equal(HttpStatusCode.Unauthorized, scopedResponse.StatusCode);

        factory.AssignmentRespondsWithMismatchedIdentity = true;
        var token = IssueToken(factory, "infer:employee");
        using var rejected = CreateRequest("/v1/chat/completions", token.Token, keyRef, body);
        using var rejectedResponse = await client.SendAsync(rejected);
        Assert.Equal(HttpStatusCode.Unauthorized, rejectedResponse.StatusCode);
        Assert.Empty(factory.OpenAI.Requests);
    }

    [Fact]
    public async Task OpenAI_pipeline_uses_the_bound_provider_base_url()
    {
        using var factory = new GatewayPipelineFactory();
        using var client = factory.CreateClient();
        var keyRef = await SetKeyAsync(factory, "openai");
        var token = IssueToken(factory, "infer:employee");

        using var request = CreateRequest("/v1/chat/completions", token.Token, keyRef,
            """{"model":"local-cheap","messages":[{"role":"user","content":"hello"}],"max_tokens":32}""");
        request.Headers.Add("X-Regent-Provider-Base-Url", "https://api.deepseek.com/v1");
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var upstream = Assert.Single(factory.OpenAI.Requests);
        Assert.Equal("api.deepseek.com", upstream.Uri.Host);
        Assert.Equal("/v1/chat/completions", upstream.Uri.AbsolutePath);
    }

    [Fact]
    public async Task Tenant_key_endpoint_stores_an_encrypted_key_and_returns_only_its_reference()
    {
        using var factory = new GatewayPipelineFactory();
        using var client = factory.CreateClient();
        var tenant = Guid.NewGuid().ToString();

        using var created = await client.PostAsJsonAsync($"/admin/tenant-keys/{tenant}/openai",
            new { apiKey = "sk-tenant-provider-secret" });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var createdBody = await created.Content.ReadAsStringAsync();
        Assert.DoesNotContain("sk-tenant-provider-secret", createdBody);
        var createdJson = JsonDocument.Parse(createdBody).RootElement;
        var keyRef = createdJson.GetProperty("keyRef").GetString();
        Assert.False(string.IsNullOrWhiteSpace(keyRef));
        Assert.Equal(1, createdJson.GetProperty("version").GetInt32());
        var vault = factory.Services.GetRequiredService<IKeyVault>();
        Assert.Equal("sk-tenant-provider-secret",
            await vault.UnlockAsync(tenant, keyRef!, CancellationToken.None));

        using var rotated = await client.PostAsJsonAsync($"/admin/tenant-keys/{tenant}/openai",
            new { apiKey = "sk-tenant-provider-secret-v2", rotateKeyRef = keyRef });
        Assert.Equal(HttpStatusCode.OK, rotated.StatusCode);
        var rotatedJson = JsonDocument.Parse(await rotated.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(keyRef, rotatedJson.GetProperty("keyRef").GetString());
        Assert.Equal(2, rotatedJson.GetProperty("version").GetInt32());
        Assert.Equal("sk-tenant-provider-secret-v2",
            await vault.UnlockAsync(tenant, keyRef!, CancellationToken.None));

        using var deleted = await client.DeleteAsync($"/admin/tenant-keys/{tenant}/{keyRef}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Null(await vault.UnlockAsync(tenant, keyRef!, CancellationToken.None));
    }

    private static HttpRequestMessage CreateRequest(string path, string? token, string keyRef, string body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path);
        if (!string.IsNullOrWhiteSpace(token))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Add("X-Regent-Key-Ref", keyRef);
        request.Headers.Add("X-Regent-Model", "local-cheap");
        request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        return request;
    }

    private static AgentAssignmentToken IssueToken(GatewayPipelineFactory factory, params string[] scopes) =>
        factory.Services.GetRequiredService<AgentAssignmentTokenService>().Issue(new AgentAssignmentRequest(
            factory.TenantId, factory.EmployeeId, null, "pipeline-test-runner", scopes, factory.Epoch));

    private static async Task<string> SetKeyAsync(GatewayPipelineFactory factory, string provider) =>
        (await factory.Services.GetRequiredService<IKeyVault>().SetAsync(factory.TenantId.ToString(), provider,
            "local-cheap", $"test-{provider}-key", CancellationToken.None)).KeyRef;

    private sealed class GatewayPipelineFactory : WebApplicationFactory<GatewayProgram>
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), $"regent-gateway-pipeline-{Guid.NewGuid():N}");

        public Guid TenantId { get; } = Guid.NewGuid();
        public Guid EmployeeId { get; } = Guid.NewGuid();
        public Guid Epoch { get; } = Guid.NewGuid();
        public bool AssignmentRespondsWithMismatchedIdentity { get; set; }
        public FakeHttpMessageHandler OpenAI { get; }
        public FakeHttpMessageHandler Anthropic { get; }
        public FakeHttpMessageHandler Assignment { get; }

        public GatewayPipelineFactory()
        {
            Directory.CreateDirectory(root);
            OpenAI = new FakeHttpMessageHandler(async (request, cancellationToken) =>
            {
                var body = request.Content is null ? string.Empty
                    : await request.Content.ReadAsStringAsync(cancellationToken);
                if (body.Contains("\"stream\":true", StringComparison.Ordinal))
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(
                            "data: {\"id\":\"stream-1\",\"choices\":[{\"delta\":{\"content\":\"hello\"}}]}\n\ndata: [DONE]\n\n",
                            Encoding.UTF8, "text/event-stream")
                    };
                }
                return FakeHttpMessageHandler.Json(
                    """{"id":"chatcmpl-native","choices":[{"message":{"role":"assistant","content":"native"}}],"usage":{"prompt_tokens":7,"completion_tokens":3}}""");
            });
            Anthropic = new FakeHttpMessageHandler((_, _) => Task.FromResult(FakeHttpMessageHandler.Json(
                """{"id":"msg-native","content":[{"type":"text","text":"anthropic"}],"usage":{"input_tokens":9,"output_tokens":4}}""")));
            Assignment = new FakeHttpMessageHandler((_, _) => Task.FromResult(FakeHttpMessageHandler.Json(JsonSerializer.Serialize(new
            {
                tenantId = TenantId.ToString(),
                employeeId = EmployeeId.ToString(),
                credentialEpoch = (AssignmentRespondsWithMismatchedIdentity ? Guid.NewGuid() : Epoch).ToString()
            }))));
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseContentRoot(FindContentRoot());
            builder.UseEnvironment("Development");
            builder.UseSetting("Observability:Profile", "off");
            builder.UseSetting("Gateway:ProviderMode", "remote");
            builder.UseSetting("Gateway:Providers:OpenAI:BaseUrl", "http://localhost:5099/v1");
            builder.UseSetting("Gateway:Providers:OpenAI:MaxRetries", "0");
            builder.UseSetting("Gateway:Providers:Anthropic:BaseUrl", "http://localhost:5098/v1");
            builder.UseSetting("Gateway:Providers:Anthropic:MaxRetries", "0");
            builder.UseSetting("Gateway:ControlPlaneUrl", "http://localhost:5097");
            builder.UseSetting("Gateway:MeteringToken", "pipeline-test-metering");
            builder.UseSetting("AgentIdentity:KeyPath", Path.Combine(root, "agent.key"));
            builder.UseSetting("Gateway:KeyVault:Provider", "local");
            builder.UseSetting("Gateway:KeyVaultPath", Path.Combine(root, "keyvault.json"));
            builder.UseSetting("Gateway:MasterKeyPath", Path.Combine(root, "master.key"));
            builder.UseSetting("Gateway:UsagePath", Path.Combine(root, "usage.jsonl"));
            builder.UseSetting("Gateway:UsageProjectionPath", Path.Combine(root, "usage-projections.json"));
            builder.UseSetting("Gateway:BudgetPath", Path.Combine(root, "budget.json"));
            builder.UseSetting("Gateway:MonthlyLimit", "1000000");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IHostedService>();
                services.AddHttpClient("openai").ConfigurePrimaryHttpMessageHandler(() => OpenAI);
                services.AddHttpClient("anthropic").ConfigurePrimaryHttpMessageHandler(() => Anthropic);
                services.AddHttpClient("controlplane-assignment").ConfigurePrimaryHttpMessageHandler(() => Assignment);
            });
        }

        protected override void Dispose(bool disposing)
        {
            try { base.Dispose(disposing); }
            finally
            {
                if (disposing && Directory.Exists(root)) Directory.Delete(root, recursive: true);
            }
        }

        private static string FindContentRoot()
        {
            for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            {
                var candidate = Path.Combine(directory.FullName, "src", "RegentAgent.Gateway");
                if (Directory.Exists(candidate)) return candidate;
            }
            throw new InvalidOperationException("Gateway content root could not be located.");
        }
    }
}