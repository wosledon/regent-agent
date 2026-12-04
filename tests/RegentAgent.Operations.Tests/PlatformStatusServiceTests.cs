using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using RegentAgent.Contracts.Operations;
using RegentAgent.Operations;
using RegentAgent.Storage;

namespace RegentAgent.Operations.Tests;

public sealed class PlatformStatusServiceTests
{
    [Fact]
    public async Task Refresh_returns_degraded_in_memory_status_when_component_path_is_unusable()
    {
        using var context = new StatusContext();
        Directory.CreateDirectory(context.ComponentsPath);

        var status = await context.Service.RefreshAsync(CancellationToken.None);

        Assert.Equal("Degraded", status.OverallStatus);
        Assert.Empty(status.Incidents);
        var storage = Assert.Single(status.Components, component => component.Name == "OperationsStorage");
        Assert.Equal("Degraded", storage.Status);
        Assert.Contains("could not be persisted", storage.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(context.ComponentsPath, storage.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Refresh_returns_degraded_status_when_incident_store_is_corrupt()
    {
        using var context = new StatusContext();
        await File.WriteAllTextAsync(context.IncidentsPath, "not-json");

        var status = await context.Service.RefreshAsync(CancellationToken.None);

        Assert.Equal("Degraded", status.OverallStatus);
        Assert.Empty(status.Incidents);
        var operations = Assert.Single(status.Components, component => component.Name == "Operations");
        Assert.Equal("Degraded", operations.Status);
        Assert.Contains("incident status could not be read", operations.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(context.IncidentsPath, operations.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Refresh_keeps_major_outage_for_open_sev1_when_component_store_is_unusable()
    {
        using var context = new StatusContext();
        var incident = new PlatformIncident
        {
            Title = "Control plane unavailable",
            Message = "All control plane requests are failing.",
            Severity = "SEV1",
            Status = "Open",
            StartedAt = DateTimeOffset.UtcNow
        };
        await new JsonDocumentStore<PlatformIncident>(context.IncidentsPath)
            .PutAsync(incident.Id.ToString(), incident, CancellationToken.None);
        Directory.CreateDirectory(context.ComponentsPath);

        var status = await context.Service.RefreshAsync(CancellationToken.None);

        Assert.Equal("MajorOutage", status.OverallStatus);
        Assert.Equal("SEV1", Assert.Single(status.Incidents).Severity);
        Assert.Equal("Degraded", Assert.Single(status.Components,
            component => component.Name == "OperationsStorage").Status);
    }

    [Fact]
    public async Task Refresh_returns_operational_status_for_an_empty_valid_incident_store()
    {
        using var context = new StatusContext();
        await File.WriteAllTextAsync(context.IncidentsPath, "{}");

        var status = await context.Service.RefreshAsync(CancellationToken.None);

        Assert.Equal("Operational", status.OverallStatus);
        Assert.Empty(status.Incidents);
        Assert.All(status.Components, component => Assert.Equal("Operational", component.Status));
    }

    [Fact]
    public async Task GetPublicAsync_returns_degraded_when_public_store_parent_is_not_a_directory()
    {
        using var context = new StatusContext();
        var blockedParent = Path.Combine(Path.GetDirectoryName(context.ComponentsPath)!, "blocked-parent");
        await File.WriteAllTextAsync(blockedParent, "not a directory");
        using var blockedContext = new StatusContext(
            Path.Combine(blockedParent, "components.json"),
            Path.Combine(blockedParent, "incidents.json"));

        var status = await blockedContext.Service.GetPublicAsync(CancellationToken.None);

        Assert.Equal("Degraded", status.OverallStatus);
        Assert.Empty(status.Components);
        Assert.Empty(status.Incidents);
    }

    [Fact]
    public async Task GetPublicAsync_returns_degraded_when_public_store_parent_is_missing()
    {
        using var context = new StatusContext();
        var missingParent = Path.Combine(Path.GetDirectoryName(context.ComponentsPath)!, "missing-parent");
        using var missingContext = new StatusContext(
            Path.Combine(missingParent, "components.json"),
            Path.Combine(missingParent, "incidents.json"));

        var status = await missingContext.Service.GetPublicAsync(CancellationToken.None);

        Assert.Equal("Degraded", status.OverallStatus);
        Assert.Empty(status.Components);
        Assert.Empty(status.Incidents);
    }

    [Fact]
    public async Task GetPublicAsync_maps_only_genuinely_absent_initial_stores_to_empty_objects()
    {
        using var context = new StatusContext();

        var status = await context.Service.GetPublicAsync(CancellationToken.None);

        Assert.Equal("Unknown", status.OverallStatus);
        Assert.Empty(status.Components);
        Assert.Empty(status.Incidents);
    }

    [Fact]
    public async Task GetPublicAsync_returns_degraded_when_initial_store_is_a_directory()
    {
        using var context = new StatusContext();
        Directory.CreateDirectory(context.ComponentsPath);

        var status = await context.Service.GetPublicAsync(CancellationToken.None);

        Assert.Equal("Degraded", status.OverallStatus);
        Assert.Empty(status.Components);
        Assert.Empty(status.Incidents);
    }

    [Fact]
    public async Task GetPublicAsync_caps_incident_count_and_keeps_open_incidents_in_order()
    {
        using var context = new StatusContext();
        var store = new JsonDocumentStore<PlatformIncident>(context.IncidentsPath);
        var now = DateTimeOffset.UtcNow;
        var expectedIds = new List<Guid>();
        for (var index = 0; index < PlatformStatusService.MaximumPublicIncidents + 10; index++)
        {
            var incident = new PlatformIncident
            {
                Title = $"Incident {index:D2}",
                Message = "Internal details",
                PublicImpact = "Customers may experience delays.",
                Severity = "SEV3",
                Status = "Open",
                StartedAt = now.AddMinutes(-index)
            };
            expectedIds.Add(incident.Id);
            await store.PutAsync(incident.Id.ToString(), incident, CancellationToken.None);
        }

        var resolved = new PlatformIncident
        {
            Title = "Resolved", Message = "Resolved", PublicImpact = "Resolved", Severity = "SEV3",
            Status = "Resolved", StartedAt = now.AddDays(1), ResolvedAt = now
        };
        await store.PutAsync(resolved.Id.ToString(), resolved, CancellationToken.None);

        var status = await context.Service.GetPublicAsync(CancellationToken.None);

        Assert.Equal(PlatformStatusService.MaximumPublicIncidents, status.Incidents.Count);
        Assert.Equal(expectedIds.Take(PlatformStatusService.MaximumPublicIncidents),
            status.Incidents.Select(incident => incident.Id));
        Assert.DoesNotContain(status.Incidents, incident => incident.Id == resolved.Id);
        Assert.Equal("Degraded", status.OverallStatus);
    }

    [Fact]
    public async Task GetPublicAsync_caps_total_public_incident_text_size()
    {
        using var context = new StatusContext();
        var store = new JsonDocumentStore<PlatformIncident>(context.IncidentsPath);
        var now = DateTimeOffset.UtcNow;
        for (var index = 0; index < 30; index++)
        {
            var incident = new PlatformIncident
            {
                Title = new string('t', 100),
                Message = "Internal details",
                PublicImpact = new string('i', 1000),
                Severity = "SEV3",
                Status = "Open",
                StartedAt = now.AddMinutes(-index)
            };
            await store.PutAsync(incident.Id.ToString(), incident, CancellationToken.None);
        }

        var status = await context.Service.GetPublicAsync(CancellationToken.None);

        Assert.InRange(status.Incidents.Count, 1, 29);
        Assert.True(status.Incidents.Sum(incident => incident.Title.Length + incident.Message.Length)
            <= PlatformStatusService.MaximumPublicIncidentTextLength);
        Assert.Equal(status.Incidents.Select(incident => incident.StartedAt),
            status.Incidents.Select(incident => incident.StartedAt).OrderByDescending(value => value));
    }

    [Fact]
    public async Task GetPublicAsync_uses_fallback_for_oversized_legacy_fields_while_ops_status_keeps_raw_values()
    {
        using var context = new StatusContext();
        var title = new string('t', PublicIncidentText.MaximumTitleLength + 1);
        var impact = new string('i', PublicIncidentText.MaximumLength + 1);
        var incident = new PlatformIncident
        {
            Title = title,
            Message = "Internal details",
            PublicImpact = impact,
            Severity = "SEV3",
            Status = "Open",
            StartedAt = DateTimeOffset.UtcNow
        };
        await new JsonDocumentStore<PlatformIncident>(context.IncidentsPath)
            .PutAsync(incident.Id.ToString(), incident, CancellationToken.None);

        var publicStatus = await context.Service.GetPublicAsync(CancellationToken.None);
        var publicIncident = Assert.Single(publicStatus.Incidents);
        Assert.Equal(PublicIncidentText.MissingImpactMessage, publicIncident.Title);
        Assert.Equal(PublicIncidentText.MissingImpactMessage, publicIncident.Message);

        var opsStatus = await context.Service.GetAsync(CancellationToken.None);
        var opsIncident = Assert.Single(opsStatus.Incidents);
        Assert.Equal(title, opsIncident.Title);
        Assert.Equal(impact, opsIncident.PublicImpact);
    }

    private sealed class StatusContext : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), $"regent-status-tests-{Guid.NewGuid():N}");

        public StatusContext(string? publicComponentsPath = null, string? publicIncidentsPath = null)
        {
            Directory.CreateDirectory(_root);
            ComponentsPath = Path.Combine(_root, "components.json");
            IncidentsPath = Path.Combine(_root, "incidents.json");
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Data:OperationsPath"] = _root,
                    ["Services:ControlPlane"] = "http://controlplane.test",
                    ["Services:Gateway"] = "http://gateway.test"
                }).Build();
            Service = new PlatformStatusService(
                new JsonDocumentStore<PlatformComponentStatus>(ComponentsPath),
                new JsonDocumentStore<PlatformIncident>(IncidentsPath),
                new HealthyHttpClientFactory(),
                configuration,
                new TestHostEnvironment { ContentRootPath = _root },
                TimeProvider.System,
                componentStatusPath: publicComponentsPath ?? ComponentsPath,
                incidentStatusPath: publicIncidentsPath ?? IncidentsPath);
        }

        public string ComponentsPath { get; }
        public string IncidentsPath { get; }
        public PlatformStatusService Service { get; }

        public void Dispose() => Directory.Delete(_root, recursive: true);
    }

    private sealed class TestHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "RegentAgent.Operations.Tests";
        public string ContentRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class HealthyHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new HealthyHandler());
    }

    private sealed class HealthyHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
    }
}
