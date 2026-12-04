using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging;
using RegentAgent.Contracts.Operations;
using RegentAgent.Operations;
using RegentAgent.Storage;
using Xunit;

namespace RegentAgent.Operations.Tests;

public sealed partial class OperationsApiTests
{
    [Fact]
    public async Task Request_id_is_shared_by_response_header_and_error_payload()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        const string requestId = "error-request-123";
        using var request = new HttpRequestMessage(HttpMethod.Post, "/ops/incidents")
        {
            Content = new StringContent(
                """{"title":"Incident","message":"Internal detail","public_impact":" ","severity":"SEV3","commander":"SRE","owner":"Ops"}""",
                Encoding.UTF8, "application/json")
        };
        request.Headers.Add("Idempotency-Key", "request-id-error");
        request.Headers.Add("X-Request-Id", requestId);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(requestId, response.Headers.GetValues("X-Request-Id").Single());
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(requestId, document.RootElement.GetProperty("request_id").GetString());
        Assert.Equal("INVALID_ARGUMENT", document.RootElement.GetProperty("error").GetProperty("code").GetString());
    }

    [Fact]
    public async Task Public_status_remains_anonymous_and_never_emits_credentialed_cors_headers()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        using var request = new HttpRequestMessage(HttpMethod.Get, "/public-status");
        request.Headers.Add("Origin", "http://localhost:4173");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
        Assert.False(response.Headers.Contains("Access-Control-Allow-Credentials"));
        Assert.False(response.Headers.Contains("Access-Control-Expose-Headers"));
    }

    [Fact]
    public async Task Anonymous_response_receives_generated_request_id_when_incoming_value_is_invalid()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/public-status");
        request.Headers.TryAddWithoutValidation("X-Request-Id", "bad request id");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var requestId = response.Headers.GetValues("X-Request-Id").Single();
        Assert.Matches("^[0-9a-f]{32}$", requestId);
    }

    [Theory]
    [InlineData("POST", "/ops/incidents", """{"title":"one","Title":"two","message":"internal","public_impact":"public","severity":"SEV3","commander":"SRE","owner":"Ops"}""")]
    [InlineData("PUT", "/ops/backup-profile", """{"profile":{"id":"default","ID":"duplicate"},"expectedVersion":1,"reason":"duplicate test"}""")]
    public async Task Duplicate_json_properties_are_rejected_before_idempotency_dispatch(string method, string path,
        string json)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        using var request = new HttpRequestMessage(new HttpMethod(method), path)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        request.Headers.Add("Idempotency-Key", "duplicate-json-key");
        request.Headers.Add("If-Match", "\"1\"");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("INVALID_ARGUMENT", document.RootElement.GetProperty("error").GetProperty("code").GetString());
        Assert.Contains("duplicate property", document.RootElement.GetProperty("error").GetProperty("message").GetString());
        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<OpsIdempotencyRecord>>()
            .GetAllAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Duplicate_json_properties_inside_arrays_are_rejected_recursively()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/telemetry/browser")
        {
            Content = new StringContent(
                """{"serviceName":"browser","samples":[{"metric":"web.vital.lcp","Metric":"duplicate","value":1}]}""",
                Encoding.UTF8, "application/json")
        };
        request.Headers.Add("X-Regent-Telemetry-Key", "operations-tests-only");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Contains("duplicate property", document.RootElement.GetProperty("error").GetProperty("message").GetString());
    }

    [Fact]
    public async Task Incident_create_redacts_public_impact_markers_and_never_publishes_internal_message()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        const string marker = "token-internal-marker";
        const string body = """{"title":"Incident","message":"Internal tenant-internal-marker token-internal-marker","public_impact":"Customers affected; token-internal-marker","severity":"SEV3","commander":"SRE","owner":"Ops"}""";

        using var created = await SendWriteAsync(client, "POST", "/ops/incidents", body);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var createdJson = await created.Content.ReadAsStringAsync();
        Assert.Contains(marker, createdJson, StringComparison.Ordinal);
        Assert.DoesNotContain(marker, JsonDocument.Parse(createdJson).RootElement.GetProperty("public_impact").GetString(),
            StringComparison.Ordinal);

        using var publicStatus = await client.GetAsync("/public-status");
        var publicJson = await publicStatus.Content.ReadAsStringAsync();
        Assert.DoesNotContain(marker, publicJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("tenant-internal-marker", publicJson, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Malformed_backup_profile_json_returns_ops_bad_request_contract()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        const string requestId = "malformed-backup-json";
        using var request = new HttpRequestMessage(HttpMethod.Put, "/ops/backup-profile")
        {
            Content = new StringContent("{\"profile\":", Encoding.UTF8, "application/json")
        };
        request.Headers.Add("Idempotency-Key", "malformed-backup-json");
        request.Headers.Add("If-Match", "\"1\"");
        request.Headers.Add("X-Request-Id", requestId);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertOpsErrorResponseAsync(response, requestId, "INVALID_ARGUMENT");
        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<OpsIdempotencyRecord>>()
            .GetAllAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Malformed_backup_job_limit_returns_ops_bad_request_contract()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        const string requestId = "malformed-backup-limit";
        using var request = new HttpRequestMessage(HttpMethod.Get, "/ops/backup-jobs?limit=abc");
        request.Headers.Add("X-Request-Id", requestId);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertOpsErrorResponseAsync(response, requestId, "INVALID_ARGUMENT");
    }

    [Fact]
    public async Task Anonymous_backup_profile_request_returns_ops_unauthorized_contract()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        const string requestId = "anonymous-backup-profile";
        const string profile = """{"profile":{"id":"default","deploymentId":"local","enabled":false,"components":"none","retentionDays":0},"expectedVersion":1,"reason":"Anonymous request"}""";

        using var response = await SendWriteAsync(client, "PUT", "/ops/backup-profile", profile,
            new Dictionary<string, string> { ["If-Match"] = "\"1\"", ["X-Request-Id"] = requestId });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        await AssertOpsErrorResponseAsync(response, requestId, "UNAUTHENTICATED");
    }

    [Fact]
    public async Task Forbidden_backup_profile_request_returns_ops_forbidden_contract()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "Ops Viewer"));
        const string requestId = "forbidden-backup-profile";
        const string profile = """{"profile":{"id":"default","deploymentId":"local","enabled":false,"components":"none","retentionDays":0},"expectedVersion":1,"reason":"Forbidden request"}""";

        using var response = await SendWriteAsync(client, "PUT", "/ops/backup-profile", profile,
            new Dictionary<string, string> { ["If-Match"] = "\"1\"", ["X-Request-Id"] = requestId });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await AssertOpsErrorResponseAsync(response, requestId, "FORBIDDEN");
    }

    [Fact]
    public async Task Operator_session_without_identifier_returns_ops_forbidden_contract()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE", operatorId: null));
        const string requestId = "forbidden-operator-session";
        using var request = new HttpRequestMessage(HttpMethod.Get, "/ops/auth/me");
        request.Headers.Add("X-Request-Id", requestId);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await AssertOpsErrorResponseAsync(response, requestId, "FORBIDDEN");
    }

    [Fact]
    public async Task Invalid_backup_profile_save_returns_ops_unprocessable_entity_contract()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        const string requestId = "invalid-backup-profile";
        const string profile = """{"profile":{"id":"default","deploymentId":"local","enabled":true,"components":"none","retentionDays":35},"expectedVersion":1,"reason":"Invalid profile"}""";

        using var response = await SendWriteAsync(client, "PUT", "/ops/backup-profile", profile,
            new Dictionary<string, string> { ["If-Match"] = "\"1\"", ["X-Request-Id"] = requestId });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        await AssertOpsErrorResponseAsync(response, requestId, "ENABLED_WITHOUT_COMPONENTS");
    }

    [Fact]
    public async Task Deterministic_backup_validation_failure_is_retryable_with_same_idempotency_key()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        const string key = "backup-validation-retry";
        const string invalidProfile = """{"profile":{"id":"default","deploymentId":"local","enabled":true,"components":"none","retentionDays":35},"expectedVersion":1,"reason":"Invalid profile"}""";
        var headers = new Dictionary<string, string>
        {
            ["Idempotency-Key"] = key,
            ["If-Match"] = "\"1\""
        };

        using var first = await SendWriteAsync(client, "PUT", "/ops/backup-profile", invalidProfile, headers);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, first.StatusCode);
        using var firstDocument = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        Assert.Equal("ENABLED_WITHOUT_COMPONENTS", firstDocument.RootElement.GetProperty("error").GetProperty("code").GetString());
        var reservation = Assert.Single(await factory.Services.GetRequiredService<JsonDocumentStore<OpsIdempotencyRecord>>()
            .GetAllAsync(CancellationToken.None));
        Assert.Equal(OpsIdempotencyState.Failed, reservation.State);

        using var retry = await SendWriteAsync(client, "PUT", "/ops/backup-profile", invalidProfile, headers);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, retry.StatusCode);
        Assert.False(retry.Headers.Contains("Idempotency-Replayed"));
        using var retryDocument = JsonDocument.Parse(await retry.Content.ReadAsStringAsync());
        Assert.Equal("ENABLED_WITHOUT_COMPONENTS", retryDocument.RootElement.GetProperty("error").GetProperty("code").GetString());

        using var conflict = await SendWriteAsync(client, "PUT", "/ops/backup-profile",
            invalidProfile.Replace("\"retentionDays\":35", "\"retentionDays\":36", StringComparison.Ordinal), headers);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        using var conflictDocument = JsonDocument.Parse(await conflict.Content.ReadAsStringAsync());
        Assert.Equal("IDEMPOTENCY_CONFLICT", conflictDocument.RootElement.GetProperty("error").GetProperty("code").GetString());
        Assert.Equal(1, (await factory.Services.GetRequiredService<JsonDocumentStore<BackupProfileRecord>>()
            .GetAsync("default", CancellationToken.None))!.Version);
    }

    [Fact]
    public async Task Declared_backup_error_responses_match_runtime_ops_error_payloads()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        using var openApiResponse = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, openApiResponse.StatusCode);
        using var document = JsonDocument.Parse(await openApiResponse.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");
        const string validProfile = """{"profile":{"id":"default","deploymentId":"local","enabled":false,"components":"none","retentionDays":0},"expectedVersion":1,"reason":"Contract test"}""";
        const string invalidProfile = """{"profile":{"id":"default","deploymentId":"local","enabled":true,"components":"none","retentionDays":35},"expectedVersion":1,"reason":"Contract test"}""";
        const string validationProfile = """{"id":"default","deploymentId":"local","enabled":false,"components":"none","retentionDays":0}""";
        var scenarios = new[]
        {
            new { Method = HttpMethod.Put, Path = "/ops/backup-profile", Json = (string?)"{\"profile\":", Role = (string?)"SRE", Status = HttpStatusCode.BadRequest, Code = "INVALID_ARGUMENT", IfMatch = true },
            new { Method = HttpMethod.Put, Path = "/ops/backup-profile", Json = (string?)validProfile, Role = (string?)null, Status = HttpStatusCode.Unauthorized, Code = "UNAUTHENTICATED", IfMatch = true },
            new { Method = HttpMethod.Put, Path = "/ops/backup-profile", Json = (string?)validProfile, Role = (string?)"Ops Viewer", Status = HttpStatusCode.Forbidden, Code = "FORBIDDEN", IfMatch = true },
            new { Method = HttpMethod.Put, Path = "/ops/backup-profile", Json = (string?)invalidProfile, Role = (string?)"SRE", Status = HttpStatusCode.UnprocessableEntity, Code = "ENABLED_WITHOUT_COMPONENTS", IfMatch = true },
            new { Method = HttpMethod.Get, Path = "/ops/backup-jobs?limit=abc", Json = (string?)null, Role = (string?)"SRE", Status = HttpStatusCode.BadRequest, Code = "INVALID_ARGUMENT", IfMatch = false },
            new { Method = HttpMethod.Get, Path = "/ops/backup-jobs", Json = (string?)null, Role = (string?)null, Status = HttpStatusCode.Unauthorized, Code = "UNAUTHENTICATED", IfMatch = false },
            new { Method = HttpMethod.Get, Path = "/ops/backup-jobs", Json = (string?)null, Role = (string?)"Owner", Status = HttpStatusCode.Forbidden, Code = "FORBIDDEN", IfMatch = false },
            new { Method = HttpMethod.Post, Path = "/ops/backup-profile/validate", Json = (string?)"{\"id\":", Role = (string?)"SRE", Status = HttpStatusCode.BadRequest, Code = "INVALID_ARGUMENT", IfMatch = false },
            new { Method = HttpMethod.Post, Path = "/ops/backup-profile/validate", Json = (string?)validationProfile, Role = (string?)null, Status = HttpStatusCode.Unauthorized, Code = "UNAUTHENTICATED", IfMatch = false },
            new { Method = HttpMethod.Post, Path = "/ops/backup-profile/validate", Json = (string?)validationProfile, Role = (string?)"Ops Viewer", Status = HttpStatusCode.Forbidden, Code = "FORBIDDEN", IfMatch = false },
            new { Method = HttpMethod.Get, Path = "/ops/backups", Json = (string?)null, Role = (string?)null, Status = HttpStatusCode.Unauthorized, Code = "UNAUTHENTICATED", IfMatch = false },
            new { Method = HttpMethod.Get, Path = "/ops/backups", Json = (string?)null, Role = (string?)"Owner", Status = HttpStatusCode.Forbidden, Code = "FORBIDDEN", IfMatch = false }
        };

        foreach (var scenario in scenarios)
        {
            var operation = paths.GetProperty(scenario.Path.Split('?', 2)[0])
                .GetProperty(scenario.Method.Method.ToLowerInvariant());
            var statusCode = ((int)scenario.Status).ToString();
            Assert.True(operation.GetProperty("responses").TryGetProperty(statusCode, out var declaredError));
            Assert.Equal("#/components/schemas/OpsErrorResponse", declaredError.GetProperty("content")
                .GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString());

            using var requestClient = factory.CreateClient();
            if (scenario.Role is not null)
                requestClient.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, scenario.Role));
            var requestId = $"backup-contract-{Guid.NewGuid():N}";
            using var request = new HttpRequestMessage(scenario.Method, scenario.Path);
            if (scenario.Json is not null)
                request.Content = new StringContent(scenario.Json, Encoding.UTF8, "application/json");
            if (scenario.Method == HttpMethod.Put)
                request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
            if (scenario.IfMatch) request.Headers.Add("If-Match", "\"1\"");
            request.Headers.Add("X-Request-Id", requestId);

            using var runtimeResponse = await requestClient.SendAsync(request);
            Assert.Equal(scenario.Status, runtimeResponse.StatusCode);
            await AssertOpsErrorResponseAsync(runtimeResponse, requestId, scenario.Code);
        }

        using var publicClient = factory.CreateClient();
        using var publicResponse = await publicClient.GetAsync("/public-status");
        Assert.Equal(HttpStatusCode.OK, publicResponse.StatusCode);
        using var publicDocument = JsonDocument.Parse(await publicResponse.Content.ReadAsStringAsync());
        Assert.False(publicDocument.RootElement.TryGetProperty("error", out _));
    }

    [Fact]
    public async Task OpenAPI_declares_complete_backup_validation_and_ops_error_responses()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");

        foreach (var path in paths.EnumerateObject().Where(path => path.Name.StartsWith("/ops", StringComparison.Ordinal)))
        {
            foreach (var method in new[] { "get", "post", "put", "patch", "delete" })
            {
                if (!path.Value.TryGetProperty(method, out var operation)) continue;
                var responses = operation.GetProperty("responses");
                foreach (var status in new[] { "401", "403" })
                    Assert.True(responses.TryGetProperty(status, out _), $"{method} {path.Name} lacks {status}.");
                foreach (var status in new[] { "400", "401", "403", "422" })
                {
                    if (!responses.TryGetProperty(status, out var errorResponse)) continue;
                    Assert.Equal("#/components/schemas/OpsErrorResponse", errorResponse.GetProperty("content")
                        .GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString());
                }
            }
        }

        var validate = paths.GetProperty("/ops/backup-profile/validate").GetProperty("post");
        Assert.Equal("#/components/schemas/BackupProfileValidationResult", validate.GetProperty("responses")
            .GetProperty("200").GetProperty("content").GetProperty("application/json").GetProperty("schema")
            .GetProperty("$ref").GetString());
        foreach (var status in new[] { "400", "401", "403" })
            Assert.True(validate.GetProperty("responses").TryGetProperty(status, out _));
    }

    [Fact]
    public async Task OpenAPI_declares_backup_success_schemas_and_profile_bounds()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");
        var successContracts = new[]
        {
            (Path: "/ops/backups", Method: "get", Schema: "BackupProfileRecord", IsArray: true),
            (Path: "/ops/backup-profile", Method: "put", Schema: "BackupProfileRecord", IsArray: false),
            (Path: "/ops/backup-coverage/{profileId}", Method: "get", Schema: "BackupCoverageDto", IsArray: false),
            (Path: "/ops/backups/run", Method: "post", Schema: "BackupJobRecord", IsArray: true),
            (Path: "/ops/restores", Method: "post", Schema: "RestoreJobRecord", IsArray: false),
            (Path: "/ops/restores/{id}/approve", Method: "post", Schema: "RestoreJobRecord", IsArray: false)
        };

        foreach (var contract in successContracts)
        {
            var schema = paths.GetProperty(contract.Path).GetProperty(contract.Method).GetProperty("responses")
                .GetProperty("200").GetProperty("content").GetProperty("application/json").GetProperty("schema");
            if (contract.IsArray)
            {
                Assert.Equal("array", schema.GetProperty("type").GetString());
                schema = schema.GetProperty("items");
            }
            Assert.Equal($"#/components/schemas/{contract.Schema}", schema.GetProperty("$ref").GetString());
        }

        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        Assert.True(schemas.TryGetProperty("BackupCoverageDto", out _));
        var profileProperties = schemas.GetProperty("BackupProfileRecord").GetProperty("properties");
        foreach (var identity in new[] { "id", "deploymentId" })
        {
            Assert.Equal(1, profileProperties.GetProperty(identity).GetProperty("minLength").GetInt32());
            Assert.Equal(200, profileProperties.GetProperty(identity).GetProperty("maxLength").GetInt32());
        }
        var retention = profileProperties.GetProperty("retentionDays");
        Assert.Equal(0M, retention.GetProperty("minimum").GetDecimal());
        Assert.Equal(3650M, retention.GetProperty("maximum").GetDecimal());
        var reason = schemas.GetProperty("BackupProfileUpdateRequest").GetProperty("properties").GetProperty("reason");
        Assert.Equal(1, reason.GetProperty("minLength").GetInt32());
        Assert.Equal(500, reason.GetProperty("maxLength").GetInt32());
    }

    [Fact]
    public async Task Expected_ops_request_failures_are_not_logged_as_unhandled_exceptions()
    {
        var logs = new RecordingLoggerProvider();
        using var factory = CreateFactory("Development", true).WithWebHostBuilder(builder =>
            builder.ConfigureLogging(logging => logging.AddProvider(logs)));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));

        using var validation = await SendWriteAsync(client, "PUT", "/ops/backup-profile",
            """{"profile":{"id":"default","deploymentId":"local","enabled":true,"components":"none","retentionDays":35},"expectedVersion":1,"reason":"Invalid profile"}""",
            new Dictionary<string, string> { ["If-Match"] = "\"1\"" });
        using var malformed = await SendWriteAsync(client, "PUT", "/ops/backup-profile", "{\"profile\":",
            new Dictionary<string, string> { ["If-Match"] = "\"1\"" });
        using var typeMismatch = await SendWriteAsync(client, "PUT", "/ops/backup-profile",
            """{"profile":42,"expectedVersion":1,"reason":"Wrong JSON shape"}""",
            new Dictionary<string, string> { ["If-Match"] = "\"1\"" });
        using var binding = await client.GetAsync("/ops/backup-jobs?limit=abc");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, validation.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, typeMismatch.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, binding.StatusCode);
        Assert.Empty(logs.Entries);
    }

    [Fact]
    public async Task Ops_cors_allows_only_the_configured_console_origin_with_credentials()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        using var request = new HttpRequestMessage(HttpMethod.Get, "/ops/auth/me");
        request.Headers.Add("Origin", "http://localhost:4173");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("http://localhost:4173", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Equal("true", response.Headers.GetValues("Access-Control-Allow-Credentials").Single());
        Assert.Contains("X-Request-Id", response.Headers.GetValues("Access-Control-Expose-Headers")
            .SelectMany(value => value.Split(',')).Select(value => value.Trim()));
    }

    [Theory]
    [InlineData("http://localhost:5173")]
    [InlineData("http://localhost:4173.evil.test")]
    [InlineData("https://localhost:4173")]
    [InlineData("http://localhost:4174")]
    [InlineData("null")]
    public async Task Ops_rejects_tenant_lookalike_scheme_port_and_null_origins(string origin)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        using var request = new HttpRequestMessage(HttpMethod.Get, "/ops/auth/me");
        request.Headers.Add("Origin", origin);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
        Assert.False(response.Headers.Contains("Access-Control-Allow-Credentials"));
    }

    [Fact]
    public async Task Ops_preflight_allows_only_configured_methods_and_headers()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/ops/incidents");
        request.Headers.Add("Origin", "http://localhost:4173");
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "content-type,idempotency-key");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("http://localhost:4173", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Equal("true", response.Headers.GetValues("Access-Control-Allow-Credentials").Single());
        Assert.Contains("POST", response.Headers.GetValues("Access-Control-Allow-Methods").Single().Split(','),
            StringComparer.OrdinalIgnoreCase);
        var allowedHeaders = response.Headers.GetValues("Access-Control-Allow-Headers").Single()
            .Split(',').Select(value => value.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains("content-type", allowedHeaders);
        Assert.Contains("idempotency-key", allowedHeaders);
    }

    [Theory]
    [InlineData("http://localhost:5173")]
    [InlineData("http://localhost:4173.evil.test")]
    [InlineData("https://localhost:4173")]
    [InlineData("http://localhost:4174")]
    [InlineData("null")]
    public async Task Denied_preflight_has_no_allow_origin_or_credentials(string origin)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/ops/incidents");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "POST");

        using var response = await client.SendAsync(request);

        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
        Assert.False(response.Headers.Contains("Access-Control-Allow-Credentials"));
    }

    [Fact]
    public async Task Cross_origin_simple_mutation_is_rejected_before_idempotency_or_state_changes()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));

        await AssertForbiddenBeforeSideEffectsAsync(client, factory, () =>
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/ops/incidents")
            {
                Content = new StringContent("cross-origin", Encoding.UTF8, "text/plain")
            };
            request.Headers.Add("Origin", "http://localhost:5173");
            request.Headers.Add("Idempotency-Key", "cross-origin-simple");
            return request;
        });
    }

    [Fact]
    public async Task Cross_site_simple_mutation_is_rejected_even_with_an_allowed_origin_before_side_effects()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));

        await AssertForbiddenBeforeSideEffectsAsync(client, factory, () =>
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/ops/incidents")
            {
                Content = new StringContent("cross-site", Encoding.UTF8, "text/plain")
            };
            request.Headers.Add("Origin", "http://localhost:4173");
            request.Headers.Add("Sec-Fetch-Site", "cross-site");
            request.Headers.Add("Idempotency-Key", "cross-site-simple");
            return request;
        }, expectNoCorsHeaders: false);
    }

    [Theory]
    [InlineData("http://localhost:5173", null)]
    [InlineData("http://localhost:4173", "cross-site")]
    public async Task Logout_rejects_disallowed_origin_or_cross_site_before_cookie_deletion(string origin,
        string? fetchSite)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));

        await AssertForbiddenBeforeSideEffectsAsync(client, factory, () =>
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/auth/logout");
            request.Headers.Add("Origin", origin);
            if (fetchSite is not null) request.Headers.Add("Sec-Fetch-Site", fetchSite);
            return request;
        }, rejectCookieDeletion: true, expectNoCorsHeaders: fetchSite is null);
    }

    [Fact]
    public async Task Same_origin_requests_without_origin_remain_compatible()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        using var sessionRequest = new HttpRequestMessage(HttpMethod.Get, "/ops/auth/me");
        sessionRequest.Headers.Add("Sec-Fetch-Site", "same-origin");

        using var session = await client.SendAsync(sessionRequest);
        using var write = await SendWriteAsync(client, "POST", "/ops/incidents",
            """{"title":"Same origin","message":"Impact","public_impact":"Customers affected.","severity":"SEV3","commander":"SRE","owner":"Ops"}""",
            new Dictionary<string, string> { ["Sec-Fetch-Site"] = "same-origin" });

        Assert.Equal(HttpStatusCode.OK, session.StatusCode);
        Assert.Equal(HttpStatusCode.OK, write.StatusCode);
    }

    [Fact]
    public async Task Production_empty_allowlist_accepts_same_origin_browser_post_with_public_origin()
    {
        using var factory = CreateFactory("Production", null).WithWebHostBuilder(builder =>
            builder.UseSetting("Operations:PublicOrigin", "https://ops.example.test"));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://ops.example.test/ops/incidents")
        {
            Content = new StringContent(
                """{"title":"Same origin","message":"Impact","public_impact":"Customers affected.","severity":"SEV3","commander":"SRE","owner":"Ops"}""",
                Encoding.UTF8, "application/json")
        };
        request.Headers.Add("Origin", "https://ops.example.test");
        request.Headers.Add("Sec-Fetch-Site", "same-origin");
        request.Headers.Add("Idempotency-Key", "production-same-origin");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Production_same_origin_mode_does_not_trust_arbitrary_host_or_forwarded_headers()
    {
        using var factory = CreateFactory("Production", null).WithWebHostBuilder(builder =>
            builder.UseSetting("Operations:PublicOrigin", "https://ops.example.test"));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));

        await AssertForbiddenBeforeSideEffectsAsync(client, factory, () =>
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "https://evil.example.test/ops/incidents")
            {
                Content = new StringContent("cross-origin", Encoding.UTF8, "text/plain")
            };
            request.Headers.Add("Origin", "https://evil.example.test");
            request.Headers.Add("Sec-Fetch-Site", "same-origin");
            request.Headers.Add("X-Forwarded-Host", "evil.example.test");
            request.Headers.Add("X-Forwarded-Proto", "https");
            request.Headers.Add("Idempotency-Key", "untrusted-forwarded-host");
            return request;
        });
    }

    [Theory]
    [InlineData("/auth/logout/")]
    [InlineData("/auth/logout//")]
    [InlineData("/auth//logout")]
    [InlineData("/auth/%6cogout")]
    [InlineData("/auth/%6Cogout")]
    [InlineData("/%61uth/logout")]
    [InlineData("/auth%2Flogout")]
    [InlineData("/%2Fauth%2Flogout")]
    [InlineData("/auth/dev-login/")]
    [InlineData("/auth/dev-login//")]
    [InlineData("/auth//dev-login")]
    [InlineData("/auth/dev%2Dlogin")]
    [InlineData("/auth/%64ev-login")]
    [InlineData("/auth%2Fdev-login")]
    [InlineData("/%2Fauth%2Fdev-login")]
    public async Task Auth_path_variants_reject_disallowed_origin_before_side_effects(string path)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));

        await AssertForbiddenBeforeSideEffectsAsync(client, factory, () =>
        {
            var request = new HttpRequestMessage(HttpMethod.Post, path);
            request.Headers.Add("Origin", "http://localhost:5173");
            return request;
        }, rejectCookieDeletion: true);
    }

    [Theory]
    [InlineData("/ops/auth/me/")]
    [InlineData("/ops//auth/me")]
    [InlineData("/o%70s/auth/me")]
    [InlineData("/%6Fps/auth/me")]
    [InlineData("/ops%2Fauth%2Fme")]
    [InlineData("/%2Fops%2Fauth%2Fme")]
    public async Task Ops_path_variants_reject_disallowed_origin_before_side_effects(string path)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));

        await AssertForbiddenBeforeSideEffectsAsync(client, factory, () =>
        {
            var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Add("Origin", "http://localhost:5173");
            return request;
        });
    }

    [Fact]
    public async Task Non_ops_prefix_is_not_treated_as_an_ops_origin_boundary()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/opsfoo");
        request.Headers.Add("Origin", "http://localhost:5173");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Production_cookie_policy_is_always_secure()
    {
        using var factory = CreateFactory("Production", null);
        var options = factory.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(CookieAuthenticationDefaults.AuthenticationScheme);
        Assert.Equal(CookieSecurePolicy.Always, options.Cookie.SecurePolicy);
    }

    [Fact]
    public void Production_requires_a_non_empty_telemetry_ingest_token()
    {
        using var factory = new OperationsWebApplicationFactory("Production", null, telemetryIngestToken: null);

        var exception = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("Production Operations requires Telemetry:IngestToken.", exception.ToString(),
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("*")]
    [InlineData("http://localhost:4173/path")]
    [InlineData("http://localhost:4173/")]
    [InlineData("http://localhost:5173")]
    [InlineData("https://localhost:5173")]
    [InlineData("http://user@localhost:4173")]
    [InlineData("http://localhost:4173?query=1")]
    [InlineData("http://localhost:4173#fragment")]
    [InlineData("not-an-origin")]
    public void Invalid_ops_origin_configuration_fails_startup(string origin)
    {
        using var factory = CreateFactory("Development", true).WithWebHostBuilder(builder =>
            builder.UseSetting("Operations:AllowedOrigins:0", origin));
        Assert.ThrowsAny<Exception>(() => factory.CreateClient());
    }

    [Fact]
    public void Duplicate_ops_origins_fail_startup()
    {
        using var factory = CreateFactory("Development", true).WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Operations:AllowedOrigins:0", "https://ops.example.test");
            builder.UseSetting("Operations:AllowedOrigins:1", "https://ops.example.test");
        });
        Assert.ThrowsAny<Exception>(() => factory.CreateClient());
    }

    [Fact]
    public void Production_ops_origins_must_use_https()
    {
        using var factory = CreateFactory("Production", null).WithWebHostBuilder(builder =>
            builder.UseSetting("Operations:AllowedOrigins:0", "http://localhost:4173"));
        Assert.ThrowsAny<Exception>(() => factory.CreateClient());
    }

    [Fact]
    public void Production_empty_allowlist_requires_an_exact_public_origin()
    {
        using var factory = CreateFactory("Production", null).WithWebHostBuilder(builder =>
            builder.UseSetting("Operations:PublicOrigin", string.Empty));

        Assert.ThrowsAny<Exception>(() => factory.CreateClient());
    }

    [Theory]
    [InlineData("https://ops.example.test/")]
    [InlineData("http://ops.example.test")]
    [InlineData("https://user@ops.example.test")]
    [InlineData("not-an-origin")]
    public void Invalid_ops_public_origin_configuration_fails_startup(string origin)
    {
        using var factory = CreateFactory("Production", null).WithWebHostBuilder(builder =>
            builder.UseSetting("Operations:PublicOrigin", origin));

        Assert.ThrowsAny<Exception>(() => factory.CreateClient());
    }

    [Fact]
    public async Task Production_accepts_an_exact_https_ops_origin()
    {
        using var factory = CreateFactory("Production", null).WithWebHostBuilder(builder =>
            builder.UseSetting("Operations:AllowedOrigins:0", "https://ops.example.test"));
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task AssertForbiddenBeforeSideEffectsAsync(HttpClient client,
        WebApplicationFactory<Program> factory, Func<HttpRequestMessage> createRequest,
        bool rejectCookieDeletion = false, bool expectNoCorsHeaders = true)
    {
        var before = await CaptureRequestStateAsync(factory);
        using var request = createRequest();

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await AssertOpsErrorResponseAsync(response, response.Headers.GetValues("X-Request-Id").Single(),
            "ORIGIN_NOT_ALLOWED");
        if (expectNoCorsHeaders)
        {
            Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
            Assert.False(response.Headers.Contains("Access-Control-Allow-Credentials"));
        }
        if (rejectCookieDeletion) Assert.False(response.Headers.Contains("Set-Cookie"));
        var after = await CaptureRequestStateAsync(factory);
        Assert.Equal(before, after);
    }

    private static async Task<(string Idempotency, string Incidents, string Audit)> CaptureRequestStateAsync(
        WebApplicationFactory<Program> factory) =>
        (JsonSerializer.Serialize(await factory.Services.GetRequiredService<JsonDocumentStore<OpsIdempotencyRecord>>()
                .GetAllAsync(CancellationToken.None)),
            JsonSerializer.Serialize(await factory.Services.GetRequiredService<JsonDocumentStore<PlatformIncident>>()
                .GetAllAsync(CancellationToken.None)),
            JsonSerializer.Serialize(await factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>()
                .GetAllAsync(CancellationToken.None)));

    private static async Task AssertOpsErrorResponseAsync(HttpResponseMessage response, string requestId,
        string expectedCode)
    {
        Assert.Equal(requestId, response.Headers.GetValues("X-Request-Id").Single());
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;
        Assert.Equal(2, root.EnumerateObject().Count());
        Assert.Equal(requestId, root.GetProperty("request_id").GetString());
        var error = root.GetProperty("error");
        Assert.Equal(3, error.EnumerateObject().Count());
        Assert.Equal(expectedCode, error.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(error.GetProperty("message").GetString()));
        Assert.False(error.GetProperty("retryable").GetBoolean());
    }

    private sealed class RecordingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<(LogLevel Level, string Category, Exception? Exception)> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new RecordingLogger(this, categoryName);

        public void Dispose() { }

        private sealed class RecordingLogger(RecordingLoggerProvider provider, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                if (IsEnabled(logLevel)) provider.Entries.Enqueue((logLevel, category, exception));
            }
        }
    }
}
