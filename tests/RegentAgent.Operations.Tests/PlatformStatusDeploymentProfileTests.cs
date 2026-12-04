using System.Net;
using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using RegentAgent.Contracts.Operations;
using RegentAgent.Operations;
using RegentAgent.Storage;

namespace RegentAgent.Operations.Tests;

public sealed class PlatformStatusDeploymentProfileTests
{
    [Fact]
    public async Task Refresh_overwrites_stale_service_checks_and_removes_legacy_storage_record()
    {
        using var context = new StatusContext();
        var stale = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        await context.Components.PutAsync("ControlPlane", new PlatformComponentStatus
        {
            Name = "ControlPlane", Status = "Operational", CheckedAt = stale, LatencyMs = 12
        }, CancellationToken.None);
        await context.Components.PutAsync("Gateway", new PlatformComponentStatus
        {
            Name = "Gateway", Status = "Down", CheckedAt = stale, LatencyMs = 34
        }, CancellationToken.None);
        await context.Components.PutAsync("LocalStorage", new PlatformComponentStatus
        {
            Name = "LocalStorage", Status = "Operational", CheckedAt = stale, LatencyMs = 56
        }, CancellationToken.None);

        var status = await context.Service.RefreshAsync(CancellationToken.None);

        Assert.Equal("Unknown", Assert.Single(status.Components, item => item.Name == "ControlPlane").Status);
        Assert.Equal("Unknown", Assert.Single(status.Components, item => item.Name == "Gateway").Status);
        Assert.All(status.Components.Where(item => item.Name is "ControlPlane" or "Gateway"), item =>
        {
            Assert.Null(item.CheckedAt);
            Assert.Null(item.LatencyMs);
        });
        Assert.Null(await context.Components.GetAsync("LocalStorage", CancellationToken.None));
        Assert.NotNull(await context.Components.GetAsync("OperationsStorage", CancellationToken.None));
        Assert.Equal(0, context.HttpClients.CreateCount);
    }

    [Fact]
    public async Task Null_and_default_checks_do_not_affect_freshness_or_overall_status()
    {
        using var context = new StatusContext();
        var checkedAt = new DateTimeOffset(2026, 2, 3, 4, 5, 6, TimeSpan.Zero);
        await context.Components.PutAsync("checked", new PlatformComponentStatus
        {
            Name = "checked", Status = "Operational", CheckedAt = checkedAt
        }, CancellationToken.None);
        await context.Components.PutAsync("null-check", new PlatformComponentStatus
        {
            Name = "null-check", Status = "Down", CheckedAt = null
        }, CancellationToken.None);
        await context.Components.PutAsync("default-check", new PlatformComponentStatus
        {
            Name = "default-check", Status = "Down", CheckedAt = default
        }, CancellationToken.None);

        var status = await context.Service.GetAsync(CancellationToken.None);

        Assert.Equal(checkedAt, status.SnapshotAt);
        Assert.Equal(checkedAt, status.LastRefreshedAt);
        Assert.Equal("Unknown", status.OverallStatus);
    }

    [Fact]
    public async Task Deployment_profile_uses_operations_identity_and_never_probes_or_leaks_configuration()
    {
        const string deploymentMarker = "deployment-42";
        const string versionMarker = "observability-version-must-not-leak";
        const string connectionMarker = "connection-string-must-not-leak";
        using var context = new StatusContext();
        context.Configuration["Operations:DeploymentId"] = $"  {deploymentMarker}  ";
        context.Configuration["Observability:ServiceVersion"] = versionMarker;
        context.Configuration["ConnectionStrings:Postgres"] = $"Host=secret-host;Password={connectionMarker}";
        context.Clock.UtcNow = new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);

        var status = await context.Service.GetAsync(CancellationToken.None);

        Assert.NotNull(status.DeploymentProfile);
        Assert.Equal(deploymentMarker, status.DeploymentProfile.DeploymentId);
        Assert.Equal("Staging", status.DeploymentProfile.Environment);
        Assert.Equal(typeof(PlatformStatusService).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
            status.DeploymentProfile.BuildVersion);
        Assert.Equal("json_files", status.DeploymentProfile.OperationsStorage);
        Assert.Equal(context.Clock.UtcNow, status.DeploymentProfile.ReadAt);
        Assert.Equal(status.GeneratedAt, status.DeploymentProfile.ReadAt);
        Assert.Equal(0, context.HttpClients.CreateCount);

