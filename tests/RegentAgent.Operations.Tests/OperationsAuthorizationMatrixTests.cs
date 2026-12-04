using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using RegentAgent.Contracts.Operations;
using RegentAgent.Operations;
using RegentAgent.Storage;
using Xunit;

namespace RegentAgent.Operations.Tests;

public sealed partial class OperationsApiTests
{
    private static readonly IReadOnlyList<string> AllCapabilities =
    [
        OperatorAuthorization.SessionReadCapability, OperatorAuthorization.TenantsReadCapability,
        OperatorAuthorization.TenantsWriteCapability, OperatorAuthorization.SupportReadCapability,
        OperatorAuthorization.SupportWriteCapability, OperatorAuthorization.PlatformReadCapability,
        OperatorAuthorization.PlatformWriteCapability, OperatorAuthorization.ObservabilityReadCapability,
        OperatorAuthorization.ObservabilityWriteCapability, OperatorAuthorization.BackupsReadCapability,
        OperatorAuthorization.BackupsWriteCapability, OperatorAuthorization.RestoresRequestCapability,
        OperatorAuthorization.RestoresApproveCapability, OperatorAuthorization.AuditReadCapability
    ];

    private static readonly Dictionary<string, string[]> ExpectedRoleCapabilities = new(StringComparer.Ordinal)
    {
        ["Ops Viewer"] = [OperatorAuthorization.SessionReadCapability, OperatorAuthorization.TenantsReadCapability,
            OperatorAuthorization.SupportReadCapability, OperatorAuthorization.PlatformReadCapability,
            OperatorAuthorization.ObservabilityReadCapability, OperatorAuthorization.BackupsReadCapability],
        ["TenantAdmin"] = [OperatorAuthorization.SessionReadCapability, OperatorAuthorization.TenantsReadCapability,
            OperatorAuthorization.TenantsWriteCapability],
        ["SRE"] = AllCapabilities.ToArray(),
        ["OperationsAdmin"] = AllCapabilities.ToArray(),
        ["SecurityAuditor"] = [OperatorAuthorization.SessionReadCapability, OperatorAuthorization.SupportReadCapability,
            OperatorAuthorization.PlatformReadCapability, OperatorAuthorization.ObservabilityReadCapability,
            OperatorAuthorization.AuditReadCapability],
        ["BillingAdmin"] = [OperatorAuthorization.SessionReadCapability],
        ["BreakGlassOperator"] = [OperatorAuthorization.SessionReadCapability]
    };

    public static TheoryData<string, string, string> ReadDomainCases => new()
    {
        { "Ops Viewer", "tenants", "/ops/tenants" },
        { "Ops Viewer", "support", "/ops/support-grants" },
        { "Ops Viewer", "platform", "/ops/status" },
        { "Ops Viewer", "observability", "/ops/observability/profile" },
        { "Ops Viewer", "backups", "/ops/backups" },
        { "Ops Viewer", "audit", "/ops/audit" },
        { "TenantAdmin", "tenants", "/ops/tenants" },
        { "TenantAdmin", "support", "/ops/support-grants" },
        { "TenantAdmin", "platform", "/ops/status" },
        { "TenantAdmin", "observability", "/ops/observability/profile" },
        { "TenantAdmin", "backups", "/ops/backups" },
        { "TenantAdmin", "audit", "/ops/audit" },
        { "SRE", "tenants", "/ops/tenants" },
        { "SRE", "support", "/ops/support-grants" },
        { "SRE", "platform", "/ops/status" },
        { "SRE", "observability", "/ops/observability/profile" },
        { "SRE", "backups", "/ops/backups" },
        { "SRE", "audit", "/ops/audit" },
        { "OperationsAdmin", "tenants", "/ops/tenants" },
        { "OperationsAdmin", "support", "/ops/support-grants" },
        { "OperationsAdmin", "platform", "/ops/status" },
        { "OperationsAdmin", "observability", "/ops/observability/profile" },
        { "OperationsAdmin", "backups", "/ops/backups" },
        { "OperationsAdmin", "audit", "/ops/audit" },
        { "SecurityAuditor", "tenants", "/ops/tenants" },
        { "SecurityAuditor", "support", "/ops/support-grants" },
        { "SecurityAuditor", "platform", "/ops/status" },
        { "SecurityAuditor", "observability", "/ops/observability/profile" },
        { "SecurityAuditor", "backups", "/ops/backups" },
        { "SecurityAuditor", "audit", "/ops/audit" },
        { "BillingAdmin", "tenants", "/ops/tenants" },
        { "BillingAdmin", "support", "/ops/support-grants" },
        { "BillingAdmin", "platform", "/ops/status" },
        { "BillingAdmin", "observability", "/ops/observability/profile" },
        { "BillingAdmin", "backups", "/ops/backups" },
        { "BillingAdmin", "audit", "/ops/audit" },
        { "BreakGlassOperator", "tenants", "/ops/tenants" },
        { "BreakGlassOperator", "support", "/ops/support-grants" },
        { "BreakGlassOperator", "platform", "/ops/status" },
        { "BreakGlassOperator", "observability", "/ops/observability/profile" },
        { "BreakGlassOperator", "backups", "/ops/backups" },
        { "BreakGlassOperator", "audit", "/ops/audit" }
    };

