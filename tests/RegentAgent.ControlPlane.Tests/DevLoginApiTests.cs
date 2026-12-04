extern alias RegentAgentControlPlane;

using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RegentAgent.ControlPlane.Application;
using RegentAgent.ControlPlane.Data;
using RegentAgent.ControlPlane.Identity;
using RegentAgent.Contracts.Identity;
using Xunit;
using ControlPlaneProgram = RegentAgentControlPlane::Program;

namespace RegentAgent.ControlPlane.Tests;

[CollectionDefinition("Dev login HTTP", DisableParallelization = true)]
public sealed class DevLoginHttpCollection;

[Collection("Dev login HTTP")]
public sealed class DevLoginApiTests
{
    [Theory]
    [InlineData("Development", null, HttpStatusCode.NotFound)]
    [InlineData("Development", false, HttpStatusCode.NotFound)]
    [InlineData("Development", true, HttpStatusCode.OK)]
    [InlineData("Staging", true, HttpStatusCode.NotFound)]
    [InlineData("Production", true, HttpStatusCode.NotFound)]
    public async Task Demo_login_requires_development_and_explicit_opt_in(
        string environment, bool? allowDemoLogin, HttpStatusCode expectedStatus)
    {
        await using var factory = await CreateFactoryAsync(environment, allowDemoLogin);
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/auth/dev-login", new { email = "owner@example.test" });

        Assert.Equal(expectedStatus, response.StatusCode);
        if (expectedStatus == HttpStatusCode.NotFound)
        {
            AssertNotFoundWithoutSessionCookie(response);
            return;
        }

        var cookies = response.Headers.GetValues("Set-Cookie")
            .Select(value => value.Split(';', 2)[0].Split('=', 2)[0])
            .ToArray();
        Assert.Equal(["regent.session"], cookies);

        using var sessionResponse = await client.GetAsync("/auth/me");
        Assert.Equal(HttpStatusCode.OK, sessionResponse.StatusCode);
        using var session = JsonDocument.Parse(await sessionResponse.Content.ReadAsStringAsync());
        Assert.Equal("Owner", session.RootElement.GetProperty("role").GetString());
        Assert.Equal("Development", session.RootElement.GetProperty("auth_method").GetString());
        Assert.False(session.RootElement.GetProperty("restricted").GetBoolean());
        Assert.Empty(session.RootElement.GetProperty("allowed_actions").EnumerateArray());
    }

    [Theory]
    [InlineData("Development", null, "")]
    [InlineData("Development", false, "")]
    [InlineData("Development", null, "{invalid")]
    [InlineData("Development", false, "{invalid")]
    [InlineData("Production", true, "")]
    [InlineData("Production", true, "{invalid")]
    [InlineData("Staging", true, "")]
    [InlineData("Staging", true, "{invalid")]
    public async Task Disabled_demo_login_returns_not_found_before_binding_request_body(
        string environment, bool? allowDemoLogin, string body)
    {
        await using var factory = await CreateFactoryAsync(environment, allowDemoLogin);
        using var client = factory.CreateClient();
        using var content = new StringContent(body, Encoding.UTF8, "application/json");

        using var response = await client.PostAsync("/auth/dev-login", content);

        AssertNotFoundWithoutSessionCookie(response);
    }

    [Fact]
    public async Task Production_cookie_policy_is_always_secure()
    {
        await using var factory = await CreateFactoryAsync("Production", null);
        var options = factory.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(CookieAuthenticationDefaults.AuthenticationScheme);

        Assert.Equal(CookieSecurePolicy.Always, options.Cookie.SecurePolicy);
    }

