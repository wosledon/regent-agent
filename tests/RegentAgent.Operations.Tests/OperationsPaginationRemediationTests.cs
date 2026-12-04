using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RegentAgent.Contracts.Operations;
using RegentAgent.Operations;
using RegentAgent.Storage;
using Xunit;

namespace RegentAgent.Operations.Tests;

public sealed partial class OperationsApiTests
{
    [Theory]
    [InlineData("incidents")]
    [InlineData("slos")]
    [InlineData("alerts")]
    [InlineData("silences")]
    [InlineData("evaluations")]
    public async Task Remediated_lists_use_snapshot_bound_keyset_cursors(string resource)
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var (path, wrongFilterPath) = ResourcePath(resource);
        var ids = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        await SeedPaginationResourceAsync(factory, resource, ids);

        using var first = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        using var firstDocument = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        Assert.Equal(3, firstDocument.RootElement.GetProperty("matched_total").GetInt32());
        Assert.True(firstDocument.RootElement.GetProperty("truncated").GetBoolean());
        var cursor = firstDocument.RootElement.GetProperty("next_cursor").GetString()!;
        Assert.False(string.IsNullOrWhiteSpace(cursor));

        using var otherOperator = factory.CreateClient();
        otherOperator.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE", operatorId: "other-operator"));
        using var crossOperator = await otherOperator.GetAsync($"{path}&cursor={Uri.EscapeDataString(cursor)}");
        Assert.Equal(HttpStatusCode.BadRequest, crossOperator.StatusCode);
        var tampered = cursor[..^1] + (cursor[^1] == 'A' ? 'B' : 'A');
        using var tamperedResponse = await client.GetAsync($"{path}&cursor={Uri.EscapeDataString(tampered)}");
        Assert.Equal(HttpStatusCode.BadRequest, tamperedResponse.StatusCode);
        using var wrongFilter = await client.GetAsync($"{wrongFilterPath}&cursor={Uri.EscapeDataString(cursor)}");
        Assert.Equal(HttpStatusCode.BadRequest, wrongFilter.StatusCode);

