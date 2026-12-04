using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RegentAgent.Contracts.Operations;
using RegentAgent.Operations;
using RegentAgent.Storage;
using Xunit;

namespace RegentAgent.Operations.Tests;

public sealed partial class OperationsApiTests
{
    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Opaque_colon_targets_round_trip_through_writer_list_detail_and_filters()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var audits = factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>();
        var createdAt = DateTimeOffset.UtcNow.AddMinutes(-5);
        var latency = OpsAuditWriter.Create(factory.Clock, "operator:one", "observability.slo_evaluated",
            "api:latency", "latency-request", id: "audit:latency", createdAt: createdAt);
        var grant = OpsAuditWriter.Create(factory.Clock, "operator:one", "support_grant.created",
            "grant:alpha", "grant-request", id: "audit:grant", createdAt: createdAt.AddSeconds(1),
            details: new Dictionary<string, string?>
            {
                ["tenant_id"] = "tenant:alpha",
                ["grant_id"] = "grant:alpha"
            });
        var tenant = OpsAuditWriter.Create(factory.Clock, "operator:one", "tenant.status_changed",
            "tenant:alpha", "tenant-request", id: "audit:tenant", createdAt: createdAt.AddSeconds(2));
        await OpsAuditWriter.WriteAsync(audits, latency, CancellationToken.None);
        await OpsAuditWriter.WriteAsync(audits, grant, CancellationToken.None);
        await OpsAuditWriter.WriteAsync(audits, tenant, CancellationToken.None);

        using var list = await client.GetAsync("/ops/audit?limit=100&sort=createdAt&direction=asc");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        using var listDocument = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
        Assert.Equal(new[] { "api:latency", "grant:alpha", "tenant:alpha" },
            listDocument.RootElement.GetProperty("items").EnumerateArray()
                .Select(item => item.GetProperty("target").GetString()!).ToArray());

        foreach (var expected in new[] { latency, grant, tenant })
        {
            using var detail = await client.GetAsync($"/ops/audit/{Uri.EscapeDataString(expected.Id)}");
            Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
            using var detailDocument = JsonDocument.Parse(await detail.Content.ReadAsStringAsync());
            Assert.Equal(expected.Target, detailDocument.RootElement.GetProperty("target").GetString());
        }

        using var grantResponse = await client.GetAsync("/ops/audit/audit%3Agrant");
        using var grantDocument = JsonDocument.Parse(await grantResponse.Content.ReadAsStringAsync());
        Assert.Equal("grant:alpha", grantDocument.RootElement.GetProperty("evidence").GetProperty("grant_id").GetString());
        using var tenantResponse = await client.GetAsync("/ops/audit/audit%3Atenant");
        using var tenantDocument = JsonDocument.Parse(await tenantResponse.Content.ReadAsStringAsync());
        Assert.Equal("tenant:alpha", tenantDocument.RootElement.GetProperty("tenant_id").GetString());
        Assert.Equal("tenant:alpha", tenantDocument.RootElement.GetProperty("evidence").GetProperty("tenant_id").GetString());