        var json = JsonSerializer.Serialize(status, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.DoesNotContain(versionMarker, json, StringComparison.Ordinal);
        Assert.DoesNotContain(connectionMarker, json, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-host", json, StringComparison.Ordinal);
        Assert.DoesNotContain(context.Root, json, StringComparison.Ordinal);
        Assert.DoesNotContain("http://", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("https://", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Deployment_profile_identity_is_null_when_configuration_is_blank()
    {
        using var context = new StatusContext();
        context.Configuration["Operations:DeploymentId"] = "   ";

        var status = await context.Service.GetAsync(CancellationToken.None);

        Assert.NotNull(status.DeploymentProfile);
        Assert.Null(status.DeploymentProfile.DeploymentId);
        Assert.Equal(0, context.HttpClients.CreateCount);
    }

    [Fact]
    public async Task Refresh_keeps_local_liveness_without_latency_and_scopes_storage_diagnostics()
    {
        using var context = new StatusContext();

        var status = await context.Service.RefreshAsync(CancellationToken.None);

        var operations = Assert.Single(status.Components, item => item.Name == "Operations");
        Assert.Equal("Operational", operations.Status);
        Assert.Null(operations.LatencyMs);
        Assert.NotNull(operations.CheckedAt);
        var storage = Assert.Single(status.Components, item => item.Name == "OperationsStorage");
        Assert.Contains("Operations JSON filesystem", storage.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(context.Root, storage.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("SQLite", storage.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("container", storage.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(status.Components, item => item.Name == "LocalStorage");
    }

    [Fact]
    public async Task Refresh_probes_startup_operations_path_after_configuration_changes()
    {
        using var context = new StatusContext();
        var changedPath = Path.Combine(context.Root, "changed-operations-path");
        await File.WriteAllTextAsync(changedPath, "not a directory");
        context.Configuration["Data:OperationsPath"] = changedPath;

        var status = await context.Service.RefreshAsync(CancellationToken.None);

        Assert.Equal("Operational", Assert.Single(status.Components,
            component => component.Name == "OperationsStorage").Status);
        Assert.True(File.Exists(Path.Combine(context.Root, "components.json")));
        Assert.False(Directory.Exists(changedPath));
    }

    [Fact]
    public async Task Public_status_does_not_publish_persisted_component_diagnostics()
    {
        using var context = new StatusContext();
        const string urlMarker = "http://secret-host.internal";
        const string versionMarker = "release-version-marker";
        await context.Components.PutAsync("api", new PlatformComponentStatus
        {
            Name = "api",
            Status = "Operational",
            CheckedAt = context.Clock.UtcNow,
            Message = $"{urlMarker} {versionMarker}"
        }, CancellationToken.None);

        var status = await context.Service.GetPublicAsync(CancellationToken.None);
        var json = JsonSerializer.Serialize(status, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.DoesNotContain(urlMarker, json, StringComparison.Ordinal);
        Assert.DoesNotContain(versionMarker, json, StringComparison.Ordinal);
        Assert.DoesNotContain("deployment_profile", json, StringComparison.Ordinal);
        Assert.Equal("Component is operational.", Assert.Single(status.Components).Message);
    }

    private sealed class StatusContext : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), $"regent-status-profile-{Guid.NewGuid():N}");

        public StatusContext()
        {
            Directory.CreateDirectory(_root);
            Root = _root;
            Configuration = new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Data:OperationsPath"] = _root,
                    ["Operations:DeploymentId"] = "",
                    ["Services:ControlPlane"] = "",
                    ["Services:Gateway"] = ""
                }).Build();
            HttpClients = new CountingHttpClientFactory(new HealthyHandler());
            Clock = new MutableClock();
            Components = new JsonDocumentStore<PlatformComponentStatus>(Path.Combine(_root, "components.json"));
            Incidents = new JsonDocumentStore<PlatformIncident>(Path.Combine(_root, "incidents.json"));
            Service = new PlatformStatusService(Components, Incidents, HttpClients, Configuration,
                new TestHostEnvironment { ContentRootPath = _root }, Clock,
                componentStatusPath: Path.Combine(_root, "components.json"),
                incidentStatusPath: Path.Combine(_root, "incidents.json"));
        }

        public string Root { get; }
        public IConfigurationRoot Configuration { get; }
        public CountingHttpClientFactory HttpClients { get; }
        public MutableClock Clock { get; }
        public JsonDocumentStore<PlatformComponentStatus> Components { get; }
        public JsonDocumentStore<PlatformIncident> Incidents { get; }
        public PlatformStatusService Service { get; }

        public void Dispose() => Directory.Delete(_root, recursive: true);
    }

    private sealed class TestHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Staging";
        public string ApplicationName { get; set; } = "RegentAgent.Operations.Tests";
        public string ContentRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class MutableClock : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => UtcNow;
    }

    private sealed class CountingHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public int CreateCount { get; private set; }
        public HttpClient CreateClient(string name)
        {
            CreateCount++;
            return new HttpClient(handler, disposeHandler: false);
        }
    }

    private sealed class HealthyHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
    }
}
