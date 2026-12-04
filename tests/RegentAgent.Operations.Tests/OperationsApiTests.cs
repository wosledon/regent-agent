using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using RegentAgent.Contracts.Operations;
using RegentAgent.Operations;
using RegentAgent.Storage;
using Xunit;

namespace RegentAgent.Operations.Tests;

public sealed partial class OperationsApiTests
{
    public static TheoryData<string, string?, string> InvalidBackupProfileIdentities { get; } = new()
    {
        { "id", null, "INVALID_PROFILE_ID" },
        { "id", "   ", "INVALID_PROFILE_ID" },
        { "id", new string('x', 201), "INVALID_PROFILE_ID" },
        { "deploymentId", null, "INVALID_DEPLOYMENT_ID" },
        { "deploymentId", "   ", "INVALID_DEPLOYMENT_ID" },
        { "deploymentId", new string('x', 201), "INVALID_DEPLOYMENT_ID" }
    };

    public static TheoryData<string, string, string?> WriteRequests { get; } = new()
    {
        { "POST", "/ops/status/refresh", null },
        { "POST", "/ops/incidents", """{"title":"Test incident","message":"Impact","public_impact":"Customers may experience delays.","severity":"SEV3","commander":"SRE","owner":"Ops"}""" },
        { "POST", "/ops/incidents/11111111-1111-1111-1111-111111111111/acknowledge", null },
        { "POST", "/ops/incidents/11111111-1111-1111-1111-111111111111/resolve", """{"resolution":"Recovered","evidenceRef":"evidence://1","postmortemRef":"postmortem://1"}""" },
        { "POST", "/ops/support-grants", """{"tenantId":"demo","scope":"read-only","minutes":30}""" },
        { "PUT", "/ops/tenants/demo/status", """{"status":"Active","reason":"Reviewed","version":1}""" },
        { "PUT", "/ops/backup-profile", """{"profile":{"id":"default","deploymentId":"local","enabled":false,"components":"none","retentionDays":0},"expectedVersion":1,"reason":"Test update"}""" },
        { "POST", "/ops/observability/alerts/11111111-1111-1111-1111-111111111111/acknowledge", """{"operator":"Test SRE"}""" },
        { "POST", "/ops/observability/alerts/silence", """{"fingerprint":"viewer-test","reason":"Maintenance","minutes":15}""" },
        { "DELETE", "/ops/observability/slos/viewer-test", null },
        { "POST", "/ops/observability/evaluate", null },
        { "POST", "/ops/observability/silences/11111111-1111-1111-1111-111111111111/revoke", null },
        { "POST", "/ops/restores", """{"backupIds":["11111111-1111-1111-1111-111111111111"],"scope":"Full"}""" }
    };

    public static TheoryData<string, string> InvalidBackupProfiles { get; } = new()
    {
        { """{"id":"default","deploymentId":"local","enabled":true,"components":"none","retentionDays":35,"schedule":"daily"}""", "ENABLED_WITHOUT_COMPONENTS" },
        { """{"id":"default","deploymentId":"local","enabled":true,"components":"postgres_pitr","retentionDays":35,"postgresPitr":true,"schedule":"daily"}""", "PITR_WITHOUT_FULL" },
        { """{"id":"default","deploymentId":"local","enabled":false,"components":"offsite","retentionDays":0,"offsite":true,"schedule":"daily"}""", "OFFSITE_WITHOUT_LOCAL_COMPONENT" },
        { """{"id":"default","deploymentId":"local","enabled":true,"components":"rustfs,offsite","retentionDays":35,"rustFs":true,"offsite":true,"schedule":"daily"}""", "OFFSITE_WITHOUT_TARGET" },
        { """{"id":"default","deploymentId":"local","enabled":false,"components":"restore_drills","retentionDays":0,"restoreDrills":true,"schedule":"daily"}""", "DRILLS_WITHOUT_COMPONENTS" },
        { """{"id":"default","deploymentId":"local","enabled":false,"components":"none","retentionDays":0,"schedule":"hourly"}""", "INVALID_SCHEDULE" },
        { """{"id":"default","deploymentId":"local","enabled":true,"components":"rustfs","retentionDays":0,"rustFs":true,"schedule":"daily"}""", "INVALID_RETENTION" },
        { """{"id":"default","deploymentId":"local","enabled":false,"components":"rustfs","retentionDays":0,"schedule":"daily"}""", "COMPONENT_FLAG_MISMATCH" }
    };

    [Theory]
    [InlineData("Development", null, HttpStatusCode.NotFound)]
    [InlineData("Development", false, HttpStatusCode.NotFound)]
    [InlineData("Development", true, HttpStatusCode.OK)]
    [InlineData("Staging", true, HttpStatusCode.NotFound)]
    [InlineData("Production", true, HttpStatusCode.NotFound)]
    public async Task Demo_login_requires_development_and_explicit_opt_in(
        string environment, bool? allowDemoLogin, HttpStatusCode expectedStatus)
    {
        using var factory = CreateFactory(environment, allowDemoLogin);
        using var client = factory.CreateClient();

        using var response = await client.PostAsync("/auth/dev-login", null);

        Assert.Equal(expectedStatus, response.StatusCode);
        if (expectedStatus == HttpStatusCode.NotFound)
        {
            Assert.False(response.Headers.Contains("Set-Cookie"));
            Assert.Null(response.Content.Headers.ContentType);
            Assert.Empty(await response.Content.ReadAsStringAsync());
            return;
        }

        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(["display_name", "email"], body.RootElement.EnumerateObject()
            .Select(property => property.Name).OrderBy(name => name, StringComparer.Ordinal));
        Assert.Equal("operator@example.test", body.RootElement.GetProperty("email").GetString());
        Assert.Equal("Demo Operator", body.RootElement.GetProperty("display_name").GetString());
        var cookies = response.Headers.GetValues("Set-Cookie")
            .Select(value => value.Split(';', 2)[0].Split('=', 2)[0])
            .ToArray();
        Assert.Equal(["regent.ops"], cookies);
    }

