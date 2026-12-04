using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using RegentAgent.Gateway.KeyVault;
using GatewayProgram = global::Program;

namespace RegentAgent.Gateway.Tests;

public sealed class GatewayStartupTests
{
    [Theory]
    [InlineData("not-base64!")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    public void Invalid_configured_master_key_fails_startup_before_readiness(string masterKey)
    {
        using var factory = new GatewayWebApplicationFactory("Development", "local", masterKey);

        var exception = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("Master key", exception.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Invalid_master_key_file_fails_startup_before_first_key_vault_operation()
    {
        using var factory = new GatewayWebApplicationFactory("Development", "local", null);
        Directory.CreateDirectory(Path.Combine(factory.Root, "secrets"));
        File.WriteAllBytes(Path.Combine(factory.Root, "secrets", "master.key"), new byte[32]);

        var exception = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("Master key", exception.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Valid_configured_master_key_is_resolved_during_startup()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        using var factory = new GatewayWebApplicationFactory("Development", "local", Convert.ToBase64String(key));
        using var client = factory.CreateClient();
        using var scope = factory.Services.CreateScope();

        var provider = scope.ServiceProvider.GetRequiredService<IMasterKeyProvider>();
        Assert.Equal(key, provider.GetMasterKey());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IKeyVault>());
    }

    [Theory]
    [InlineData("Host=db.example;Server=other.example;Database=regent;Username=gateway;Password=secret;SSL Mode=VerifyFull")]
    [InlineData("Host=db.example;Database=regent;User=gateway;Password=secret;SSL Mode=VerifyFull")]
    [InlineData("Host=db.example;Database=regent;Username=gateway;Password=secret;Unknown=value;SSL Mode=VerifyFull")]
    public void Production_startup_rejects_ambiguous_or_unsupported_keyvault_dsns(string dsn)
    {
        using var factory = new GatewayWebApplicationFactory("Production", "postgres", ValidKey(), dsn);

        var exception = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("Gateway:KeyVault:ConnectionString", exception.ToString(), StringComparison.Ordinal);
    }

    private static string ValidKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    private sealed class GatewayWebApplicationFactory : WebApplicationFactory<GatewayProgram>
    {
        private readonly string environment;
        private readonly string provider;
        private readonly string? masterKey;
        private readonly string? dsn;
        private readonly string contentRoot;

        public GatewayWebApplicationFactory(string environment, string provider, string? masterKey, string? dsn = null)
        {
            this.environment = environment;
            this.provider = provider;
            this.masterKey = masterKey;
            this.dsn = dsn;
            Root = Path.Combine(Path.GetTempPath(), $"regent-gateway-startup-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Root);
            contentRoot = FindContentRoot();
        }

        public string Root { get; }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseContentRoot(contentRoot);
            builder.UseEnvironment(environment);
            builder.UseSetting("Observability:Profile", "off");
            builder.UseSetting("AgentIdentity:KeyPath", Path.Combine(Root, "secrets", "agent-token.key"));
            builder.UseSetting("Gateway:AdminToken", "gateway-test-admin-token");
            builder.UseSetting("Gateway:ControlPlaneUrl", "http://controlplane.example.test");
            builder.UseSetting("Gateway:MeteringToken", "gateway-test-metering-token");
            builder.UseSetting("Gateway:ProviderMode", "local");
            builder.UseSetting("Gateway:KeyVault:Provider", provider);
            builder.UseSetting("Gateway:KeyVault:ConnectionString", dsn ?? string.Empty);
            builder.UseSetting("Gateway:KeyVault:RequireTls", "true");
            builder.UseSetting("Gateway:KeyVaultPath", Path.Combine(Root, "keyvault.json"));
            builder.UseSetting("Gateway:MasterKeyPath", Path.Combine(Root, "secrets", "master.key"));
            builder.UseSetting("Gateway:MasterKey", masterKey ?? string.Empty);
            builder.UseSetting("Gateway:UsagePath", Path.Combine(Root, "usage.jsonl"));
            builder.UseSetting("Gateway:UsageProjectionPath", Path.Combine(Root, "usage-projections.json"));
            builder.UseSetting("Gateway:BudgetPath", Path.Combine(Root, "budget.json"));
        }

        protected override void Dispose(bool disposing)
        {
            try { base.Dispose(disposing); }
            finally
            {
                if (disposing && Directory.Exists(Root)) Directory.Delete(Root, recursive: true);
            }
        }

        private static string FindContentRoot()
        {
            for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            {
                var candidate = Path.Combine(directory.FullName, "src", "RegentAgent.Gateway");
                if (File.Exists(Path.Combine(candidate, "RegentAgent.Gateway.csproj"))) return candidate;
            }
            return "/app";
        }
    }
}