        await MutatePaginationResourceAsync(factory, resource, ids);
        using var second = await client.GetAsync($"{path}&cursor={Uri.EscapeDataString(cursor)}");
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        using var secondDocument = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
        Assert.Equal(3, secondDocument.RootElement.GetProperty("matched_total").GetInt32());
        var item = secondDocument.RootElement.GetProperty("items")[0];
        switch (resource)
        {
            case "incidents":
                Assert.Equal(ids[1], item.GetProperty("id").GetGuid());
                break;
            case "slos":
                Assert.Equal("b", item.GetProperty("name").GetString());
                break;
            case "alerts":
                Assert.Equal(ids[1], item.GetProperty("id").GetGuid());
                break;
            case "silences":
                Assert.Equal(ids[1], item.GetProperty("id").GetGuid());
                break;
            case "evaluations":
                Assert.Equal("b", item.GetProperty("name").GetString());
                break;
        }
    }

    [Fact]
    public async Task Post_evaluation_cursor_keeps_original_sort_keys_when_values_change()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var slos = factory.Services.GetRequiredService<JsonDocumentStore<SloDefinition>>();
        foreach (var name in new[] { "a", "b" })
            await slos.PutAsync(name, new SloDefinition
            {
                Name = name, Metric = $"cursor.{name}", Target = 0.99m, MinimumSampleCount = 1
            }, CancellationToken.None);
        var samples = factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>();
        var observedAt = DateTimeOffset.UtcNow;
        foreach (var (id, name, success) in new[]
                 {
                     ("a-1", "a", true), ("a-2", "a", false),
                     ("b-1", "b", true), ("b-2", "b", true)
                 })
            await samples.PutAsync(id, new TelemetrySample
            {
                Id = id, Metric = $"cursor.{name}", Success = success, ObservedAt = observedAt
            }, CancellationToken.None);
        const string path = "/ops/observability/evaluate?limit=1&sort=actual&direction=asc";

        using var first = await SendWriteAsync(client, "POST", path, null);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        using var firstDocument = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        Assert.Equal("a", firstDocument.RootElement.GetProperty("items")[0].GetProperty("name").GetString());
        Assert.Equal(2, firstDocument.RootElement.GetProperty("matched_total").GetInt32());
        Assert.True(firstDocument.RootElement.GetProperty("truncated").GetBoolean());
        var cursor = firstDocument.RootElement.GetProperty("next_cursor").GetString()!;
        Assert.False(string.IsNullOrWhiteSpace(cursor));

        foreach (var id in new[] { "b-1", "b-2" })
            await samples.PutAsync(id, new TelemetrySample
            {
                Id = id, Metric = "cursor.b", Success = false, ObservedAt = observedAt
            }, CancellationToken.None);

        using var second = await SendWriteAsync(client, "POST",
            $"{path}&cursor={Uri.EscapeDataString(cursor)}", null);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        using var secondDocument = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
        Assert.Equal("b", secondDocument.RootElement.GetProperty("items")[0].GetProperty("name").GetString());
        Assert.Equal(0m, secondDocument.RootElement.GetProperty("items")[0].GetProperty("actual").GetDecimal());
        Assert.Equal(2, secondDocument.RootElement.GetProperty("matched_total").GetInt32());
        Assert.False(secondDocument.RootElement.GetProperty("truncated").GetBoolean());
        Assert.Equal(JsonValueKind.Null, secondDocument.RootElement.GetProperty("next_cursor").ValueKind);
    }

    [Fact]
    public async Task Alert_cursor_uses_stable_id_tie_breaker_for_equal_sort_keys()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var alerts = factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>();
        var now = DateTimeOffset.UtcNow;
        var ids = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        foreach (var id in ids)
            await alerts.PutAsync(id.ToString(), new AlertRecord
            {
                Id = id, Fingerprint = $"fp-{id:N}", SloName = "api", Status = "Firing", Level = "L1",
                CreatedAt = now, UpdatedAt = now
            }, CancellationToken.None);

        var seen = new List<Guid>();
        string? cursor = null;
        do
        {
            var suffix = cursor is null ? string.Empty : $"&cursor={Uri.EscapeDataString(cursor)}";
            using var response = await client.GetAsync($"/ops/observability/alerts?limit=1&sort=updatedAt&direction=desc{suffix}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            seen.Add(document.RootElement.GetProperty("items")[0].GetProperty("id").GetGuid());
            cursor = document.RootElement.GetProperty("next_cursor").GetString();
        } while (cursor is not null);

        Assert.Equal(ids.OrderBy(id => id.ToString(), StringComparer.Ordinal).Reverse(), seen);
    }

    private static (string Path, string WrongFilterPath) ResourcePath(string resource) => resource switch
    {
        "incidents" => ("/ops/incidents?limit=1&sort=startedAt&direction=desc",
            "/ops/incidents?limit=1&sort=startedAt&direction=desc&status=Resolved"),
        "slos" => ("/ops/observability/slos?limit=1&sort=name&direction=asc",
            "/ops/observability/slos?limit=1&sort=name&direction=asc&search=zzz"),
        "alerts" => ("/ops/observability/alerts?limit=1&sort=updatedAt&direction=desc",
            "/ops/observability/alerts?limit=1&sort=updatedAt&direction=desc&status=Resolved"),
        "silences" => ("/ops/observability/silences?limit=1&sort=expiresAt&direction=asc",
            "/ops/observability/silences?limit=1&sort=expiresAt&direction=asc&status=Revoked"),
        "evaluations" => ("/ops/observability/evaluation?limit=1&sort=name&direction=asc",
            "/ops/observability/evaluation?limit=1&sort=name&direction=asc&status=Healthy"),
        _ => throw new ArgumentOutOfRangeException(nameof(resource))
    };

    private static async Task SeedPaginationResourceAsync(OperationsWebApplicationFactory factory, string resource,
        Guid[] ids)
    {
        var now = DateTimeOffset.UtcNow;
        switch (resource)
        {
            case "incidents":
                var incidents = factory.Services.GetRequiredService<JsonDocumentStore<PlatformIncident>>();
                for (var index = 0; index < 3; index++)
                    await incidents.PutAsync(ids[index].ToString(), new PlatformIncident
                    {
                        Id = ids[index], Title = $"Incident {index}", Status = "Open", Severity = "SEV3",
                        StartedAt = now.AddMinutes(index - 3)
                    }, CancellationToken.None);
                break;
            case "slos":
                var slos = factory.Services.GetRequiredService<JsonDocumentStore<SloDefinition>>();
                foreach (var name in new[] { "a", "b", "c" })
                    await slos.PutAsync(name, new SloDefinition { Name = name, Metric = "api.request", Target = 0.99m },
                        CancellationToken.None);
                break;
            case "alerts":
                var alerts = factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>();
                for (var index = 0; index < 3; index++)
                    await alerts.PutAsync(ids[index].ToString(), new AlertRecord
                    {
                        Id = ids[index], Fingerprint = $"fp-{index}", SloName = "api", Status = "Firing", Level = "L1",
                        CreatedAt = now.AddMinutes(index - 3), UpdatedAt = now.AddMinutes(index - 3)
                    }, CancellationToken.None);
                break;
            case "silences":
                var silences = factory.Services.GetRequiredService<JsonDocumentStore<AlertSilenceRecord>>();
                for (var index = 0; index < 3; index++)
                    await silences.PutAsync(ids[index].ToString(), new AlertSilenceRecord
                    {
                        Id = ids[index], Fingerprint = $"fp-{index}", Reason = "Maintenance", ApprovedBy = "operator",
                        CreatedAt = now, ExpiresAt = now.AddMinutes(index + 1), Revision = 1
                    }, CancellationToken.None);
                break;
            case "evaluations":
                var evaluationSlos = factory.Services.GetRequiredService<JsonDocumentStore<SloDefinition>>();
                foreach (var name in new[] { "a", "b", "c" })
                    await evaluationSlos.PutAsync(name, new SloDefinition { Name = name, Metric = "api.request", Target = 0.99m },
                        CancellationToken.None);
                break;
        }
    }

    private static async Task MutatePaginationResourceAsync(OperationsWebApplicationFactory factory, string resource,
        Guid[] ids)
    {
        var now = DateTimeOffset.UtcNow;
        switch (resource)
        {
            case "incidents":
                var incidents = factory.Services.GetRequiredService<JsonDocumentStore<PlatformIncident>>();
                await incidents.DeleteAsync(ids[0].ToString(), CancellationToken.None);
                await incidents.PutAsync(ids[3].ToString(), new PlatformIncident
                {
                    Id = ids[3], Title = "Inserted", Status = "Open", Severity = "SEV3", StartedAt = now
                }, CancellationToken.None);
                break;
            case "slos":
                var slos = factory.Services.GetRequiredService<JsonDocumentStore<SloDefinition>>();
                await slos.DeleteAsync("a", CancellationToken.None);
                await slos.PutAsync("0", new SloDefinition { Name = "0", Metric = "api.request", Target = 0.99m },
                    CancellationToken.None);
                break;
            case "alerts":
                var alerts = factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>();
                await alerts.DeleteAsync(ids[0].ToString(), CancellationToken.None);
                await alerts.PutAsync(ids[3].ToString(), new AlertRecord
                {
                    Id = ids[3], Fingerprint = "inserted", SloName = "api", Status = "Firing", Level = "L1",
                    CreatedAt = now, UpdatedAt = now
                }, CancellationToken.None);
                break;
            case "silences":
                var silences = factory.Services.GetRequiredService<JsonDocumentStore<AlertSilenceRecord>>();
                await silences.DeleteAsync(ids[0].ToString(), CancellationToken.None);
                await silences.PutAsync(ids[3].ToString(), new AlertSilenceRecord
                {
                    Id = ids[3], Fingerprint = "inserted", Reason = "Maintenance", ApprovedBy = "operator",
                    CreatedAt = now, ExpiresAt = now.AddSeconds(1), Revision = 1
                }, CancellationToken.None);
                break;
            case "evaluations":
                var evaluationSlos = factory.Services.GetRequiredService<JsonDocumentStore<SloDefinition>>();
                await evaluationSlos.DeleteAsync("a", CancellationToken.None);
                await evaluationSlos.PutAsync("0", new SloDefinition { Name = "0", Metric = "api.request", Target = 0.99m },
                    CancellationToken.None);
                break;
        }
    }
}
