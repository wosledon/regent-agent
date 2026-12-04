using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RegentAgent.Contracts.Operations;
using RegentAgent.Operations;
using RegentAgent.Storage;
using Xunit;
using Xunit.Abstractions;

namespace RegentAgent.Operations.Tests;

[CollectionDefinition("Public status benchmark", DisableParallelization = true)]
public sealed class PublicStatusBenchmarkCollection;

public sealed partial class OperationsApiTests
{
    [Fact]
    public async Task Platform_status_reports_actual_freshness_without_advancing_snapshot_time()
    {
        using var factory = new OperationsWebApplicationFactory("Development", true, useMutableClock: true);
        using var client = factory.CreateClient();
        var generatedAt = factory.Clock.UtcNow;

        using var empty = await client.GetAsync("/public-status");
        Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
        using var emptyDocument = JsonDocument.Parse(await empty.Content.ReadAsStringAsync());
        Assert.Equal("Unknown", emptyDocument.RootElement.GetProperty("overall_status").GetString());
        Assert.Equal(JsonValueKind.Null, emptyDocument.RootElement.GetProperty("snapshot_at").ValueKind);
        Assert.Equal(JsonValueKind.Null, emptyDocument.RootElement.GetProperty("last_refreshed_at").ValueKind);
        Assert.Equal(JsonValueKind.Null, emptyDocument.RootElement.GetProperty("checked_at").ValueKind);
        Assert.Equal(generatedAt, emptyDocument.RootElement.GetProperty("generated_at").GetDateTimeOffset());
        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<PlatformComponentStatus>>()
            .GetAllAsync(CancellationToken.None));

        factory.Clock.UtcNow = generatedAt.AddMinutes(10);
        using var stillEmpty = await client.GetAsync("/public-status");
        using var stillEmptyDocument = JsonDocument.Parse(await stillEmpty.Content.ReadAsStringAsync());
        Assert.Equal(generatedAt.AddMinutes(10), stillEmptyDocument.RootElement.GetProperty("generated_at").GetDateTimeOffset());
        Assert.Equal(JsonValueKind.Null, stillEmptyDocument.RootElement.GetProperty("snapshot_at").ValueKind);

        var oldest = generatedAt.AddMinutes(-5);
        var newest = generatedAt.AddMinutes(-1);
        var components = factory.Services.GetRequiredService<JsonDocumentStore<PlatformComponentStatus>>();
        await components.PutAsync("a", new PlatformComponentStatus
        {
            Name = "a", Status = "Operational", CheckedAt = newest
        }, CancellationToken.None);
        await components.PutAsync("b", new PlatformComponentStatus
        {
            Name = "b", Status = "Operational", CheckedAt = oldest
        }, CancellationToken.None);

        using var checkedStatus = await client.GetAsync("/public-status");
        using var checkedDocument = JsonDocument.Parse(await checkedStatus.Content.ReadAsStringAsync());
        Assert.Equal(oldest, checkedDocument.RootElement.GetProperty("snapshot_at").GetDateTimeOffset());
        Assert.Equal(oldest, checkedDocument.RootElement.GetProperty("checked_at").GetDateTimeOffset());
        Assert.Equal(newest, checkedDocument.RootElement.GetProperty("last_refreshed_at").GetDateTimeOffset());
        Assert.Equal("Operational", checkedDocument.RootElement.GetProperty("overall_status").GetString());