    [Fact]
    public async Task Logout_returns_204_without_a_response_body()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));

        using var response = await client.PostAsync("/auth/logout", null);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Null(response.Content.Headers.ContentType);
        Assert.Empty(await response.Content.ReadAsStringAsync());
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), value => value.StartsWith("regent.ops=", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Anonymous_logout_returns_401_without_a_response_body()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();

        using var response = await client.PostAsync("/auth/logout", null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Content.Headers.ContentType);
        Assert.Empty(await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task OpenAPI_auth_responses_match_runtime_status_and_body_contracts()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");

        var devLogin = paths.GetProperty("/auth/dev-login").GetProperty("post").GetProperty("responses");
        Assert.Equal("#/components/schemas/OperatorDevLoginResponse", devLogin.GetProperty("200")
            .GetProperty("content").GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString());
        Assert.Equal("#/components/schemas/OpsErrorResponse", devLogin.GetProperty("403")
            .GetProperty("content").GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString());
        Assert.False(devLogin.GetProperty("404").TryGetProperty("content", out _));

        var logout = paths.GetProperty("/auth/logout").GetProperty("post").GetProperty("responses");
        Assert.False(logout.GetProperty("204").TryGetProperty("content", out _));
        Assert.False(logout.GetProperty("401").TryGetProperty("content", out _));
        Assert.Equal("#/components/schemas/OpsErrorResponse", logout.GetProperty("403")
            .GetProperty("content").GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString());
    }

    [Fact]
    public void Tracked_configuration_defaults_demo_login_to_false()
    {
        using var factory = CreateFactory("Development", null);

        var allowDemoLogin = factory.Services.GetRequiredService<IConfiguration>()
            .GetValue<bool>("Operations:AllowDemoLogin");

        Assert.False(allowDemoLogin);
    }

    [Fact]
    public void Every_ops_endpoint_has_one_explicit_domain_authorization_policy()
    {
        using var factory = CreateFactory("Development", true);

        var endpoints = GetOpsEndpoints(factory);

        Assert.Equal(44, endpoints.Length);
        Assert.Contains(endpoints, endpoint => endpoint.RoutePattern.RawText == "/ops/auth/me");
        Assert.Equal(21, endpoints.Count(endpoint => HasMethod(endpoint, HttpMethods.Get)));
        Assert.Equal(20, endpoints.Count(endpoint => HasMethod(endpoint, HttpMethods.Post)));
        Assert.Equal(2, endpoints.Count(endpoint => HasMethod(endpoint, HttpMethods.Put)));
        Assert.Equal(1, endpoints.Count(endpoint => HasMethod(endpoint, HttpMethods.Delete)));
        Assert.All(endpoints, endpoint =>
        {
            var policies = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
                .Select(authorization => authorization.Policy)
                .ToArray();
            var method = Assert.Single(endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? []);
            Assert.Equal(ExpectedPolicy(endpoint.RoutePattern.RawText ?? string.Empty, method), Assert.Single(policies));
        });
    }

    private static string ExpectedPolicy(string route, string method)
    {
        if (route == "/ops/auth/me") return OperatorAuthorization.SessionPolicyName;
        if (route.StartsWith("/ops/audit", StringComparison.Ordinal)) return OperatorAuthorization.AuditReadPolicyName;
        if (route.StartsWith("/ops/tenants", StringComparison.Ordinal))
            return HttpMethods.IsGet(method) ? OperatorAuthorization.TenantsReadPolicyName : OperatorAuthorization.TenantsWritePolicyName;
        if (route.StartsWith("/ops/support-grants", StringComparison.Ordinal))
            return HttpMethods.IsGet(method) ? OperatorAuthorization.SupportReadPolicyName : OperatorAuthorization.SupportWritePolicyName;
        if (route.StartsWith("/ops/restores", StringComparison.Ordinal))
            return route.EndsWith("/approve", StringComparison.Ordinal)
                ? OperatorAuthorization.RestoresApprovePolicyName
                : HttpMethods.IsGet(method) ? OperatorAuthorization.BackupsReadPolicyName : OperatorAuthorization.RestoresRequestPolicyName;
        if (route.StartsWith("/ops/backup", StringComparison.Ordinal))
            return HttpMethods.IsGet(method) ? OperatorAuthorization.BackupsReadPolicyName : OperatorAuthorization.BackupsWritePolicyName;
        if (route.StartsWith("/ops/observability", StringComparison.Ordinal))
            return HttpMethods.IsGet(method) ? OperatorAuthorization.ObservabilityReadPolicyName : OperatorAuthorization.ObservabilityWritePolicyName;
        if (route.StartsWith("/ops/status", StringComparison.Ordinal) || route.StartsWith("/ops/incidents", StringComparison.Ordinal))
            return HttpMethods.IsGet(method) ? OperatorAuthorization.PlatformReadPolicyName : OperatorAuthorization.PlatformWritePolicyName;
        throw new InvalidOperationException($"Unmapped Ops endpoint {method} {route}.");
    }

    private static bool HasMethod(RouteEndpoint endpoint, string method) =>
        endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains(method) == true;

    [Theory]
    [InlineData("/ops/auth/me")]
    [InlineData("/ops/tenants")]
    [InlineData("/ops/backups")]
    [InlineData("/ops/audit")]
    public async Task Anonymous_principals_cannot_invoke_ops_endpoints(string path)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("/ops/auth/me")]
    [InlineData("/ops/tenants")]
    [InlineData("/ops/backups")]
    [InlineData("/ops/audit")]
    public async Task Authenticated_non_operators_cannot_invoke_ops_endpoints(string path)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "Owner"));

        using var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(WriteRequests))]
    public async Task Ops_viewer_can_read_but_cannot_invoke_representative_writes(string method, string path, string? json)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "Ops Viewer"));

        using var readResponse = await client.GetAsync("/ops/auth/me");
        using var writeResponse = await SendWriteAsync(client, method, path, json);

        Assert.Equal(HttpStatusCode.OK, readResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, writeResponse.StatusCode);
    }

    [Theory]
    [MemberData(nameof(WriteRequests))]
    public async Task Anonymous_principals_cannot_invoke_ops_writes(string method, string path, string? json)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();

        using var response = await SendWriteAsync(client, method, path, json);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(WriteRequests))]
    public async Task Authenticated_non_operators_cannot_invoke_ops_writes(string method, string path, string? json)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "Owner"));

        using var response = await SendWriteAsync(client, method, path, json);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Sre_can_read_and_write_ops_resources()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));

        using var sessionResponse = await client.GetAsync("/ops/auth/me");
        using var tenantsResponse = await client.GetAsync("/ops/tenants");
        using var tenantsDocument = JsonDocument.Parse(await tenantsResponse.Content.ReadAsStringAsync());
        var tenantVersion = tenantsDocument.RootElement.GetProperty("items")[0].GetProperty("version").GetInt32();
        var tenantApproval = await factory.Services.GetRequiredService<OperationsService>()
            .IssueTenantApprovalAsync("demo", "read-only", "tenant-owner", 30, CancellationToken.None);
        using var grantResponse = await SendWriteAsync(client, "POST", "/ops/support-grants",
            $$"""{"tenantId":"demo","scope":"read-only","minutes":30,"approvalRef":"{{tenantApproval.Reference}}"}""");
        Assert.Equal(HttpStatusCode.OK, sessionResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, tenantsResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, grantResponse.StatusCode);
        using var grant = JsonDocument.Parse(await grantResponse.Content.ReadAsStringAsync());
        var grantId = grant.RootElement.GetProperty("id").GetString()!;

        var approverClient = factory.CreateClient();
        approverClient.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE", operatorId: "second-operator"));
        using var approveResponse = await SendWriteAsync(approverClient, "POST", $"/ops/support-grants/{grantId}/approve", null);
        using var tenantResponse = await SendWriteAsync(client, "PUT", "/ops/tenants/demo/status",
            $$"""{"status":"Active","reason":"SRE verification","version":{{tenantVersion}}}""",
            new Dictionary<string, string> { ["If-Match"] = $"\"{tenantVersion}\"" });
        using var sloResponse = await SendWriteAsync(client, "POST", "/ops/observability/slos",
            """{"name":"sre_writer_test","metric":"api.request","target":0.99,"windowDays":30}""");

        Assert.Equal(HttpStatusCode.OK, approveResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, tenantResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, sloResponse.StatusCode);
        using var silence = await SendWriteAsync(client, "POST", "/ops/observability/alerts/silence",
            """{"fingerprint":"sre-writer-test","reason":"Maintenance","minutes":15}""");
        using var forgedSilence = await SendWriteAsync(client, "POST", "/ops/observability/alerts/silence",
            """{"fingerprint":"forged-authority-test","reason":"Maintenance","approvedBy":"forged-operator","minutes":15}""");
        Assert.Equal(HttpStatusCode.OK, silence.StatusCode);
        Assert.Equal(HttpStatusCode.OK, forgedSilence.StatusCode);
        var silences = await factory.Services.GetRequiredService<JsonDocumentStore<AlertSilenceRecord>>()
            .GetAllAsync(CancellationToken.None);
        Assert.Equal(2, silences.Count);
        Assert.All(silences, record => Assert.Equal("test-operator", record.ApprovedBy));
    }

    [Fact]
    public async Task A_valid_ticket_in_the_tenant_cookie_is_not_an_operator_session()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE", "regent.session"));

        using var response = await client.GetAsync("/ops/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [Trait("Category", "OpsAudit")]
    [InlineData("Ops Viewer", false, false)]
    [InlineData("TenantAdmin", true, false)]
    [InlineData("SRE", true, true)]
    [InlineData("OperationsAdmin", true, true)]
    [InlineData("SecurityAuditor", false, true)]
    [InlineData("BillingAdmin", false, false)]
    [InlineData("BreakGlassOperator", false, false)]
    public async Task Operator_session_has_exact_authoritative_claim_summary(string role, bool canWrite, bool canReadAudit)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, role, operatorId: "operator-42",
            capabilities: ["OperatorReader"]));

        using var response = await client.GetAsync("/ops/auth/me");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;
        Assert.Equal("operator@example.test", root.GetProperty("email").GetString());
        Assert.Equal(role, root.GetProperty("role").GetString());
        Assert.Equal("Operator", root.GetProperty("session_kind").GetString());
        Assert.Equal("operator-42", root.GetProperty("operator_id").GetString());
        Assert.Equal([role], root.GetProperty("roles").EnumerateArray().Select(item => item.GetString()!).ToArray());
        Assert.Equal(canWrite, root.GetProperty("can_write").GetBoolean());
        Assert.Equal(canReadAudit, root.GetProperty("can_read_audit").GetBoolean());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("emergency").ValueKind);
        Assert.Equal(OperatorAuthorization.CapabilitiesForRoles([role]),
            root.GetProperty("capabilities").EnumerateArray().Select(item => item.GetString()!).ToArray());
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Operator_session_preserves_all_roles_and_derives_write_access_from_them()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "TenantAdmin", operatorId: "operator-42",
            roles: ["TenantAdmin", "SecurityAuditor"], capabilities: ["OperatorReader", "OperatorWriter"]));

        using var response = await client.GetAsync("/ops/auth/me");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;
        Assert.Equal("TenantAdmin", root.GetProperty("role").GetString());
        Assert.Equal(["TenantAdmin", "SecurityAuditor"], root.GetProperty("roles").EnumerateArray().Select(item => item.GetString()!).ToArray());
        Assert.Equal(OperatorAuthorization.CapabilitiesForRoles(["TenantAdmin", "SecurityAuditor"]),
            root.GetProperty("capabilities").EnumerateArray().Select(item => item.GetString()!).ToArray());
        Assert.True(root.GetProperty("can_write").GetBoolean());
        Assert.True(root.GetProperty("can_read_audit").GetBoolean());
    }

    [Fact]
    public async Task Operator_session_fails_closed_without_an_authenticated_operator_identifier()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE", operatorId: null));

        using var response = await client.GetAsync("/ops/auth/me");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [Trait("Category", "OpsAudit")]
    [InlineData("SRE")]
    [InlineData("Ops Viewer")]
    public async Task Operator_reader_roles_can_invoke_every_ops_get(string role)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, role));
        var readPaths = GetOpsGetPaths(factory);
        Assert.Equal(21, readPaths.Length);

        foreach (var path in readPaths)
        {
            using var response = await client.GetAsync(path);
            if (path.StartsWith("/ops/audit", StringComparison.Ordinal) && role == "Ops Viewer")
            {
                Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
                continue;
            }
            var missingDetail = response.StatusCode == HttpStatusCode.NotFound
                && (path.StartsWith("/ops/incidents/", StringComparison.Ordinal)
                    || path.StartsWith("/ops/observability/alerts/", StringComparison.Ordinal)
                    || path.StartsWith("/ops/audit/", StringComparison.Ordinal));
            Assert.True(response.StatusCode == HttpStatusCode.OK || missingDetail,
                $"{role} GET {path} returned {(int)response.StatusCode} {response.ReasonPhrase}.");
            if (path != "/ops/auth/me") continue;

            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal("test-operator", document.RootElement.GetProperty("operator_id").GetString());
            Assert.Equal(role, document.RootElement.GetProperty("role").GetString());
            Assert.Equal([role], document.RootElement.GetProperty("roles").EnumerateArray().Select(item => item.GetString()!).ToArray());
            Assert.Equal(role != "Ops Viewer", document.RootElement.GetProperty("can_write").GetBoolean());
            Assert.Equal(role == "SRE", document.RootElement.GetProperty("can_read_audit").GetBoolean());
            Assert.False(document.RootElement.TryGetProperty("tenant_id", out _));
        }
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Backup_profile_update_requires_a_current_strong_version_and_records_before_and_after_state()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        const string body = """
            {
              "profile": {
                "id": "default", "deploymentId": "custom-deployment", "enabled": true,
                "components": "postgres,postgres_pitr,rustfs,keyvault,offsite,restore_drills",
                "retentionDays": 73, "postgresFull": true, "postgresPitr": true, "rustFs": true,
                "keyVault": true, "offsite": true, "restoreDrills": true,
                "schedule": "weekly", "targetRef": "offsite://backup-target", "version": 1
              },
              "expectedVersion": 1,
              "reason": "Approved backup policy change"
            }
            """;

        using var configured = await SendWriteAsync(client, "PUT", "/ops/backup-profile", body,
            new Dictionary<string, string> { ["If-Match"] = "\"1\"" });
        Assert.Equal(HttpStatusCode.OK, configured.StatusCode);
        using var configuredDocument = JsonDocument.Parse(await configured.Content.ReadAsStringAsync());
        Assert.Equal(2, configuredDocument.RootElement.GetProperty("version").GetInt32());

        using var stale = await SendWriteAsync(client, "PUT", "/ops/backup-profile", body,
            new Dictionary<string, string> { ["If-Match"] = "\"1\"" });
        using var mismatched = await SendWriteAsync(client, "PUT", "/ops/backup-profile",
            body.Replace("\"expectedVersion\": 1", "\"expectedVersion\": 2", StringComparison.Ordinal),
            new Dictionary<string, string> { ["If-Match"] = "\"1\"" });
        using var weak = await SendWriteAsync(client, "PUT", "/ops/backup-profile", body,
            new Dictionary<string, string> { ["If-Match"] = "W/\"2\"" });
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, mismatched.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);
        using var staleDocument = JsonDocument.Parse(await stale.Content.ReadAsStringAsync());
        Assert.Equal("VERSION_CONFLICT", staleDocument.RootElement.GetProperty("error").GetProperty("code").GetString());

        using var profiles = await client.GetAsync("/ops/backups");
        using var profilesDocument = JsonDocument.Parse(await profiles.Content.ReadAsStringAsync());
        var profile = Assert.Single(profilesDocument.RootElement.EnumerateArray());
        Assert.Equal(2, profile.GetProperty("version").GetInt32());
        Assert.True(profile.GetProperty("postgresPitr").GetBoolean());

        using var audit = await client.GetAsync("/ops/audit");
        Assert.Equal(HttpStatusCode.OK, audit.StatusCode);
        using var auditDocument = JsonDocument.Parse(await audit.Content.ReadAsStringAsync());
        var update = auditDocument.RootElement.GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("action").GetString() == "backup.profile_updated");
        Assert.True(update.GetProperty("reason_recorded").GetBoolean());
        Assert.False(update.TryGetProperty("reason", out _));
        Assert.False(update.TryGetProperty("details", out _));
        Assert.False(update.TryGetProperty("beforeState", out _));
        Assert.False(update.TryGetProperty("afterState", out _));
        using var detail = await client.GetAsync($"/ops/audit/{update.GetProperty("id").GetString()}");
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        using var detailDocument = JsonDocument.Parse(await detail.Content.ReadAsStringAsync());
        Assert.Equal("backup", detailDocument.RootElement.GetProperty("evidence").GetProperty("kind").GetString());
        Assert.Equal(64, detailDocument.RootElement.GetProperty("evidence").GetProperty("backup_target_sha256").GetString()!.Length);
        Assert.False(detailDocument.RootElement.GetProperty("evidence").TryGetProperty("target_ref", out _));
        Assert.DoesNotContain("offsite://backup-target", await detail.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        using var removedToggle = await SendWriteAsync(client, "PUT", "/ops/backups", """{"enabled":false}""");
        Assert.Contains(removedToggle.StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed });
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Backup_profile_update_idempotency_replay_does_not_double_increment()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        const string body = """
            {
              "profile": {
                "id": "default", "deploymentId": "local", "enabled": true,
                "components": "rustfs", "retentionDays": 35, "rustFs": true, "schedule": "daily"
              },
              "expectedVersion": 1,
              "reason": "Idempotent profile update"
            }
            """;
        var headers = new Dictionary<string, string>
        {
            ["Idempotency-Key"] = "backup-profile-lost-response",
            ["If-Match"] = "\"1\""
        };

        using var first = await SendWriteAsync(client, "PUT", "/ops/backup-profile", body, headers);
        using var replay = await SendWriteAsync(client, "PUT", "/ops/backup-profile", body, headers);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal("true", replay.Headers.GetValues("Idempotency-Replayed").Single());
        Assert.Equal(await first.Content.ReadAsStringAsync(), await replay.Content.ReadAsStringAsync());
        var stored = await factory.Services.GetRequiredService<JsonDocumentStore<BackupProfileRecord>>()
            .GetAsync("default", CancellationToken.None);
        Assert.Equal(2, stored!.Version);
        var audits = await factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>()
            .GetAllAsync(CancellationToken.None);
        Assert.Single(audits, audit => audit.Action == "backup.profile_updated");
    }

    [Theory]
    [MemberData(nameof(InvalidBackupProfiles))]
    public async Task Backup_profile_validation_endpoint_and_save_share_stable_issue_codes(string profileJson,
        string expectedCode)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));

        using var validation = await SendWriteAsync(client, "POST", "/ops/backup-profile/validate", profileJson);
        Assert.Equal(HttpStatusCode.OK, validation.StatusCode);
        using var validationDocument = JsonDocument.Parse(await validation.Content.ReadAsStringAsync());
        Assert.False(validationDocument.RootElement.GetProperty("valid").GetBoolean());
        Assert.Contains(validationDocument.RootElement.GetProperty("issues").EnumerateArray(),
            issue => issue.GetProperty("code").GetString() == expectedCode && !string.IsNullOrWhiteSpace(issue.GetProperty("message").GetString()));

        using var save = await SendWriteAsync(client, "PUT", "/ops/backup-profile",
            $$"""{"profile":{{profileJson}},"expectedVersion":1,"reason":"Validation parity"}""",
            new Dictionary<string, string> { ["If-Match"] = "\"1\"" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, save.StatusCode);
        using var saveDocument = JsonDocument.Parse(await save.Content.ReadAsStringAsync());
        Assert.Equal(expectedCode, saveDocument.RootElement.GetProperty("error").GetProperty("code").GetString());
    }

    [Theory]
    [MemberData(nameof(InvalidBackupProfileIdentities))]
    public async Task Backup_profile_identity_is_validated_before_store_lookup(string field, string? value,
        string expectedCode)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var id = field == "id" ? JsonSerializer.Serialize(value) : "\"default\"";
        var deploymentId = field == "deploymentId" ? JsonSerializer.Serialize(value) : "\"local\"";
        var profileJson = $$"""{"id":{{id}},"deploymentId":{{deploymentId}},"enabled":false,"components":"none","retentionDays":0}""";

        using var validation = await SendWriteAsync(client, "POST", "/ops/backup-profile/validate", profileJson);
        Assert.Equal(HttpStatusCode.OK, validation.StatusCode);
        using var validationDocument = JsonDocument.Parse(await validation.Content.ReadAsStringAsync());
        Assert.Contains(validationDocument.RootElement.GetProperty("issues").EnumerateArray(),
            issue => issue.GetProperty("code").GetString() == expectedCode
                && issue.GetProperty("field").GetString() == field);

        var expectedSaveStatus = field == "id" && value is { Length: > 200 }
            ? HttpStatusCode.BadRequest
            : HttpStatusCode.UnprocessableEntity;
        var expectedSaveCode = expectedSaveStatus == HttpStatusCode.BadRequest ? "INVALID_ARGUMENT" : expectedCode;
        using var save = await SendWriteAsync(client, "PUT", "/ops/backup-profile",
            $$"""{"profile":{{profileJson}},"expectedVersion":1,"reason":"Identity validation"}""",
            new Dictionary<string, string> { ["If-Match"] = "\"1\"" });
        Assert.Equal(expectedSaveStatus, save.StatusCode);
        using var saveDocument = JsonDocument.Parse(await save.Content.ReadAsStringAsync());
        Assert.Equal(expectedSaveCode, saveDocument.RootElement.GetProperty("error").GetProperty("code").GetString());
    }

    [Fact]
    public async Task Backup_profile_validation_is_pure_but_real_mutations_require_idempotency()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        const string profile = """{"id":"default","deploymentId":"local","enabled":false,"components":"none","retentionDays":0}""";

        using var validation = await SendWriteAsync(client, "POST", "/ops/backup-profile/validate", profile,
            includeIdempotencyKey: false);
        using var mutation = await SendWriteAsync(client, "POST", "/ops/status/refresh", null,
            includeIdempotencyKey: false);

        Assert.Equal(HttpStatusCode.OK, validation.StatusCode);
        using var validationDocument = JsonDocument.Parse(await validation.Content.ReadAsStringAsync());
        Assert.True(validationDocument.RootElement.GetProperty("valid").GetBoolean());
        Assert.Equal(HttpStatusCode.BadRequest, mutation.StatusCode);
        using var mutationDocument = JsonDocument.Parse(await mutation.Content.ReadAsStringAsync());
        Assert.Equal("INVALID_ARGUMENT", mutationDocument.RootElement.GetProperty("error").GetProperty("code").GetString());
        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<OpsIdempotencyRecord>>()
            .GetAllAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Support_grant_rejects_an_unknown_tenant()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));

        using var response = await SendWriteAsync(client, "POST", "/ops/support-grants",
            """{"tenantId":"missing-tenant","scope":"read-only","minutes":30}""");
        using var grants = await client.GetAsync("/ops/support-grants");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, grants.StatusCode);
        using var document = JsonDocument.Parse(await grants.Content.ReadAsStringAsync());
        Assert.Empty(document.RootElement.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task Support_grants_require_tenant_approval_and_reject_self_approval()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var service = factory.Services.GetRequiredService<OperationsService>();
        var approval = await service.IssueTenantApprovalAsync("demo", "read-only", "tenant-owner", 30, CancellationToken.None);

        using var invalidScope = await SendWriteAsync(client, "POST", "/ops/support-grants",
            $$"""{"tenantId":"demo","scope":"*","minutes":30,"approvalRef":"{{approval.Reference}}"}""");
        using var invalidDuration = await SendWriteAsync(client, "POST", "/ops/support-grants",
            $$"""{"tenantId":"demo","scope":"read-only","minutes":525600,"approvalRef":"{{approval.Reference}}"}""");
        Assert.Equal(HttpStatusCode.Conflict, invalidScope.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, invalidDuration.StatusCode);

        using var created = await SendWriteAsync(client, "POST", "/ops/support-grants",
            $$"""{"tenantId":"demo","scope":"read-only","minutes":30,"approvalRef":"{{approval.Reference}}"}""");
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        using var document = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var grantId = document.RootElement.GetProperty("id").GetString()!;
        using var selfApproval = await SendWriteAsync(client, "POST", $"/ops/support-grants/{grantId}/approve", null);
        Assert.Equal(HttpStatusCode.Conflict, selfApproval.StatusCode);
        using var selfApprovalDocument = JsonDocument.Parse(await selfApproval.Content.ReadAsStringAsync());
        Assert.Equal("SELF_APPROVAL_FORBIDDEN", selfApprovalDocument.RootElement.GetProperty("error").GetProperty("code").GetString());

        using var approverClient = factory.CreateClient();
        approverClient.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE", operatorId: "second-operator"));
        using var approved = await SendWriteAsync(approverClient, "POST", $"/ops/support-grants/{grantId}/approve", null);
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        using var approvedDocument = JsonDocument.Parse(await approved.Content.ReadAsStringAsync());
        Assert.Equal("second-operator", approvedDocument.RootElement.GetProperty("approvedBy").GetString());
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Tenant_status_requires_reason_and_current_version_and_records_the_transition()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        using var tenants = await client.GetAsync("/ops/tenants");
        using var tenantsDocument = JsonDocument.Parse(await tenants.Content.ReadAsStringAsync());
        var version = tenantsDocument.RootElement.GetProperty("items")[0].GetProperty("version").GetInt32();

        using var missingReason = await SendWriteAsync(client, "PUT", "/ops/tenants/demo/status",
            $$"""{"status":"Suspended","reason":"  ","version":{{version}}}""",
            new Dictionary<string, string> { ["If-Match"] = $"\"{version}\"" });
        using var stale = await SendWriteAsync(client, "PUT", "/ops/tenants/demo/status",
            $$"""{"status":"Suspended","reason":"Security review","version":{{version + 1}}}""",
            new Dictionary<string, string> { ["If-Match"] = $"\"{version + 1}\"" });
        Assert.Equal(HttpStatusCode.BadRequest, missingReason.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        using var staleDocument = JsonDocument.Parse(await stale.Content.ReadAsStringAsync());
        Assert.Equal("VERSION_CONFLICT", staleDocument.RootElement.GetProperty("error").GetProperty("code").GetString());

        using var updated = await SendWriteAsync(client, "PUT", "/ops/tenants/demo/status",
            $$"""{"status":"Suspended","reason":"Security review","version":{{version}}}""",
            new Dictionary<string, string> { ["If-Match"] = $"\"{version}\"" });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        using var updatedDocument = JsonDocument.Parse(await updated.Content.ReadAsStringAsync());
        Assert.Equal("Suspended", updatedDocument.RootElement.GetProperty("status").GetString());
        Assert.Equal(version + 1, updatedDocument.RootElement.GetProperty("version").GetInt32());
        Assert.Equal("Security review", updatedDocument.RootElement.GetProperty("statusReason").GetString());

        using var detail = await client.GetAsync("/ops/tenants/demo");
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        using var detailDocument = JsonDocument.Parse(await detail.Content.ReadAsStringAsync());
        var audit = detailDocument.RootElement.GetProperty("recentAuditEvents").EnumerateArray()
            .Single(item => item.GetProperty("action").GetString() == "tenant.status_changed");
        Assert.True(audit.GetProperty("reason_recorded").GetBoolean());
        Assert.Equal("Active", audit.GetProperty("before_status").GetString());
        Assert.Equal("Suspended", audit.GetProperty("after_status").GetString());
        Assert.False(audit.TryGetProperty("reason", out _));
        Assert.False(audit.TryGetProperty("details", out _));

        using var missing = await client.GetAsync("/ops/tenants/does-not-exist");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.DoesNotContain("does-not-exist", await missing.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public void Legacy_tenant_and_grant_json_uses_backward_compatible_defaults()
    {
        var tenant = JsonSerializer.Deserialize<TenantAccount>("""{"id":"legacy","name":"Legacy","status":"Active","employees":1,"runnerCount":0}""")!;
        var grant = JsonSerializer.Deserialize<SupportGrantRecord>(
            """{"id":"legacy-grant","tenantId":"legacy","operatorId":"operator","scope":"read-only","expiresAt":"2026-01-01T00:00:00Z","status":"Pending"}""")!;

        Assert.Equal(1, tenant.Version);
        Assert.Null(tenant.StatusReason);
        Assert.Equal(default, tenant.UpdatedAt);
        Assert.Equal(default, grant.CreatedAt);
        Assert.Null(grant.ApprovedAt);
        Assert.Null(grant.RevokedAt);
        Assert.Null(grant.RevokedBy);
    }

    [Fact]
    public async Task Grant_approval_rejects_expiry_and_revoke_is_idempotent_for_expired_grants()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE", operatorId: "second-operator"));
        var service = factory.Services.GetRequiredService<OperationsService>();
        var approval = await service.IssueTenantApprovalAsync("demo", "read-only", "tenant-owner", 30, CancellationToken.None);
        var grant = await service.CreateGrantAsync("demo", "operator-1", "read-only", 30, approval.Reference, CancellationToken.None);
        var grants = factory.Services.GetRequiredService<JsonDocumentStore<SupportGrantRecord>>();
        await grants.PutAsync(grant.Id, grant with { ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1) }, CancellationToken.None);

        using var expiredApproval = await SendWriteAsync(client, "POST", $"/ops/support-grants/{grant.Id}/approve", null);
        Assert.Equal(HttpStatusCode.Conflict, expiredApproval.StatusCode);
        using var expiredDocument = JsonDocument.Parse(await expiredApproval.Content.ReadAsStringAsync());
        Assert.Equal("GRANT_EXPIRED", expiredDocument.RootElement.GetProperty("error").GetProperty("code").GetString());

        using var revoked = await SendWriteAsync(client, "POST", $"/ops/support-grants/{grant.Id}/revoke", null);
        using var revokedAgain = await SendWriteAsync(client, "POST", $"/ops/support-grants/{grant.Id}/revoke", null);
        Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, revokedAgain.StatusCode);
        var stored = await grants.GetAsync(grant.Id, CancellationToken.None);
        Assert.Equal("Revoked", stored!.Status);
        Assert.NotNull(stored.RevokedAt);
        Assert.Equal("second-operator", stored.RevokedBy);

        var pendingApproval = await service.IssueTenantApprovalAsync("demo", "diagnostics", "tenant-owner", 30, CancellationToken.None);
        var pending = await service.CreateGrantAsync("demo", "operator-1", "diagnostics", 30, pendingApproval.Reference, CancellationToken.None);
        using var invalidRevoke = await SendWriteAsync(client, "POST", $"/ops/support-grants/{pending.Id}/revoke", null);
        Assert.Equal(HttpStatusCode.Conflict, invalidRevoke.StatusCode);
        using var invalidDocument = JsonDocument.Parse(await invalidRevoke.Content.ReadAsStringAsync());
        Assert.Equal("INVALID_TRANSITION", invalidDocument.RootElement.GetProperty("error").GetProperty("code").GetString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Grant_approval_revalidates_expiry_inside_the_atomic_decision(bool expireGrant)
    {
        using var factory = new OperationsWebApplicationFactory("Development", true, useMutableClock: true);
        var clock = factory.Clock;
        var service = factory.Services.GetRequiredService<OperationsService>();
        var approval = await service.IssueTenantApprovalAsync("demo", "read-only", "tenant-owner", 30, CancellationToken.None);
        var grant = await service.CreateGrantAsync("demo", "requester", "read-only", 30, approval.Reference, CancellationToken.None);
        var issuedAt = clock.UtcNow;
        var expiry = issuedAt.AddMinutes(30);
        await factory.Services.GetRequiredService<JsonDocumentStore<SupportGrantRecord>>()
            .PutAsync(grant.Id, grant with { ExpiresAt = expireGrant ? expiry : expiry.AddMinutes(1) }, CancellationToken.None);
        await factory.Services.GetRequiredService<JsonDocumentStore<SupportGrantApprovalRecord>>()
            .PutAsync(approval.Reference, approval with { ExpiresAt = expireGrant ? expiry.AddMinutes(1) : expiry }, CancellationToken.None);
        clock.UtcNow = issuedAt.AddMinutes(28);
        clock.AutoAdvance = TimeSpan.FromMinutes(1);

        if (expireGrant)
        {
            var exception = await Assert.ThrowsAsync<OpsRequestException>(() =>
                service.ApproveGrantAsync(grant.Id, "approver", CancellationToken.None));
            Assert.Equal(OpsErrorCodes.GrantExpired, exception.Code);
        }
        else
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.ApproveGrantAsync(grant.Id, "approver", CancellationToken.None));
        }

        var storedGrant = await factory.Services.GetRequiredService<JsonDocumentStore<SupportGrantRecord>>()
            .GetAsync(grant.Id, CancellationToken.None);
        var storedApproval = await factory.Services.GetRequiredService<JsonDocumentStore<SupportGrantApprovalRecord>>()
            .GetAsync(approval.Reference, CancellationToken.None);
        var decisions = await factory.Services.GetRequiredService<JsonDocumentStore<SupportGrantDecisionRecord>>()
            .GetAllAsync(CancellationToken.None);
        Assert.Equal("Pending", storedGrant!.Status);
        Assert.False(storedApproval!.Used);
        Assert.Empty(decisions);
    }

    [Fact]
    public async Task Tenant_and_grant_cursors_are_opaque_and_bound_to_operator_and_filters()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var tenants = factory.Services.GetRequiredService<JsonDocumentStore<TenantAccount>>();
        await tenants.PutAsync("tenant-b", new TenantAccount("tenant-b", "Beta", "Active", 1, 0), CancellationToken.None);
        await tenants.PutAsync("tenant-c", new TenantAccount("tenant-c", "Gamma", "Suspended", 1, 0), CancellationToken.None);

        using var first = await client.GetAsync("/ops/tenants?limit=1&sort=name&direction=asc");
        using var firstDocument = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        Assert.Equal(3, firstDocument.RootElement.GetProperty("matched_total").GetInt32());
        var cursor = firstDocument.RootElement.GetProperty("next_cursor").GetString()!;

        using var otherOperator = factory.CreateClient();
        otherOperator.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE", operatorId: "other-operator"));
        using var wrongOperator = await otherOperator.GetAsync($"/ops/tenants?limit=1&sort=name&direction=asc&cursor={Uri.EscapeDataString(cursor)}");
        using var wrongFilter = await client.GetAsync($"/ops/tenants?limit=1&sort=name&direction=asc&search=beta&cursor={Uri.EscapeDataString(cursor)}");
        Assert.Equal(HttpStatusCode.BadRequest, wrongOperator.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, wrongFilter.StatusCode);

        using var second = await client.GetAsync($"/ops/tenants?limit=1&sort=name&direction=asc&cursor={Uri.EscapeDataString(cursor)}");
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        using var secondDocument = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
        Assert.Equal("Gamma", secondDocument.RootElement.GetProperty("items")[0].GetProperty("name").GetString());

        var grants = factory.Services.GetRequiredService<JsonDocumentStore<SupportGrantRecord>>();
        await grants.PutAsync("grant-a", new SupportGrantRecord("grant-a", "demo", "operator-1", "read-only",
            DateTimeOffset.UtcNow.AddMinutes(30), "Pending") { CreatedAt = DateTimeOffset.UtcNow.AddSeconds(-2) }, CancellationToken.None);
        await grants.PutAsync("grant-b", new SupportGrantRecord("grant-b", "demo", "operator-1", "read-only",
            DateTimeOffset.UtcNow.AddMinutes(30), "Pending") { CreatedAt = DateTimeOffset.UtcNow.AddSeconds(-1) }, CancellationToken.None);
        using var grantFirst = await client.GetAsync("/ops/support-grants?limit=1&sort=createdAt&direction=asc");
        using var grantDocument = JsonDocument.Parse(await grantFirst.Content.ReadAsStringAsync());
        Assert.Equal(2, grantDocument.RootElement.GetProperty("matched_total").GetInt32());
        Assert.NotNull(grantDocument.RootElement.GetProperty("next_cursor").GetString());
    }

    [Fact]
    public async Task Backup_job_queries_are_profile_scoped_bounded_and_cursor_bound()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var store = factory.Services.GetRequiredService<JsonDocumentStore<BackupJobRecord>>();
        var now = DateTimeOffset.UtcNow;
        await store.PutAsync("a", Job("default", "a", now.AddMinutes(-2)), CancellationToken.None);
        await store.PutAsync("b", Job("default", "b", now.AddMinutes(-1)), CancellationToken.None);
        await store.PutAsync("c", Job("other", "c", now), CancellationToken.None);

        using var first = await client.GetAsync("/ops/backup-jobs?profile_id=default&limit=1");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        using var firstDocument = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        Assert.Equal(1, firstDocument.RootElement.GetProperty("items").GetArrayLength());
        Assert.Equal(2, firstDocument.RootElement.GetProperty("matched_total").GetInt32());
        Assert.True(firstDocument.RootElement.GetProperty("truncated").GetBoolean());
        Assert.NotEqual(default, firstDocument.RootElement.GetProperty("snapshot_at").GetDateTimeOffset());
        var cursor = firstDocument.RootElement.GetProperty("next_cursor").GetString()!;

        using var otherOperator = factory.CreateClient();
        otherOperator.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE", operatorId: "other-operator"));
        using var wrongOperator = await otherOperator.GetAsync(
            $"/ops/backup-jobs?profile_id=default&limit=1&cursor={Uri.EscapeDataString(cursor)}");
        using var wrongProfile = await client.GetAsync(
            $"/ops/backup-jobs?profile_id=other&limit=1&cursor={Uri.EscapeDataString(cursor)}");
        Assert.Equal(HttpStatusCode.BadRequest, wrongOperator.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, wrongProfile.StatusCode);

        using var second = await client.GetAsync(
            $"/ops/backup-jobs?profile_id=default&limit=1&cursor={Uri.EscapeDataString(cursor)}");
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        using var secondDocument = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
        Assert.Equal(1, secondDocument.RootElement.GetProperty("items").GetArrayLength());
        Assert.False(secondDocument.RootElement.GetProperty("truncated").GetBoolean());
        Assert.Equal(JsonValueKind.Null, secondDocument.RootElement.GetProperty("next_cursor").ValueKind);

        BackupJobRecord Job(string profileId, string id, DateTimeOffset startedAt) => new()
        {
            Id = Guid.Parse(id == "a" ? "11111111-1111-1111-1111-111111111111" :
                id == "b" ? "22222222-2222-2222-2222-222222222222" : "33333333-3333-3333-3333-333333333333"),
            ProfileId = profileId, Component = "rustfs", Status = "Completed", StartedAt = startedAt,
            CompletedAt = startedAt
        };
    }

    [Fact]
    public async Task Restore_queries_are_profile_scoped_bounded_and_cursor_bound()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var store = factory.Services.GetRequiredService<JsonDocumentStore<RestoreJobRecord>>();
        var now = DateTimeOffset.UtcNow;
        await store.PutAsync("a", Job("default", "11111111-1111-1111-1111-111111111111", now.AddMinutes(-2)), CancellationToken.None);
        await store.PutAsync("b", Job("default", "22222222-2222-2222-2222-222222222222", now.AddMinutes(-1)), CancellationToken.None);
        await store.PutAsync("c", Job("other", "33333333-3333-3333-3333-333333333333", now), CancellationToken.None);

        using var first = await client.GetAsync("/ops/restores?profile_id=default&limit=1");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        using var firstDocument = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        Assert.Equal(1, firstDocument.RootElement.GetProperty("items").GetArrayLength());
        Assert.Equal(2, firstDocument.RootElement.GetProperty("matched_total").GetInt32());
        Assert.True(firstDocument.RootElement.GetProperty("truncated").GetBoolean());
        var cursor = firstDocument.RootElement.GetProperty("next_cursor").GetString()!;

        using var wrongProfile = await client.GetAsync(
            $"/ops/restores?profile_id=other&limit=1&cursor={Uri.EscapeDataString(cursor)}");
        Assert.Equal(HttpStatusCode.BadRequest, wrongProfile.StatusCode);
        using var second = await client.GetAsync(
            $"/ops/restores?profile_id=default&limit=1&cursor={Uri.EscapeDataString(cursor)}");
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        using var secondDocument = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
        Assert.Equal(1, secondDocument.RootElement.GetProperty("items").GetArrayLength());
        Assert.False(secondDocument.RootElement.GetProperty("truncated").GetBoolean());

        RestoreJobRecord Job(string profileId, string id, DateTimeOffset requestedAt) => new()
        {
            Id = Guid.Parse(id), ProfileId = profileId, Scope = "Full", Status = "PendingApproval",
            Requester = "operator", RequestedAt = requestedAt
        };
    }

    [Fact]
    public async Task Full_restore_requires_every_component_in_the_profile()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var backups = await CreateCompletedBackupSetAsync(factory, client, includeKeyVault: true);
        var rustfs = backups.Single(backup => backup.Component == "rustfs");

        var backupIds = string.Join(",", backups.Select(backup => $"\"{backup.Id}\""));
        using var incomplete = await SendWriteAsync(client, "POST", "/ops/restores",
            $$"""{"backupIds":["{{rustfs.Id}}"],"scope":"Full"}""");
        using var complete = await SendWriteAsync(client, "POST", "/ops/restores",
            $$"""{"backupIds":[{{backupIds}}],"scope":"Full","requester":"Forged Requester"}""");

        Assert.Equal(HttpStatusCode.Conflict, incomplete.StatusCode);
        Assert.Equal(HttpStatusCode.OK, complete.StatusCode);
        using var document = JsonDocument.Parse(await complete.Content.ReadAsStringAsync());
        Assert.Equal("test-operator", document.RootElement.GetProperty("requester").GetString());
        Assert.Equal("PendingApproval", document.RootElement.GetProperty("status").GetString());
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Tenant_restore_requires_a_known_tenant_and_matching_tenant_scoped_evidence()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var store = factory.Services.GetRequiredService<JsonDocumentStore<BackupJobRecord>>();
        await factory.Services.GetRequiredService<JsonDocumentStore<BackupProfileRecord>>()
            .PutAsync("default", new BackupProfileRecord("default", "local", true, "rustfs", 35)
            {
                RustFs = true,
                Schedule = "daily",
                Version = 1
            }, CancellationToken.None);
        var now = DateTimeOffset.UtcNow;
        var objects = factory.Services.GetRequiredService<IObjectStore>();
        var manifestKey = $"tests/{Guid.NewGuid():N}.json";
        await using var manifestStream = new MemoryStream(Encoding.UTF8.GetBytes("{}"));
        var manifest = await objects.PutAsync(new ObjectUploadRequest(manifestKey, manifestStream, "application/json"),
            CancellationToken.None);
        var deployment = NewScopedBackup("Deployment", null);
        var tenantBackup = NewScopedBackup("Tenant", "demo");
        var otherTenantBackup = NewScopedBackup("Tenant", "other-tenant");
        await store.PutAsync(deployment.Id.ToString(), deployment, CancellationToken.None);
        await store.PutAsync(tenantBackup.Id.ToString(), tenantBackup, CancellationToken.None);
        await store.PutAsync(otherTenantBackup.Id.ToString(), otherTenantBackup, CancellationToken.None);

        using var missing = await SendWriteAsync(client, "POST", "/ops/restores",
            $$"""{"backupIds":["{{tenantBackup.Id}}"],"scope":"Tenant"}""");
        using var unknown = await SendWriteAsync(client, "POST", "/ops/restores",
            $$"""{"backupIds":["{{tenantBackup.Id}}"],"scope":"Tenant","tenantId":"missing-tenant"}""");
        using var fullWithTenant = await SendWriteAsync(client, "POST", "/ops/restores",
            $$"""{"backupIds":["{{deployment.Id}}"],"scope":"Full","tenantId":"demo"}""");
        using var deploymentEvidence = await SendWriteAsync(client, "POST", "/ops/restores",
            $$"""{"backupIds":["{{deployment.Id}}"],"scope":"Tenant","tenantId":"demo"}""");
        using var wrongTenantEvidence = await SendWriteAsync(client, "POST", "/ops/restores",
            $$"""{"backupIds":["{{otherTenantBackup.Id}}"],"scope":"Tenant","tenantId":"demo"}""");
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, fullWithTenant.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, deploymentEvidence.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, wrongTenantEvidence.StatusCode);
        using var unsupportedDocument = JsonDocument.Parse(await deploymentEvidence.Content.ReadAsStringAsync());
        using var tenantMismatchDocument = JsonDocument.Parse(await wrongTenantEvidence.Content.ReadAsStringAsync());
        Assert.Equal("UNSUPPORTED_SCOPE", unsupportedDocument.RootElement.GetProperty("error").GetProperty("code").GetString());
        Assert.Equal("TENANT_SCOPE_UNSUPPORTED", tenantMismatchDocument.RootElement.GetProperty("error").GetProperty("code").GetString());

        using var accepted = await SendWriteAsync(client, "POST", "/ops/restores",
            $$"""{"backupIds":["{{tenantBackup.Id}}"],"scope":"Tenant","tenantId":"demo"}""");
        Assert.True(accepted.StatusCode == HttpStatusCode.OK, await accepted.Content.ReadAsStringAsync());
        using var acceptedDocument = JsonDocument.Parse(await accepted.Content.ReadAsStringAsync());
        Assert.Equal("Tenant", acceptedDocument.RootElement.GetProperty("scope").GetString());
        Assert.Equal("demo", acceptedDocument.RootElement.GetProperty("tenantId").GetString());
        using var audit = await client.GetAsync("/ops/audit");
        Assert.Equal(HttpStatusCode.OK, audit.StatusCode);
        using var auditDocument = JsonDocument.Parse(await audit.Content.ReadAsStringAsync());
        var requestAudit = auditDocument.RootElement.GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("action").GetString() == "backup.restore_requested");
        Assert.Equal("demo", requestAudit.GetProperty("tenant_id").GetString());
        Assert.False(requestAudit.TryGetProperty("details", out _));

        BackupJobRecord NewScopedBackup(string scope, string? tenantId) => new()
        {
            ProfileId = "default", BackupSetId = Guid.NewGuid(), SnapshotAt = now,
            EvidenceScope = BackupProfileRules.LocalEvidenceScope, TargetRef = string.Empty,
            ProfileVersion = 1, Component = "rustfs", Scope = scope, TenantId = tenantId, Status = "Completed",
            StartedAt = now, CompletedAt = now, ManifestRef = manifest.ObjectKey, Sha256 = manifest.Sha256
        };
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Restore_approval_persists_evidence_and_rejects_self_approval_and_invalid_transitions()
    {
        using var factory = CreateFactory("Development", true);
        using var requesterClient = factory.CreateClient();
        requesterClient.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var backups = await CreateCompletedBackupSetAsync(factory, requesterClient, includeKeyVault: false);
        var backup = Assert.Single(backups);
        using var request = await SendWriteAsync(requesterClient, "POST", "/ops/restores",
            $$"""{"backupIds":["{{backup.Id}}"],"scope":"Full","requester":"Forged Requester"}""");
        Assert.Equal(HttpStatusCode.OK, request.StatusCode);
        string restoreId;
        using (var document = JsonDocument.Parse(await request.Content.ReadAsStringAsync()))
        {
            restoreId = document.RootElement.GetProperty("id").GetString()!;
            Assert.Equal("test-operator", document.RootElement.GetProperty("requester").GetString());
            Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("tenantId").ValueKind);
        }

        const string validEvidence = """{"resolution":"Isolated verification","evidenceRef":"evidence://restore/manifest-1","verificationMode":"isolated-manifest"}""";
        using var selfApproval = await SendWriteAsync(requesterClient, "POST", $"/ops/restores/{restoreId}/approve",
            validEvidence);
        Assert.Equal(HttpStatusCode.Conflict, selfApproval.StatusCode);
        using var selfDocument = JsonDocument.Parse(await selfApproval.Content.ReadAsStringAsync());
        Assert.Equal("SELF_APPROVAL_FORBIDDEN", selfDocument.RootElement.GetProperty("error").GetProperty("code").GetString());

        using var approverClient = factory.CreateClient();
        approverClient.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE", operatorId: "second-operator"));
        using var missingEvidence = await SendWriteAsync(approverClient, "POST", $"/ops/restores/{restoreId}/approve",
            """{"resolution":"Isolated verification","evidenceRef":" ","verificationMode":"isolated-manifest"}""");
        using var unsupportedMode = await SendWriteAsync(approverClient, "POST", $"/ops/restores/{restoreId}/approve",
            """{"resolution":"Isolated verification","evidenceRef":"evidence://restore/manifest-1","verificationMode":"production"}""");
        Assert.Equal(HttpStatusCode.Conflict, missingEvidence.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, unsupportedMode.StatusCode);
        using var missingDocument = JsonDocument.Parse(await missingEvidence.Content.ReadAsStringAsync());
        using var modeDocument = JsonDocument.Parse(await unsupportedMode.Content.ReadAsStringAsync());
        Assert.Equal("RESTORE_EVIDENCE_REQUIRED", missingDocument.RootElement.GetProperty("error").GetProperty("code").GetString());
        Assert.Equal("UNSUPPORTED_VERIFICATION_MODE", modeDocument.RootElement.GetProperty("error").GetProperty("code").GetString());

        using var approval = await SendWriteAsync(approverClient, "POST", $"/ops/restores/{restoreId}/approve",
            validEvidence);
        Assert.Equal(HttpStatusCode.OK, approval.StatusCode);
        using var approvedDocument = JsonDocument.Parse(await approval.Content.ReadAsStringAsync());
        Assert.Equal("second-operator", approvedDocument.RootElement.GetProperty("approver").GetString());
        Assert.Equal("Verified", approvedDocument.RootElement.GetProperty("status").GetString());
        Assert.Equal("evidence://restore/manifest-1", approvedDocument.RootElement.GetProperty("evidenceRef").GetString());
        Assert.Equal("isolated-manifest", approvedDocument.RootElement.GetProperty("verificationMode").GetString());
        Assert.Equal("not_measured", approvedDocument.RootElement.GetProperty("measurementStatus").GetString());
        Assert.Equal(JsonValueKind.Null, approvedDocument.RootElement.GetProperty("rpoActualMinutes").ValueKind);
        Assert.Equal(JsonValueKind.Null, approvedDocument.RootElement.GetProperty("rtoActualMinutes").ValueKind);
        Assert.Equal(64, approvedDocument.RootElement.GetProperty("evidenceSha256").GetString()!.Length);
        Assert.NotEqual(default, approvedDocument.RootElement.GetProperty("approvedAt").GetDateTimeOffset());
        Assert.NotEqual(default, approvedDocument.RootElement.GetProperty("verifiedAt").GetDateTimeOffset());
        var reportRef = approvedDocument.RootElement.GetProperty("reportRef").GetString()!;
        Assert.False(string.IsNullOrWhiteSpace(reportRef));
        var objects = factory.Services.GetRequiredService<IObjectStore>();
        await using var reportStream = await objects.OpenReadAsync(reportRef, CancellationToken.None);
        using var report = await JsonDocument.ParseAsync(reportStream!);
        Assert.Equal("not_measured", report.RootElement.GetProperty("measurement_status").GetString());
        Assert.Equal(JsonValueKind.Null, report.RootElement.GetProperty("rpo_actual_minutes").ValueKind);
        Assert.Equal(JsonValueKind.Null, report.RootElement.GetProperty("rto_actual_minutes").ValueKind);

        using var repeated = await SendWriteAsync(approverClient, "POST", $"/ops/restores/{restoreId}/approve",
            validEvidence);
        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
        Assert.Equal(await approval.Content.ReadAsStringAsync(), await repeated.Content.ReadAsStringAsync());
        using var changedEvidence = await SendWriteAsync(approverClient, "POST", $"/ops/restores/{restoreId}/approve",
            """{"resolution":"Different verification","evidenceRef":"evidence://restore/manifest-2","verificationMode":"isolated-manifest"}""");
        Assert.Equal(HttpStatusCode.Conflict, changedEvidence.StatusCode);
        using var changedDocument = JsonDocument.Parse(await changedEvidence.Content.ReadAsStringAsync());
        Assert.Equal("INVALID_TRANSITION", changedDocument.RootElement.GetProperty("error").GetProperty("code").GetString());
        var audits = await factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>()
            .GetAllAsync(CancellationToken.None);
        Assert.Single(audits, audit => audit.Action == "backup.restore_verified");
    }

    [Fact]
    public async Task Restore_approval_rejects_manifest_checksum_mismatch_without_verifying()
    {
        using var factory = CreateFactory("Development", true);
        using var requesterClient = factory.CreateClient();
        requesterClient.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var backup = Assert.Single(await CreateCompletedBackupSetAsync(factory, requesterClient, includeKeyVault: false));
        using var request = await SendWriteAsync(requesterClient, "POST", "/ops/restores",
            $$"""{"backupIds":["{{backup.Id}}"],"scope":"Full"}""");
        using var requestDocument = JsonDocument.Parse(await request.Content.ReadAsStringAsync());
        var restoreId = requestDocument.RootElement.GetProperty("id").GetGuid();
        var jobs = factory.Services.GetRequiredService<JsonDocumentStore<BackupJobRecord>>();
        var stored = await jobs.GetAsync(backup.Id.ToString(), CancellationToken.None);
        stored!.Sha256 = new string('0', 64);
        await jobs.PutAsync(stored.Id.ToString(), stored, CancellationToken.None);

        using var approverClient = factory.CreateClient();
        approverClient.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE", operatorId: "second-operator"));
        using var approval = await SendWriteAsync(approverClient, "POST", $"/ops/restores/{restoreId}/approve",
            """{"resolution":"Isolated verification","evidenceRef":"evidence://restore/manifest-1","verificationMode":"isolated-manifest"}""");
        Assert.Equal(HttpStatusCode.Conflict, approval.StatusCode);
        using var approvalDocument = JsonDocument.Parse(await approval.Content.ReadAsStringAsync());
        Assert.Equal("CHECKSUM_MISMATCH", approvalDocument.RootElement.GetProperty("error").GetProperty("code").GetString());
        var restore = await factory.Services.GetRequiredService<JsonDocumentStore<RestoreJobRecord>>()
            .GetAsync(restoreId.ToString(), CancellationToken.None);
        Assert.Equal("PendingApproval", restore!.Status);
        Assert.Null(restore.VerifiedAt);
    }

    [Fact]
    public async Task Restore_approval_revalidates_profile_version_before_publishing_report()
    {
        using var factory = CreateFactory("Development", true);
        using var requesterClient = factory.CreateClient();
        requesterClient.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var backup = Assert.Single(await CreateCompletedBackupSetAsync(factory, requesterClient, includeKeyVault: false));
        var restoreId = await CreatePendingRestoreAsync(requesterClient, backup.Id);
        const string update = """
            {
              "profile": {
                "id": "default", "deploymentId": "local", "enabled": true,
                "components": "rustfs,restore_drills", "retentionDays": 35,
                "rustFs": true, "restoreDrills": true, "schedule": "daily", "version": 2
              },
              "expectedVersion": 2,
              "reason": "Profile changed while restore awaited approval"
            }
            """;
        using var configured = await SendWriteAsync(requesterClient, "PUT", "/ops/backup-profile", update,
            new Dictionary<string, string> { ["If-Match"] = "\"2\"" });
        Assert.Equal(HttpStatusCode.OK, configured.StatusCode);

        using var approverClient = factory.CreateClient();
        approverClient.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE", operatorId: "second-operator"));
        using var approval = await SendWriteAsync(approverClient, "POST", $"/ops/restores/{restoreId}/approve",
            """{"resolution":"Isolated verification","evidenceRef":"evidence://restore/stale-profile","verificationMode":"isolated-manifest"}""");

        Assert.Equal(HttpStatusCode.Conflict, approval.StatusCode);
        using var document = JsonDocument.Parse(await approval.Content.ReadAsStringAsync());
        Assert.Equal("RESTORE_EVIDENCE_STALE", document.RootElement.GetProperty("error").GetProperty("code").GetString());
        AssertNoRestoreReports(factory);
        var restore = await factory.Services.GetRequiredService<JsonDocumentStore<RestoreJobRecord>>()
            .GetAsync(restoreId.ToString(), CancellationToken.None);
        Assert.Equal(RestoreJobStates.PendingApproval, restore!.Status);
    }

    [Fact]
    public async Task Restore_approval_revalidates_component_snapshot_before_publishing_report()
    {
        using var factory = CreateFactory("Development", true);
        using var requesterClient = factory.CreateClient();
        requesterClient.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var backup = Assert.Single(await CreateCompletedBackupSetAsync(factory, requesterClient, includeKeyVault: false));
        var restoreId = await CreatePendingRestoreAsync(requesterClient, backup.Id);
        var profiles = factory.Services.GetRequiredService<JsonDocumentStore<BackupProfileRecord>>();
        var profile = await profiles.GetAsync("default", CancellationToken.None);
        await profiles.PutAsync("default", profile! with
        {
            Components = "rustfs,keyvault,restore_drills",
            KeyVault = true
        }, CancellationToken.None);

        using var approverClient = factory.CreateClient();
        approverClient.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE", operatorId: "second-operator"));
        using var approval = await SendWriteAsync(approverClient, "POST", $"/ops/restores/{restoreId}/approve",
            """{"resolution":"Isolated verification","evidenceRef":"evidence://restore/changed-components","verificationMode":"isolated-manifest"}""");

        Assert.Equal(HttpStatusCode.Conflict, approval.StatusCode);
        using var document = JsonDocument.Parse(await approval.Content.ReadAsStringAsync());
        Assert.Equal("RESTORE_COMPONENT_MISMATCH", document.RootElement.GetProperty("error").GetProperty("code").GetString());
        AssertNoRestoreReports(factory);
    }

    [Fact]
    public async Task Restore_approval_revalidates_the_bound_backup_components()
    {
        using var factory = CreateFactory("Development", true);
        using var requesterClient = factory.CreateClient();
        requesterClient.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var backups = await CreateCompletedBackupSetAsync(factory, requesterClient, includeKeyVault: true);
        var rustfs = backups.Single(backup => backup.Component == "rustfs");
        var jobs = factory.Services.GetRequiredService<JsonDocumentStore<BackupJobRecord>>();
        var job = await jobs.GetAsync(rustfs.Id.ToString(), CancellationToken.None);
        job!.Scope = "Tenant";
        job.TenantId = "demo";
        await jobs.PutAsync(job.Id.ToString(), job, CancellationToken.None);
        var restoreId = await CreatePendingRestoreAsync(requesterClient, rustfs.Id, "Tenant", "demo");
        job.Component = "keyvault";
        await jobs.PutAsync(job.Id.ToString(), job, CancellationToken.None);

        using var approverClient = factory.CreateClient();
        approverClient.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE", operatorId: "second-operator"));
        using var approval = await SendWriteAsync(approverClient, "POST", $"/ops/restores/{restoreId}/approve",
            """{"resolution":"Isolated verification","evidenceRef":"evidence://restore/changed-backup-component","verificationMode":"isolated-manifest"}""");

        Assert.Equal(HttpStatusCode.Conflict, approval.StatusCode);
        using var document = JsonDocument.Parse(await approval.Content.ReadAsStringAsync());
        Assert.Equal("RESTORE_COMPONENT_MISMATCH", document.RootElement.GetProperty("error").GetProperty("code").GetString());
        AssertNoRestoreReports(factory);
    }

    [Fact]
    public async Task Restore_approval_revalidates_tenant_scope_before_publishing_report()
    {
        using var factory = CreateFactory("Development", true);
        using var requesterClient = factory.CreateClient();
        requesterClient.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var backup = Assert.Single(await CreateCompletedBackupSetAsync(factory, requesterClient, includeKeyVault: false));
        var jobs = factory.Services.GetRequiredService<JsonDocumentStore<BackupJobRecord>>();
        var job = await jobs.GetAsync(backup.Id.ToString(), CancellationToken.None);
        job!.Scope = "Tenant";
        job.TenantId = "demo";
        await jobs.PutAsync(job.Id.ToString(), job, CancellationToken.None);
        var restoreId = await CreatePendingRestoreAsync(requesterClient, backup.Id, "Tenant", "demo");
        job.TenantId = "other-tenant";
        await jobs.PutAsync(job.Id.ToString(), job, CancellationToken.None);

        using var approverClient = factory.CreateClient();
        approverClient.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE", operatorId: "second-operator"));
        using var approval = await SendWriteAsync(approverClient, "POST", $"/ops/restores/{restoreId}/approve",
            """{"resolution":"Isolated verification","evidenceRef":"evidence://restore/wrong-tenant","verificationMode":"isolated-manifest"}""");

        Assert.Equal(HttpStatusCode.Conflict, approval.StatusCode);
        using var document = JsonDocument.Parse(await approval.Content.ReadAsStringAsync());
        Assert.Equal("TENANT_SCOPE_UNSUPPORTED", document.RootElement.GetProperty("error").GetProperty("code").GetString());
        AssertNoRestoreReports(factory);
    }

    [Fact]
    public async Task Restore_approval_rejects_a_stale_bound_profile_version()
    {
        using var factory = CreateFactory("Development", true);
        using var requesterClient = factory.CreateClient();
        requesterClient.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var backup = Assert.Single(await CreateCompletedBackupSetAsync(factory, requesterClient, includeKeyVault: false));
        var restoreId = await CreatePendingRestoreAsync(requesterClient, backup.Id);
        var restores = factory.Services.GetRequiredService<JsonDocumentStore<RestoreJobRecord>>();
        var restore = await restores.GetAsync(restoreId.ToString(), CancellationToken.None);
        restore!.ProfileVersion = 0;
        await restores.PutAsync(restoreId.ToString(), restore, CancellationToken.None);

        using var approverClient = factory.CreateClient();
        approverClient.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE", operatorId: "second-operator"));
        using var approval = await SendWriteAsync(approverClient, "POST", $"/ops/restores/{restoreId}/approve",
            """{"resolution":"Isolated verification","evidenceRef":"evidence://restore/stale-binding","verificationMode":"isolated-manifest"}""");

        Assert.Equal(HttpStatusCode.Conflict, approval.StatusCode);
        using var document = JsonDocument.Parse(await approval.Content.ReadAsStringAsync());
        Assert.Equal("RESTORE_EVIDENCE_STALE", document.RootElement.GetProperty("error").GetProperty("code").GetString());
        AssertNoRestoreReports(factory);
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Restore_approval_recovers_a_crashed_report_upload_without_duplicate_side_effects()
    {
        using var factory = new OperationsWebApplicationFactory("Development", true, crashAfterReportUpload: true);
        using var requesterClient = factory.CreateClient();
        requesterClient.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var backup = Assert.Single(await CreateCompletedBackupSetAsync(factory, requesterClient, includeKeyVault: false));
        var restoreId = await CreatePendingRestoreAsync(requesterClient, backup.Id);
        var objects = factory.Services.GetRequiredService<CrashAfterReportUploadObjectStore>();
        using var approverClient = factory.CreateClient();
        approverClient.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE", operatorId: "second-operator"));
        const string evidence = """{"resolution":"Isolated verification","evidenceRef":"evidence://restore/crash-recovery","verificationMode":"isolated-manifest"}""";
        var headers = new Dictionary<string, string> { ["Idempotency-Key"] = "restore-approve-crash-recovery" };

        using var crashed = await SendWriteAsync(approverClient, "POST", $"/ops/restores/{restoreId}/approve",
            evidence, headers);
        Assert.Equal(HttpStatusCode.InternalServerError, crashed.StatusCode);
        var attempted = await factory.Services.GetRequiredService<JsonDocumentStore<RestoreJobRecord>>()
            .GetAsync(restoreId.ToString(), CancellationToken.None);
        Assert.Equal(RestoreJobStates.ApprovalAttempted, attempted!.Status);
        Assert.NotNull(attempted.ApprovalAttemptId);
        Assert.Empty(attempted.ReportRef);
        Assert.Equal(1, objects.ReportUploads);

        using var recovered = await SendWriteAsync(approverClient, "POST", $"/ops/restores/{restoreId}/approve",
            evidence, headers);

        Assert.True(recovered.StatusCode == HttpStatusCode.OK, await recovered.Content.ReadAsStringAsync());
        Assert.Equal(1, objects.ReportUploads);
        using var document = JsonDocument.Parse(await recovered.Content.ReadAsStringAsync());
        Assert.Equal(RestoreJobStates.Verified, document.RootElement.GetProperty("status").GetString());
        var reportRef = document.RootElement.GetProperty("reportRef").GetString()!;
        Assert.Contains($"/attempts/{attempted.ApprovalAttemptId:N}/", reportRef);
        var audits = await factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>()
            .GetAllAsync(CancellationToken.None);
        Assert.Single(audits, audit => audit.Action == "backup.restore_verified");
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(201)]
    public async Task Ops_writes_require_a_bounded_idempotency_key(int? keyLength)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var headers = new Dictionary<string, string>();
        if (keyLength.HasValue)
            headers["Idempotency-Key"] = keyLength.Value == 0 ? string.Empty : new string('k', keyLength.Value);

        using var response = await SendWriteAsync(client, "POST", "/ops/status/refresh", null, headers,
            includeIdempotencyKey: false);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("INVALID_ARGUMENT", document.RootElement.GetProperty("error").GetProperty("code").GetString());
    }

    [Fact]
    public async Task Idempotency_key_replays_grant_creation_and_rejects_a_different_request()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var approval = await factory.Services.GetRequiredService<OperationsService>()
            .IssueTenantApprovalAsync("demo", "read-only", "tenant-owner", 30, CancellationToken.None);
        const string key = "grant-create-lost-response";
        var body = $$"""{"tenantId":"demo","scope":"read-only","minutes":30,"approvalRef":"{{approval.Reference}}"}""";

        using var first = await SendWriteAsync(client, "POST", "/ops/support-grants", body,
            new Dictionary<string, string> { ["Idempotency-Key"] = key });
        using var replay = await SendWriteAsync(client, "POST", "/ops/support-grants", body,
            new Dictionary<string, string> { ["Idempotency-Key"] = key });
        using var conflict = await SendWriteAsync(client, "POST", "/ops/support-grants",
            body.Replace("\"minutes\":30", "\"minutes\":20", StringComparison.Ordinal),
            new Dictionary<string, string> { ["Idempotency-Key"] = key });

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal("true", replay.Headers.GetValues("Idempotency-Replayed").Single());
        Assert.Equal(first.Content.Headers.ContentType?.ToString(), replay.Content.Headers.ContentType?.ToString());
        Assert.Equal(await first.Content.ReadAsStringAsync(), await replay.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        using var conflictDocument = JsonDocument.Parse(await conflict.Content.ReadAsStringAsync());
        Assert.Equal("IDEMPOTENCY_CONFLICT", conflictDocument.RootElement.GetProperty("error").GetProperty("code").GetString());
        var grants = await factory.Services.GetRequiredService<JsonDocumentStore<SupportGrantRecord>>()
            .GetAllAsync(CancellationToken.None);
        Assert.Single(grants);
    }

    [Fact]
    public async Task Idempotency_replay_canonicalizes_route_path_case_and_trailing_slash()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var approval = await factory.Services.GetRequiredService<OperationsService>()
            .IssueTenantApprovalAsync("demo", "read-only", "tenant-owner", 30, CancellationToken.None);
        const string key = "grant-create-path-canonicalization";
        var body = $$"""{"tenantId":"demo","scope":"read-only","minutes":30,"approvalRef":"{{approval.Reference}}"}""";

        using var first = await SendWriteAsync(client, "POST", "/ops/support-grants", body,
            new Dictionary<string, string> { ["Idempotency-Key"] = key });
        using var replay = await SendWriteAsync(client, "POST", "/OPS/SUPPORT-GRANTS/", body,
            new Dictionary<string, string> { ["Idempotency-Key"] = key });

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal("true", replay.Headers.GetValues("Idempotency-Replayed").Single());
        Assert.Equal(await first.Content.ReadAsStringAsync(), await replay.Content.ReadAsStringAsync());
        var grants = await factory.Services.GetRequiredService<JsonDocumentStore<SupportGrantRecord>>()
            .GetAllAsync(CancellationToken.None);
        Assert.Single(grants);
    }

    [Fact]
    public async Task Thrown_not_found_is_unknown_and_same_key_retry_is_not_retried()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        const string key = "retry-after-thrown-not-found";
        const string body = """{"tenantId":"later","scope":"read-only","minutes":30,"approvalRef":"missing"}""";

        using var failed = await SendWriteAsync(client, "POST", "/ops/support-grants", body,
            new Dictionary<string, string> { ["Idempotency-Key"] = key });
        Assert.Equal(HttpStatusCode.NotFound, failed.StatusCode);
        await factory.Services.GetRequiredService<JsonDocumentStore<TenantAccount>>()
            .PutAsync("later", new TenantAccount("later", "Later", "Active", 0, 0), CancellationToken.None);
        await factory.Services.GetRequiredService<JsonDocumentStore<SupportGrantApprovalRecord>>()
            .PutAsync("missing", new SupportGrantApprovalRecord("missing", "later", "read-only",
                DateTimeOffset.UtcNow.AddMinutes(30), "tenant-owner", DateTimeOffset.UtcNow), CancellationToken.None);

        using var retried = await SendWriteAsync(client, "POST", "/ops/support-grants", body,
            new Dictionary<string, string> { ["Idempotency-Key"] = key });

        Assert.Equal(HttpStatusCode.Conflict, retried.StatusCode);
        Assert.False(retried.Headers.Contains("Idempotency-Replayed"));
        using var document = JsonDocument.Parse(await retried.Content.ReadAsStringAsync());
        Assert.Equal("IDEMPOTENCY_IN_PROGRESS", document.RootElement.GetProperty("error").GetProperty("code").GetString());
        Assert.False(document.RootElement.GetProperty("error").GetProperty("retryable").GetBoolean());
        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<SupportGrantRecord>>()
            .GetAllAsync(CancellationToken.None));
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Lost_response_retry_replays_grant_approval_without_duplicate_audit()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE", operatorId: "approver"));
        var service = factory.Services.GetRequiredService<OperationsService>();
        var approval = await service.IssueTenantApprovalAsync("demo", "read-only", "tenant-owner", 30, CancellationToken.None);
        var grant = await service.CreateGrantAsync("demo", "requester", "read-only", 30, approval.Reference, CancellationToken.None);
        const string key = "grant-approve-lost-response";

        using var first = await SendWriteAsync(client, "POST", $"/ops/support-grants/{grant.Id}/approve", null,
            new Dictionary<string, string> { ["Idempotency-Key"] = key });
        using var replay = await SendWriteAsync(client, "POST", $"/ops/support-grants/{grant.Id}/approve", null,
            new Dictionary<string, string> { ["Idempotency-Key"] = key });

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal("true", replay.Headers.GetValues("Idempotency-Replayed").Single());
        Assert.Equal(await first.Content.ReadAsStringAsync(), await replay.Content.ReadAsStringAsync());
        var audits = await factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>()
            .GetAllAsync(CancellationToken.None);
        Assert.Single(audits, audit => audit.Action == "support_grant.approved");
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Lost_response_retry_replays_revocation_without_duplicate_audit()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE", operatorId: "approver"));
        var service = factory.Services.GetRequiredService<OperationsService>();
        var approval = await service.IssueTenantApprovalAsync("demo", "read-only", "tenant-owner", 30, CancellationToken.None);
        var grant = await service.CreateGrantAsync("demo", "requester", "read-only", 30, approval.Reference, CancellationToken.None);
        await service.ApproveGrantAsync(grant.Id, "approver", CancellationToken.None);
        const string key = "grant-revoke-lost-response";

        using var first = await SendWriteAsync(client, "POST", $"/ops/support-grants/{grant.Id}/revoke", null,
            new Dictionary<string, string> { ["Idempotency-Key"] = key });
        using var replay = await SendWriteAsync(client, "POST", $"/ops/support-grants/{grant.Id}/revoke", null,
            new Dictionary<string, string> { ["Idempotency-Key"] = key });

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, replay.StatusCode);
        Assert.Equal("true", replay.Headers.GetValues("Idempotency-Replayed").Single());
        var audits = await factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>()
            .GetAllAsync(CancellationToken.None);
        Assert.Single(audits, audit => audit.Action == "support_grant.revoked");
    }

    [Fact]
    public async Task Lost_response_retry_replays_tenant_status_update_without_double_increment()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        using var tenants = await client.GetAsync("/ops/tenants");
        using var tenantsDocument = JsonDocument.Parse(await tenants.Content.ReadAsStringAsync());
        var version = tenantsDocument.RootElement.GetProperty("items")[0].GetProperty("version").GetInt32();
        const string key = "tenant-status-lost-response";
        var body = $$"""{"status":"Suspended","reason":"Lost response retry","version":{{version}}}""";
        var headers = new Dictionary<string, string>
        {
            ["Idempotency-Key"] = key,
            ["If-Match"] = $"\"{version}\""
        };

        using var first = await SendWriteAsync(client, "PUT", "/ops/tenants/demo/status", body, headers);
        using var replay = await SendWriteAsync(client, "PUT", "/ops/tenants/demo/status", body, headers);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal("true", replay.Headers.GetValues("Idempotency-Replayed").Single());
        Assert.Equal(await first.Content.ReadAsStringAsync(), await replay.Content.ReadAsStringAsync());
        var stored = await factory.Services.GetRequiredService<JsonDocumentStore<TenantAccount>>()
            .GetAsync("demo", CancellationToken.None);
        Assert.Equal(version + 1, stored!.Version);
    }

    [Fact]
    public async Task Concurrent_grant_approvals_consume_the_same_tenant_approval_only_once()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE", operatorId: "approver"));
        var service = factory.Services.GetRequiredService<OperationsService>();
        var approval = await service.IssueTenantApprovalAsync("demo", "read-only", "tenant-owner", 30, CancellationToken.None);
        var firstGrant = await service.CreateGrantAsync("demo", "requester-a", "read-only", 30, approval.Reference, CancellationToken.None);
        var secondGrant = await service.CreateGrantAsync("demo", "requester-b", "read-only", 30, approval.Reference, CancellationToken.None);

        var first = SendWriteAsync(client, "POST", $"/ops/support-grants/{firstGrant.Id}/approve", null);
        var second = SendWriteAsync(client, "POST", $"/ops/support-grants/{secondGrant.Id}/approve", null);
        var responses = await Task.WhenAll(first, second);

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], responses.Select(response => response.StatusCode).OrderBy(status => status));
        var decisions = await factory.Services.GetRequiredService<JsonDocumentStore<SupportGrantDecisionRecord>>()
            .GetAllAsync(CancellationToken.None);
        var decision = Assert.Single(decisions);
        var grants = await factory.Services.GetRequiredService<JsonDocumentStore<SupportGrantRecord>>()
            .GetAllAsync(CancellationToken.None);
        Assert.Single(grants, grant => grant.Status == "Active");
        Assert.Single(grants, grant => grant.Status == "Pending");
        var storedApproval = await factory.Services.GetRequiredService<JsonDocumentStore<SupportGrantApprovalRecord>>()
            .GetAsync(approval.Reference, CancellationToken.None);
        Assert.True(storedApproval!.Used);
        Assert.Equal(decision.Grant.Id, storedApproval.ConsumedByGrantId);
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Grant_activation_recovers_projections_from_the_approval_decision_after_a_crash()
    {
        using var factory = CreateFactory("Development", true);
        var service = factory.Services.GetRequiredService<OperationsService>();
        var approval = await service.IssueTenantApprovalAsync("demo", "read-only", "tenant-owner", 30, CancellationToken.None);
        var grant = await service.CreateGrantAsync("demo", "requester", "read-only", 30, approval.Reference, CancellationToken.None);
        var now = DateTimeOffset.UtcNow;
        var active = grant with { Status = "Active", ApprovedBy = "approver", ApprovedAt = now };
        await factory.Services.GetRequiredService<JsonDocumentStore<SupportGrantDecisionRecord>>()
            .PutAsync(approval.Reference, new SupportGrantDecisionRecord(approval.Reference, active, "Active", "approver", now),
                CancellationToken.None);

        await service.GrantsAsync(new OpsListQuery(), "approver", CancellationToken.None);
        await service.GrantsAsync(new OpsListQuery(), "approver", CancellationToken.None);

        var storedGrant = await factory.Services.GetRequiredService<JsonDocumentStore<SupportGrantRecord>>()
            .GetAsync(grant.Id, CancellationToken.None);
        var storedApproval = await factory.Services.GetRequiredService<JsonDocumentStore<SupportGrantApprovalRecord>>()
            .GetAsync(approval.Reference, CancellationToken.None);
        var audits = await factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>()
            .GetAllAsync(CancellationToken.None);
        Assert.Equal("Active", storedGrant!.Status);
        Assert.True(storedApproval!.Used);
        Assert.Equal(grant.Id, storedApproval.ConsumedByGrantId);
        Assert.Single(audits, audit => audit.Action == "support_grant.approved");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("1")]
    [InlineData("W/\"1\"")]
    [InlineData("\"0\"")]
    [InlineData("\"-1\"")]
    [InlineData("\"01\"")]
    [InlineData("\"1")]
    [InlineData("1\"")]
    [InlineData("\"\"")]
    public async Task Tenant_status_rejects_missing_weak_or_malformed_if_match(string? ifMatch)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var headers = new Dictionary<string, string>();
        if (ifMatch is not null) headers["If-Match"] = ifMatch;

        using var response = await SendWriteAsync(client, "PUT", "/ops/tenants/demo/status",
            """{"status":"Suspended","reason":"Invalid ETag","version":1}""", headers);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("INVALID_ARGUMENT", document.RootElement.GetProperty("error").GetProperty("code").GetString());
    }

    [Fact]
    public async Task Tenant_and_grant_pages_include_global_summaries()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var tenants = factory.Services.GetRequiredService<JsonDocumentStore<TenantAccount>>();
        await tenants.PutAsync("tenant-active", new TenantAccount("tenant-active", "Active Two", "Active", 2, 3), CancellationToken.None);
        await tenants.PutAsync("tenant-suspended", new TenantAccount("tenant-suspended", "Suspended", "Suspended", 5, 2), CancellationToken.None);

        using var tenantResponse = await client.GetAsync("/ops/tenants?status=Active&search=demo&limit=1");
        Assert.Equal(HttpStatusCode.OK, tenantResponse.StatusCode);
        using var tenantDocument = JsonDocument.Parse(await tenantResponse.Content.ReadAsStringAsync());
        Assert.Equal(1, tenantDocument.RootElement.GetProperty("matched_total").GetInt32());
        var tenantSummary = tenantDocument.RootElement.GetProperty("summary");
        Assert.Equal(2, tenantSummary.GetProperty("active").GetInt32());
        Assert.Equal(1, tenantSummary.GetProperty("suspended").GetInt32());
        Assert.Equal(11, tenantSummary.GetProperty("totalEmployees").GetInt32());
        Assert.Equal(6, tenantSummary.GetProperty("totalRunners").GetInt32());

        var grants = factory.Services.GetRequiredService<JsonDocumentStore<SupportGrantRecord>>();
        var now = DateTimeOffset.UtcNow;
        await grants.PutAsync("grant-pending", new SupportGrantRecord("grant-pending", "demo", "operator", "read-only", now.AddMinutes(30), "Pending") { CreatedAt = now }, CancellationToken.None);
        await grants.PutAsync("grant-active", new SupportGrantRecord("grant-active", "demo", "operator", "read-only", now.AddMinutes(30), "Active") { CreatedAt = now }, CancellationToken.None);
        await grants.PutAsync("grant-expired", new SupportGrantRecord("grant-expired", "demo", "operator", "read-only", now.AddMinutes(-1), "Active") { CreatedAt = now }, CancellationToken.None);
        await grants.PutAsync("grant-revoked", new SupportGrantRecord("grant-revoked", "demo", "operator", "read-only", now.AddMinutes(30), "Revoked") { CreatedAt = now }, CancellationToken.None);

        using var grantResponse = await client.GetAsync("/ops/support-grants?status=Pending&search=grant-pending&limit=1");
        Assert.Equal(HttpStatusCode.OK, grantResponse.StatusCode);
        using var grantDocument = JsonDocument.Parse(await grantResponse.Content.ReadAsStringAsync());
        Assert.Equal(1, grantDocument.RootElement.GetProperty("matched_total").GetInt32());
        var grantSummary = grantDocument.RootElement.GetProperty("summary");
        Assert.Equal(1, grantSummary.GetProperty("pending").GetInt32());
        Assert.Equal(1, grantSummary.GetProperty("active").GetInt32());
        Assert.Equal(1, grantSummary.GetProperty("expired").GetInt32());
        Assert.Equal(1, grantSummary.GetProperty("revoked").GetInt32());
        Assert.Equal(4, grantSummary.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Tenant_keyset_cursor_ignores_inserts_and_deletes_between_pages()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var tenants = factory.Services.GetRequiredService<JsonDocumentStore<TenantAccount>>();
        var now = DateTimeOffset.UtcNow;
        foreach (var id in new[] { "tie-a", "tie-b", "tie-c" })
            await tenants.PutAsync(id, new TenantAccount(id, "Same", "Active", 1, 0) { UpdatedAt = now }, CancellationToken.None);

        using var first = await client.GetAsync("/ops/tenants?search=same&sort=name&direction=asc&limit=1");
        using var firstDocument = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        Assert.Equal("tie-a", firstDocument.RootElement.GetProperty("items")[0].GetProperty("id").GetString());
        var cursor = firstDocument.RootElement.GetProperty("next_cursor").GetString()!;
        await tenants.PutAsync("tie-aa", new TenantAccount("tie-aa", "Same", "Active", 1, 0) { UpdatedAt = now }, CancellationToken.None);
        await tenants.DeleteAsync("tie-a", CancellationToken.None);

        using var second = await client.GetAsync($"/ops/tenants?search=same&sort=name&direction=asc&limit=1&cursor={Uri.EscapeDataString(cursor)}");
        using var secondDocument = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
        Assert.Equal("tie-b", secondDocument.RootElement.GetProperty("items")[0].GetProperty("id").GetString());
    }

    [Fact]
    public async Task Grant_keyset_cursor_ignores_inserts_and_deletes_between_pages()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var grants = factory.Services.GetRequiredService<JsonDocumentStore<SupportGrantRecord>>();
        var createdAt = DateTimeOffset.UtcNow.AddMinutes(-5);
        foreach (var id in new[] { "grant-a", "grant-b", "grant-c" })
            await grants.PutAsync(id, new SupportGrantRecord(id, "demo", "operator", "read-only", createdAt.AddMinutes(30), "Pending") { CreatedAt = createdAt }, CancellationToken.None);

        using var first = await client.GetAsync("/ops/support-grants?search=grant-&sort=createdAt&direction=asc&limit=1");
        using var firstDocument = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        Assert.Equal("grant-a", firstDocument.RootElement.GetProperty("items")[0].GetProperty("id").GetString());
        var cursor = firstDocument.RootElement.GetProperty("next_cursor").GetString()!;
        await grants.PutAsync("grant-aa", new SupportGrantRecord("grant-aa", "demo", "operator", "read-only", createdAt.AddMinutes(30), "Pending") { CreatedAt = createdAt }, CancellationToken.None);
        await grants.DeleteAsync("grant-a", CancellationToken.None);

        using var second = await client.GetAsync($"/ops/support-grants?search=grant-&sort=createdAt&direction=asc&limit=1&cursor={Uri.EscapeDataString(cursor)}");
        using var secondDocument = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
        Assert.Equal("grant-b", secondDocument.RootElement.GetProperty("items")[0].GetProperty("id").GetString());
    }

    [Fact]
    public async Task OpenAPI_exposes_versioned_backup_and_bounded_restore_contracts()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");
        Assert.True(paths.TryGetProperty("/ops/backup-profile", out var profilePath));
        Assert.True(profilePath.TryGetProperty("put", out _));
        Assert.True(paths.TryGetProperty("/ops/backup-profile/validate", out _));
        Assert.False(paths.TryGetProperty("/ops/backups", out var backupsPath) && backupsPath.TryGetProperty("put", out _));
        Assert.True(paths.TryGetProperty("/ops/backup-jobs", out var backupJobsPath));
        Assert.Contains("profile_id", backupJobsPath.GetProperty("get").GetProperty("parameters").EnumerateArray()
            .Select(parameter => parameter.GetProperty("name").GetString()));
        Assert.True(paths.TryGetProperty("/ops/restores", out var restoresPath));
        Assert.Contains("profile_id", restoresPath.GetProperty("get").GetProperty("parameters").EnumerateArray()
            .Select(parameter => parameter.GetProperty("name").GetString()));

        var updateProfile = profilePath.GetProperty("put");
        var backupCoverage = paths.GetProperty("/ops/backup-coverage/{profileId}").GetProperty("get");
        var requestRestore = restoresPath.GetProperty("post");
        var approveRestore = paths.GetProperty("/ops/restores/{id}/approve").GetProperty("post");
        foreach (var operation in new[] { updateProfile, backupCoverage, backupJobsPath.GetProperty("get"),
                     requestRestore, approveRestore, restoresPath.GetProperty("get") })
        {
            Assert.Equal("#/components/schemas/OpsErrorResponse", operation.GetProperty("responses")
                .GetProperty("400").GetProperty("content").GetProperty("application/json")
                .GetProperty("schema").GetProperty("$ref").GetString());
        }
        foreach (var operation in new[] { updateProfile, requestRestore, approveRestore })
        {
            Assert.Equal("#/components/schemas/OpsErrorResponse", operation.GetProperty("responses")
                .GetProperty("422").GetProperty("content").GetProperty("application/json")
                .GetProperty("schema").GetProperty("$ref").GetString());
        }

        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        Assert.True(schemas.GetProperty("BackupProfileUpdateRequest").GetProperty("properties")
            .TryGetProperty("expectedVersion", out _));
        Assert.True(schemas.GetProperty("RestoreApprovalRequest").GetProperty("properties")
            .TryGetProperty("evidenceRef", out _));
        var backupJobProperties = schemas.GetProperty("BackupJobRecord").GetProperty("properties");
        Assert.True(backupJobProperties.TryGetProperty("snapshotAt", out _));
        Assert.True(backupJobProperties.TryGetProperty("evidenceScope", out _));
        Assert.True(backupJobProperties.TryGetProperty("targetRef", out _));
        Assert.True(schemas.GetProperty("RestoreJobRecord").GetProperty("properties")
            .TryGetProperty("measurementStatus", out _));
        Assert.True(schemas.GetProperty("BackupJobPage").GetProperty("properties")
            .TryGetProperty("snapshot_at", out _));
        Assert.True(schemas.GetProperty("RestoreJobPage").GetProperty("properties")
            .TryGetProperty("truncated", out _));
    }

    [Fact]
    public async Task OpenAPI_declares_required_ops_mutation_headers()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");
        var writeMethods = new[] { "post", "put", "patch", "delete" };

        foreach (var path in paths.EnumerateObject().Where(path => path.Name.StartsWith("/ops", StringComparison.Ordinal)))
        {
            foreach (var method in writeMethods)
            {
                if (!path.Value.TryGetProperty(method, out var operation)) continue;
                var parameters = operation.TryGetProperty("parameters", out var parameterElement)
                    ? parameterElement.EnumerateArray()
                        .Where(parameter => parameter.GetProperty("in").GetString() == "header")
                        .ToArray()
                    : [];
                var idempotency = parameters.SingleOrDefault(parameter =>
                    parameter.GetProperty("name").GetString() == "Idempotency-Key");
                if (path.Name == "/ops/backup-profile/validate")
                    Assert.Equal(JsonValueKind.Undefined, idempotency.ValueKind);
                else
                {
                    Assert.True(idempotency.ValueKind == JsonValueKind.Object,
                        $"{method} {path.Name} lacks required Idempotency-Key.");
                    Assert.True(idempotency.GetProperty("required").GetBoolean());
                    Assert.Equal(1, idempotency.GetProperty("schema").GetProperty("minLength").GetInt32());
                    Assert.Equal(200, idempotency.GetProperty("schema").GetProperty("maxLength").GetInt32());
                }

                if (path.Name is "/ops/tenants/{id}/status" or "/ops/backup-profile" or "/ops/observability/slos/{name}")
                {
                    var ifMatch = parameters.SingleOrDefault(parameter =>
                        parameter.GetProperty("name").GetString() == "If-Match");
                    Assert.True(ifMatch.ValueKind == JsonValueKind.Object, $"{method} {path.Name} lacks If-Match.");
                    Assert.True(ifMatch.GetProperty("required").GetBoolean());
                    Assert.Equal("^\"[1-9][0-9]*\"$", ifMatch.GetProperty("schema").GetProperty("pattern").GetString());
                    Assert.Equal(3, ifMatch.GetProperty("schema").GetProperty("minLength").GetInt32());
                    Assert.Equal(12, ifMatch.GetProperty("schema").GetProperty("maxLength").GetInt32());
                    var precondition = operation.GetProperty("responses").GetProperty("412");
                    Assert.Equal("#/components/schemas/OpsErrorResponse",
                        precondition.GetProperty("content").GetProperty("application/json")
                            .GetProperty("schema").GetProperty("$ref").GetString());
                }
            }
        }
    }

    [Fact]
    public async Task OpenAPI_exposes_tenant_and_grant_page_summaries()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json");
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        var tenantPage = schemas.GetProperty("TenantPage");
        var grantPage = schemas.GetProperty("GrantPage");
        Assert.Equal("#/components/schemas/TenantListSummary", tenantPage.GetProperty("properties").GetProperty("summary").GetProperty("$ref").GetString());
        Assert.Equal("#/components/schemas/GrantListSummary", grantPage.GetProperty("properties").GetProperty("summary").GetProperty("$ref").GetString());
        Assert.True(schemas.GetProperty("TenantListSummary").GetProperty("properties").TryGetProperty("totalEmployees", out _));
        Assert.True(schemas.GetProperty("GrantListSummary").GetProperty("properties").TryGetProperty("pending", out _));
    }

    [Fact]
    public async Task Idempotency_records_are_scoped_to_the_authenticated_operator()
    {
        using var factory = CreateFactory("Development", true);
        using var firstOperator = factory.CreateClient();
        using var secondOperator = factory.CreateClient();
        firstOperator.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE", operatorId: "operator-a"));
        secondOperator.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE", operatorId: "operator-b"));
        const string key = "operator-scoped-key";
        const string body = """{"status":"Suspended","reason":"Operator scoped","version":1}""";
        var headers = new Dictionary<string, string>
        {
            ["Idempotency-Key"] = key,
            ["If-Match"] = "\"1\""
        };

        using var first = await SendWriteAsync(firstOperator, "PUT", "/ops/tenants/demo/status", body, headers);
        using var second = await SendWriteAsync(secondOperator, "PUT", "/ops/tenants/demo/status", body, headers);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, second.StatusCode);
        Assert.False(second.Headers.Contains("Idempotency-Replayed"));
        using var document = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
        Assert.Equal("VERSION_CONFLICT", document.RootElement.GetProperty("error").GetProperty("code").GetString());
    }

    [Fact]
    public async Task Idempotency_reservation_is_atomic_for_concurrent_requests()
    {
        var path = Path.Combine(Path.GetTempPath(), $"regent-ops-idempotency-{Guid.NewGuid():N}.json");
        var store = new JsonDocumentStore<OpsIdempotencyRecord>(path);
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var middleware = new OpsIdempotencyMiddleware(async context =>
        {
            Interlocked.Increment(ref calls);
            entered.TrySetResult();
            await release.Task;
            context.Response.StatusCode = StatusCodes.Status204NoContent;
        }, store, TimeProvider.System);
        var firstContext = CreateIdempotencyContext(services, "concurrent-key");
        var secondContext = CreateIdempotencyContext(services, "concurrent-key");

        var first = middleware.InvokeAsync(firstContext);
        await entered.Task;
        await middleware.InvokeAsync(secondContext);

        Assert.Equal(StatusCodes.Status409Conflict, secondContext.Response.StatusCode);
        secondContext.Response.Body.Position = 0;
        using var document = JsonDocument.Parse(await new StreamReader(secondContext.Response.Body).ReadToEndAsync());
        Assert.Equal("IDEMPOTENCY_IN_PROGRESS", document.RootElement.GetProperty("error").GetProperty("code").GetString());
        release.TrySetResult();
        await first;
        Assert.Equal(1, calls);
        File.Delete(path);
    }

    private static DefaultHttpContext CreateIdempotencyContext(IServiceProvider services, string key)
    {
        var context = new DefaultHttpContext { RequestServices = services };
        context.Request.Method = "POST";
        context.Request.Path = "/ops/test";
        context.Request.Headers["Idempotency-Key"] = key;
        context.Request.Body = new MemoryStream();
        context.Response.Body = new MemoryStream();
        context.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, "operator")], "test"));
        return context;
    }

    private static RouteEndpoint[] GetOpsEndpoints(WebApplicationFactory<Program> factory) =>
        factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText is string route
                && (route == "/ops" || route.StartsWith("/ops/", StringComparison.Ordinal)))
            .ToArray();

    private static string[] GetOpsGetPaths(WebApplicationFactory<Program> factory) =>
        GetOpsEndpoints(factory)
            .Where(endpoint => HasMethod(endpoint, HttpMethods.Get))
            .Select(endpoint => endpoint.RoutePattern.RawText!
                .Replace("{profileId}", "default", StringComparison.Ordinal)
                .Replace("{id:guid}", "11111111-1111-1111-1111-111111111111", StringComparison.Ordinal)
                .Replace("{name}", "browser_api_availability", StringComparison.Ordinal)
                .Replace("{id}", "demo", StringComparison.Ordinal))
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToArray();

    private static async Task<HttpResponseMessage> SendWriteAsync(HttpClient client, string method, string path, string? json,
        IReadOnlyDictionary<string, string>? headers = null, bool includeIdempotencyKey = true)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (json is not null) request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        if (headers is not null)
            foreach (var (name, value) in headers) request.Headers.TryAddWithoutValidation(name, value);
        if (includeIdempotencyKey && (headers is null || !headers.ContainsKey("Idempotency-Key")))
            request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        return await client.SendAsync(request);
    }

    private static OperationsWebApplicationFactory CreateFactory(string environment, bool? allowDemoLogin,
        string? telemetryIngestToken = "operations-tests-only") =>
        new(environment, allowDemoLogin, telemetryIngestToken: telemetryIngestToken);

    private static async Task<Guid> CreatePendingRestoreAsync(HttpClient client, Guid backupId,
        string scope = "Full", string? tenantId = null)
    {
        var tenantJson = tenantId is null ? string.Empty : $",\"tenantId\":{JsonSerializer.Serialize(tenantId)}";
        using var response = await SendWriteAsync(client, "POST", "/ops/restores",
            $$"""{"backupIds":["{{backupId}}"],"scope":"{{scope}}"{{tenantJson}}}""");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("id").GetGuid();
    }

    private static void AssertNoRestoreReports(OperationsWebApplicationFactory factory)
    {
        var reports = Path.Combine(factory.DataPath, "objects", "restores");
        Assert.False(Directory.Exists(reports) && Directory.EnumerateFiles(reports, "*", SearchOption.AllDirectories).Any());
    }

    private async Task<IReadOnlyList<(Guid Id, string Component)>> CreateCompletedBackupSetAsync(
        OperationsWebApplicationFactory factory, HttpClient client, bool includeKeyVault)
    {
        var components = includeKeyVault ? "rustfs,keyvault,restore_drills" : "rustfs,restore_drills";
        var keyVault = includeKeyVault ? "true" : "false";
        if (includeKeyVault) await File.WriteAllTextAsync(Path.Combine(factory.SourcePath, "keyvault.json"), "{}");
        using var configure = await SendWriteAsync(client, "PUT", "/ops/backup-profile",
            $$"""
            {
              "profile": {
                "id": "default", "deploymentId": "local", "enabled": true,
                "components": "{{components}}", "retentionDays": 35,
                "rustFs": true, "keyVault": {{keyVault}}, "restoreDrills": true,
                "schedule": "daily", "targetRef": "", "version": 1
              },
              "expectedVersion": 1,
              "reason": "Enable focused backup test profile"
            }
            """, new Dictionary<string, string> { ["If-Match"] = "\"1\"" });
        Assert.Equal(HttpStatusCode.OK, configure.StatusCode);
        using var run = await SendWriteAsync(client, "POST", "/ops/backups/run", """{"profileId":"default"}""");
        Assert.Equal(HttpStatusCode.OK, run.StatusCode);
        using var document = JsonDocument.Parse(await run.Content.ReadAsStringAsync());
        var jobs = document.RootElement.EnumerateArray()
            .Select(job => (Id: job.GetProperty("id").GetGuid(), Component: job.GetProperty("component").GetString()!,
                Status: job.GetProperty("status").GetString()))
            .ToArray();
        Assert.Equal(includeKeyVault ? 2 : 1, jobs.Length);
        Assert.Contains(jobs, job => job.Component == "rustfs");
        Assert.All(jobs, job => Assert.Equal("Completed", job.Status));
        return jobs.Select(job => (job.Id, job.Component)).ToArray();
    }

    private static string CreateCookie(WebApplicationFactory<Program> factory, string role, string cookieName = "regent.ops",
        string? operatorId = "test-operator", IReadOnlyList<string>? roles = null,
        IReadOnlyList<string>? capabilities = null, string sessionKind = "Operator",
        string authMethod = "Cookie", string? email = "operator@example.test",
        string? displayName = "Test Operator", string? emergencyGrantId = null, string? duplicateClaim = null)
    {
        var claims = new List<Claim>
        {
            new("auth_method", authMethod),
            new("session_kind", sessionKind)
        };
        if (!string.IsNullOrWhiteSpace(operatorId)) claims.Add(new Claim(ClaimTypes.NameIdentifier, operatorId));
        if (!string.IsNullOrWhiteSpace(email)) claims.Add(new Claim(ClaimTypes.Email, email));
        if (!string.IsNullOrWhiteSpace(displayName)) claims.Add(new Claim(ClaimTypes.Name, displayName));
        if (duplicateClaim is not null) claims.Add(new Claim(duplicateClaim, "duplicate-value"));
        if (!string.IsNullOrWhiteSpace(emergencyGrantId)) claims.Add(new Claim("emergency_grant_id", emergencyGrantId));
        claims.AddRange((roles ?? [role]).Select(value => new Claim(ClaimTypes.Role, value)));
        claims.AddRange((capabilities ?? []).Select(value => new Claim("capability", value)));
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
        var options = factory.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(CookieAuthenticationDefaults.AuthenticationScheme);
        var ticket = options.TicketDataFormat.Protect(
            new AuthenticationTicket(principal, CookieAuthenticationDefaults.AuthenticationScheme));
        return $"{cookieName}={Uri.EscapeDataString(ticket)}";
    }

    public sealed class CrashAfterReportUploadObjectStore(LocalFileObjectStore inner) : IObjectStore
    {
        private int failAfterUpload = 1;

        public int ReportUploads { get; private set; }

        public async Task<StoredObject> PutAsync(ObjectUploadRequest request, CancellationToken cancellationToken)
        {
            var stored = await inner.PutAsync(request, cancellationToken);
            if (stored.ObjectKey.Contains("/attempts/", StringComparison.Ordinal))
            {
                ReportUploads++;
                if (Interlocked.Exchange(ref failAfterUpload, 0) == 1)
                    throw new TimeoutException("Simulated crash after the restore report was stored.");
            }
            return stored;
        }

        public Task<StoredObject?> GetMetadataAsync(string objectKey, CancellationToken cancellationToken) =>
            inner.GetMetadataAsync(objectKey, cancellationToken);

        public Task<Stream?> OpenReadAsync(string objectKey, CancellationToken cancellationToken) =>
            inner.OpenReadAsync(objectKey, cancellationToken);

        public Task<bool> DeleteAsync(string objectKey, CancellationToken cancellationToken) =>
            inner.DeleteAsync(objectKey, cancellationToken);

        public Task<int> DeletePrefixAsync(string prefix, CancellationToken cancellationToken) =>
            inner.DeletePrefixAsync(prefix, cancellationToken);

        public Task<bool> IsPrefixEmptyAsync(string prefix, CancellationToken cancellationToken) =>
            inner.IsPrefixEmptyAsync(prefix, cancellationToken);
    }

    public sealed class MutableTimeProvider : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UtcNow;

        public DateTimeOffset UtcNow
        {
            get => now;
            set => now = value;
        }

        public TimeSpan AutoAdvance { get; set; }
        public int CallCount { get; private set; }
        public Action? OnGetUtcNow { get; set; }

        public void ResetCallCount() => CallCount = 0;

        public override DateTimeOffset GetUtcNow()
        {
            CallCount++;
            OnGetUtcNow?.Invoke();
            var current = now;
            now += AutoAdvance;
            return current;
        }
    }

    private sealed class OperationsWebApplicationFactory : WebApplicationFactory<Program>
    {
        private readonly string _environment;
        private readonly bool? _allowDemoLogin;
        private readonly bool _useMutableClock;
        private readonly bool _crashAfterReportUpload;
        private readonly string? _telemetryIngestToken;
        private readonly int _retainedSampleLimit;
        private readonly int _browserRateLimitPermitLimit;
        private readonly int _browserRateLimitWindowSeconds;
        private readonly Action<IServiceCollection>? _configureTestServices;
        private readonly string _dataPath = Path.Combine(Path.GetTempPath(), $"regent-operations-tests-{Guid.NewGuid():N}");
        private readonly string _sourcePath;
        private readonly MutableTimeProvider _clock = new();

        public string SourcePath => _sourcePath;
        public string DataPath => _dataPath;
        public MutableTimeProvider Clock => _clock;

        public OperationsWebApplicationFactory(string environment, bool? allowDemoLogin, bool useMutableClock = false,
            bool crashAfterReportUpload = false, string? telemetryIngestToken = "operations-tests-only",
            Action<IServiceCollection>? configureTestServices = null, int retainedSampleLimit = 100_000,
            int browserRateLimitPermitLimit = 60, int browserRateLimitWindowSeconds = 60)
        {
            _environment = environment;
            _allowDemoLogin = allowDemoLogin;
            _useMutableClock = useMutableClock;
            _crashAfterReportUpload = crashAfterReportUpload;
            _telemetryIngestToken = telemetryIngestToken;
            _retainedSampleLimit = retainedSampleLimit;
            _browserRateLimitPermitLimit = browserRateLimitPermitLimit;
            _browserRateLimitWindowSeconds = browserRateLimitWindowSeconds;
            _configureTestServices = configureTestServices;
            _sourcePath = Path.Combine(_dataPath, "source");
            Directory.CreateDirectory(_dataPath);
            Directory.CreateDirectory(Path.Combine(_sourcePath, "objects"));
            File.WriteAllText(Path.Combine(_sourcePath, "objects", ".snapshot-verified"), "verified");
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(_environment);
            builder.UseSetting("Data:OperationsPath", _dataPath);
            builder.UseSetting("Backup:SourceRoot", _sourcePath);
            builder.UseSetting("Telemetry:IngestToken", _telemetryIngestToken ?? string.Empty);
            builder.UseSetting("Telemetry:RetainedSampleLimit", _retainedSampleLimit.ToString());
            builder.UseSetting("Telemetry:BrowserRateLimitPermitLimit", _browserRateLimitPermitLimit.ToString());
            builder.UseSetting("Telemetry:BrowserRateLimitWindowSeconds", _browserRateLimitWindowSeconds.ToString());
            if (_environment.Equals("Production", StringComparison.OrdinalIgnoreCase))
                builder.UseSetting("Operations:PublicOrigin", "https://ops.example.test");
            if (_allowDemoLogin.HasValue)
                builder.UseSetting("Operations:AllowDemoLogin", _allowDemoLogin.Value.ToString());
            if (_useMutableClock)
                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton<TimeProvider>(_clock);
                });
            if (_configureTestServices is not null) builder.ConfigureTestServices(_configureTestServices);
            if (_crashAfterReportUpload)
                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<IObjectStore>();
                    services.AddSingleton<CrashAfterReportUploadObjectStore>();
                    services.AddSingleton<IObjectStore>(provider =>
                        provider.GetRequiredService<CrashAfterReportUploadObjectStore>());
                });
        }

        protected override void Dispose(bool disposing)
        {
            try
            {
                base.Dispose(disposing);
            }
            finally
            {
                if (disposing && Directory.Exists(_dataPath)) Directory.Delete(_dataPath, recursive: true);
            }
        }
    }
}