        foreach (var (query, expectedId) in new[]
                 {
                     ("api%3Alatency", latency.Id),
                     ("grant%3Aalpha", grant.Id),
                     ("tenant%3Aalpha", tenant.Id)
                 })
        {
            using var filtered = await client.GetAsync($"/ops/audit?target={query}");
            Assert.Equal(HttpStatusCode.OK, filtered.StatusCode);
            using var filteredDocument = JsonDocument.Parse(await filtered.Content.ReadAsStringAsync());
            Assert.Equal(expectedId, Assert.Single(filteredDocument.RootElement.GetProperty("items").EnumerateArray())
                .GetProperty("id").GetString());
        }
    }

    [Theory]
    [Trait("Category", "OpsAudit")]
    [InlineData("bad/target")]
    [InlineData("bad\\target")]
    [InlineData("user:password@target")]
    [InlineData("target?query")]
    [InlineData("target#fragment")]
    [InlineData("bad\u0001target")]
    [InlineData("javascript:alert(1)")]
    [InlineData("JaVaScRiPt:alert(1)")]
    [InlineData("data:text/plain,secret")]
    [InlineData("file:secret")]
    [InlineData("vbscript:msgbox(1)")]
    [InlineData("blob:opaque")]
    public void Audit_writer_rejects_unsafe_opaque_targets(string target)
    {
        Assert.Throws<ArgumentException>(() => OpsAuditWriter.Create(TimeProvider.System, "operator",
            "custom.action", target, null));
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task OpenAPI_audit_patterns_match_ecma_262_and_runtime_validation()
    {
        var cases = new[]
        {
            (Kind: "timestamp", Pattern: OpsAuditContractLimits.UtcTimestampPattern, Value: "2026-01-01T00:00:00Z", Expected: true),
            (Kind: "timestamp", Pattern: OpsAuditContractLimits.UtcTimestampPattern, Value: "2026-01-01T00:00:00.1Z", Expected: true),
            (Kind: "timestamp", Pattern: OpsAuditContractLimits.UtcTimestampPattern, Value: "2026-01-01T00:00:00.1234567+00:00", Expected: true),
            (Kind: "timestamp", Pattern: OpsAuditContractLimits.UtcTimestampPattern, Value: "2026-01-01T00:00:00", Expected: false),
            (Kind: "timestamp", Pattern: OpsAuditContractLimits.UtcTimestampPattern, Value: "2026-01-01T00:00:00.12345678Z", Expected: false),
            (Kind: "timestamp", Pattern: OpsAuditContractLimits.UtcTimestampPattern, Value: "2026-01-01T00:00:00+01:00", Expected: false),
            (Kind: "timestamp", Pattern: OpsAuditContractLimits.UtcTimestampPattern, Value: "2026-01-01T00:00:00Z\n", Expected: false),
            (Kind: "identifier", Pattern: OpsAuditContractLimits.SafeIdentifierPattern, Value: "operator:one", Expected: true),
            (Kind: "identifier", Pattern: OpsAuditContractLimits.SafeIdentifierPattern, Value: "ops.state_skipped:alert.put:abc:0", Expected: true),
            (Kind: "identifier", Pattern: OpsAuditContractLimits.SafeIdentifierPattern, Value: "bad/identifier", Expected: false),
            (Kind: "identifier", Pattern: OpsAuditContractLimits.SafeIdentifierPattern, Value: "bad\\identifier", Expected: false),
            (Kind: "identifier", Pattern: OpsAuditContractLimits.SafeIdentifierPattern, Value: "bad?identifier", Expected: false),
            (Kind: "identifier", Pattern: OpsAuditContractLimits.SafeIdentifierPattern, Value: "bad#identifier", Expected: false),
            (Kind: "identifier", Pattern: OpsAuditContractLimits.SafeIdentifierPattern, Value: "bad identifier", Expected: false),
            (Kind: "identifier", Pattern: OpsAuditContractLimits.SafeIdentifierPattern, Value: "bad\nidentifier", Expected: false),
            (Kind: "identifier", Pattern: OpsAuditContractLimits.SafeIdentifierPattern, Value: "operator\n", Expected: false),
            (Kind: "identifier", Pattern: OpsAuditContractLimits.SafeIdentifierPattern, Value: "", Expected: false),
            (Kind: "reference", Pattern: OpsAuditContractLimits.SafeReferencePattern, Value: "evidence://host/path", Expected: true),
            (Kind: "reference", Pattern: OpsAuditContractLimits.SafeReferencePattern, Value: "https://example.test/evidence", Expected: true),
            (Kind: "reference", Pattern: OpsAuditContractLimits.SafeReferencePattern, Value: "relative/path", Expected: true),
            (Kind: "reference", Pattern: OpsAuditContractLimits.SafeReferencePattern, Value: "javascript:alert(1)", Expected: false),
            (Kind: "reference", Pattern: OpsAuditContractLimits.SafeReferencePattern, Value: "https://user:password@example.test/evidence", Expected: false),
            (Kind: "reference", Pattern: OpsAuditContractLimits.SafeReferencePattern, Value: "https://example.test/evidence?token=secret", Expected: false),
            (Kind: "reference", Pattern: OpsAuditContractLimits.SafeReferencePattern, Value: "https://example.test/evidence#fragment", Expected: false),
            (Kind: "reference", Pattern: OpsAuditContractLimits.SafeReferencePattern, Value: "evidence://host/../secret", Expected: false),
            (Kind: "reference", Pattern: OpsAuditContractLimits.SafeReferencePattern, Value: "evidence://host/%2e%2e/secret", Expected: false),
            (Kind: "reference", Pattern: OpsAuditContractLimits.SafeReferencePattern, Value: "relative//path", Expected: false),
            (Kind: "reference", Pattern: OpsAuditContractLimits.SafeReferencePattern, Value: "relative/path\\secret", Expected: false),
            (Kind: "reference", Pattern: OpsAuditContractLimits.SafeReferencePattern, Value: "evidence://host/path\n", Expected: false),
            (Kind: "target", Pattern: OpsAuditContractLimits.SafeTargetPattern, Value: "api:latency", Expected: true),
            (Kind: "target", Pattern: OpsAuditContractLimits.SafeTargetPattern, Value: "grant:alpha", Expected: true),
            (Kind: "target", Pattern: OpsAuditContractLimits.SafeTargetPattern, Value: "tenant:alpha", Expected: true),
            (Kind: "target", Pattern: OpsAuditContractLimits.SafeTargetPattern, Value: "bad/target", Expected: false),
            (Kind: "target", Pattern: OpsAuditContractLimits.SafeTargetPattern, Value: "user:password@target", Expected: false),
            (Kind: "target", Pattern: OpsAuditContractLimits.SafeTargetPattern, Value: "target?query", Expected: false),
            (Kind: "target", Pattern: OpsAuditContractLimits.SafeTargetPattern, Value: "target#fragment", Expected: false),
            (Kind: "target", Pattern: OpsAuditContractLimits.SafeTargetPattern, Value: "JaVaScRiPt:alert(1)", Expected: false),
            (Kind: "target", Pattern: OpsAuditContractLimits.SafeTargetPattern, Value: "data:text/plain,secret", Expected: false),
            (Kind: "target", Pattern: OpsAuditContractLimits.SafeTargetPattern, Value: "target\n", Expected: false)
        };
        var startInfo = new ProcessStartInfo("node")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        startInfo.ArgumentList.Add("-e");
        startInfo.ArgumentList.Add("let input='';process.stdin.setEncoding('utf8');process.stdin.on('data',chunk=>input+=chunk);process.stdin.on('end',()=>{const cases=JSON.parse(input);process.stdout.write(JSON.stringify(cases.map(({pattern,value})=>new RegExp(pattern).test(value))));});");
        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Unable to start Node.js.");
        await process.StandardInput.WriteAsync(JsonSerializer.Serialize(cases.Select(item => new
        {
            pattern = item.Pattern,
            value = item.Value
        })));
        await process.StandardInput.FlushAsync();
        process.StandardInput.Close();
        var standardOutput = process.StandardOutput.ReadToEndAsync();
        var standardError = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, await standardError);
        var javaScriptResults = JsonSerializer.Deserialize<bool[]>(await standardOutput)!;
        Assert.Equal(cases.Select(item => item.Expected), javaScriptResults);

        for (var index = 0; index < cases.Length; index++)
        {
            var item = cases[index];
            Assert.DoesNotContain("\\A", item.Pattern, StringComparison.Ordinal);
            Assert.DoesNotContain("\\z", item.Pattern, StringComparison.Ordinal);
            var runtimeResult = item.Kind switch
            {
                "timestamp" => Regex.IsMatch(item.Value, item.Pattern),
                "identifier" => OpsAuditProjection.SafeIdentifier(item.Value) is not null,
                "reference" => OpsAuditProjection.SafeReference(item.Value) is not null,
                "target" => OpsAuditProjection.SafeTarget(item.Value) is not null,
                _ => throw new InvalidOperationException("Unknown audit pattern kind.")
            };
            Assert.Equal(item.Expected, runtimeResult);
        }
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public void Snapshot_row_overflow_is_rejected_without_evicting_existing_entries()
    {
        var clock = new MutableTimeProvider { UtcNow = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero) };
        var store = new OpsSnapshotStore(clock);
        var existingId = store.Create(clock.UtcNow, ["existing"], 1);
        var rowsBefore = store.SnapshotRowCount;
        var bytesBefore = store.SnapshotByteCount;
        var oversizedIds = Enumerable.Range(0, OpsSnapshotStore.MaximumSnapshotRows + 1)
            .Select(index => index.ToString()).ToArray();

        var exception = Assert.Throws<OpsRequestException>(() =>
            store.Create(clock.UtcNow.AddSeconds(1), oversizedIds, oversizedIds.Length));

        Assert.Equal(StatusCodes.Status413PayloadTooLarge, exception.StatusCode);
        Assert.Equal(1, store.SnapshotCount);
        Assert.Equal(rowsBefore, store.SnapshotRowCount);
        Assert.Equal(bytesBefore, store.SnapshotByteCount);
        Assert.True(store.TryGet(existingId, out var existing));
        Assert.Equal(["existing"], existing.Ids);
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public void Snapshot_byte_overflow_is_rejected_without_evicting_existing_entries()
    {
        var clock = new MutableTimeProvider { UtcNow = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero) };
        var store = new OpsSnapshotStore(clock);
        var existingId = store.Create(clock.UtcNow, ["existing"], 1);
        var rowsBefore = store.SnapshotRowCount;
        var bytesBefore = store.SnapshotByteCount;
        var oversizedRows = new Dictionary<string, object>
        {
            ["large"] = new string('x', (int)OpsSnapshotStore.MaximumSnapshotBytes)
        };

        var exception = Assert.Throws<OpsRequestException>(() =>
            store.Create(clock.UtcNow.AddSeconds(1), [], 0, rows: oversizedRows));

        Assert.Equal(StatusCodes.Status413PayloadTooLarge, exception.StatusCode);
        Assert.Equal(1, store.SnapshotCount);
        Assert.Equal(rowsBefore, store.SnapshotRowCount);
        Assert.Equal(bytesBefore, store.SnapshotByteCount);
        Assert.True(store.TryGet(existingId, out var existing));
        Assert.Equal(["existing"], existing.Ids);
    }

    [Fact]
    [Trait("Category", "OpsAudit")]
    public async Task Quarantine_reporting_logs_and_preserves_deterministic_id_payload_collisions()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true, useMutableClock: true);
        var logs = new CollectingLoggerProvider();
        using var restarted = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<ILoggerProvider>(logs)));
        var sourceAudit = OpsAuditWriter.Create(factory.Clock, "operator", "observability.alert_updated",
            "alert:alpha", "source-request", id: "source:audit");
        var state = OpsMutationJournal.State("alert.put", "alert:alpha", 1, new AlertRecord
        {
            Fingerprint = "quarantine-collision",
            Status = "Firing",
            Revision = 1
        }, auditIds: [sourceAudit.Id]);
        var mutation = new OpsMutationRecord
        {
            Id = "quarantine:collision",
            CreatedAt = factory.Clock.GetUtcNow().AddMinutes(-2),
            PayloadHash = "quarantine-payload",
            States = [state],
            Audits = [sourceAudit],
            QuarantinedAt = factory.Clock.GetUtcNow().AddMinutes(-1),
            QuarantineReason = "State conflicts with the retained revision.",
            QuarantinedStateIndex = 0
        };
        var collisionId = $"ops.state_skipped:{mutation.Id}:0";
        var collision = OpsAuditWriter.Create(factory.Clock, "operator", "incident.created",
            "incident:alpha", "collision-request", reason: "original collision payload", id: collisionId);
        var audits = restarted.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>();
        await OpsAuditWriter.WriteAsync(audits, collision, CancellationToken.None);
        await restarted.Services.GetRequiredService<JsonDocumentStore<OpsMutationRecord>>()
            .PutAsync(mutation.Id, mutation, CancellationToken.None);

        await restarted.Services.GetRequiredService<OpsMutationJournal>().ReconcileAsync(CancellationToken.None);

        var stored = await audits.GetAsync(collisionId, CancellationToken.None);
        Assert.NotNull(stored);
        Assert.Equal(collision.Action, stored.Action);
        Assert.Equal(collision.Target, stored.Target);
        Assert.Equal(ReasonHash("original collision payload"), stored.ReasonSha256);
        Assert.Contains(logs.Messages, message => message.Contains("was quarantined at state 0", StringComparison.Ordinal));
    }

    private sealed class CollectingLoggerProvider : ILoggerProvider
    {
        public List<string> Messages { get; } = [];

        public ILogger CreateLogger(string categoryName) => new CollectingLogger(Messages);

        public void Dispose() { }

        private sealed class CollectingLogger(List<string> messages) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter) => messages.Add(formatter(state, exception));
        }
    }
}