    public static TheoryData<string, string, string, string> WriteDomainCases => new()
    {
        { "Ops Viewer", "tenants", "PUT", "/ops/tenants/demo/status" },
        { "Ops Viewer", "support", "POST", "/ops/support-grants" },
        { "Ops Viewer", "platform", "POST", "/ops/incidents" },
        { "Ops Viewer", "backups", "PUT", "/ops/backup-profile" },
        { "Ops Viewer", "restores", "POST", "/ops/restores" },
        { "Ops Viewer", "observability", "POST", "/ops/observability/slos" },
        { "TenantAdmin", "tenants", "PUT", "/ops/tenants/demo/status" },
        { "TenantAdmin", "support", "POST", "/ops/support-grants" },
        { "TenantAdmin", "platform", "POST", "/ops/incidents" },
        { "TenantAdmin", "backups", "PUT", "/ops/backup-profile" },
        { "TenantAdmin", "restores", "POST", "/ops/restores" },
        { "TenantAdmin", "observability", "POST", "/ops/observability/slos" },
        { "SRE", "tenants", "PUT", "/ops/tenants/demo/status" },
        { "SRE", "support", "POST", "/ops/support-grants" },
        { "SRE", "platform", "POST", "/ops/incidents" },
        { "SRE", "backups", "PUT", "/ops/backup-profile" },
        { "SRE", "restores", "POST", "/ops/restores" },
        { "SRE", "observability", "POST", "/ops/observability/slos" },
        { "OperationsAdmin", "tenants", "PUT", "/ops/tenants/demo/status" },
        { "OperationsAdmin", "support", "POST", "/ops/support-grants" },
        { "OperationsAdmin", "platform", "POST", "/ops/incidents" },
        { "OperationsAdmin", "backups", "PUT", "/ops/backup-profile" },
        { "OperationsAdmin", "restores", "POST", "/ops/restores" },
        { "OperationsAdmin", "observability", "POST", "/ops/observability/slos" },
        { "SecurityAuditor", "tenants", "PUT", "/ops/tenants/demo/status" },
        { "SecurityAuditor", "support", "POST", "/ops/support-grants" },
        { "SecurityAuditor", "platform", "POST", "/ops/incidents" },
        { "SecurityAuditor", "backups", "PUT", "/ops/backup-profile" },
        { "SecurityAuditor", "restores", "POST", "/ops/restores" },
        { "SecurityAuditor", "observability", "POST", "/ops/observability/slos" },
        { "BillingAdmin", "tenants", "PUT", "/ops/tenants/demo/status" },
        { "BillingAdmin", "support", "POST", "/ops/support-grants" },
        { "BillingAdmin", "platform", "POST", "/ops/incidents" },
        { "BillingAdmin", "backups", "PUT", "/ops/backup-profile" },
        { "BillingAdmin", "restores", "POST", "/ops/restores" },
        { "BillingAdmin", "observability", "POST", "/ops/observability/slos" },
        { "BreakGlassOperator", "tenants", "PUT", "/ops/tenants/demo/status" },
        { "BreakGlassOperator", "support", "POST", "/ops/support-grants" },
        { "BreakGlassOperator", "platform", "POST", "/ops/incidents" },
        { "BreakGlassOperator", "backups", "PUT", "/ops/backup-profile" },
        { "BreakGlassOperator", "restores", "POST", "/ops/restores" },
        { "BreakGlassOperator", "observability", "POST", "/ops/observability/slos" }
    };