        factory.Clock.UtcNow = generatedAt.AddMinutes(20);
        using var later = await client.GetAsync("/public-status");
        using var laterDocument = JsonDocument.Parse(await later.Content.ReadAsStringAsync());
        Assert.Equal(oldest, laterDocument.RootElement.GetProperty("snapshot_at").GetDateTimeOffset());
        Assert.Equal(newest, laterDocument.RootElement.GetProperty("last_refreshed_at").GetDateTimeOffset());
        Assert.Equal(generatedAt.AddMinutes(20), laterDocument.RootElement.GetProperty("generated_at").GetDateTimeOffset());
    }

    [Theory]
    [InlineData("Operational", "Operational", null, "Operational")]
    [InlineData("Down", "Operational", null, "Degraded")]
    [InlineData("Down", "Down", null, "Down")]
    [InlineData("Degraded", "Operational", null, "Degraded")]
    [InlineData("Operational", "Operational", "SEV1", "MajorOutage")]
    [InlineData("Operational", "Operational", "SEV2", "Degraded")]
    public async Task Platform_status_preserves_distinct_overall_states(string first, string second,
        string? severity, string expected)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        var now = DateTimeOffset.UtcNow;
        var components = factory.Services.GetRequiredService<JsonDocumentStore<PlatformComponentStatus>>();
        await components.PutAsync("a", new PlatformComponentStatus { Name = "a", Status = first, CheckedAt = now }, CancellationToken.None);
        await components.PutAsync("b", new PlatformComponentStatus { Name = "b", Status = second, CheckedAt = now }, CancellationToken.None);
        if (severity is not null)
            await factory.Services.GetRequiredService<JsonDocumentStore<PlatformIncident>>().PutAsync(Guid.NewGuid().ToString(),
                new PlatformIncident { Title = "Impact", Message = "Impact", Severity = severity, Status = "Open", StartedAt = now },
                CancellationToken.None);

        using var response = await client.GetAsync("/public-status");
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(expected, document.RootElement.GetProperty("overall_status").GetString());
    }

    [Fact]
    public async Task Public_status_is_anonymous_sanitized_and_keeps_acknowledged_incidents_active()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        var now = DateTimeOffset.UtcNow;
        const string tenantMarker = "tenant-internal-marker";
        const string tokenMarker = "token-internal-marker";
        var incidents = factory.Services.GetRequiredService<JsonDocumentStore<PlatformIncident>>();
        var openId = Guid.NewGuid();
        var acknowledgedId = Guid.NewGuid();
        var legacyId = Guid.NewGuid();
        var resolvedId = Guid.NewGuid();
        await incidents.PutAsync(openId.ToString(), new PlatformIncident
        {
            Id = openId, Title = $"Public impact for {tenantMarker}", Message = $"Internal {tenantMarker} {tokenMarker}",
            PublicImpact = "Customers may experience delayed responses.", Severity = "SEV3", Status = "Open",
            Commander = "internal-commander", Owner = "internal-owner", StartedAt = now,
            EvidenceRefs = ["evidence://secret"], PostmortemRef = "postmortem://secret",
            Timeline = [new IncidentTimelineEntry { At = now, Actor = "internal", Action = "created", Message = tokenMarker }]
        }, CancellationToken.None);
        await incidents.PutAsync(acknowledgedId.ToString(), new PlatformIncident
        {
            Id = acknowledgedId, Title = "Elevated errors", Message = $"Internal {tokenMarker}",
            PublicImpact = "We are investigating elevated error rates.", Severity = "SEV2", Status = "Acknowledged",
            StartedAt = now.AddMinutes(-5)
        }, CancellationToken.None);
        await incidents.PutAsync(legacyId.ToString(), new PlatformIncident
        {
            Id = legacyId, Title = "Legacy incident", Message = $"Internal {tenantMarker} {tokenMarker}",
            Severity = "SEV3", Status = "Open", StartedAt = now.AddMinutes(-10)
        }, CancellationToken.None);
        await incidents.PutAsync(resolvedId.ToString(), new PlatformIncident
        {
            Id = resolvedId, Title = "Resolved", Message = "Resolved", PublicImpact = "Resolved",
            Severity = "SEV3", Status = "Resolved", StartedAt = now.AddMinutes(-20), ResolvedAt = now
        }, CancellationToken.None);

        using var publicResponse = await client.GetAsync("/public-status");
        Assert.Equal(HttpStatusCode.OK, publicResponse.StatusCode);
        var publicJson = await publicResponse.Content.ReadAsStringAsync();
        Assert.DoesNotContain(tenantMarker, publicJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(tokenMarker, publicJson, StringComparison.OrdinalIgnoreCase);
        using var publicDocument = JsonDocument.Parse(publicJson);
        var publicIncidents = publicDocument.RootElement.GetProperty("incidents").EnumerateArray()
            .ToDictionary(item => item.GetProperty("id").GetGuid());
        Assert.Equal(3, publicIncidents.Count);
        Assert.Equal("Customers may experience delayed responses.", publicIncidents[openId].GetProperty("message").GetString());
        Assert.Equal("Acknowledged", publicIncidents[acknowledgedId].GetProperty("status").GetString());
        Assert.Equal("Impact details are being assessed.", publicIncidents[legacyId].GetProperty("message").GetString());
        Assert.DoesNotContain(resolvedId, publicIncidents.Keys);
        Assert.All(publicIncidents.Values, incident =>
        {
            Assert.False(incident.TryGetProperty("commander", out _));
            Assert.False(incident.TryGetProperty("owner", out _));
            Assert.False(incident.TryGetProperty("evidenceRefs", out _));
            Assert.False(incident.TryGetProperty("timeline", out _));
        });

        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        using var opsResponse = await client.GetAsync("/ops/incidents");
        var opsJson = await opsResponse.Content.ReadAsStringAsync();
        Assert.Contains(tenantMarker, opsJson, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(tokenMarker, opsJson, StringComparison.OrdinalIgnoreCase);
        using var opsDocument = JsonDocument.Parse(opsJson);
        Assert.Equal(4, opsDocument.RootElement.GetProperty("items").GetArrayLength());
        Assert.NotEqual(default, opsDocument.RootElement.GetProperty("snapshot_at").GetDateTimeOffset());
    }

    [Theory]
    [InlineData("token")]
    [InlineData("apiKey")]
    [InlineData("password")]
    [InlineData("credentials")]
    [InlineData("auth")]
    public async Task Public_status_redacts_unquoted_sensitive_keys_with_closed_block_comment_bypass(string key)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        const string secret = "closed-comment-secret-731";
        var incidentId = Guid.NewGuid();
        await factory.Services.GetRequiredService<JsonDocumentStore<PlatformIncident>>().PutAsync(
            incidentId.ToString(), new PlatformIncident
            {
                Id = incidentId,
                Title = $"Title: {key}/*previous value: {secret}*/",
                Message = "Internal details must not be public.",
                PublicImpact = $"Impact: {key}/*previous value: {secret}*/",
                Severity = "SEV3",
                Status = "Open",
                StartedAt = DateTimeOffset.UtcNow
            }, CancellationToken.None);

        using var response = await client.GetAsync("/public-status");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var publicJson = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(secret, publicJson, StringComparison.Ordinal);
        Assert.Contains("[redacted]", publicJson, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(PublicIncidentTextTests.BearerAssignmentCases), MemberType = typeof(PublicIncidentTextTests))]
    public Task Public_status_never_persists_or_publishes_bearer_assignment_secrets(string text, string expected) =>
        AssertIncidentPersistenceAndPublicRedactionAsync(text, expected, ["SECRET", "opaque-secret"]);

    [Theory]
    [MemberData(nameof(PublicIncidentTextTests.BearerStructuredCredentialCases), MemberType = typeof(PublicIncidentTextTests))]
    public Task Public_status_never_persists_or_publishes_bearer_structured_secrets(string text, string[] secrets) =>
        AssertIncidentPersistenceAndPublicRedactionAsync(text, "[redacted]", secrets);

    [Theory]
    [MemberData(nameof(PublicIncidentTextTests.EscapedQuoteCredentialCases), MemberType = typeof(PublicIncidentTextTests))]
    public Task Public_status_never_preserves_escaped_quote_credential_tails(string text, string[] secrets) =>
        AssertIncidentPersistenceAndPublicRedactionAsync(text, "[redacted]", secrets);

    [Theory]
    [MemberData(nameof(PublicIncidentTextTests.SensitiveBalancedValueCases), MemberType = typeof(PublicIncidentTextTests))]
    public Task Public_status_never_preserves_balanced_sensitive_value_tails(string text, string[] secrets) =>
        AssertIncidentPersistenceAndPublicRedactionAsync(text, "[redacted]", secrets);

    [Theory]
    [MemberData(nameof(PublicIncidentTextTests.EscapedQuoteCredentialCases), MemberType = typeof(PublicIncidentTextTests))]
    public async Task Public_status_never_persists_or_publishes_encoded_escaped_quote_tails(string text,
        string[] secrets)
    {
        var encoded = PercentEncodeEveryByte(text);
        await AssertIncidentPersistenceAndPublicRedactionAsync(encoded, PublicIncidentText.MissingImpactMessage, secrets);
        await AssertIncidentPersistenceAndPublicRedactionAsync(PercentEncodeEveryByte(encoded),
            PublicIncidentText.MissingImpactMessage, secrets);
    }

    [Theory]
    [MemberData(nameof(PublicIncidentTextTests.SensitiveBalancedValueCases), MemberType = typeof(PublicIncidentTextTests))]
    public async Task Public_status_never_persists_or_publishes_encoded_balanced_sensitive_value_tails(string text,
        string[] secrets)
    {
        var encoded = PercentEncodeEveryByte(text);
        await AssertIncidentPersistenceAndPublicRedactionAsync(encoded, PublicIncidentText.MissingImpactMessage, secrets);
        await AssertIncidentPersistenceAndPublicRedactionAsync(PercentEncodeEveryByte(encoded),
            PublicIncidentText.MissingImpactMessage, secrets);
    }

    [Theory]
    [MemberData(nameof(PublicIncidentTextTests.UnterminatedSensitiveCommentCases), MemberType = typeof(PublicIncidentTextTests))]
    public async Task Public_status_fails_closed_for_unterminated_comments_after_sensitive_keys(string text,
        string[] secrets)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        Assert.False(client.DefaultRequestHeaders.Contains("Cookie"));
        var incidentId = Guid.NewGuid();
        await factory.Services.GetRequiredService<JsonDocumentStore<PlatformIncident>>().PutAsync(
            incidentId.ToString(), new PlatformIncident
            {
                Id = incidentId,
                Title = text,
                Message = "Internal details must not be public.",
                PublicImpact = text,
                Severity = "SEV3",
                Status = "Open",
                StartedAt = DateTimeOffset.UtcNow
            }, CancellationToken.None);

        using var response = await client.GetAsync("/public-status");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var publicJson = await response.Content.ReadAsStringAsync();
        foreach (var secret in secrets)
            Assert.DoesNotContain(secret, publicJson, StringComparison.OrdinalIgnoreCase);
        using var document = JsonDocument.Parse(publicJson);
        var incident = Assert.Single(document.RootElement.GetProperty("incidents").EnumerateArray());
        Assert.Equal("[redacted]", incident.GetProperty("title").GetString());
        Assert.Equal("[redacted]", incident.GetProperty("message").GetString());
    }

    [Theory]
    [MemberData(nameof(PublicIncidentTextTests.NativeScriptCredentialCases), MemberType = typeof(PublicIncidentTextTests))]
    public Task Public_status_never_persists_or_publishes_native_script_credentials(string text, string[] secrets) =>
        AssertIncidentPersistenceAndPublicRedactionAsync(text, PublicIncidentText.MissingImpactMessage, secrets);

    [Theory]
    [MemberData(nameof(PublicIncidentTextTests.MalformedPercentKeyShapeCases), MemberType = typeof(PublicIncidentTextTests))]
    public Task Public_status_never_persists_or_publishes_malformed_percent_key_shapes(string text) =>
        AssertIncidentPersistenceAndPublicRedactionAsync(text, PublicIncidentText.MissingImpactMessage, [text]);

    [Theory]
    [MemberData(nameof(PublicIncidentTextTests.MalformedPercentAuthorityCases), MemberType = typeof(PublicIncidentTextTests))]
    public Task Public_status_never_persists_or_publishes_malformed_percent_authorities(string text) =>
        AssertIncidentPersistenceAndPublicRedactionAsync(text, PublicIncidentText.MissingImpactMessage, [text]);

    private static async Task ClearIncidentsAsync(JsonDocumentStore<PlatformIncident> store)
    {
        var ids = (await store.GetAllAsync(CancellationToken.None)).Select(item => item.Id.ToString()).ToArray();
        if (ids.Length > 0) await store.DeleteAllAsync(ids, CancellationToken.None);
    }

    private static async Task AssertIncidentPersistenceAndPublicRedactionAsync(string text, string expected,
        string[] secrets)
    {
        using var factory = CreateFactory("Development", true);
        using var admin = factory.CreateClient();
        admin.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        using var publicClient = factory.CreateClient();
        await AssertIncidentPersistenceAndPublicRedactionAsync(factory, admin, publicClient, text, expected, secrets);
    }

    private static async Task AssertIncidentPersistenceAndPublicRedactionAsync(OperationsWebApplicationFactory factory,
        HttpClient admin, HttpClient publicClient, string text, string expected, string[] secrets)
    {
        await ClearIncidentsAsync(factory.Services.GetRequiredService<JsonDocumentStore<PlatformIncident>>());
        var body = JsonSerializer.Serialize(new
        {
            title = "Public impact",
            message = "Internal details must not be public.",
            public_impact = text,
            severity = "SEV3",
            commander = "incident-commander",
            owner = "incident-owner"
        });

        using var created = await SendWriteAsync(admin, "POST", "/ops/incidents", body);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        using var createdDocument = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var incidentId = createdDocument.RootElement.GetProperty("id").GetGuid();
        var stored = await factory.Services.GetRequiredService<JsonDocumentStore<PlatformIncident>>()
            .GetAsync(incidentId.ToString(), CancellationToken.None);
        Assert.NotNull(stored);
        Assert.Equal(expected, stored.PublicImpact);
        foreach (var secret in secrets)
            Assert.DoesNotContain(secret, stored.PublicImpact, StringComparison.OrdinalIgnoreCase);

        Assert.False(publicClient.DefaultRequestHeaders.Contains("Cookie"));
        using var publicResponse = await publicClient.GetAsync("/public-status");
        Assert.Equal(HttpStatusCode.OK, publicResponse.StatusCode);
        using var publicDocument = JsonDocument.Parse(await publicResponse.Content.ReadAsStringAsync());
        var publicIncident = Assert.Single(publicDocument.RootElement.GetProperty("incidents").EnumerateArray());
        var publicFields = new List<string?>
        {
            publicIncident.GetProperty("title").GetString(),
            publicIncident.GetProperty("message").GetString()
        };
        if (publicIncident.TryGetProperty("public_impact", out var publicImpact))
            publicFields.Add(publicImpact.GetString());
        foreach (var secret in secrets)
            Assert.All(publicFields, field => Assert.DoesNotContain(secret, field, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(expected, publicIncident.GetProperty("message").GetString());
    }

    [Theory]
    [MemberData(nameof(PublicIncidentTextTests.UnicodeCredentialCases), MemberType = typeof(PublicIncidentTextTests))]
    [MemberData(nameof(PublicIncidentTextTests.ConfusableEmailCases), MemberType = typeof(PublicIncidentTextTests))]
    [MemberData(nameof(PublicIncidentTextTests.AmbiguousUserinfoCases), MemberType = typeof(PublicIncidentTextTests))]
    public async Task Public_status_never_persists_or_publishes_unicode_or_userinfo_secrets(string text)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var body = JsonSerializer.Serialize(new
        {
            title = "Public impact",
            message = "Internal details must not be public.",
            public_impact = text,
            severity = "SEV3",
            commander = "incident-commander",
            owner = "incident-owner"
        });

        using var created = await SendWriteAsync(client, "POST", "/ops/incidents", body);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        using var createdDocument = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var incidentId = createdDocument.RootElement.GetProperty("id").GetGuid();
        var stored = await factory.Services.GetRequiredService<JsonDocumentStore<PlatformIncident>>()
            .GetAsync(incidentId.ToString(), CancellationToken.None);
        Assert.NotNull(stored);
        Assert.Equal(PublicIncidentText.MissingImpactMessage, stored.PublicImpact);

        using var anonymous = factory.CreateClient();
        Assert.False(anonymous.DefaultRequestHeaders.Contains("Cookie"));
        using var publicResponse = await anonymous.GetAsync("/public-status");
        Assert.Equal(HttpStatusCode.OK, publicResponse.StatusCode);
        var publicJson = await publicResponse.Content.ReadAsStringAsync();
        Assert.DoesNotContain("opaque-", publicJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("example.test", publicJson, StringComparison.OrdinalIgnoreCase);
        using var publicDocument = JsonDocument.Parse(publicJson);
        var incident = Assert.Single(publicDocument.RootElement.GetProperty("incidents").EnumerateArray());
        Assert.Equal(PublicIncidentText.MissingImpactMessage, incident.GetProperty("message").GetString());
    }

    [Theory]
    [MemberData(nameof(PublicIncidentTextTests.PublicUrlLexicalSuffixCases), MemberType = typeof(PublicIncidentTextTests))]
    [MemberData(nameof(PublicIncidentTextTests.NativeUnicodeAssignmentCases), MemberType = typeof(PublicIncidentTextTests))]
    [MemberData(nameof(PublicIncidentTextTests.UnicodeCommentSplitCredentialCases), MemberType = typeof(PublicIncidentTextTests))]
    public Task Public_status_never_persists_or_publishes_remaining_redaction_regressions(
        string text, string[] secrets) =>
        AssertIncidentPersistenceAndPublicRedactionAsync(text, PublicIncidentText.MissingImpactMessage, secrets);

    [Theory]
    [MemberData(nameof(PublicIncidentTextTests.AmbiguousUserinfoCases), MemberType = typeof(PublicIncidentTextTests))]
    public async Task Public_status_fails_closed_for_ambiguous_userinfo(string text)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        Assert.False(client.DefaultRequestHeaders.Contains("Cookie"));
        var incidentId = Guid.NewGuid();
        await factory.Services.GetRequiredService<JsonDocumentStore<PlatformIncident>>().PutAsync(
            incidentId.ToString(), new PlatformIncident
            {
                Id = incidentId,
                Title = text,
                Message = "Internal details must not be public.",
                PublicImpact = text,
                Severity = "SEV3",
                Status = "Open",
                StartedAt = DateTimeOffset.UtcNow
            }, CancellationToken.None);

        using var response = await client.GetAsync("/public-status");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var incident = Assert.Single(document.RootElement.GetProperty("incidents").EnumerateArray());
        Assert.Equal(PublicIncidentText.MissingImpactMessage, incident.GetProperty("title").GetString());
        Assert.Equal(PublicIncidentText.MissingImpactMessage, incident.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Public_status_allowlists_component_name_and_status_while_ops_status_keeps_raw_values()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        const string credentialMarker = "sk-abcdefghijklmnop";
        const string internalUrlMarker = "https://user:pass@internal.test/private";
        var rawName = $"ControlPlane {credentialMarker} {internalUrlMarker}";
        var rawStatus = $"Operational {credentialMarker} {internalUrlMarker}";
        await factory.Services.GetRequiredService<JsonDocumentStore<PlatformComponentStatus>>().PutAsync(
            "corrupt-component", new PlatformComponentStatus
            {
                Name = rawName,
                Status = rawStatus,
                CheckedAt = DateTimeOffset.UtcNow,
                Message = $"Internal diagnostics {credentialMarker} {internalUrlMarker}"
            }, CancellationToken.None);

        using var publicResponse = await client.GetAsync("/public-status");
        Assert.Equal(HttpStatusCode.OK, publicResponse.StatusCode);
        var publicJson = await publicResponse.Content.ReadAsStringAsync();
        Assert.DoesNotContain(credentialMarker, publicJson, StringComparison.Ordinal);
        Assert.DoesNotContain(internalUrlMarker, publicJson, StringComparison.OrdinalIgnoreCase);
        using var publicDocument = JsonDocument.Parse(publicJson);
        var publicComponent = Assert.Single(publicDocument.RootElement.GetProperty("components").EnumerateArray());
        Assert.Equal("Unknown", publicComponent.GetProperty("name").GetString());
        Assert.Equal("Unknown", publicComponent.GetProperty("status").GetString());
        Assert.Equal("Component status is unknown.", publicComponent.GetProperty("message").GetString());

        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        using var opsResponse = await client.GetAsync("/ops/status");
        Assert.Equal(HttpStatusCode.OK, opsResponse.StatusCode);
        var opsJson = await opsResponse.Content.ReadAsStringAsync();
        Assert.Contains(credentialMarker, opsJson, StringComparison.Ordinal);
        Assert.Contains(internalUrlMarker, opsJson, StringComparison.OrdinalIgnoreCase);
    }

    private static Task WriteStatusStoreAsync(string dataPath, string fileName, object value) =>
        File.WriteAllTextAsync(Path.Combine(dataPath, fileName), JsonSerializer.Serialize(value));

    internal static WebApplicationFactory<Program> CreatePublicStatusBenchmarkFactory(out string dataPath)
    {
        var factory = CreateFactory("Development", true);
        dataPath = factory.DataPath;
        return factory;
    }

    internal static Task WritePublicStatusBenchmarkStoreAsync(string dataPath, object value) =>
        WriteStatusStoreAsync(dataPath, "status-incidents.json", value);

    private static string PercentEncodeEveryByte(string value) =>
        string.Concat(Encoding.UTF8.GetBytes(value).Select(byteValue => $"%{byteValue:X2}"));

    private static async Task AssertDegradedPublicSnapshotAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/public-status");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync();
        Assert.True(Encoding.UTF8.GetByteCount(json) <= PlatformStatusService.MaximumPublicResponseBytes);
        using var document = JsonDocument.Parse(json);
        Assert.Equal("Degraded", document.RootElement.GetProperty("overall_status").GetString());
        Assert.Empty(document.RootElement.GetProperty("components").EnumerateArray());
        Assert.Empty(document.RootElement.GetProperty("incidents").EnumerateArray());
    }

    [Fact]
    public async Task Public_status_returns_degraded_when_storage_file_exceeds_byte_limit()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        await File.WriteAllTextAsync(Path.Combine(factory.DataPath, "status-components.json"),
            new string('x', PlatformStatusService.MaximumPublicStatusFileBytes + 1));

        await AssertDegradedPublicSnapshotAsync(client);
    }

    [Theory]
    [InlineData("status-components.json")]
    [InlineData("status-incidents.json")]
    public async Task Public_status_returns_degraded_when_storage_path_is_a_directory(string fileName)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        Directory.CreateDirectory(Path.Combine(factory.DataPath, fileName));

        await AssertDegradedPublicSnapshotAsync(client);
    }

    [Fact]
    public async Task Public_status_returns_degraded_when_storage_file_is_locked()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        var path = Path.Combine(factory.DataPath, "status-components.json");
        await File.WriteAllTextAsync(path, "{}");
        await using var locked = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        await AssertDegradedPublicSnapshotAsync(client);
    }

    [Theory]
    [InlineData("status-components.json", """{"a":{"Name":"ControlPlane","name":"Gateway"}}""")]
    [InlineData("status-components.json", """{"a":{"Status":"Operational","STATUS":"Down"}}""")]
    [InlineData("status-components.json", """{"a":{"Name":"ControlPlane","Nested":{"value":1,"VALUE":2}}}""")]
    [InlineData("status-incidents.json", """{"a":{"Title":"One","title":"Two"}}""")]
    [InlineData("status-incidents.json", """{"a":{"PublicImpact":"One","publicimpact":"Two"}}""")]
    [InlineData("status-incidents.json", """{"a":{"Status":"Open","status":"Resolved"}}""")]
    [InlineData("status-incidents.json", """{"a":{"Title":"One"},"A":{"Title":"Two"}}""")]
    [InlineData("status-incidents.json", """{"a":{"Timeline":[{"Message":"one","message":"two"}]}}""")]
    [InlineData("status-incidents.json", """{"a":{"Timeline":[[[{"Message":"one","message":"two"}]]]}}""")]
    [InlineData("status-incidents.json", """{"a":{"Title":"One","\u0054itle":"Two"}}""")]
    public async Task Public_status_returns_degraded_for_case_insensitive_duplicate_properties(
        string fileName, string json)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        await File.WriteAllTextAsync(Path.Combine(factory.DataPath, fileName), json);

        await AssertDegradedPublicSnapshotAsync(client);
    }

    [Fact]
    public async Task Public_status_returns_degraded_when_storage_record_limit_is_exceeded()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        var records = Enumerable.Range(0, PlatformStatusService.MaximumPublicIncidentRecords + 1)
            .ToDictionary(index => index.ToString(), _ => new PlatformIncident
            {
                Title = "Bounded incident",
                PublicImpact = "Customers may experience delays.",
                Severity = "SEV3",
                Status = "Open",
                StartedAt = DateTimeOffset.UtcNow
            });
        await WriteStatusStoreAsync(factory.DataPath, "status-incidents.json", records);

        await AssertDegradedPublicSnapshotAsync(client);
    }

    [Fact]
    public async Task Public_status_returns_degraded_when_storage_field_length_limit_is_exceeded()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        var records = new Dictionary<string, object>
        {
            ["corrupt"] = new
            {
                Name = new string('n', PlatformStatusService.MaximumPublicStoredFieldLength + 1),
                Status = "Operational"
            }
        };
        await WriteStatusStoreAsync(factory.DataPath, "status-components.json", records);

        await AssertDegradedPublicSnapshotAsync(client);
    }

    [Fact]
    public async Task Public_status_returns_degraded_when_storage_number_field_length_limit_is_exceeded()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        var json = "{\"corrupt\":{\"Name\":\"Unknown\",\"Status\":\"Operational\",\"LatencyMs\":"
            + new string('9', PlatformStatusService.MaximumPublicStoredFieldLength + 1) + "}}";
        await File.WriteAllTextAsync(Path.Combine(factory.DataPath, "status-components.json"), json);

        await AssertDegradedPublicSnapshotAsync(client);
    }

    [Fact]
    public async Task Public_status_returns_degraded_when_public_component_limit_is_exceeded()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        var records = Enumerable.Range(0, PlatformStatusService.MaximumPublicComponents + 1)
            .ToDictionary(index => index.ToString(), _ => new PlatformComponentStatus
            {
                Name = "Unknown",
                Status = "Operational",
                CheckedAt = DateTimeOffset.UtcNow
            });
        await WriteStatusStoreAsync(factory.DataPath, "status-components.json", records);

        await AssertDegradedPublicSnapshotAsync(client);
    }

    [Fact]
    public async Task Public_status_returns_degraded_when_serialized_response_byte_limit_is_exceeded()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        var title = string.Concat(Enumerable.Repeat("😀", 100));
        var impact = string.Concat(Enumerable.Repeat("😀", 1000));
        var records = Enumerable.Range(0, 10).ToDictionary(index => index.ToString(), _ => new PlatformIncident
        {
            Title = title,
            PublicImpact = impact,
            Severity = "SEV3",
            Status = "Open",
            StartedAt = DateTimeOffset.UtcNow
        });
        await WriteStatusStoreAsync(factory.DataPath, "status-incidents.json", records);

        await AssertDegradedPublicSnapshotAsync(client);
    }

    [Fact]
    public async Task Public_status_projects_only_the_bounded_newest_open_incidents()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        var now = DateTimeOffset.UtcNow;
        var records = new Dictionary<string, PlatformIncident>();
        var expectedIds = new List<Guid>();
        for (var index = 0; index < PlatformStatusService.MaximumPublicIncidentRecords; index++)
        {
            var incident = new PlatformIncident
            {
                Title = $"Incident {index:D3}",
                PublicImpact = "Customers may experience delays.",
                Severity = "SEV3",
                Status = "Open",
                StartedAt = now.AddMinutes(-index)
            };
            records[incident.Id.ToString()] = incident;
            if (index < PlatformStatusService.MaximumPublicIncidents) expectedIds.Add(incident.Id);
        }
        await WriteStatusStoreAsync(factory.DataPath, "status-incidents.json", records);

        using var response = await client.GetAsync("/public-status");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var incidents = document.RootElement.GetProperty("incidents").EnumerateArray()
            .Select(item => item.GetProperty("id").GetGuid()).ToArray();
        Assert.Equal(PlatformStatusService.MaximumPublicIncidents, incidents.Length);
        Assert.Equal(expectedIds, incidents);
    }

    [Theory]
    [InlineData("a,", "b,")]
    [InlineData("=a", "=a")]
    public async Task Public_status_sanitizes_maximum_allowed_incident_payloads_within_work_budget(
        string titleToken, string impactToken)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        var now = DateTimeOffset.UtcNow;
        var title = string.Concat(Enumerable.Repeat(titleToken, PublicIncidentText.MaximumTitleLength / 2));
        var impact = string.Concat(Enumerable.Repeat(impactToken, PublicIncidentText.MaximumLength / 2));
        var records = Enumerable.Range(0, PlatformStatusService.MaximumPublicIncidentRecords)
            .ToDictionary(index => index.ToString(), index => new PlatformIncident
            {
                Id = Guid.NewGuid(),
                Title = title,
                PublicImpact = impact,
                Severity = "SEV3",
                Status = "Open",
                StartedAt = now.AddMinutes(-index)
            });
        await WriteStatusStoreAsync(factory.DataPath, "status-incidents.json", records);
        var storedBytes = new FileInfo(Path.Combine(factory.DataPath, "status-incidents.json")).Length;
        Assert.InRange(storedBytes, 1024L * 1024, PlatformStatusService.MaximumPublicStatusFileBytes);

        var stopwatch = Stopwatch.StartNew();
        using var response = await client.GetAsync("/public-status");
        stopwatch.Stop();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5),
            $"Public-status sanitization took {stopwatch.Elapsed}.");
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.All(document.RootElement.GetProperty("incidents").EnumerateArray(), incident =>
        {
            Assert.True(incident.GetProperty("title").GetString()!.Length <= PublicIncidentText.MaximumTitleLength);
            Assert.True(incident.GetProperty("message").GetString()!.Length <= PublicIncidentText.MaximumLength);
        });
    }

    [Fact]
    public async Task Public_status_bounds_500_records_with_unclosed_nested_block_comments()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        var now = DateTimeOffset.UtcNow;
        var title = "token" + string.Concat(Enumerable.Repeat("/*x", 65));
        var impact = "password" + string.Concat(Enumerable.Repeat("/*x", 664));
        var records = Enumerable.Range(0, PlatformStatusService.MaximumPublicIncidentRecords)
            .ToDictionary(index => index.ToString(), _ => new PlatformIncident
            {
                Title = title,
                PublicImpact = impact,
                Severity = "SEV3",
                Status = "Open",
                StartedAt = now
            });
        await WriteStatusStoreAsync(factory.DataPath, "status-incidents.json", records);
        var storedBytes = new FileInfo(Path.Combine(factory.DataPath, "status-incidents.json")).Length;
        Assert.InRange(storedBytes, 1024L * 1024, PlatformStatusService.MaximumPublicStatusFileBytes);

        var stopwatch = Stopwatch.StartNew();
        using var response = await client.GetAsync("/public-status");
        stopwatch.Stop();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5),
            $"Public-status adversarial comment sanitization took {stopwatch.Elapsed}.");
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.All(document.RootElement.GetProperty("incidents").EnumerateArray(), incident =>
        {
            Assert.Equal("[redacted]", incident.GetProperty("title").GetString());
            Assert.Equal("[redacted]", incident.GetProperty("message").GetString());
        });
    }

    [Fact]
    public async Task Public_status_sanitizes_only_top_50_of_500_comment_heavy_records_within_five_seconds()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        var now = DateTimeOffset.UtcNow;
        var title = "token" + string.Concat(Enumerable.Repeat("/*x", 65));
        var impact = "password" + string.Concat(Enumerable.Repeat("/*x", 664));
        var records = new Dictionary<string, PlatformIncident>();
        var expectedIds = new List<Guid>();
        for (var index = 0; index < PlatformStatusService.MaximumPublicIncidentRecords; index++)
        {
            var incident = new PlatformIncident
            {
                Title = title,
                PublicImpact = impact,
                Severity = "SEV3",
                Status = "Open",
                StartedAt = now.AddMinutes(-index)
            };
            records[incident.Id.ToString()] = incident;
            if (index < PlatformStatusService.MaximumPublicIncidents) expectedIds.Add(incident.Id);
        }

        await WriteStatusStoreAsync(factory.DataPath, "status-incidents.json", records);
        var storedBytes = new FileInfo(Path.Combine(factory.DataPath, "status-incidents.json")).Length;
        Assert.InRange(storedBytes, 1024L * 1024, PlatformStatusService.MaximumPublicStatusFileBytes);

        var stopwatch = Stopwatch.StartNew();
        using var response = await client.GetAsync("/public-status");
        stopwatch.Stop();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5),
            $"Public-status Top-50 sanitization took {stopwatch.Elapsed}.");
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var incidents = document.RootElement.GetProperty("incidents").EnumerateArray().ToArray();
        Assert.Equal(expectedIds, incidents.Select(incident => incident.GetProperty("id").GetGuid()));
        Assert.All(incidents, incident =>
        {
            Assert.Equal("[redacted]", incident.GetProperty("title").GetString());
            Assert.Equal("[redacted]", incident.GetProperty("message").GetString());
        });
    }

    }

    [Collection("Public status benchmark")]
    public sealed class PublicStatusBenchmarkTests
    {
        private readonly ITestOutputHelper _output;

        public PublicStatusBenchmarkTests(ITestOutputHelper output) => _output = output;

        [Fact]
        [Trait("Category", "PublicStatusBenchmark")]
        public async Task Public_status_top_50_idna_dot_storm_is_bounded_by_time_and_allocations()
        {
            using var factory = OperationsApiTests.CreatePublicStatusBenchmarkFactory(out var dataPath);
            using var client = factory.CreateClient();
            Assert.False(client.DefaultRequestHeaders.Contains("Cookie"));
            var now = DateTimeOffset.UtcNow;
            var impact = string.Concat(Enumerable.Repeat("a。", PublicIncidentText.MaximumLength / 2));
            var records = new Dictionary<string, PlatformIncident>();
            var expectedIds = new List<Guid>();
            for (var index = 0; index < PlatformStatusService.MaximumPublicIncidentRecords; index++)
            {
                var incident = new PlatformIncident
                {
                    Title = $"Incident {index:D3}",
                    PublicImpact = index < PlatformStatusService.MaximumPublicIncidents
                        ? impact
                        : "Customers may experience delays.",
                    Severity = "SEV3",
                    Status = "Open",
                    StartedAt = now.AddMinutes(-index)
                };
                records[incident.Id.ToString()] = incident;
                if (index < PlatformStatusService.MaximumPublicIncidents) expectedIds.Add(incident.Id);
            }

            await OperationsApiTests.WritePublicStatusBenchmarkStoreAsync(dataPath, records);
            var storedBytes = new FileInfo(Path.Combine(dataPath, "status-incidents.json")).Length;
            Assert.InRange(storedBytes, 1L, PlatformStatusService.MaximumPublicStatusFileBytes);

            var allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
            var stopwatch = Stopwatch.StartNew();
            using var response = await client.GetAsync("/public-status");
            stopwatch.Stop();
            var allocatedBytes = GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore;
            _output.WriteLine(FormattableString.Invariant(
                $"Public-status IDNA dot storm: {stopwatch.Elapsed.TotalMilliseconds:F3} ms, {allocatedBytes} bytes ({allocatedBytes / 1048576d:F3} MiB)."));

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5),
                $"Public-status IDNA dot storm took {stopwatch.Elapsed}.");
            Assert.True(allocatedBytes < 64L * 1024 * 1024,
                $"Public-status IDNA dot storm allocated {allocatedBytes} bytes.");
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var incidents = document.RootElement.GetProperty("incidents").EnumerateArray().ToArray();
            _output.WriteLine(FormattableString.Invariant(
                $"Public-status IDNA dot storm incidents: {incidents.Length}; first message length: {incidents[0].GetProperty("message").GetString()!.Length}."));
            Assert.Equal(expectedIds, incidents.Select(incident => incident.GetProperty("id").GetGuid()));
            Assert.All(incidents, incident =>
                Assert.Equal(PublicIncidentText.MissingImpactMessage, incident.GetProperty("message").GetString()));
        }
    }

    public sealed partial class OperationsApiTests
    {
        [Fact]
        public async Task Public_status_read_does_not_reconcile_pending_mutations_but_ops_status_still_does()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        var incident = new PlatformIncident
        {
            Title = "Pending incident",
            Message = "Internal pending details",
            PublicImpact = "Customers may experience delays.",
            Severity = "SEV3",
            Status = "Open",
            StartedAt = DateTimeOffset.UtcNow,
            Revision = 1
        };
        var state = OpsMutationJournal.State("incident.put", incident.Id.ToString(), 1, incident, true);
        var mutation = new OpsMutationRecord
        {
            Id = "public-status-pending-mutation",
            CreatedAt = DateTimeOffset.UtcNow,
            PayloadHash = OpsMutationJournal.MutationId("public-status-pending-mutation", [state], [])
                .Split(':').Last(),
            States = [state],
            Audits = []
        };
        var mutations = factory.Services.GetRequiredService<JsonDocumentStore<OpsMutationRecord>>();
        var incidents = factory.Services.GetRequiredService<JsonDocumentStore<PlatformIncident>>();
        await mutations.PutAsync(mutation.Id, mutation, CancellationToken.None);

        using var publicResponse = await client.GetAsync("/public-status");
        Assert.Equal(HttpStatusCode.OK, publicResponse.StatusCode);
        using var publicDocument = JsonDocument.Parse(await publicResponse.Content.ReadAsStringAsync());
        Assert.Empty(publicDocument.RootElement.GetProperty("incidents").EnumerateArray());
        Assert.NotNull(await mutations.GetAsync(mutation.Id, CancellationToken.None));
        Assert.Null(await incidents.GetAsync(incident.Id.ToString(), CancellationToken.None));

        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        using var opsResponse = await client.GetAsync("/ops/status");
        Assert.Equal(HttpStatusCode.OK, opsResponse.StatusCode);
        using var opsDocument = JsonDocument.Parse(await opsResponse.Content.ReadAsStringAsync());
        Assert.Contains(opsDocument.RootElement.GetProperty("incidents").EnumerateArray(),
            item => item.GetProperty("id").GetGuid() == incident.Id);
        Assert.Null(await mutations.GetAsync(mutation.Id, CancellationToken.None));
        Assert.NotNull(await incidents.GetAsync(incident.Id.ToString(), CancellationToken.None));
    }

    [Fact]
    public async Task Public_status_never_persists_or_publishes_whitespace_varied_pem_markers()
    {
        using var factory = CreateFactory("Development", true);
        using var admin = factory.CreateClient();
        admin.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        using var publicClient = factory.CreateClient();
        foreach (var row in PublicIncidentTextTests.WhitespaceVariedPemMarkerCases)
        {
            var text = row;
            var encoded = PercentEncodeEveryByte(text);
            foreach (var candidate in new[] { text, encoded, PercentEncodeEveryByte(encoded) })
                await AssertIncidentPersistenceAndPublicRedactionAsync(factory, admin, publicClient, candidate,
                    PublicIncidentText.MissingImpactMessage, ["QZ73QX"]);
        }
    }

    [Fact]
    public async Task Public_status_redacts_whitespace_varied_pem_markers_from_title_and_impact()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        Assert.False(client.DefaultRequestHeaders.Contains("Cookie"));
        var incidents = factory.Services.GetRequiredService<JsonDocumentStore<PlatformIncident>>();
        foreach (var row in PublicIncidentTextTests.WhitespaceVariedPemMarkerCases)
        {
            var text = row;
            await ClearIncidentsAsync(incidents);
            var incidentId = Guid.NewGuid();
            await incidents.PutAsync(incidentId.ToString(), new PlatformIncident
            {
                Id = incidentId,
                Title = text,
                Message = "Internal details must not be public.",
                PublicImpact = text,
                Severity = "SEV3",
                Status = "Open",
                StartedAt = DateTimeOffset.UtcNow
            }, CancellationToken.None);

            using var response = await client.GetAsync("/public-status");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var publicJson = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain("QZ73QX", publicJson, StringComparison.Ordinal);
            using var document = JsonDocument.Parse(publicJson);
            var incident = Assert.Single(document.RootElement.GetProperty("incidents").EnumerateArray());
            Assert.Equal(PublicIncidentText.MissingImpactMessage, incident.GetProperty("title").GetString());
            Assert.Equal(PublicIncidentText.MissingImpactMessage, incident.GetProperty("message").GetString());
        }
    }

    [Fact]
    public async Task Public_status_never_persists_or_publishes_idna_dot_separator_authorities()
    {
        var cases = new List<object[]>();
        cases.AddRange(PublicIncidentTextTests.IdnaDotSeparatorBareAuthorityCases);
        cases.AddRange(PublicIncidentTextTests.OneDotLeaderAndSmallFullStopCases);

        using var factory = CreateFactory("Development", true);
        using var admin = factory.CreateClient();
        admin.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        using var publicClient = factory.CreateClient();
        foreach (var row in cases)
        {
            var text = (string)row[0];
            var expected = (string)row[1];
            await AssertIncidentPersistenceAndPublicRedactionAsync(factory, admin, publicClient, text, expected, [text]);

            var encoded = PercentEncodeEveryByte(text);
            await AssertIncidentPersistenceAndPublicRedactionAsync(factory, admin, publicClient, encoded,
                PublicIncidentText.MissingImpactMessage, [text]);
            await AssertIncidentPersistenceAndPublicRedactionAsync(factory, admin, publicClient,
                PercentEncodeEveryByte(encoded), PublicIncidentText.MissingImpactMessage, [text]);
        }
    }

    [Fact]
    public async Task Public_status_never_persists_or_publishes_complete_bare_authorities()
    {
        var cases = new List<object[]>();
        cases.AddRange(PublicIncidentTextTests.CompleteBareAuthorityCases);
        cases.AddRange(PublicIncidentTextTests.NumericFinalLabelBareAuthorityCases);
        cases.AddRange(PublicIncidentTextTests.TrailingRootDotStructuredAuthorityCases);

        using var factory = CreateFactory("Development", true);
        using var admin = factory.CreateClient();
        admin.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        using var publicClient = factory.CreateClient();
        foreach (var row in cases)
        {
            var text = (string)row[0];
            var expected = (string)row[1];
            await AssertIncidentPersistenceAndPublicRedactionAsync(factory, admin, publicClient, text, expected, [text]);

            var encoded = PercentEncodeEveryByte(text);
            await AssertIncidentPersistenceAndPublicRedactionAsync(factory, admin, publicClient, encoded,
                PublicIncidentText.MissingImpactMessage, [text]);
            await AssertIncidentPersistenceAndPublicRedactionAsync(factory, admin, publicClient,
                PercentEncodeEveryByte(encoded), PublicIncidentText.MissingImpactMessage, [text]);
        }
    }

    [Fact]
    public async Task Public_status_preserves_numeric_final_label_prose()
    {
        using var factory = CreateFactory("Development", true);
        using var admin = factory.CreateClient();
        admin.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        using var publicClient = factory.CreateClient();
        foreach (var row in PublicIncidentTextTests.NumericFinalLabelProseCases)
        {
            var text = row;
            await AssertIncidentPersistenceAndPublicRedactionAsync(factory, admin, publicClient, text, text, []);

            var encoded = PercentEncodeEveryByte(text);
            await AssertIncidentPersistenceAndPublicRedactionAsync(factory, admin, publicClient, encoded, encoded, []);
            await AssertIncidentPersistenceAndPublicRedactionAsync(factory, admin, publicClient,
                PercentEncodeEveryByte(encoded), PercentEncodeEveryByte(encoded), []);
        }
    }

    public static TheoryData<string, string[]> PublicCredentialCases { get; } = new()
    {
        { "Authorization: Bearer bearer-credential-123", ["bearer-credential-123"] },
        { "aUtHoRiZaTiOn: bEaReR mixed-case-credential-456", ["mixed-case-credential-456"] },
        { "//service\nTrailing prose", ["//service"] },
        { "//service\rTrailing prose", ["//service"] },
        { "//service\r\nTrailing prose", ["//service"] },
        { "//service\u0085Trailing prose", ["//service"] },
        { "//service\u2028Trailing prose", ["//service"] },
        { "//service\u2029Trailing prose", ["//service"] },
        { "token: [redacted]super-secret", ["super-secret"] },
        { "password: [redacted] super-secret", ["super-secret"] },
        {
            """{"Authorization":"Bearer quoted-bearer-credential"}""",
            ["quoted-bearer-credential"]
        },
        {
            "Credential: Bearer \\\"json-escaped-bearer-credential\\\"",
            ["json-escaped-bearer-credential"]
        },
        {
            """Credential: Bearer \\\"opaque secret\\\" """,
            ["opaque secret"]
        },
        {
            """Credential: Bearer \"opaque-secret\\\"fragment\" """,
            ["opaque-secret", "fragment"]
        },
        {
            """Credential: Bearer \"opaque-secret\\\" fragment""",
            ["opaque-secret", "fragment"]
        },
        {
            """Credential: Bearer \"opaque-secret\\\", fragment""",
            ["opaque-secret", "fragment"]
        },
        {
            """{"Access_Token":"opaque-access-value","REFRESH-TOKEN":"opaque-refresh-value","Client_Secret":"opaque-client-value","X-API-Key":"opaque-api-value"}""",
            ["opaque-access-value", "opaque-refresh-value", "opaque-client-value", "opaque-api-value"]
        },
        {
            """{"TeNaNt_Id":"opaque-value-789","ToKeN":"opaque-value-987"}""",
            ["opaque-value-789", "opaque-value-987"]
        },
        {
            """{"tokenValue":"opaque-token-value","secretValue":"opaque-secret-value","passwordHash":"opaque-password-hash","authorizationHeader":"opaque-authorization-header","prefixTokenValue":"opaque-prefix-token-value"}""",
            ["opaque-token-value", "opaque-secret-value", "opaque-password-hash", "opaque-authorization-header", "opaque-prefix-token-value"]
        },
        {
            """{"TokenValue":"opaque-pascal-token-value","SecretValue":"opaque-pascal-secret-value","PasswordHash":"opaque-pascal-password-hash","AuthorizationHeader":"opaque-pascal-authorization-header","PrefixTokenValue":"opaque-pascal-prefix-token-value"}""",
            ["opaque-pascal-token-value", "opaque-pascal-secret-value", "opaque-pascal-password-hash", "opaque-pascal-authorization-header", "opaque-pascal-prefix-token-value"]
        },
        {
            """{"token\q":"opaque-malformed-key-value"}""",
            ["opaque-malformed-key-value"]
        },
        {
            """{"to\qken":"opaque-credential-111"}""",
            ["opaque-credential-111"]
        },
        {
            """{"api\qKey":"opaque-credential-222"}""",
            ["opaque-credential-222"]
        },
        {
            """{"pass\qword":"opaque-credential-333"}""",
            ["opaque-credential-333"]
        },
        {
            """{"refreshTo\qken":"opaque-credential-444"}""",
            ["opaque-credential-444"]
        },
        { """to\qken: opaque-unquoted-token""", ["opaque-unquoted-token"] },
        { """api\u12Key＝opaque-unquoted-api""", ["opaque-unquoted-api"] },
        { """pass\\word = opaque-unquoted-password""", ["opaque-unquoted-password"] },
        { """refreshTo\xen：opaque-unquoted-refresh""", ["opaque-unquoted-refresh"] },
        { """{"to\\qken":"opaque-double-token"}""", ["opaque-double-token"] },
        { """{"api\\xKey":"opaque-double-api"}""", ["opaque-double-api"] },
        { """{"pass\\u12word":"opaque-double-password"}""", ["opaque-double-password"] },
        { """{"refreshTo\\qken":"opaque-double-refresh"}""", ["opaque-double-refresh"] },
        { """{"to\qken" /* comment */ : "opaque-comment-token"}""", ["opaque-comment-token"] },
        { """{"api\qKey" ： opaque-comment-api}""", ["opaque-comment-api"] },
        { """{'pass\qword' // junk = 'opaque-comment-password'}""", ["opaque-comment-password"] },
        { """{"refreshTo\qken" /* junk */ ＝ "opaque-comment-refresh"}""", ["opaque-comment-refresh"] },
        { """to\qken: opaque token with spaces""", ["opaque token with spaces"] },
        { """{"api\qKey": opaque api with spaces}""", ["opaque api with spaces"] },
        { """{"pass\qword": {"nested":"opaque-object-password"}}""", ["opaque-object-password"] },
        { """{"refreshTo\qken": ["opaque-array-refresh"]}""", ["opaque-array-refresh"] },
        { """{"to\u005cqken":"opaque-unicode-token"}""", ["opaque-unicode-token"] },
        { """{"to\\qken": \"opaque-escaped-value\"}""", ["opaque-escaped-value"] },
        {
            "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJqd3QtY3JlZGVudGlhbCJ9.c2lnbmF0dXJlLWNyZWRlbnRpYWw",
            ["eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJqd3QtY3JlZGVudGlhbCJ9.c2lnbmF0dXJlLWNyZWRlbnRpYWw"]
        },
        {
            "IHsgImFsZyI6ICJIUzI1NiIsICJ0eXAiOiAiSldUIiB9.eyJzdWIiOiJqd3MtY3JlZGVudGlhbCJ9.c2lnbmF0dXJlLWNyZWRlbnRpYWw",
            ["IHsgImFsZyI6ICJIUzI1NiIsICJ0eXAiOiAiSldUIiB9.eyJzdWIiOiJqd3MtY3JlZGVudGlhbCJ9.c2lnbmF0dXJlLWNyZWRlbnRpYWw"]
        },
        {
            "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCIsImtpZCI6IjEifQ==.eyJzdWIiOiJqd3QtY3JlZGVudGlhbCJ9.c2lnbmF0dXJlLWNyZWRlbnRpYWw",
            ["eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCIsImtpZCI6IjEifQ==", "eyJzdWIiOiJqd3QtY3JlZGVudGlhbCJ9", "c2lnbmF0dXJlLWNyZWRlbnRpYWw"]
        },
        {
            "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJwYWRkZWQtcGF5bG9hZC1yZWdyZXNzaW9uIn0=.c2lnbmF0dXJlLWNyZWRlbnRpYWw=",
            ["eyJhbGciOiJIUzI1NiJ9", "eyJzdWIiOiJwYWRkZWQtcGF5bG9hZC1yZWdyZXNzaW9uIn0=", "c2lnbmF0dXJlLWNyZWRlbnRpYWw="]
        },
        {
            "eyJhbGciOiJIUzI1NiJ9.payload===.c2lnbmF0dXJl",
            ["eyJhbGciOiJIUzI1NiJ9", "payload===", "c2lnbmF0dXJl"]
        },
        {
            "tEnAnT-InTeRnAl-MaRkEr tOkEn_InTeRnAl_MaRkEr",
            ["tEnAnT-InTeRnAl-MaRkEr", "tOkEn_InTeRnAl_MaRkEr"]
        },
        { "api%JUNKkey: opaque-api-junk", ["opaque-api-junk"] },
        { "to%XYZken: opaque-token-junk", ["opaque-token-junk"] },
        { "to%u006Ben: opaque-token-unicode", ["opaque-token-unicode"] },
        { "to%u200Bken: opaque-token-zero-width", ["opaque-token-zero-width"] },
        { "tokens: opaque-plural-token", ["opaque-plural-token"] },
        { "apiTokens: opaque-plural-api-token", ["opaque-plural-api-token"] },
        { "idTokens: opaque-plural-id-token", ["opaque-plural-id-token"] },
        { "secrets: opaque-plural-secret", ["opaque-plural-secret"] },
        { "passwords: opaque-plural-password", ["opaque-plural-password"] },
        { "See postgresql://user:pass@db.example.test:5432/app for details.", ["db.example.test", "user:pass"] },
        { "See https%3A%2F%2Fexample.test%2Fprivate for details.", ["example.test"] }
    };

    [Fact]
    public async Task Public_status_redacts_complete_bare_authorities_from_title_and_impact()
    {
        var cases = new List<object[]>();
        cases.AddRange(PublicIncidentTextTests.CompleteBareAuthorityCases);
        cases.AddRange(PublicIncidentTextTests.IdnaDotSeparatorBareAuthorityCases);
        cases.AddRange(PublicIncidentTextTests.OneDotLeaderAndSmallFullStopCases);
        cases.AddRange(PublicIncidentTextTests.NumericFinalLabelBareAuthorityCases);
        cases.AddRange(PublicIncidentTextTests.TrailingRootDotStructuredAuthorityCases);

        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        Assert.False(client.DefaultRequestHeaders.Contains("Cookie"));
        var incidents = factory.Services.GetRequiredService<JsonDocumentStore<PlatformIncident>>();
        foreach (var row in cases)
        {
            var text = (string)row[0];
            var expected = (string)row[1];
            await ClearIncidentsAsync(incidents);
            var incidentId = Guid.NewGuid();
            await incidents.PutAsync(incidentId.ToString(), new PlatformIncident
            {
                Id = incidentId,
                Title = text,
                Message = "Internal details must not be public.",
                PublicImpact = text,
                Severity = "SEV3",
                Status = "Open",
                StartedAt = DateTimeOffset.UtcNow
            }, CancellationToken.None);

            using var response = await client.GetAsync("/public-status");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var incident = Assert.Single(document.RootElement.GetProperty("incidents").EnumerateArray());
            Assert.Equal(expected, incident.GetProperty("title").GetString());
            Assert.Equal(expected, incident.GetProperty("message").GetString());
        }
    }

    [Fact]
    public async Task Public_status_redacts_sensitive_patterns_from_title_and_impact()
    {
        var cases = new List<object[]>();
        cases.AddRange(PublicCredentialCases);
        cases.AddRange(PublicIncidentTextTests.FailClosedCredentialCases);
        cases.AddRange(PublicIncidentTextTests.CommentAndLeadingEscapeAssignmentCases);
        cases.AddRange(PublicIncidentTextTests.ResidualCommentAssignmentCases);
        cases.AddRange(PublicIncidentTextTests.FailClosedCommentAssignmentCases);
        cases.AddRange(PublicIncidentTextTests.AfterCommentSeparatorAssignmentCases);
        cases.AddRange(PublicIncidentTextTests.UnquotedMultiwordSensitiveAssignmentCases);
        cases.AddRange(PublicIncidentTextTests.QuotedFirstMultiwordCredentialCases);
        cases.AddRange(PublicIncidentTextTests.SpacedSensitiveKeyCases);
        cases.AddRange(PublicIncidentTextTests.CommentInternalSeparatorAssignmentCases);
        cases.AddRange(PublicIncidentTextTests.MalformedQuotedControlKeyCommentSeparatorCases);
        cases.AddRange(PublicIncidentTextTests.BearerStructuredCredentialCases);
        cases.AddRange(PublicIncidentTextTests.PublicUrlRedactionCases);
        cases.AddRange(PublicIncidentTextTests.PublicEncodedUrlCases);
        cases.AddRange(PublicIncidentTextTests.PublicAmbiguousUriCases);
        cases.AddRange(PublicIncidentTextTests.PublicEndpointUrlBoundaryCases);
        cases.AddRange(PublicIncidentTextTests.CentralizedSensitiveKeyCases);

        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        Assert.False(client.DefaultRequestHeaders.Contains("Cookie"));
        var incidents = factory.Services.GetRequiredService<JsonDocumentStore<PlatformIncident>>();
        foreach (var row in cases)
        {
            var text = (string)row[0];
            var secrets = (string[])row[1];
            await ClearIncidentsAsync(incidents);
            var incidentId = Guid.NewGuid();
            await incidents.PutAsync(incidentId.ToString(), new PlatformIncident
            {
                Id = incidentId,
                Title = $"Title: {text}",
                Message = "Internal details must not be public.",
                PublicImpact = $"Impact: {text}",
                Severity = "SEV3",
                Status = "Open",
                StartedAt = DateTimeOffset.UtcNow
            }, CancellationToken.None);

            using var response = await client.GetAsync("/public-status");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var incident = Assert.Single(document.RootElement.GetProperty("incidents").EnumerateArray());
            foreach (var secret in secrets)
            {
                Assert.DoesNotContain(secret, incident.GetProperty("title").GetString(), StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(secret, incident.GetProperty("message").GetString(), StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    [Fact]
    public async Task Status_refresh_keeps_startup_storage_path_after_configuration_changes()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var changedPath = Path.Combine(factory.DataPath, "storage-path-is-a-file");
        await File.WriteAllTextAsync(changedPath, "not a directory");
        factory.Services.GetRequiredService<IConfiguration>()["Data:OperationsPath"] = changedPath;

        using var response = await SendWriteAsync(client, "POST", "/ops/status/refresh", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var storage = Assert.Single(document.RootElement.GetProperty("components").EnumerateArray(),
            component => component.GetProperty("name").GetString() == "OperationsStorage");
        Assert.Equal("Operational", storage.GetProperty("status").GetString());
        Assert.Contains("write/read/delete", storage.GetProperty("message").GetString());
        Assert.DoesNotContain(changedPath, storage.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(factory.DataPath, ".regent-storage-probe-*", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Status_refresh_returns_in_memory_results_when_status_storage_is_unavailable(
        bool incidentStoreReadable)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var incidentId = Guid.NewGuid();
        if (incidentStoreReadable)
        {
            await factory.Services.GetRequiredService<JsonDocumentStore<PlatformIncident>>().PutAsync(
                incidentId.ToString(), new PlatformIncident
                {
                    Id = incidentId,
                    Title = "Storage incident",
                    Message = "Component status persistence is unavailable.",
                    PublicImpact = "Status refreshes may be delayed.",
                    Severity = "SEV3",
                    Status = "Open",
                    StartedAt = DateTimeOffset.UtcNow
                }, CancellationToken.None);
        }
        else
        {
            await File.WriteAllTextAsync(Path.Combine(factory.DataPath, "status-incidents.json"), "not-json");
        }

        Directory.CreateDirectory(Path.Combine(factory.DataPath, "status-components.json"));

        using var response = await SendWriteAsync(client, "POST", "/ops/status/refresh", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Degraded", document.RootElement.GetProperty("overall_status").GetString());
        var components = document.RootElement.GetProperty("components").EnumerateArray().ToArray();
        Assert.Equal(["ControlPlane", "Gateway", "Operations", "OperationsStorage"],
            components.Select(component => component.GetProperty("name").GetString()));
        var operationsStorage = Assert.Single(components,
            component => component.GetProperty("name").GetString() == "OperationsStorage");
        Assert.Contains("could not be persisted", operationsStorage.GetProperty("message").GetString(),
            StringComparison.OrdinalIgnoreCase);
        if (!incidentStoreReadable)
        {
            var operations = Assert.Single(components,
                component => component.GetProperty("name").GetString() == "Operations");
            Assert.Contains("incident status could not be read", operations.GetProperty("message").GetString(),
                StringComparison.OrdinalIgnoreCase);
        }
        Assert.All(components.Where(component => component.GetProperty("name").GetString() is "ControlPlane" or "Gateway"),
            component =>
            {
                Assert.Equal(JsonValueKind.Null, component.GetProperty("checkedAt").ValueKind);
                Assert.Equal(JsonValueKind.Null, component.GetProperty("latencyMs").ValueKind);
            });
        Assert.All(components.Where(component => component.GetProperty("name").GetString() is "Operations" or "OperationsStorage"),
            component => Assert.NotEqual(default, component.GetProperty("checkedAt").GetDateTimeOffset()));
        Assert.Equal(JsonValueKind.Null, components.Single(component => component.GetProperty("name").GetString() == "Operations")
            .GetProperty("latencyMs").ValueKind);
        Assert.NotEqual(default, document.RootElement.GetProperty("snapshot_at").GetDateTimeOffset());
        Assert.NotEqual(default, document.RootElement.GetProperty("last_refreshed_at").GetDateTimeOffset());
        Assert.NotEqual(default, document.RootElement.GetProperty("generated_at").GetDateTimeOffset());
        var incidents = document.RootElement.GetProperty("incidents").EnumerateArray().ToArray();
        if (incidentStoreReadable)
            Assert.Equal(incidentId, Assert.Single(incidents).GetProperty("id").GetGuid());
        else
            Assert.Empty(incidents);
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Incident_lifecycle_records_identity_evidence_timeline_and_audit()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        const string body = """
            {"title":"Database latency","message":"Elevated API latency","public_impact":"Customers may experience elevated API latency.",
             "severity":"SEV2","commander":"incident-commander","owner":"database-owner"}
            """;
        const string createRequestId = "incident-create-request-123";
        var headers = new Dictionary<string, string>
        {
            ["Idempotency-Key"] = "incident-create-lost-response",
            ["X-Request-Id"] = createRequestId
        };

        using var created = await SendWriteAsync(client, "POST", "/ops/incidents", body, headers);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        Assert.Equal(createRequestId, created.Headers.GetValues("X-Request-Id").Single());
        using var createdDocument = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var id = createdDocument.RootElement.GetProperty("id").GetGuid();
        Assert.Equal("incident-commander", createdDocument.RootElement.GetProperty("commander").GetString());
        Assert.Equal("database-owner", createdDocument.RootElement.GetProperty("owner").GetString());
        Assert.Equal("created", createdDocument.RootElement.GetProperty("timeline")[0].GetProperty("action").GetString());
        Assert.Equal("Customers may experience elevated API latency.",
            createdDocument.RootElement.GetProperty("public_impact").GetString());

        const string replayRequestId = "incident-replay-request-456";
        using var replay = await SendWriteAsync(client, "POST", "/ops/incidents", body,
            new Dictionary<string, string>
            {
                ["Idempotency-Key"] = "incident-create-lost-response",
                ["X-Request-Id"] = replayRequestId
            });
        Assert.Equal("true", replay.Headers.GetValues("Idempotency-Replayed").Single());
        Assert.Equal(replayRequestId, replay.Headers.GetValues("X-Request-Id").Single());
        Assert.Equal(await created.Content.ReadAsStringAsync(), await replay.Content.ReadAsStringAsync());
        Assert.Single(await factory.Services.GetRequiredService<JsonDocumentStore<PlatformIncident>>()
            .GetAllAsync(CancellationToken.None));

        using var acknowledged = await SendWriteAsync(client, "POST", $"/ops/incidents/{id}/acknowledge", null);
        Assert.Equal(HttpStatusCode.OK, acknowledged.StatusCode);
        using var acknowledgedDocument = JsonDocument.Parse(await acknowledged.Content.ReadAsStringAsync());
        Assert.Equal("test-operator", acknowledgedDocument.RootElement.GetProperty("acknowledged_by").GetString());
        Assert.NotEqual(default, acknowledgedDocument.RootElement.GetProperty("acknowledged_at").GetDateTimeOffset());

        using var missingPostmortem = await SendWriteAsync(client, "POST", $"/ops/incidents/{id}/resolve",
            """{"resolution":"Recovered","evidence_ref":"evidence://recovery"}""");
        Assert.Equal(HttpStatusCode.BadRequest, missingPostmortem.StatusCode);

        using var resolved = await SendWriteAsync(client, "POST", $"/ops/incidents/{id}/resolve",
            """{"resolution":"Recovered","evidence_ref":"evidence://recovery","postmortem_ref":"postmortem://follow-up"}""");
        Assert.Equal(HttpStatusCode.OK, resolved.StatusCode);
        using var resolvedDocument = JsonDocument.Parse(await resolved.Content.ReadAsStringAsync());
        Assert.Equal("Resolved", resolvedDocument.RootElement.GetProperty("status").GetString());
        Assert.Equal("Recovered", resolvedDocument.RootElement.GetProperty("resolution").GetString());
        Assert.Contains("evidence://recovery", resolvedDocument.RootElement.GetProperty("evidence_refs").EnumerateArray()
            .Select(item => item.GetString()));
        Assert.Equal("postmortem://follow-up", resolvedDocument.RootElement.GetProperty("postmortem_ref").GetString());
        Assert.Equal("resolved", resolvedDocument.RootElement.GetProperty("timeline").EnumerateArray().Last()
            .GetProperty("action").GetString());

        using var invalidTransition = await SendWriteAsync(client, "POST", $"/ops/incidents/{id}/resolve",
            """{"resolution":"Again","evidence_ref":"evidence://again","postmortem_ref":"postmortem://again"}""");
        Assert.Equal(HttpStatusCode.Conflict, invalidTransition.StatusCode);

        using var detail = await client.GetAsync($"/ops/incidents/{id}");
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        var audits = await factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>()
            .GetAllAsync(CancellationToken.None);
        Assert.Contains(audits, audit => audit.Action == "incident.created" && audit.OperatorId == "test-operator"
            && audit.RequestId == createRequestId);
        Assert.Contains(audits, audit => audit.Action == "incident.acknowledged" && audit.OperatorId == "test-operator");
        var resolutionAudit = Assert.Single(audits, audit => audit.Action == "incident.resolved");
        Assert.Equal("evidence://recovery", resolutionAudit.Details!["evidence_ref"]);
        Assert.Equal("postmortem://follow-up", resolutionAudit.Details["postmortem_ref"]);
        Assert.False(string.IsNullOrWhiteSpace(resolutionAudit.RequestId));
    }

    [Theory]
    [InlineData("title")]
    [InlineData("message")]
    [InlineData("public_impact")]
    [InlineData("severity")]
    [InlineData("commander")]
    [InlineData("owner")]
    public async Task Incident_create_rejects_missing_required_fields(string field)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var body = new Dictionary<string, string>
        {
            ["title"] = "Title", ["message"] = "Message", ["public_impact"] = "Public impact",
            ["severity"] = "SEV3", ["commander"] = "Commander", ["owner"] = "Owner"
        };
        body[field] = " ";
        using var response = await SendWriteAsync(client, "POST", "/ops/incidents",
            JsonSerializer.Serialize(body, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Observability_profile_is_configuration_derived_and_read_only()
    {
        using var factory = CreateFactory("Development", true).WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Observability:Profile", "local");
            builder.UseSetting("Observability:ServiceName", "configured-operations");
            builder.UseSetting("Observability:MetricIntervalSeconds", "30");
        });
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var dataPath = factory.Services.GetRequiredService<IConfiguration>()["Data:OperationsPath"]!;
        await File.WriteAllTextAsync(Path.Combine(dataPath, "observability-profile.json"),
            """{"mode":"off","serviceName":"legacy-persisted-profile","metricIntervalSeconds":99}""");

        using var fetched = await client.GetAsync("/ops/observability/profile");
        Assert.Equal(HttpStatusCode.OK, fetched.StatusCode);
        using var fetchedDocument = JsonDocument.Parse(await fetched.Content.ReadAsStringAsync());
        Assert.Equal("local", fetchedDocument.RootElement.GetProperty("mode").GetString());
        Assert.Equal("configured-operations", fetchedDocument.RootElement.GetProperty("serviceName").GetString());
        Assert.False(fetchedDocument.RootElement.GetProperty("elasticEnabled").GetBoolean());
        Assert.Equal(30, fetchedDocument.RootElement.GetProperty("metricIntervalSeconds").GetInt32());

        using var update = await SendWriteAsync(client, "PUT", "/ops/observability/profile",
            """{"mode":"off","serviceName":"runtime-change","metricIntervalSeconds":60}""");
        Assert.Equal(HttpStatusCode.MethodNotAllowed, update.StatusCode);
    }

    [Fact]
    public async Task Observability_profile_changes_apply_only_after_configuration_and_restart()
    {
        using var firstFactory = CreateFactory("Development", true).WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Observability:ServiceName", "first-process");
            builder.UseSetting("Observability:MetricIntervalSeconds", "15");
        });
        using var firstClient = firstFactory.CreateClient();
        firstClient.DefaultRequestHeaders.Add("Cookie", CreateCookie(firstFactory, "SRE"));
        using var first = await firstClient.GetAsync("/ops/observability/profile");
        using var firstDocument = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        Assert.Equal("first-process", firstDocument.RootElement.GetProperty("serviceName").GetString());
        Assert.Equal(15, firstDocument.RootElement.GetProperty("metricIntervalSeconds").GetInt32());

        using var restartedFactory = CreateFactory("Development", true).WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Observability:ServiceName", "restarted-process");
            builder.UseSetting("Observability:MetricIntervalSeconds", "60");
        });
        using var restartedClient = restartedFactory.CreateClient();
        restartedClient.DefaultRequestHeaders.Add("Cookie", CreateCookie(restartedFactory, "SRE"));
        using var restarted = await restartedClient.GetAsync("/ops/observability/profile");
        using var restartedDocument = JsonDocument.Parse(await restarted.Content.ReadAsStringAsync());
        Assert.Equal("restarted-process", restartedDocument.RootElement.GetProperty("serviceName").GetString());
        Assert.Equal(60, restartedDocument.RootElement.GetProperty("metricIntervalSeconds").GetInt32());
    }

    [Theory]
    [InlineData(4)]
    [InlineData(301)]
    public void Observability_profile_rejects_invalid_metric_interval_at_startup(int intervalSeconds)
    {
        using var factory = CreateFactory("Development", true).WithWebHostBuilder(builder =>
            builder.UseSetting("Observability:MetricIntervalSeconds", intervalSeconds.ToString()));

        Assert.ThrowsAny<Exception>(() => factory.CreateClient());
    }

    [Fact]
    public async Task Slo_crud_requires_strong_versions_and_exposes_snapshots()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        const string createBody = """{"name":"versioned_slo","metric":"api.request","target":0.99,"windowDays":30}""";
        const string updateBody = """{"name":"versioned_slo","metric":"api.request","target":0.99,"windowDays":30,"expectedVersion":1}""";

        using var created = await SendWriteAsync(client, "POST", "/ops/observability/slos", createBody);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        using var createdDocument = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        Assert.Equal(1, createdDocument.RootElement.GetProperty("version").GetInt32());

        var headers = new Dictionary<string, string>
        {
            ["Idempotency-Key"] = "slo-upsert-lost-response",
            ["If-Match"] = "\"1\""
        };
        using var updated = await SendWriteAsync(client, "POST", "/ops/observability/slos", updateBody, headers);
        using var replay = await SendWriteAsync(client, "POST", "/ops/observability/slos", updateBody, headers);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal("true", replay.Headers.GetValues("Idempotency-Replayed").Single());
        using var updatedDocument = JsonDocument.Parse(await updated.Content.ReadAsStringAsync());
        Assert.Equal(2, updatedDocument.RootElement.GetProperty("version").GetInt32());
        Assert.Equal(await updated.Content.ReadAsStringAsync(), await replay.Content.ReadAsStringAsync());

        using var stale = await SendWriteAsync(client, "POST", "/ops/observability/slos", updateBody,
            new Dictionary<string, string> { ["If-Match"] = "\"1\"" });
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        using var staleDocument = JsonDocument.Parse(await stale.Content.ReadAsStringAsync());
        Assert.Equal("VERSION_CONFLICT", staleDocument.RootElement.GetProperty("error").GetProperty("code").GetString());

        var service = factory.Services.GetRequiredService<ObservabilityService>();
        var first = TrySaveAsync(0.98m);
        var second = TrySaveAsync(0.97m);
        await Task.WhenAll(first, second);
        var results = new[] { await first, await second };
        Assert.NotEqual(results[0] is null, results[1] is null);
        var stored = await service.GetSloAsync("versioned_slo", CancellationToken.None);
        Assert.Equal(3, stored.Version);

        using var listed = await client.GetAsync("/ops/observability/slos?limit=1");
        using var listedDocument = JsonDocument.Parse(await listed.Content.ReadAsStringAsync());
        Assert.Single(listedDocument.RootElement.GetProperty("items").EnumerateArray());
        Assert.NotEqual(default, listedDocument.RootElement.GetProperty("snapshot_at").GetDateTimeOffset());
        using var detail = await client.GetAsync("/ops/observability/slos/versioned_slo");
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        using var deleted = await SendWriteAsync(client, "DELETE", "/ops/observability/slos/versioned_slo", null,
            new Dictionary<string, string> { ["If-Match"] = "\"3\"" });
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        using var missing = await client.GetAsync("/ops/observability/slos/versioned_slo");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        async Task<OpsRequestException?> TrySaveAsync(decimal target)
        {
            try
            {
                await service.SaveSloAsync(new SloUpsertRequest
                {
                    Name = "versioned_slo", Metric = "api.request", Target = target, WindowDays = 30,
                    ExpectedVersion = 2
                }, "test-operator", null, "\"2\"", CancellationToken.None);
                return null;
            }
            catch (OpsRequestException exception)
            {
                Assert.Equal(OpsErrorCodes.VersionConflict, exception.Code);
                return exception;
            }
        }
    }

    [Theory]
    [InlineData("""{"name":" ","metric":"api.request","target":0.99,"windowDays":30}""")]
    [InlineData("""{"name":"api","metric":" ","target":0.99,"windowDays":30}""")]
    [InlineData("""{"name":"api","metric":"api.request","target":1.1,"windowDays":30}""")]
    [InlineData("""{"name":"api","metric":"api.request","target":0.99,"windowDays":0}""")]
    public async Task Slo_upsert_rejects_invalid_definitions(string body)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        using var response = await SendWriteAsync(client, "POST", "/ops/observability/slos", body);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Evaluation_get_is_pure_and_explicit_evaluate_synchronizes_alerts()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var now = DateTimeOffset.UtcNow;
        await factory.Services.GetRequiredService<JsonDocumentStore<SloDefinition>>().PutAsync("pure_slo",
            new SloDefinition
            {
                Name = "pure_slo", Metric = "pure.metric", Target = 0.99m, WindowDays = 30,
                MinimumSampleCount = 1, Dimension = "Global"
            }, CancellationToken.None);
        await PutTelemetrySampleAsync(factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>(),
            "sample", "pure.metric", false, "ops", now);

        using var read = await client.GetAsync("/ops/observability/evaluation");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        using var readDocument = JsonDocument.Parse(await read.Content.ReadAsStringAsync());
        Assert.NotEqual(default, readDocument.RootElement.GetProperty("snapshot_at").GetDateTimeOffset());
        var evaluation = readDocument.RootElement.GetProperty("items")[0];
        Assert.NotEqual(default, evaluation.GetProperty("evaluated_at").GetDateTimeOffset());
        Assert.Equal("Breaching", evaluation.GetProperty("status").GetString());
        Assert.Equal("Unknown", evaluation.GetProperty("level").GetString());
        Assert.False(evaluation.GetProperty("alertSynchronized").GetBoolean());
        Assert.Equal(JsonValueKind.Null, evaluation.GetProperty("alertId").ValueKind);
        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>()
            .GetAllAsync(CancellationToken.None));
        Assert.Single(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
            .GetAllAsync(CancellationToken.None));

        using var evaluated = await SendWriteAsync(client, "POST", "/ops/observability/evaluate", null);
        Assert.Equal(HttpStatusCode.OK, evaluated.StatusCode);
        var alerts = await factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>()
            .GetAllAsync(CancellationToken.None);
        var alert = Assert.Single(alerts);
        var updatedAt = alert.UpdatedAt;
        var historyCount = alert.History.Count;

        using var readAgain = await client.GetAsync("/ops/observability/evaluation");
        Assert.Equal(HttpStatusCode.OK, readAgain.StatusCode);
        using var readAgainDocument = JsonDocument.Parse(await readAgain.Content.ReadAsStringAsync());
        var projected = readAgainDocument.RootElement.GetProperty("items")[0];
        Assert.Equal(alert.Id, projected.GetProperty("alertId").GetGuid());
        Assert.Equal(alert.Level, projected.GetProperty("level").GetString());
        Assert.True(projected.GetProperty("alertSynchronized").GetBoolean());
        var unchanged = await factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>()
            .GetAsync(alert.Id.ToString(), CancellationToken.None);
        Assert.Equal(updatedAt, unchanged!.UpdatedAt);
        Assert.Equal(historyCount, unchanged.History.Count);
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Alert_resolution_preserves_impact_and_records_history_and_audit()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var alertId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        await factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>().PutAsync(alertId.ToString(),
            new AlertRecord
            {
                Id = alertId, Fingerprint = "fingerprint", SloName = "api", Status = "Firing",
                Message = "Original impact message", CreatedAt = now, UpdatedAt = now,
                History = [new AlertHistoryEntry { At = now, Actor = "system", Action = "created", Status = "Firing" }]
            }, CancellationToken.None);

        using var listed = await client.GetAsync("/ops/observability/alerts?limit=1");
        using var listedDocument = JsonDocument.Parse(await listed.Content.ReadAsStringAsync());
        Assert.Single(listedDocument.RootElement.GetProperty("items").EnumerateArray());
        Assert.NotEqual(default, listedDocument.RootElement.GetProperty("snapshot_at").GetDateTimeOffset());

        using var blank = await SendWriteAsync(client, "POST", $"/ops/observability/alerts/{alertId}/resolve",
            """{"resolution":" "}""");
        Assert.Equal(HttpStatusCode.BadRequest, blank.StatusCode);
        using var resolved = await SendWriteAsync(client, "POST", $"/ops/observability/alerts/{alertId}/resolve",
            """{"resolution":"Restored database capacity"}""");
        Assert.Equal(HttpStatusCode.NoContent, resolved.StatusCode);

        using var detail = await client.GetAsync($"/ops/observability/alerts/{alertId}");
        using var detailDocument = JsonDocument.Parse(await detail.Content.ReadAsStringAsync());
        Assert.Equal("Original impact message", detailDocument.RootElement.GetProperty("message").GetString());
        Assert.Equal("Restored database capacity", detailDocument.RootElement.GetProperty("resolution").GetString());
        Assert.Equal("test-operator", detailDocument.RootElement.GetProperty("resolvedBy").GetString());
        Assert.NotEqual(default, detailDocument.RootElement.GetProperty("resolvedAt").GetDateTimeOffset());
        Assert.Equal("resolved", detailDocument.RootElement.GetProperty("history").EnumerateArray().Last()
            .GetProperty("action").GetString());

        var audits = await factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>()
            .GetAllAsync(CancellationToken.None);
        var audit = Assert.Single(audits, item => item.Action == "observability.alert_resolved");
        Assert.Equal("test-operator", audit.OperatorId);
        Assert.False(string.IsNullOrWhiteSpace(audit.RequestId));
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Silence_governance_prevents_duplicates_lists_active_and_audits_revoke()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        const string body = """{"fingerprint":"silenced-fingerprint","reason":"Approved maintenance","minutes":30,"approvedBy":"forged"}""";

        using var created = await SendWriteAsync(client, "POST", "/ops/observability/alerts/silence", body);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        using var createdDocument = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var id = createdDocument.RootElement.GetProperty("id").GetGuid();
        Assert.Equal("test-operator", createdDocument.RootElement.GetProperty("approvedBy").GetString());

        using var duplicate = await SendWriteAsync(client, "POST", "/ops/observability/alerts/silence", body);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        using var active = await client.GetAsync("/ops/observability/silences");
        using var activeDocument = JsonDocument.Parse(await active.Content.ReadAsStringAsync());
        Assert.Single(activeDocument.RootElement.GetProperty("items").EnumerateArray());
        Assert.NotEqual(default, activeDocument.RootElement.GetProperty("snapshot_at").GetDateTimeOffset());

        using var revoked = await SendWriteAsync(client, "POST", $"/ops/observability/silences/{id}/revoke", null);
        Assert.Equal(HttpStatusCode.OK, revoked.StatusCode);
        using var revokedDocument = JsonDocument.Parse(await revoked.Content.ReadAsStringAsync());
        Assert.Equal("test-operator", revokedDocument.RootElement.GetProperty("revokedBy").GetString());
        Assert.NotEqual(default, revokedDocument.RootElement.GetProperty("revokedAt").GetDateTimeOffset());
        using var empty = await client.GetAsync("/ops/observability/silences");
        using var emptyDocument = JsonDocument.Parse(await empty.Content.ReadAsStringAsync());
        Assert.Empty(emptyDocument.RootElement.GetProperty("items").EnumerateArray());

        using var recreated = await SendWriteAsync(client, "POST", "/ops/observability/alerts/silence", body);
        Assert.Equal(HttpStatusCode.OK, recreated.StatusCode);
        var audits = await factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>()
            .GetAllAsync(CancellationToken.None);
        Assert.Contains(audits, item => item.Action == "observability.silence_created" && item.OperatorId == "test-operator");
        Assert.Contains(audits, item => item.Action == "observability.silence_revoked" && item.OperatorId == "test-operator");
    }

    [Theory]
    [InlineData("/ops/incidents")]
    [InlineData("/ops/observability/slos")]
    [InlineData("/ops/observability/alerts")]
    [InlineData("/ops/observability/silences")]
    [InlineData("/ops/observability/evaluation")]
    public async Task Observability_and_incident_reads_are_bounded_and_include_snapshot_metadata(string path)
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));

        using var invalid = await client.GetAsync(path + "?limit=101");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var valid = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
        using var document = JsonDocument.Parse(await valid.Content.ReadAsStringAsync());
        Assert.NotEqual(default, document.RootElement.GetProperty("snapshot_at").GetDateTimeOffset());
    }

    [Fact]
    public async Task OpenAPI_exposes_status_incident_and_observability_remediation_contracts()
    {
        using var factory = CreateFactory("Development", true);
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");
        var incidents = paths.GetProperty("/ops/incidents");
        var createIncident = incidents.GetProperty("post");
        var incidentDetail = paths.GetProperty("/ops/incidents/{id}").GetProperty("get");
        var profile = paths.GetProperty("/ops/observability/profile");
        Assert.True(profile.TryGetProperty("get", out _));
        Assert.False(profile.TryGetProperty("put", out _));
        var upsertSlo = paths.GetProperty("/ops/observability/slos").GetProperty("post");
        var deleteSlo = paths.GetProperty("/ops/observability/slos/{name}").GetProperty("delete");
        var publicStatus = paths.GetProperty("/public-status").GetProperty("get");

        AssertOpsError(createIncident, "400");
        AssertOpsError(createIncident, "403");
        AssertOpsError(createIncident, "409");
        AssertOpsError(incidentDetail, "404");
        AssertOpsError(deleteSlo, "400");
        AssertOpsError(deleteSlo, "403");
        AssertOpsError(deleteSlo, "404");
        AssertOpsError(deleteSlo, "409");
        AssertOpsError(deleteSlo, "412");

        var createIdempotency = Header(createIncident, "Idempotency-Key");
        Assert.True(createIdempotency.GetProperty("required").GetBoolean());
        Assert.Equal(1, createIdempotency.GetProperty("schema").GetProperty("minLength").GetInt32());
        Assert.Equal(200, createIdempotency.GetProperty("schema").GetProperty("maxLength").GetInt32());
        AssertOpsError(upsertSlo, "412");
        var upsertIfMatch = Header(upsertSlo, "If-Match");
        Assert.False(upsertIfMatch.TryGetProperty("required", out var isRequired) && isRequired.GetBoolean());
        Assert.Equal("^\"[1-9][0-9]*\"$", upsertIfMatch.GetProperty("schema").GetProperty("pattern").GetString());
        foreach (var (operation, successStatus) in new[] { (upsertSlo, "200"), (deleteSlo, "204") })
        {
            var idempotency = Header(operation, "Idempotency-Key");
            Assert.True(idempotency.GetProperty("required").GetBoolean());
            var replayHeader = operation.GetProperty("responses")
                .GetProperty(successStatus)
                .GetProperty("headers").GetProperty("Idempotency-Replayed");
            Assert.Equal("string", replayHeader.GetProperty("schema").GetProperty("type").GetString());
        }
        var deleteIfMatch = Header(deleteSlo, "If-Match");
        Assert.True(deleteIfMatch.GetProperty("required").GetBoolean());
        Assert.Equal("^\"[1-9][0-9]*\"$", deleteIfMatch.GetProperty("schema").GetProperty("pattern").GetString());
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        Assert.True(schemas.GetProperty("SloDefinition").GetProperty("properties")
            .GetProperty("version").GetProperty("readOnly").GetBoolean());
        Assert.True(schemas.GetProperty("SloUpsertRequest").GetProperty("properties")
            .TryGetProperty("expectedVersion", out _));

        var requestId = Header(publicStatus, "X-Request-Id");
        Assert.False(requestId.TryGetProperty("required", out var required) && required.GetBoolean());
        Assert.Equal(128, requestId.GetProperty("schema").GetProperty("maxLength").GetInt32());
        var responseRequestId = publicStatus.GetProperty("responses").GetProperty("200")
            .GetProperty("headers").GetProperty("X-Request-Id");
        Assert.Equal(128, responseRequestId.GetProperty("schema").GetProperty("maxLength").GetInt32());
        Assert.False(string.IsNullOrEmpty(createIncident.GetProperty("responses").GetProperty("400")
            .GetProperty("headers").GetProperty("X-Request-Id").GetProperty("schema").GetProperty("pattern").GetString()));

        var publicImpact = schemas.GetProperty("CreatePlatformIncidentRequest").GetProperty("properties")
            .GetProperty("public_impact");
        Assert.Equal(1, publicImpact.GetProperty("minLength").GetInt32());
        Assert.Equal(2000, publicImpact.GetProperty("maxLength").GetInt32());
        Assert.True(schemas.GetProperty("OpsErrorResponse").GetProperty("properties")
            .TryGetProperty("request_id", out _));
        Assert.True(schemas.GetProperty("OpsErrorResponse").GetProperty("properties")
            .GetProperty("error").GetProperty("$ref").GetString() == "#/components/schemas/OpsErrorBody");
        Assert.True(schemas.GetProperty("OpsErrorBody").GetProperty("properties").TryGetProperty("code", out _));
        Assert.True(schemas.GetProperty("PlatformStatusDto").GetProperty("properties")
            .TryGetProperty("snapshot_at", out _));
        Assert.True(schemas.GetProperty("PlatformStatusDto").GetProperty("properties")
            .TryGetProperty("last_refreshed_at", out _));
        Assert.True(schemas.GetProperty("IncidentResolutionRequest").GetProperty("properties")
            .TryGetProperty("evidence_ref", out _));
        Assert.True(schemas.GetProperty("AlertResolutionRequest").GetProperty("properties")
            .TryGetProperty("resolution", out _));
        Assert.True(schemas.GetProperty("SloEvaluationSnapshot").GetProperty("properties")
            .TryGetProperty("snapshot_at", out _));
        Assert.True(schemas.GetProperty("AlertPage").GetProperty("properties")
            .TryGetProperty("snapshot_at", out _));
        Assert.True(schemas.GetProperty("AlertSilencePage").GetProperty("properties")
            .TryGetProperty("snapshot_at", out _));

        static JsonElement Header(JsonElement operation, string name) =>
            Assert.Single(operation.GetProperty("parameters").EnumerateArray(),
                parameter => parameter.GetProperty("name").GetString() == name);

        static void AssertOpsError(JsonElement operation, string statusCode)
        {
            var content = operation.GetProperty("responses").GetProperty(statusCode)
                .GetProperty("content").GetProperty("application/json");
            Assert.Equal("#/components/schemas/OpsErrorResponse",
                content.GetProperty("schema").GetProperty("$ref").GetString());
        }
    }
}
