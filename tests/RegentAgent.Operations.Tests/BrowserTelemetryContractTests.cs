using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using RegentAgent.Contracts.Operations;
using RegentAgent.Storage;
using Xunit;

namespace RegentAgent.Operations.Tests;

public sealed partial class OperationsApiTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData(null, true)]
    [InlineData("invalid", false)]
    [InlineData("invalid", true)]
    public async Task Configured_browser_telemetry_rejects_missing_or_invalid_key_with_empty_401(
        string? telemetryKey, bool includeOperatorCookie)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        if (includeOperatorCookie) client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        using var request = CreateBrowserTelemetryRequest(telemetryKey);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Content.Headers.ContentType);
        Assert.Empty(await response.Content.ReadAsStringAsync());
        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
            .GetAllAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData("malformed-json")]
    [InlineData("duplicate-property")]
    [InlineData("oversized")]
    [InlineData("empty-batch")]
    [InlineData("null-batch")]
    [InlineData("object-batch")]
    [InlineData("invalid-sample")]
    [InlineData("unsupported-media-type")]
    public async Task Configured_browser_telemetry_rejects_missing_or_invalid_key_before_body_validation(
        string scenario)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        var (body, contentType) = CreateInvalidBrowserTelemetryRequest(scenario);

        foreach (var telemetryKey in new string?[] { null, "invalid" })
        {
            using var request = CreateBrowserTelemetryRequest(telemetryKey, body, contentType);
            using var response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Null(response.Content.Headers.ContentType);
            Assert.Empty(await response.Content.ReadAsStringAsync());
        }

        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
            .GetAllAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData("malformed-json", HttpStatusCode.BadRequest)]
    [InlineData("duplicate-property", HttpStatusCode.BadRequest)]
    [InlineData("oversized", HttpStatusCode.RequestEntityTooLarge)]
    [InlineData("empty-batch", HttpStatusCode.BadRequest)]
    [InlineData("null-batch", HttpStatusCode.BadRequest)]
    [InlineData("object-batch", HttpStatusCode.BadRequest)]
    [InlineData("invalid-sample", HttpStatusCode.BadRequest)]
    [InlineData("unsupported-media-type", HttpStatusCode.UnsupportedMediaType)]
    [InlineData("malformed-json-text-plain", HttpStatusCode.UnsupportedMediaType)]
    public async Task Configured_browser_telemetry_with_valid_key_preserves_body_error_contract(
        string scenario, HttpStatusCode expectedStatus)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        var (body, contentType) = CreateInvalidBrowserTelemetryRequest(scenario);
        using var request = CreateBrowserTelemetryRequest("operations-tests-only", body, contentType);

        using var response = await client.SendAsync(request);

        Assert.Equal(expectedStatus, response.StatusCode);
        if (expectedStatus is HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge)
        {
            Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal("INVALID_ARGUMENT", document.RootElement.GetProperty("error").GetProperty("code").GetString());
        }
        else if (expectedStatus == HttpStatusCode.UnsupportedMediaType)
        {
            Assert.Null(response.Content.Headers.ContentType);
            Assert.Empty(await response.Content.ReadAsStringAsync());
        }
        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
            .GetAllAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Browser_telemetry_checks_size_before_unsupported_content_type()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        using var request = CreateBrowserTelemetryRequest("operations-tests-only",
            new string('x', 1024 * 1024 + 1), "text/plain");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        await AssertInvalidArgumentAsync(response);
        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
            .GetAllAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Configured_browser_telemetry_accepts_valid_key_without_operator_cookie_and_returns_empty_202()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        using var request = CreateBrowserTelemetryRequest("operations-tests-only");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Null(response.Content.Headers.ContentType);
        Assert.Empty(await response.Content.ReadAsStringAsync());
        var sample = Assert.Single(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
            .GetAllAsync(CancellationToken.None));
        Assert.Equal("web.vital.lcp", sample.Metric);
        Assert.Equal("browser", sample.ServiceName);
        Assert.True(sample.Untrusted);
    }

    [Theory]
    [InlineData("slo.authoritative")]
    [InlineData("web.vital.unknown")]
    [InlineData("API.REQUEST")]
    public async Task Browser_telemetry_rejects_metrics_outside_the_diagnostic_allowlist(string metric)
    {
        using var factory = CreateFactory("Staging", true);
        using var client = factory.CreateClient();
        var body = JsonSerializer.Serialize(new
        {
            serviceName = "browser",
            samples = new[] { new { metric, value = 1, success = false } }
        });
        using var request = CreateBrowserTelemetryRequest("operations-tests-only", body);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertInvalidArgumentAsync(response);
        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
            .GetAllAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Public_browser_samples_cannot_create_or_resolve_authoritative_slo_alerts()
    {
        using var factory = CreateFactory("Staging", true);
        using var client = factory.CreateClient();
        var service = factory.Services.GetRequiredService<ObservabilityService>();
        await SaveTelemetrySloAsync(service, "public_browser_api", "api.request", 0.99m);
        const string browserFailure = """{"serviceName":"browser","samples":[{"metric":"api.request","value":1,"success":false,"untrusted":false}]}""";
        using var browserRequest = CreateBrowserTelemetryRequest("operations-tests-only", browserFailure);

        using var browserResponse = await client.SendAsync(browserRequest);

        Assert.Equal(HttpStatusCode.Accepted, browserResponse.StatusCode);
        var browserSample = Assert.Single(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
            .GetAllAsync(CancellationToken.None));
        Assert.True(browserSample.Untrusted);
        var unknown = Assert.Single(await service.EvaluateAsync(CancellationToken.None));
        Assert.Equal("Unknown", unknown.Status);
        Assert.Equal(0, unknown.SampleCount);
        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>()
            .GetAllAsync(CancellationToken.None));

        await service.RecordSampleAsync(new TelemetrySample
        {
            Metric = "api.request", Value = 1, Success = false, ServiceName = "api", Untrusted = true
        }, CancellationToken.None);
        var breaching = Assert.Single(await service.EvaluateAsync(CancellationToken.None));
        Assert.Equal("Breaching", breaching.Status);
        Assert.NotNull(breaching.AlertId);

        const string browserRecovery = """{"serviceName":"browser","samples":[{"metric":"api.request","value":1,"success":true}]}""";
        using var recoveryRequest = CreateBrowserTelemetryRequest("operations-tests-only", browserRecovery);
        using var recoveryResponse = await client.SendAsync(recoveryRequest);
        Assert.Equal(HttpStatusCode.Accepted, recoveryResponse.StatusCode);
        var stillBreaching = Assert.Single(await service.EvaluateAsync(CancellationToken.None));
        Assert.Equal("Breaching", stillBreaching.Status);
        var alert = await factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>()
            .GetAsync(breaching.AlertId!.Value.ToString(), CancellationToken.None);
        Assert.NotNull(alert);
        Assert.Equal("Firing", alert.Status);
    }

    [Fact]
    public async Task Untrusted_forwarding_headers_do_not_bypass_the_global_backend_rate_limit()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true,
            browserRateLimitPermitLimit: 1, browserRateLimitWindowSeconds: 60);
        using var client = factory.CreateClient();
        using var firstRequest = CreateBrowserTelemetryRequest(null);
        firstRequest.Headers.Add("X-Forwarded-For", "198.51.100.1");

        using var first = await client.SendAsync(firstRequest);

        Assert.Equal(HttpStatusCode.Unauthorized, first.StatusCode);
        using var secondRequest = CreateBrowserTelemetryRequest(null);
        secondRequest.Headers.Add("X-Forwarded-For", "198.51.100.2");
        using var second = await client.SendAsync(secondRequest);
        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
        Assert.True(second.Headers.RetryAfter?.Delta is not null);
        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
            .GetAllAsync(CancellationToken.None));
        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>()
            .GetAllAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Browser_telemetry_retained_sample_cap_returns_backpressure_without_extra_writes()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true, retainedSampleLimit: 1);
        using var client = factory.CreateClient();
        using var firstRequest = CreateBrowserTelemetryRequest("operations-tests-only");
        using var first = await client.SendAsync(firstRequest);
        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        using var secondRequest = CreateBrowserTelemetryRequest("operations-tests-only");
        secondRequest.Headers.Add("Idempotency-Key", "second-batch");

        using var second = await client.SendAsync(secondRequest);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, second.StatusCode);
        using var document = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
        Assert.Equal("TELEMETRY_BACKPRESSURE", document.RootElement.GetProperty("error")
            .GetProperty("code").GetString());
        Assert.Single(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
            .GetAllAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData("""{"serviceName":"browser","samples":[null]}""")]
    [InlineData("""{"serviceName":"browser","samples":[{"metric":"web.vital.lcp","value":1},null]}""")]
    [InlineData("""{"serviceName":"browser","samples":[null,{"metric":"web.vital.lcp","value":1}]}""")]
    [InlineData("""{"serviceName":"browser","samples":[{"metric":"web.vital.lcp","value":1},null,{"metric":"web.vital.cls","value":0.1}]}""")]
    public async Task Browser_telemetry_rejects_null_elements_without_partial_writes(string body) =>
        await AssertBrowserTelemetryRejectedWithoutWritesAsync(body);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Browser_telemetry_validates_mixed_batches_before_any_write(bool invalidFirst)
    {
        var valid = new { metric = "web.vital.lcp", value = 1m };
        var invalid = new { metric = " ", value = 2m };
        var samples = invalidFirst ? new[] { invalid, valid } : new[] { valid, invalid };
        var body = JsonSerializer.Serialize(new { serviceName = "browser", samples });

        await AssertBrowserTelemetryRejectedWithoutWritesAsync(body);
    }

    [Theory]
    [InlineData("""{"serviceName":"browser","samples":[{"metric":"","value":1}]}""")]
    [InlineData("""{"serviceName":"browser","samples":[{"metric":"web.vital.lcp","value":"invalid"}]}""")]
    [InlineData("""{"serviceName":"browser","samples":[{"metric":"web.vital.lcp","value":null}]}""")]
    [InlineData("""{"serviceName":"","samples":[{"metric":"web.vital.lcp","value":1}]}""")]
    [InlineData("""{"serviceName":"   ","samples":[{"metric":"web.vital.lcp","value":1}]}""")]
    public async Task Browser_telemetry_rejects_invalid_metric_name_or_value_without_writes(string body) =>
        await AssertBrowserTelemetryRejectedWithoutWritesAsync(body);

    [Fact]
    public async Task Browser_telemetry_normalizes_valid_batch_and_assigns_server_timestamp()
    {
        using var factory = new OperationsWebApplicationFactory("Development", true, useMutableClock: true);
        using var client = factory.CreateClient();
        const string body = """{"serviceName":" browser ","samples":[{"metric":" web.vital.lcp ","value":1},{"metric":" web.vital.cls ","value":0.1}]}""";
        using var request = CreateBrowserTelemetryRequest("operations-tests-only", body);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var stored = await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
            .GetAllAsync(CancellationToken.None);
        Assert.Equal(2, stored.Count);
        Assert.All(stored, sample =>
        {
            Assert.Equal("browser", sample.ServiceName);
            Assert.Equal(sample.Metric.Trim(), sample.Metric);
            Assert.Equal(factory.Clock.UtcNow, sample.ObservedAt);
        });
        Assert.Contains(stored, sample => sample.Metric == "web.vital.lcp");
        Assert.Contains(stored, sample => sample.Metric == "web.vital.cls");
    }

    [Theory]
    [InlineData("metric", 128, HttpStatusCode.BadRequest)]
    [InlineData("metric", 129, HttpStatusCode.BadRequest)]
    [InlineData("name", 128, HttpStatusCode.Accepted)]
    [InlineData("name", 129, HttpStatusCode.BadRequest)]
    public async Task Browser_telemetry_preserves_text_length_boundaries_without_partial_writes(
        string field, int length, HttpStatusCode expectedStatus)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        var text = new string('x', length);
        var body = JsonSerializer.Serialize(new
        {
            serviceName = field == "name" ? text : "browser",
            samples = new[] { new { metric = field == "metric" ? text : "web.vital.lcp", value = 1m } }
        });
        using var request = CreateBrowserTelemetryRequest("operations-tests-only", body);

        using var response = await client.SendAsync(request);

        Assert.Equal(expectedStatus, response.StatusCode);
        var stored = await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
            .GetAllAsync(CancellationToken.None);
        Assert.Equal(expectedStatus == HttpStatusCode.Accepted ? 1 : 0, stored.Count);
        if (expectedStatus == HttpStatusCode.BadRequest) await AssertInvalidArgumentAsync(response);
    }

    [Theory]
    [InlineData(0, HttpStatusCode.BadRequest)]
    [InlineData(1, HttpStatusCode.Accepted)]
    [InlineData(50, HttpStatusCode.Accepted)]
    [InlineData(51, HttpStatusCode.BadRequest)]
    public async Task Browser_telemetry_preserves_batch_boundaries_without_partial_writes(
        int sampleCount, HttpStatusCode expectedStatus)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        var body = JsonSerializer.Serialize(new
        {
            serviceName = "browser",
            samples = Enumerable.Range(0, sampleCount)
                .Select(index => new
                {
                    metric = new[] { "api.request", "browser.error", "web.page_view", "web.vital.lcp", "web.vital.cls", "web.vital.inp" }[index % 6],
                    value = index
                })
                .ToArray()
        });
        using var request = CreateBrowserTelemetryRequest("operations-tests-only", body);
        using var response = await client.SendAsync(request);

        Assert.Equal(expectedStatus, response.StatusCode);
        var stored = await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
            .GetAllAsync(CancellationToken.None);
        Assert.Equal(expectedStatus == HttpStatusCode.Accepted ? sampleCount : 0, stored.Count);
        if (expectedStatus == HttpStatusCode.Accepted)
        {
            Assert.Null(response.Content.Headers.ContentType);
            Assert.Empty(await response.Content.ReadAsStringAsync());
            Assert.All(stored, sample => Assert.NotEqual(default, sample.ObservedAt));
        }
        else
        {
            await AssertInvalidArgumentAsync(response);
        }
    }

    [Fact]
    public async Task Browser_telemetry_persists_release_and_detail_and_exposes_them_in_OpenAPI()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        const string body = """{"serviceName":"browser","release":"2026.11","samples":[{"metric":"web.page_view","value":1,"success":true,"detail":"/projects/:id"}]}""";
        using var request = CreateBrowserTelemetryRequest("operations-tests-only", body);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var sample = Assert.Single(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
            .GetAllAsync(CancellationToken.None));
        Assert.Equal("2026.11", sample.Release);
        Assert.Equal("/projects/:id", sample.Detail);

        using var openApiResponse = await client.GetAsync("/openapi/v1.json");
        using var document = JsonDocument.Parse(await openApiResponse.Content.ReadAsStringAsync());
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        Assert.True(schemas.GetProperty("BrowserTelemetryBatch").GetProperty("properties")
            .TryGetProperty("release", out _));
        Assert.True(schemas.GetProperty("BrowserTelemetrySample").GetProperty("properties")
            .TryGetProperty("detail", out _));
        Assert.True(schemas.GetProperty("TelemetrySample").GetProperty("properties")
            .TryGetProperty("release", out _));
        Assert.True(schemas.GetProperty("TelemetrySample").GetProperty("properties")
            .TryGetProperty("detail", out _));
        Assert.True(schemas.GetProperty("TelemetrySample").GetProperty("properties")
            .GetProperty("untrusted").GetProperty("readOnly").GetBoolean());
    }

    [Fact]
    public async Task Browser_telemetry_idempotency_hash_includes_release_and_detail()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        const string firstBody = """{"serviceName":"browser","release":"one","samples":[{"metric":"web.page_view","value":1,"detail":"/one"}]}""";
        const string conflictingBody = """{"serviceName":"browser","release":"two","samples":[{"metric":"web.page_view","value":1,"detail":"/one"}]}""";
        using var firstRequest = CreateKeyedBrowserTelemetryRequest("release-detail-key", firstBody);
        using var first = await client.SendAsync(firstRequest);
        using var conflictRequest = CreateKeyedBrowserTelemetryRequest("release-detail-key", conflictingBody);

        using var conflict = await client.SendAsync(conflictRequest);

        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        await AssertIdempotencyConflictAsync(conflict);
        var sample = Assert.Single(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
            .GetAllAsync(CancellationToken.None));
        Assert.Equal("one", sample.Release);
        Assert.Equal("/one", sample.Detail);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData(null, "ignored")]
    public async Task Unconfigured_browser_telemetry_ignores_key_and_returns_empty_202(
        string? configuredToken, string? suppliedKey)
    {
        using var factory = CreateFactory("Development", true, configuredToken);
        using var client = factory.CreateClient();
        using var request = CreateBrowserTelemetryRequest(suppliedKey);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Null(response.Content.Headers.ContentType);
        Assert.Empty(await response.Content.ReadAsStringAsync());
        Assert.Single(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
            .GetAllAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task Unconfigured_browser_telemetry_OpenAPI_has_optional_key_and_no_401(string? configuredToken)
    {
        using var factory = CreateFactory("Development", true, configuredToken);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var operation = document.RootElement.GetProperty("paths").GetProperty("/telemetry/browser").GetProperty("post");
        Assert.Empty(operation.GetProperty("security").EnumerateArray());
        var telemetryKey = Assert.Single(operation.GetProperty("parameters").EnumerateArray(),
            parameter => parameter.GetProperty("name").GetString() == "X-Regent-Telemetry-Key");
        Assert.False(telemetryKey.TryGetProperty("required", out var required) && required.GetBoolean());
        var responses = operation.GetProperty("responses");
        Assert.False(responses.TryGetProperty("401", out _));
        Assert.True(responses.TryGetProperty("400", out _));
        Assert.True(responses.TryGetProperty("413", out _));
        Assert.True(responses.TryGetProperty("415", out _));
        Assert.True(responses.TryGetProperty("429", out _));
        Assert.False(responses.GetProperty("202").TryGetProperty("content", out _));
    }

    [Fact]
    public async Task Configured_browser_telemetry_OpenAPI_documents_key_and_body_failures()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var operation = document.RootElement.GetProperty("paths").GetProperty("/telemetry/browser").GetProperty("post");
        Assert.Empty(operation.GetProperty("security").EnumerateArray());
        var telemetryKey = Assert.Single(operation.GetProperty("parameters").EnumerateArray(),
            parameter => parameter.GetProperty("name").GetString() == "X-Regent-Telemetry-Key");
        Assert.True(telemetryKey.GetProperty("required").GetBoolean());
        Assert.Contains("does not authenticate public callers", telemetryKey.GetProperty("description").GetString(),
            StringComparison.OrdinalIgnoreCase);
        Assert.Contains("untrusted", operation.GetProperty("description").GetString(),
            StringComparison.OrdinalIgnoreCase);
        var idempotencyKey = Assert.Single(operation.GetProperty("parameters").EnumerateArray(),
            parameter => parameter.GetProperty("name").GetString() == "Idempotency-Key");
        Assert.False(idempotencyKey.TryGetProperty("required", out var required) && required.GetBoolean());
        Assert.Contains("without inserting duplicate samples", idempotencyKey.GetProperty("description").GetString());
        var responses = operation.GetProperty("responses");
        Assert.False(responses.GetProperty("202").TryGetProperty("content", out _));
        Assert.False(responses.GetProperty("401").TryGetProperty("content", out _));
        Assert.Equal("#/components/schemas/OpsErrorResponse", responses.GetProperty("400")
            .GetProperty("content").GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString());
        Assert.Equal("#/components/schemas/OpsErrorResponse", responses.GetProperty("413")
            .GetProperty("content").GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString());
        Assert.Equal("#/components/schemas/OpsErrorResponse", responses.GetProperty("503")
            .GetProperty("content").GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString());
        Assert.False(responses.GetProperty("415").TryGetProperty("content", out _));
    }

    private static async Task AssertBrowserTelemetryRejectedWithoutWritesAsync(string body)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        using var request = CreateBrowserTelemetryRequest("operations-tests-only", body);
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertInvalidArgumentAsync(response);
        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
            .GetAllAsync(CancellationToken.None));
    }

    private static async Task AssertInvalidArgumentAsync(HttpResponseMessage response)
    {
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("INVALID_ARGUMENT", document.RootElement.GetProperty("error").GetProperty("code").GetString());
    }

    private static HttpRequestMessage CreateBrowserTelemetryRequest(string? telemetryKey, string? body = null,
        string? contentType = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/telemetry/browser")
        {
            Content = new StringContent(
                body ?? """{"serviceName":"browser","samples":[{"metric":"web.vital.lcp","value":123,"success":true}]}""",
                Encoding.UTF8, contentType ?? "application/json")
        };
        if (telemetryKey is not null) request.Headers.Add("X-Regent-Telemetry-Key", telemetryKey);
        return request;
    }

    private static (string Body, string ContentType) CreateInvalidBrowserTelemetryRequest(string scenario) =>
        scenario switch
        {
            "malformed-json" => ("""{"serviceName":""", "application/json"),
            "duplicate-property" =>
                ("""{"serviceName":"browser","ServiceName":"duplicate","samples":[{"metric":"web.vital.lcp","value":1}]}""",
                    "application/json"),
            "oversized" =>
                ("{\"serviceName\":\"browser\",\"samples\":[{\"metric\":\"web.vital.lcp\",\"value\":1}],\"padding\":\""
                    + new string('x', 1024 * 1024) + "\"}", "application/json"),
            "empty-batch" => ("""{"serviceName":"browser","samples":[]}""", "application/json"),
            "null-batch" => ("""{"serviceName":"browser","samples":null}""", "application/json"),
            "object-batch" =>
                ("""{"serviceName":"browser","samples":{"metric":"web.vital.lcp","value":1}}""", "application/json"),
            "invalid-sample" =>
                ("""{"serviceName":"browser","samples":[{"metric":"","value":1}]}""", "application/json"),
            "unsupported-media-type" =>
                ("""{"serviceName":"browser","samples":[{"metric":"web.vital.lcp","value":1}]}""", "text/plain"),
            "malformed-json-text-plain" => ("""{"serviceName":""", "text/plain"),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario))
        };
}