    [Fact]
    public async Task Production_external_transaction_cookie_is_secure_over_http()
    {
        await using var factory = await CreateFactoryAsync("Production", null, builder =>
        {
            builder.UseSetting("Frontend:TenantUrl", "https://tenant.example.test");
            builder.ConfigureServices(services => services.AddSingleton<IExternalIdentityProviderResolver>(
                new StubExternalIdentityProviderResolver()));
        });
        using var secureClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });
        using var registration = await secureClient.PostAsJsonAsync("/auth/register", new
        {
            email = "owner@external-cookie.test",
            password = "strong-password-123",
            displayName = "External Cookie Owner",
            companyName = "External Cookie Co"
        });
        Assert.Equal(HttpStatusCode.OK, registration.StatusCode);
        using var auth = JsonDocument.Parse(await registration.Content.ReadAsStringAsync());
        var tenantId = auth.RootElement.GetProperty("tenant_id").GetGuid();
        secureClient.DefaultRequestHeaders.Add("If-Match", "*");
        secureClient.DefaultRequestHeaders.Add("Idempotency-Key", "external-cookie-provider");
        using var configured = await secureClient.PutAsJsonAsync($"/v1/tenants/{tenantId}/identity-providers/Oidc", new
        {
            tenantId,
            provider = "Oidc",
            issuer = "https://idp.example.test/tenant",
            clientId = "external-cookie-client",
            enabled = true,
            groupMappingJson = "{}",
            redirectUri = "https://tenant.example.test/auth/oidc/callback"
        });
        Assert.True(HttpStatusCode.OK == configured.StatusCode, await configured.Content.ReadAsStringAsync());

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        Assert.Equal("http", client.BaseAddress?.Scheme);
        using var response = await client.GetAsync($"/auth/oidc/start?tenantId={tenantId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.StartsWith("regent.external.tx=", cookie, StringComparison.Ordinal);
        AssertCookieAttributes(cookie, "regent.external.tx");

        using var authorization = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var transactionId = authorization.RootElement.GetProperty("transactionId").GetGuid();
        var state = authorization.RootElement.GetProperty("state").GetString()!;
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"/auth/oidc/callback?code=code-1&state={Uri.EscapeDataString(state)}");
        request.Headers.Add("Cookie", $"regent.external.tx={transactionId}");
        using var callback = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        Assert.Equal("https://tenant.example.test/", callback.Headers.Location?.ToString());

        var callbackCookies = callback.Headers.GetValues("Set-Cookie").ToArray();
        Assert.Equal(2, callbackCookies.Length);
        var deletedTransaction = Assert.Single(callbackCookies, value =>
            value.StartsWith("regent.external.tx=;", StringComparison.Ordinal));
        Assert.Contains("expires=", deletedTransaction, StringComparison.OrdinalIgnoreCase);
        AssertCookieAttributes(deletedTransaction, "regent.external.tx");
        AssertCookieAttributes(Assert.Single(callbackCookies, value =>
            value.StartsWith("regent.session=", StringComparison.Ordinal)), "regent.session");
    }

    [Fact]
    public async Task Login_rate_limit_returns_retry_after_until_window_resets()
    {
        await using var factory = await CreateFactoryAsync("Development", null);
        using var client = factory.CreateClient();

        for (var attempt = 0; attempt < 5; attempt++)
        {
            using var rejected = await client.PostAsJsonAsync("/auth/login", new
            {
                email = "owner@example.test",
                password = "incorrect-password"
            });
            Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);
        }

        using var limited = await client.PostAsJsonAsync("/auth/login", new
        {
            email = "owner@example.test",
            password = "incorrect-password"
        });

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.NotNull(limited.Headers.RetryAfter);
        Assert.NotNull(limited.Headers.RetryAfter.Delta);
        Assert.InRange(limited.Headers.RetryAfter.Delta.Value.TotalSeconds, 1, 900);
        using var body = JsonDocument.Parse(await limited.Content.ReadAsStringAsync());
        Assert.Equal("RATE_LIMITED", body.RootElement.GetProperty("error").GetProperty("code").GetString());
    }

    [Fact]
    public void Tracked_configuration_defaults_demo_login_to_false()
    {
        using var factory = new DevLoginWebApplicationFactory("Development", null);

        var allowDemoLogin = factory.Services.GetRequiredService<IConfiguration>()
            .GetValue<bool>("Identity:AllowDemoLogin");

        Assert.False(allowDemoLogin);
    }

    private static void AssertNotFoundWithoutSessionCookie(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    private static void AssertCookieAttributes(string cookie, string name)
    {
        Assert.StartsWith($"{name}=", cookie, StringComparison.Ordinal);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<DevLoginWebApplicationFactory> CreateFactoryAsync(string environment, bool? allowDemoLogin,
        Action<IWebHostBuilder>? configure = null)
    {
        var factory = new DevLoginWebApplicationFactory(environment, allowDemoLogin, configure);
        try
        {
            await factory.InitializeAsync();
            return factory;
        }
        catch
        {
            factory.Dispose();
            throw;
        }
    }

    private sealed class StubExternalIdentityProviderResolver : IExternalIdentityProviderResolver
    {
        private readonly IExternalIdentityProvider provider = new StubExternalIdentityProvider();

        public IExternalIdentityProvider Resolve(string provider) => this.provider;
    }

    private sealed class StubExternalIdentityProvider : IExternalIdentityProvider
    {
        public string Provider => "Oidc";

        public Task<ExternalIdentityResult> AuthenticateAsync(ExternalIdentityRequest request,
            ExternalIdentityProviderConfiguration configuration, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new ExternalIdentityResult(configuration.Issuer, "subject-1",
                "owner@external-cookie.test", true, "External Cookie Owner",
                new Dictionary<string, string>())
            {
                AuthTime = DateTimeOffset.UtcNow
            });
        }

        public Task<string> BuildAuthorizationUrlAsync(ExternalAuthorizationParameters parameters,
            ExternalIdentityProviderConfiguration configuration, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult("https://idp.example.test/authorize");
        }
    }

    private sealed class DevLoginWebApplicationFactory : WebApplicationFactory<ControlPlaneProgram>
    {
        private readonly string _environment;
        private readonly bool? _allowDemoLogin;
        private readonly Action<IWebHostBuilder>? _configure;
        private readonly string _previousCurrentDirectory = Directory.GetCurrentDirectory();
        private readonly string _root = Path.Combine(Path.GetTempPath(), $"regent-dev-login-tests-{Guid.NewGuid():N}");
        private readonly string _contentRoot = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "RegentAgent.ControlPlane"));
        private string DatabasePath => Path.Combine(_root, "regent.db");

        public DevLoginWebApplicationFactory(string environment, bool? allowDemoLogin,
            Action<IWebHostBuilder>? configure = null)
        {
            _environment = environment;
            _allowDemoLogin = allowDemoLogin;
            _configure = configure;
            Directory.CreateDirectory(_root);
            Directory.SetCurrentDirectory(_root);
        }

        public async Task InitializeAsync()
        {
            if (_environment == "Development") return;

            var options = new DbContextOptionsBuilder<RegentDbContext>()
                .UseSqlite($"Data Source={DatabasePath}")
                .Options;
            await using var db = new RegentDbContext(options);
            await db.Database.EnsureCreatedAsync();
            db.SchemaVersions.Add(new SchemaVersionRecord
            {
                Version = SchemaVersionService.CurrentVersion,
                Name = "test-schema-baseline",
                AppliedAt = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync();
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseContentRoot(_contentRoot);
            builder.UseEnvironment(_environment);
            builder.UseSetting("Data:OperationsPath", Path.Combine(_root, "ops"));
            builder.UseSetting("Storage:ObjectRoot", Path.Combine(_root, "objects"));
            if (_environment == "Development")
            {
                builder.UseSetting("Storage:Provider", "InMemory");
                builder.UseSetting("Storage:UseInMemory", "true");
            }
            else
            {
                builder.UseSetting("Storage:Provider", "Sqlite");
                builder.UseSetting("Storage:UseInMemory", "false");
                builder.UseSetting("ConnectionStrings:Sqlite", $"Data Source={DatabasePath}");
                builder.UseSetting("Runner:Token", "controlplane-tests-only");
                builder.UseSetting("Metering:Token", "controlplane-tests-only");
            }

            if (_allowDemoLogin.HasValue)
                builder.UseSetting("Identity:AllowDemoLogin", _allowDemoLogin.Value.ToString());
            _configure?.Invoke(builder);
        }

        protected override void Dispose(bool disposing)
        {
            try
            {
                base.Dispose(disposing);
            }
            finally
            {
                if (disposing)
                {
                    Directory.SetCurrentDirectory(_previousCurrentDirectory);
                    if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
                }
            }
        }
    }
}
