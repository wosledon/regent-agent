using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RegentAgent.Operations;

namespace RegentAgent.Operations.Tests;

public sealed partial class OperationsApiTests
{
    [Fact]
    public async Task Authenticated_status_and_refresh_include_deployment_profile_but_public_status_does_not()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true, useMutableClock: true);
        factory.Services.GetRequiredService<IConfiguration>()["Operations:DeploymentId"] = "  contract-deployment  ";
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));

        using var statusResponse = await client.GetAsync("/ops/status");
        Assert.Equal(HttpStatusCode.OK, statusResponse.StatusCode);
        using var statusDocument = JsonDocument.Parse(await statusResponse.Content.ReadAsStringAsync());
        var profile = statusDocument.RootElement.GetProperty("deployment_profile");
        Assert.Equal("contract-deployment", profile.GetProperty("deployment_id").GetString());
        Assert.Equal("Staging", profile.GetProperty("environment").GetString());
        Assert.False(string.IsNullOrWhiteSpace(profile.GetProperty("build_version").GetString()));
        Assert.Equal("json_files", profile.GetProperty("operations_storage").GetString());
        Assert.Equal(statusDocument.RootElement.GetProperty("generated_at").GetDateTimeOffset(),
            profile.GetProperty("read_at").GetDateTimeOffset());

        using var refreshResponse = await SendWriteAsync(client, "POST", "/ops/status/refresh", null);
        Assert.Equal(HttpStatusCode.OK, refreshResponse.StatusCode);
        using var refreshDocument = JsonDocument.Parse(await refreshResponse.Content.ReadAsStringAsync());
        Assert.True(refreshDocument.RootElement.TryGetProperty("deployment_profile", out _));

        using var publicClient = factory.CreateClient();
        using var publicResponse = await publicClient.GetAsync("/public-status");
        Assert.Equal(HttpStatusCode.OK, publicResponse.StatusCode);
        var publicJson = await publicResponse.Content.ReadAsStringAsync();
        using var publicDocument = JsonDocument.Parse(publicJson);
        Assert.False(publicDocument.RootElement.TryGetProperty("deployment_profile", out _));
        Assert.DoesNotContain("build_version", publicJson, StringComparison.Ordinal);
        Assert.DoesNotContain("operations_storage", publicJson, StringComparison.Ordinal);
        Assert.DoesNotContain("release_manifest", publicJson, StringComparison.Ordinal);
        Assert.DoesNotContain("http://", publicJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("https://", publicJson, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Anonymous_ops_status_is_unauthorized()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/ops/status");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Status_refresh_does_not_follow_controlplane_redirects()
    {
        using var listener = new HttpListener();
        var portReservation = new TcpListener(IPAddress.Loopback, 0);
        portReservation.Start();
        var port = ((IPEndPoint)portReservation.LocalEndpoint).Port;
        portReservation.Stop();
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
        using var factory = CreateFactory("Development", true);
        factory.Services.GetRequiredService<IConfiguration>()["Services:ControlPlane"] = $"http://127.0.0.1:{port}";
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));

        using var response = await SendWriteAsync(client, "POST", "/ops/status/refresh", null);
        await server.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var controlPlane = Assert.Single(document.RootElement.GetProperty("components").EnumerateArray(),
            component => component.GetProperty("name").GetString() == "ControlPlane");
        Assert.Equal("Degraded", controlPlane.GetProperty("status").GetString());
        Assert.Equal(1, requests);
    }

    [Fact]
    public async Task OpenAPI_status_contract_keeps_profile_authenticated_and_component_checks_nullable()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");
        Assert.False(paths.TryGetProperty("/ops/deployment-profile", out _));
        Assert.Equal("#/components/schemas/PlatformStatusDto", ResponseSchema(paths, "/ops/status", "get"));
        Assert.Equal("#/components/schemas/PlatformStatusDto", ResponseSchema(paths, "/ops/status/refresh", "post"));
        Assert.Equal("#/components/schemas/PublicPlatformStatusDto", ResponseSchema(paths, "/public-status", "get"));

        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        var authenticatedProperties = schemas.GetProperty("PlatformStatusDto").GetProperty("properties");
        AssertReferences(authenticatedProperties.GetProperty("deployment_profile"),
            "#/components/schemas/DeploymentProfileDto");
        Assert.False(schemas.GetProperty("PublicPlatformStatusDto").GetProperty("properties")
            .TryGetProperty("deployment_profile", out _));

        var profileProperties = schemas.GetProperty("DeploymentProfileDto").GetProperty("properties");
        Assert.True(profileProperties.TryGetProperty("deployment_id", out _));
        Assert.True(profileProperties.TryGetProperty("environment", out _));
        Assert.True(profileProperties.TryGetProperty("build_version", out _));
        Assert.True(profileProperties.TryGetProperty("operations_storage", out _));
        Assert.True(profileProperties.TryGetProperty("read_at", out _));
        AssertNullable(profileProperties.GetProperty("deployment_id"));
        AssertNullable(profileProperties.GetProperty("build_version"));

        var componentProperties = schemas.GetProperty("PlatformComponentStatus").GetProperty("properties");
        AssertNullable(componentProperties.GetProperty("latencyMs"));
        AssertNullable(componentProperties.GetProperty("checkedAt"));

        var publicComponents = schemas.GetProperty("PublicPlatformStatusDto").GetProperty("properties")
            .GetProperty("components");
        Assert.Equal("#/components/schemas/PublicPlatformComponentDto",
            publicComponents.GetProperty("items").GetProperty("$ref").GetString());
        var publicComponentProperties = schemas.GetProperty("PublicPlatformComponentDto").GetProperty("properties");
        AssertNullable(publicComponentProperties.GetProperty("latencyMs"));
        AssertNullable(publicComponentProperties.GetProperty("checkedAt"));
        Assert.Equal(44, GetOpsEndpoints(factory).Length);
        Assert.Equal(21, GetOpsEndpoints(factory).Count(endpoint => HasMethod(endpoint, HttpMethods.Get)));
    }

    private static string ResponseSchema(JsonElement paths, string path, string method) =>
        paths.GetProperty(path).GetProperty(method).GetProperty("responses").GetProperty("200")
            .GetProperty("content").GetProperty("application/json").GetProperty("schema")
            .GetProperty("$ref").GetString()!;

    private static void AssertReferences(JsonElement schema, string expected)
    {
        if (schema.TryGetProperty("$ref", out var direct))
        {
            Assert.Equal(expected, direct.GetString());
            return;
        }

        var alternatives = schema.TryGetProperty("anyOf", out var anyOf)
            ? anyOf
            : schema.GetProperty("oneOf");
        Assert.True(alternatives.EnumerateArray().Any(item => item.TryGetProperty("$ref", out var reference)
            && reference.GetString() == expected), schema.GetRawText());
    }

    private static void AssertNullable(JsonElement schema)
    {
        if (schema.TryGetProperty("type", out var type))
        {
            if (type.ValueKind == JsonValueKind.Array)
                Assert.Contains("null", type.EnumerateArray().Select(item => item.GetString()));
            else
                Assert.Equal("null", type.GetString());
        }
        else if (schema.TryGetProperty("anyOf", out var anyOf) || schema.TryGetProperty("oneOf", out anyOf))
            Assert.Contains(anyOf.EnumerateArray(), item => item.TryGetProperty("type", out var itemType)
                && itemType.GetString() == "null");
        else
            Assert.Fail("Schema is not nullable.");
    }
}
