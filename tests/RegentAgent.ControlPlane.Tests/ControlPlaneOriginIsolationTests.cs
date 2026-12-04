extern alias RegentAgentControlPlane;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RegentAgent.ControlPlane.Application;
using RegentAgent.ControlPlane.Data;
using RegentAgent.Contracts.Billing;
using RegentAgent.Storage;
using ControlPlaneProgram = RegentAgentControlPlane::Program;

namespace RegentAgent.ControlPlane.Tests;

[Collection("ControlPlane HTTP security")]
public sealed class ControlPlaneOriginIsolationTests
{
    [Theory]
    [InlineData("http://localhost:4173")]
    [InlineData("http://localhost:5173.evil.test")]
    [InlineData("https://localhost:5173")]
    [InlineData("http://localhost:5174")]
    [InlineData("null")]
    public async Task ControlPlane_cors_rejects_ops_lookalike_scheme_port_and_null_origins(string origin)
    {
        using var factory = new ControlPlaneRuntimeFactory("Development", "InMemory", true);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        request.Headers.Add("Origin", origin);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertNoCredentialedCorsHeaders(response);
    }

    [Theory]
    [InlineData("http://localhost:4173")]
    [InlineData("http://localhost:5173.evil.test")]
    [InlineData("https://localhost:5173")]
    [InlineData("http://localhost:5174")]
    [InlineData("null")]
    public async Task ControlPlane_preflight_rejects_ops_lookalike_scheme_port_and_null_origins(string origin)
    {
        using var factory = new ControlPlaneRuntimeFactory("Development", "InMemory", true);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/health/live");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "GET");

        using var response = await client.SendAsync(request);

        AssertNoCredentialedCorsHeaders(response);
    }