    [Theory]
    [MemberData(nameof(ReadDomainCases))]
    public async Task Read_domain_matrix_is_explicit_and_default_deny(string role, string domain, string path)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, role));

        using var response = await client.GetAsync(path);

        var allowed = ExpectedRoleCapabilities[role].Contains($"{domain}.read", StringComparer.Ordinal);
        Assert.Equal(allowed ? HttpStatusCode.OK : HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(WriteDomainCases))]
    public async Task Write_domain_matrix_does_not_infer_authority_from_read_access(string role, string domain,
        string method, string path)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, role));

        using var response = await SendWriteAsync(client, method, path, "{}",
            new Dictionary<string, string> { ["If-Match"] = "\"1\"" });

        var capability = domain == "restores" ? OperatorAuthorization.RestoresRequestCapability : $"{domain}.write";
        var allowed = ExpectedRoleCapabilities[role].Contains(capability, StringComparer.Ordinal);
        if (allowed) Assert.NotEqual(HttpStatusCode.Forbidden, response.StatusCode);
        else Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("Tenant", "Cookie", "operator@example.test", "Test Operator", "SRE", null)]
    [InlineData("Operator", "", "operator@example.test", "Test Operator", "SRE", null)]
    [InlineData("Operator", "Cookie", null, "Test Operator", "SRE", null)]
    [InlineData("Operator", "Cookie", "operator@example.test", null, "SRE", null)]
    [InlineData("Operator", "Cookie", "operator@example.test", "Test Operator", "UnknownRole", null)]
    [InlineData("Operator", "Cookie", "operator@example.test", "Test Operator", "SRE", "UnknownRole")]
    public async Task Malformed_operator_sessions_fail_closed(string sessionKind, string authMethod, string? email,
        string? displayName, string role, string? extraRole)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, role, sessionKind: sessionKind,
            authMethod: authMethod, email: email, displayName: displayName,
            roles: extraRole is null ? [role] : [role, extraRole]));

        using var response = await client.GetAsync("/ops/auth/me");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("sre")]
    [InlineData("Sre")]
    [InlineData("operationsadmin")]
    [InlineData("Operationsadmin")]
    [InlineData("ops viewer")]
    [InlineData("OpsViewer")]
    [InlineData("tenantadmin")]
    [InlineData("securityauditor")]
    [InlineData("billingadmin")]
    [InlineData("breakglassoperator")]
    public async Task Operator_role_claims_require_exact_ordinal_canonical_values(string role)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, role));

        using var response = await client.GetAsync("/ops/auth/me");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("SRE", "SRE")]
    [InlineData("SRE", "sre")]
    [InlineData("TenantAdmin", "SecurityAuditor", "tenantadmin")]
    public async Task Duplicate_or_case_variant_operator_role_claims_fail_closed(params string[] roles)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, roles[0], roles: roles));

        using var response = await client.GetAsync("/ops/auth/me");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData(ClaimTypes.NameIdentifier)]
    [InlineData(ClaimTypes.Email)]
    [InlineData(ClaimTypes.Name)]
    public async Task Duplicate_operator_identity_claims_fail_closed(string claimType)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE", duplicateClaim: claimType));

        using var response = await client.GetAsync("/ops/auth/me");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("expired")]
    [InlineData("single-approval")]
    [InlineData("self-approved")]
    [InlineData("no-step-up")]
    [InlineData("revoked")]
    [InlineData("too-long")]
    [InlineData("future")]
    public async Task BreakGlass_requires_a_current_dual_approved_emergency_grant(string scenario)
    {
        using var factory = CreateFactory("Development", true);
        var now = DateTimeOffset.UtcNow;
        var grant = new OperatorEmergencyGrantRecord("emergency-1", "test-operator", "Security incident",
            now.AddMinutes(-5), now.AddMinutes(5), "approver-1", "approver-2", true, "Active");
        grant = scenario switch
        {
            "expired" => grant with { ExpiresAt = now.AddMinutes(-1) },
            "single-approval" => grant with { ApprovedBy2 = grant.ApprovedBy1 },
            "self-approved" => grant with { ApprovedBy2 = "test-operator" },
            "no-step-up" => grant with { StepUpVerified = false },
            "revoked" => grant with { Status = "Revoked" },
            "too-long" => grant with { GrantedAt = now.AddHours(-2), ExpiresAt = now.AddMinutes(5) },
            "future" => grant with { GrantedAt = now.AddMinutes(1), ExpiresAt = now.AddMinutes(10) },
            _ => grant
        };
        if (scenario != "missing")
            await factory.Services.GetRequiredService<JsonDocumentStore<OperatorEmergencyGrantRecord>>()
                .PutAsync(grant.Id, grant, CancellationToken.None);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "BreakGlassOperator",
            emergencyGrantId: "emergency-1"));

        using var session = await client.GetAsync("/ops/auth/me");
        using var write = await SendWriteAsync(client, "POST", "/ops/incidents", "{}");

        Assert.Equal(HttpStatusCode.OK, session.StatusCode);
        using var document = JsonDocument.Parse(await session.Content.ReadAsStringAsync());
        Assert.Equal([OperatorAuthorization.SessionReadCapability],
            document.RootElement.GetProperty("capabilities").EnumerateArray().Select(item => item.GetString()!).ToArray());
        Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("emergency").ValueKind);
        Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
    }

    [Fact]
    public async Task Valid_BreakGlass_grants_full_capabilities_only_while_the_grant_is_active()
    {
        using var factory = CreateFactory("Development", true);
        var now = DateTimeOffset.UtcNow;
        var grant = new OperatorEmergencyGrantRecord("emergency-1", "test-operator", "Security incident",
            now.AddMinutes(-5), now.AddMinutes(5), "approver-1", "approver-2", true, "Active");
        await factory.Services.GetRequiredService<JsonDocumentStore<OperatorEmergencyGrantRecord>>()
            .PutAsync(grant.Id, grant, CancellationToken.None);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "BreakGlassOperator",
            emergencyGrantId: "emergency-1"));

        using var session = await client.GetAsync("/ops/auth/me");
        using var write = await SendWriteAsync(client, "POST", "/ops/incidents", "{}");

        Assert.Equal(HttpStatusCode.OK, session.StatusCode);
        using var document = JsonDocument.Parse(await session.Content.ReadAsStringAsync());
        Assert.Equal(AllCapabilities,
            document.RootElement.GetProperty("capabilities").EnumerateArray().Select(item => item.GetString()!).ToArray());
        Assert.True(document.RootElement.GetProperty("can_write").GetBoolean());
        Assert.True(document.RootElement.GetProperty("can_read_audit").GetBoolean());
        Assert.NotEqual(JsonValueKind.Null, document.RootElement.GetProperty("emergency").ValueKind);
        Assert.NotEqual(HttpStatusCode.Forbidden, write.StatusCode);
    }

    [Fact]
    public async Task Documentation_configuration_and_OpenAPI_match_the_authorization_contract()
    {
        var root = FindRepositoryRoot();
        var documentation = await File.ReadAllTextAsync(Path.Combine(root, "docs", "design", "07-operations-platform.md"));
        foreach (var role in OperatorAuthorization.KnownRoles)
            Assert.Contains(role, documentation, StringComparison.Ordinal);
        foreach (var capability in OperatorAuthorization.ImplementedCapabilities)
            Assert.Contains(capability, documentation, StringComparison.Ordinal);
        Assert.Contains("ControlPlane", documentation, StringComparison.Ordinal);
        Assert.Contains("不执行 antiforgery token 校验", documentation, StringComparison.Ordinal);
        Assert.Contains(OperatorAuthorization.AuditReadPolicyName, documentation, StringComparison.Ordinal);
        Assert.Contains("Ordinal", documentation, StringComparison.Ordinal);
        Assert.Contains("PermissionDenied", documentation, StringComparison.Ordinal);
        AssertNoObsoleteOperatorPolicies(documentation);
        var activeDocuments = new[]
            {
                Path.Combine(root, "README.md"), Path.Combine(root, "AGENTS.md"), Path.Combine(root, "CONTRIBUTING.md")
            }
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "docs"), "*.md", SearchOption.AllDirectories));
        foreach (var path in activeDocuments)
            AssertNoObsoleteOperatorPolicies(await File.ReadAllTextAsync(path));

        var appsettings = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(root, "src", "RegentAgent.Operations", "appsettings.json")));
        var development = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(root, "src", "RegentAgent.Operations", "appsettings.Development.json")));
        Assert.Empty(appsettings!["Operations"]!["AllowedOrigins"]!.AsArray());
        Assert.Equal(string.Empty, appsettings["Operations"]!["PublicOrigin"]!.GetValue<string>());
        var developmentOrigins = development!["Operations"]!["AllowedOrigins"]!.AsArray();
        Assert.Equal(2, developmentOrigins.Count);
        Assert.Equal("http://localhost:4173", developmentOrigins[0]!.GetValue<string>());
        Assert.Equal("http://127.0.0.1:4173", developmentOrigins[1]!.GetValue<string>());
        var compose = await File.ReadAllTextAsync(Path.Combine(root, "compose.yaml"));
        Assert.Contains("Operations__AllowedOrigins__0: \"${OPERATIONS_FRONTEND_ORIGIN:-http://localhost:4173}\"", compose, StringComparison.Ordinal);
        Assert.DoesNotContain("Operations__AllowedOrigins__1:", compose, StringComparison.Ordinal);
        Assert.DoesNotContain("Frontend__Origins__1:", compose, StringComparison.Ordinal);

        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        using var openApiResponse = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, openApiResponse.StatusCode);
        using var openApi = JsonDocument.Parse(await openApiResponse.Content.ReadAsStringAsync());
        AssertNoObsoleteOperatorPolicies(openApi.RootElement.GetRawText());
        var schemas = openApi.RootElement.GetProperty("components").GetProperty("schemas");
        var sessionSummarySchema = schemas.GetProperty("OperatorSessionSummaryDto");
        var sessionSchema = sessionSummarySchema.GetProperty("properties");
        Assert.Equal(OperatorAuthorization.KnownRoles,
            sessionSchema.GetProperty("role").GetProperty("enum").EnumerateArray().Select(value => value.GetString()!));
        var roles = sessionSchema.GetProperty("roles");
        Assert.True(roles.GetProperty("uniqueItems").GetBoolean());
        Assert.Equal(OperatorAuthorization.KnownRoles.Count,
            roles.GetProperty("items").GetProperty("enum").EnumerateArray().Count());
        var capabilities = sessionSchema.GetProperty("capabilities");
        Assert.True(capabilities.GetProperty("uniqueItems").GetBoolean());
        Assert.Equal(OperatorAuthorization.ImplementedCapabilities.Count,
            capabilities.GetProperty("items").GetProperty("enum").EnumerateArray().Count());
        Assert.True(sessionSchema.TryGetProperty("emergency", out _));
        Assert.Contains("emergency", sessionSummarySchema.GetProperty("required").EnumerateArray()
            .Select(required => required.GetString()!));
        var frontendContract = await File.ReadAllTextAsync(Path.Combine(root, "apps", "ops-console", "src", "lib", "api.ts"));
        Assert.Matches(@"\bemergency\s*:\s*OperatorEmergencySession\s*\|\s*null\s*;", frontendContract);
        var emergencyApprovals = schemas.GetProperty("OperatorEmergencySessionDto").GetProperty("properties")
            .GetProperty("approved_by");
        Assert.Equal(2, emergencyApprovals.GetProperty("minItems").GetInt32());
        Assert.Equal(2, emergencyApprovals.GetProperty("maxItems").GetInt32());
        Assert.True(emergencyApprovals.GetProperty("uniqueItems").GetBoolean());

        var paths = openApi.RootElement.GetProperty("paths");
        foreach (var path in new[] { "/ops/incidents", "/auth/logout", "/auth/dev-login" })
        {
            var operation = paths.GetProperty(path).GetProperty("post");
            var parameters = operation.GetProperty("parameters").EnumerateArray()
                .ToDictionary(parameter => parameter.GetProperty("name").GetString()!, parameter => parameter);
            Assert.True(parameters.ContainsKey("Origin"));
            Assert.True(parameters.ContainsKey("Sec-Fetch-Site"));
            Assert.Contains("does not enforce an antiforgery token", operation.GetProperty("description").GetString());
            Assert.True(operation.GetProperty("responses").TryGetProperty("403", out _));
        }
        Assert.True(paths.GetProperty("/auth/dev-login").GetProperty("post").GetProperty("responses")
            .TryGetProperty("404", out _));
        var tenantDetailProperties = schemas.GetProperty("TenantDetailDto").GetProperty("properties");
        Assert.Contains("support.read", tenantDetailProperties.GetProperty("supportGrants").GetProperty("description").GetString());
        Assert.Contains("audit.read", tenantDetailProperties.GetProperty("recentAuditEvents").GetProperty("description").GetString());
        Assert.Contains("Anonymous status endpoint", paths.GetProperty("/public-status").GetProperty("get")
            .GetProperty("description").GetString());
    }

    [Fact]
    public async Task OpenAPI_declares_operator_cookie_security_and_capability_metadata_for_every_protected_operation()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;
        var scheme = root.GetProperty("components").GetProperty("securitySchemes").GetProperty("OperatorCookie");
        Assert.Equal("apiKey", scheme.GetProperty("type").GetString());
        Assert.Equal("cookie", scheme.GetProperty("in").GetString());
        Assert.Equal("regent.ops", scheme.GetProperty("name").GetString());
        var paths = root.GetProperty("paths");

        foreach (var endpoint in GetOpsEndpoints(factory))
        {
            var route = endpoint.RoutePattern.RawText!.Replace("{id:guid}", "{id}", StringComparison.Ordinal);
            var method = Assert.Single(endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [])
                .ToLowerInvariant();
            Assert.True(paths.TryGetProperty(route, out var pathItem), $"Missing OpenAPI path {route}.");
            var operation = pathItem.GetProperty(method);
            AssertOperatorCookieSecurity(operation);
            var policy = ExpectedPolicy(endpoint.RoutePattern.RawText!, method);
            Assert.Equal(policy, operation.GetProperty("x-authorization-policy").GetString());
            Assert.Equal(policy["Operator:".Length..],
                operation.GetProperty("x-required-capability").GetString());
        }

        var logout = paths.GetProperty("/auth/logout").GetProperty("post");
        AssertOperatorCookieSecurity(logout);
        Assert.Equal("Default", logout.GetProperty("x-authorization-policy").GetString());
        Assert.False(logout.TryGetProperty("x-required-capability", out _));
    }

    [Fact]
    public async Task OpenAPI_marks_all_runtime_anonymous_endpoints_explicitly_anonymous()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");
        var requiredAnonymous = new[]
        {
            ("/public-status", "get"), ("/health/live", "get"), ("/health/ready", "get"),
            ("/openapi/{documentName}.json", "get"), ("/auth/dev-login", "post"),
            ("/telemetry/browser", "post")
        };

        foreach (var (route, method) in requiredAnonymous)
        {
            Assert.True(paths.TryGetProperty(route, out var pathItem), $"Missing anonymous OpenAPI path {route}.");
            AssertAnonymous(pathItem.GetProperty(method));
        }

        var browserTelemetry = paths.GetProperty("/telemetry/browser").GetProperty("post");
        var telemetryKey = Assert.Single(browserTelemetry.GetProperty("parameters").EnumerateArray(),
            parameter => parameter.GetProperty("name").GetString() == "X-Regent-Telemetry-Key");
        Assert.True(telemetryKey.GetProperty("required").GetBoolean());
        Assert.Contains("Telemetry:IngestToken", telemetryKey.GetProperty("description").GetString(), StringComparison.Ordinal);
        Assert.Contains("Operator-cookie", browserTelemetry.GetProperty("description").GetString(), StringComparison.Ordinal);
        Assert.Contains("not caller authentication", browserTelemetry.GetProperty("description").GetString(),
            StringComparison.OrdinalIgnoreCase);
        var telemetryResponses = browserTelemetry.GetProperty("responses");
        Assert.False(telemetryResponses.GetProperty("202").TryGetProperty("content", out _));
        Assert.False(telemetryResponses.GetProperty("401").TryGetProperty("content", out _));
        Assert.False(telemetryResponses.GetProperty("429").TryGetProperty("content", out _));

        var anonymousEndpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            .ToArray();
        Assert.NotEmpty(anonymousEndpoints);
        foreach (var endpoint in anonymousEndpoints)
        {
            var route = endpoint.RoutePattern.RawText!
                .Replace("{id:guid}", "{id}", StringComparison.Ordinal);
            var method = Assert.Single(endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [])
                .ToLowerInvariant();
            Assert.True(paths.TryGetProperty(route, out var pathItem), $"Missing anonymous OpenAPI path {route}.");
            AssertAnonymous(pathItem.GetProperty(method));
        }
    }

    private static void AssertOperatorCookieSecurity(JsonElement operation)
    {
        var requirement = Assert.Single(operation.GetProperty("security").EnumerateArray());
        var scheme = Assert.Single(requirement.EnumerateObject());
        Assert.Equal("OperatorCookie", scheme.Name);
        Assert.Empty(scheme.Value.EnumerateArray());
    }

    private static void AssertAnonymous(JsonElement operation) =>
        Assert.Empty(operation.GetProperty("security").EnumerateArray());

    private static void AssertNoObsoleteOperatorPolicies(string content)
    {
        foreach (var policy in new[] { "OperatorReader", "OperatorWriter", "OperatorAuditReader" })
            Assert.DoesNotContain(policy, content, StringComparison.Ordinal);
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "RegentAgent.slnx"))) return directory.FullName;
            directory = directory.Parent;
        }
        throw new InvalidOperationException("Repository root was not found.");
    }
}