    [Fact]
    public async Task ControlPlane_cors_allows_only_the_configured_tenant_origin_with_credentials()
    {
        using var factory = new ControlPlaneRuntimeFactory("Development", "InMemory", true);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        request.Headers.Add("Origin", "http://localhost:5173");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("http://localhost:5173", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Equal("true", response.Headers.GetValues("Access-Control-Allow-Credentials").Single());
        Assert.Contains("Retry-After", response.Headers.GetValues("Access-Control-Expose-Headers").Single()
            .Split(',').Select(value => value.Trim()), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ControlPlane_preflight_allows_the_configured_tenant_origin()
    {
        using var factory = new ControlPlaneRuntimeFactory("Development", "InMemory", true);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/health/live");
        request.Headers.Add("Origin", "http://localhost:5173");
        request.Headers.Add("Access-Control-Request-Method", "GET");
        request.Headers.Add("Access-Control-Request-Headers", "content-type,idempotency-key");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("http://localhost:5173", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Equal("true", response.Headers.GetValues("Access-Control-Allow-Credentials").Single());
        Assert.Contains("GET", response.Headers.GetValues("Access-Control-Allow-Methods").Single().Split(','),
            StringComparer.OrdinalIgnoreCase);
        Assert.Contains("content-type", response.Headers.GetValues("Access-Control-Allow-Headers").Single()
            .Split(',').Select(value => value.Trim()), StringComparer.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("*")]
    [InlineData("http://localhost:4173")]
    [InlineData("https://localhost:4173")]
    [InlineData("http://localhost:5173/path")]
    [InlineData("http://localhost:5173/")]
    [InlineData("http://user@localhost:5173")]
    [InlineData("http://localhost:5173?query=1")]
    [InlineData("http://localhost:5173#fragment")]
    [InlineData("not-an-origin")]
    public void Invalid_controlplane_origin_configuration_fails_startup(string origin)
    {
        using var factory = new ControlPlaneRuntimeFactory("Development", "InMemory", true)
            .WithWebHostBuilder(builder => builder.UseSetting("Frontend:Origins:0", origin));

        Assert.ThrowsAny<Exception>(() => factory.CreateClient());
    }

    [Fact]
    public void Duplicate_controlplane_origins_fail_startup()
    {
        using var factory = new ControlPlaneRuntimeFactory("Development", "InMemory", true)
            .WithWebHostBuilder(builder =>
            {
                builder.UseSetting("Frontend:Origins:0", "https://tenant.example.test");
                builder.UseSetting("Frontend:Origins:1", "https://tenant.example.test");
            });

        Assert.ThrowsAny<Exception>(() => factory.CreateClient());
    }

    [Fact]
    public void Production_controlplane_origins_must_use_https()
    {
        using var factory = new ControlPlaneRuntimeFactory("Production", "InMemory", true)
            .WithWebHostBuilder(builder => builder.UseSetting("Frontend:Origins:0", "http://localhost:5173"));

        Assert.ThrowsAny<Exception>(() => factory.CreateClient());
    }

    [Fact]
    public async Task Tracked_configuration_and_compose_keep_controlplane_tenant_only()
    {
        var root = PostgresTestSupport.RepositoryRoot;
        var defaults = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(root, "src", "RegentAgent.ControlPlane", "appsettings.json")));
        var development = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(root, "src", "RegentAgent.ControlPlane", "appsettings.Development.json")));
        Assert.Empty(defaults!["Frontend"]!["Origins"]!.AsArray());
        var developmentOrigins = development!["Frontend"]!["Origins"]!.AsArray();
        Assert.Equal(2, developmentOrigins.Count);
        Assert.Equal("http://localhost:5173", developmentOrigins[0]!.GetValue<string>());
        Assert.Equal("http://127.0.0.1:5173", developmentOrigins[1]!.GetValue<string>());

        foreach (var file in new[] { "compose.yaml", "compose.production.yaml" })
        {
            var compose = await File.ReadAllTextAsync(Path.Combine(root, file));
            Assert.Contains("Frontend__Origins__0:", compose, StringComparison.Ordinal);
            Assert.DoesNotContain("Frontend__Origins__1:", compose, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Valid_session_rejects_disallowed_browser_mutations_before_session_or_export_effects(
        bool useFetchMetadata)
    {
        using var factory = new ControlPlaneRuntimeFactory("Development", "InMemory", true)
            .WithWebHostBuilder(builder => builder.UseSetting("Identity:AllowDemoLogin", "true"));
        using var client = factory.CreateClient();
        using var login = await client.PostAsJsonAsync("/auth/dev-login", new { email = "owner@example.test" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        using var scope = factory.Services.CreateScope();
        var sessions = scope.ServiceProvider.GetRequiredService<JsonDocumentStore<AuthSessionRecord>>();
        var exports = scope.ServiceProvider.GetRequiredService<JsonDocumentStore<DataExportDto>>();
        var before = Assert.Single(await sessions.GetAllAsync(CancellationToken.None));
        var paths = new[]
        {
            "/auth/logout", "/auth/logout/", "/auth/%6cogout", "/auth/logout%2F",
            "/v1/exports", "/v1/exports/", "/v1/%65xports", "/v1/exports%2F"
        };

        foreach (var path in paths)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, path);
            if (useFetchMetadata)
                request.Headers.Add("Sec-Fetch-Site", "cross-site");
            else
                request.Headers.Add("Origin", "https://attacker.example.test");

            using var response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal("ORIGIN_NOT_ALLOWED", body.RootElement.GetProperty("error").GetProperty("code").GetString());
            var after = Assert.Single(await sessions.GetAllAsync(CancellationToken.None));
            Assert.Equal("Active", after.Status);
            Assert.Equal(before.LastActivityAt, after.LastActivityAt);
            Assert.Empty(await exports.GetAllAsync(CancellationToken.None));
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("http://localhost:5173")]
    public async Task Logout_allows_same_origin_and_non_browser_requests(string? origin)
    {
        using var factory = new ControlPlaneRuntimeFactory("Development", "InMemory", true)
            .WithWebHostBuilder(builder => builder.UseSetting("Identity:AllowDemoLogin", "true"));
        using var client = factory.CreateClient();
        using var login = await client.PostAsJsonAsync("/auth/dev-login", new { email = "owner@example.test" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/auth/logout");
        if (origin is not null) request.Headers.Add("Origin", origin);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        using var me = await client.GetAsync("/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("http://localhost:5173")]
    public async Task Export_allows_same_origin_and_non_browser_requests(string? origin)
    {
        using var factory = new ControlPlaneRuntimeFactory("Development", "Sqlite", false)
            .WithWebHostBuilder(builder => builder.UseSetting("Identity:AllowDemoLogin", "true"));
        using var client = factory.CreateClient();
        using var login = await client.PostAsJsonAsync("/auth/dev-login", new { email = "owner@example.test" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/exports");
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        if (origin is not null) request.Headers.Add("Origin", origin);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var scope = factory.Services.CreateScope();
        var exports = scope.ServiceProvider.GetRequiredService<JsonDocumentStore<DataExportDto>>();
        Assert.Single(await exports.GetAllAsync(CancellationToken.None));
    }

    private static void AssertNoCredentialedCorsHeaders(HttpResponseMessage response)
    {
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
        Assert.False(response.Headers.Contains("Access-Control-Allow-Credentials"));
        Assert.False(response.Headers.Contains("Access-Control-Expose-Headers"));
    }
}
