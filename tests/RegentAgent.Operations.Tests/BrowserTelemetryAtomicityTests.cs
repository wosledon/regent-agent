using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RegentAgent.Contracts.Operations;
using RegentAgent.Operations;
using RegentAgent.Storage;
using Xunit;

namespace RegentAgent.Operations.Tests;

public sealed partial class OperationsApiTests
{
    [Fact]
    public async Task Json_batch_second_write_failure_leaves_only_the_previous_committed_batch()
    {
        var root = NewTelemetryTestRoot();
        try
        {
            var writer = new FaultingAtomicDocumentWriter { FailOnWriteNumber = 2 };
            var store = new JsonDocumentStore<TelemetrySample>(Path.Combine(root, "samples.json"),
                atomicWriter: writer);
            await store.PutAllAsync(new Dictionary<string, TelemetrySample>
            {
                ["existing"] = new() { Id = "existing", Metric = "api.request", Success = true }
            }, CancellationToken.None);

            var failure = await Assert.ThrowsAsync<JsonStorageException>(() => store.PutAllAsync(
                new Dictionary<string, TelemetrySample>
                {
                    ["first-new"] = new() { Id = "first-new", Metric = "api.request", Success = false },
                    ["second-new"] = new() { Id = "second-new", Metric = "api.request", Success = true }
                }, CancellationToken.None));

            Assert.IsType<IOException>(failure.InnerException);
            Assert.Equal("existing", Assert.Single(await store.GetAllAsync(CancellationToken.None)).Id);
            Assert.Equal(2, writer.WriteAttempts);
            AssertNoTelemetryTempFiles(root);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Json_batch_cancellation_during_write_leaves_zero_samples_and_cleans_temp_file()
    {
        var root = NewTelemetryTestRoot();
        using var cancellation = new CancellationTokenSource();
        try
        {
            var writer = new FaultingAtomicDocumentWriter
            {
                CancelDuringWrite = true,
                CancellationSource = cancellation
            };
            var store = new JsonDocumentStore<TelemetrySample>(Path.Combine(root, "samples.json"),
                atomicWriter: writer);

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.PutAllAsync(
                new Dictionary<string, TelemetrySample>
                {
                    ["first"] = new() { Id = "first", Metric = "api.request", Success = false },
                    ["second"] = new() { Id = "second", Metric = "api.request", Success = true }
                }, cancellation.Token));

            Assert.True(cancellation.IsCancellationRequested);
            Assert.Empty(await store.GetAllAsync(CancellationToken.None));
            AssertNoTelemetryTempFiles(root);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Browser_batch_commits_all_samples_before_completion_without_authoritative_evaluation()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true, useMutableClock: true);
        using var client = factory.CreateClient();
        var service = factory.Services.GetRequiredService<ObservabilityService>();
        await SaveTelemetrySloAsync(service, "atomic_api", "api.request", 0.5m);
        factory.Clock.ResetCallCount();
        using var request = CreateKeyedBrowserTelemetryRequest("healthy-batch", CreateTelemetryBatchBody(false, true));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(2, factory.Clock.CallCount);
        var stored = await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
            .GetAllAsync(CancellationToken.None);
        Assert.Equal(2, stored.Count);
        Assert.All(stored, sample => Assert.True(sample.Untrusted));
        var snapshot = await service.GetEvaluationSnapshotAsync(new OpsListQuery(), "system", CancellationToken.None);
        var evaluation = Assert.Single(snapshot.Items);
        Assert.Equal("Unknown", evaluation.Status);
        Assert.Null(evaluation.Actual);
        Assert.Equal(0, evaluation.SampleCount);
        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>()
            .GetAllAsync(CancellationToken.None));
        Assert.DoesNotContain(await factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>()
            .GetAllAsync(CancellationToken.None), audit => audit.Action.StartsWith("observability.alert_",
                StringComparison.Ordinal));
    }

    [Fact]
    public async Task Browser_batch_does_not_evaluate_or_transition_authoritative_alerts()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        var service = factory.Services.GetRequiredService<ObservabilityService>();
        await SaveTelemetrySloAsync(service, "browser_isolated_api", "api.request", 0.5m);
        await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>().PutAsync(
            "authoritative", new TelemetrySample
            {
                Id = "authoritative", Metric = "api.request", Value = 1, Success = false,
                ServiceName = "api", ObservedAt = DateTimeOffset.UtcNow
            }, CancellationToken.None);
        using var request = CreateKeyedBrowserTelemetryRequest("browser-isolated",
            CreateTelemetryBatchBody(false, true));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var completed = Assert.Single(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>()
            .GetAllAsync(CancellationToken.None));
        Assert.NotNull(completed.EvaluatedAt);
        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>()
            .GetAllAsync(CancellationToken.None));
        Assert.DoesNotContain(await factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>()
            .GetAllAsync(CancellationToken.None), audit => audit.Action.StartsWith("observability.alert_",
                StringComparison.Ordinal));

        var evaluation = Assert.Single(await service.EvaluateAsync(CancellationToken.None));
        Assert.Equal("Breaching", evaluation.Status);
        Assert.NotNull(evaluation.AlertId);
    }

    [Fact]
    public async Task Browser_batch_retry_after_unknown_commit_outcome_preserves_original_timestamp_when_clock_advances()
    {
        var sampleRoot = NewTelemetryTestRoot();
        var writer = new FaultingAtomicDocumentWriter { FailAfterReplaceOnce = true };
        try
        {
            using var factory = new OperationsWebApplicationFactory("Staging", true, useMutableClock: true,
                configureTestServices: services =>
                {
                    services.RemoveAll<JsonDocumentStore<TelemetrySample>>();
                    services.AddSingleton(new JsonDocumentStore<TelemetrySample>(
                        Path.Combine(sampleRoot, "samples.json"), atomicWriter: writer));
                });
            using var client = factory.CreateClient();
            var service = factory.Services.GetRequiredService<ObservabilityService>();
            await SaveTelemetrySloAsync(service, "unknown_api", "api.request", 0.5m);
            var originalObservedAt = factory.Clock.UtcNow;
            await File.WriteAllTextAsync(Path.Combine(sampleRoot, "samples.json"), JsonSerializer.Serialize(
                new Dictionary<string, TelemetrySample>
                {
                    ["authoritative"] = new()
                    {
                        Id = "authoritative", Metric = "api.request", Value = 1, Success = false,
                        ServiceName = "api", ObservedAt = originalObservedAt
                    }
                }), CancellationToken.None);
            var body = CreateTelemetryBatchBody(false, false);
            using var firstRequest = CreateKeyedBrowserTelemetryRequest("unknown-batch", body);

            using var first = await client.SendAsync(firstRequest);

            Assert.Equal(HttpStatusCode.ServiceUnavailable, first.StatusCode);
            await AssertStorageUnavailableAsync(first);
            var committed = await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
                .GetAllAsync(CancellationToken.None);
            Assert.Equal(3, committed.Count);
            Assert.All(committed, sample => Assert.Equal(originalObservedAt, sample.ObservedAt));
            var pending = Assert.Single(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>()
                .GetAllAsync(CancellationToken.None));
            Assert.Equal("unknown-batch", pending.IdempotencyKey);
            Assert.Equal(TelemetryBatchCommitState.Pending, pending.CommitState);
            Assert.Null(pending.EvaluatedAt);
            Assert.Equal(originalObservedAt, pending.ObservedAt);
            Assert.Equal(committed.Where(sample => sample.Untrusted).Select(sample => sample.Id).OrderBy(id => id),
                pending.SampleIds.OrderBy(id => id));

            factory.Clock.UtcNow = originalObservedAt.AddHours(1);
            using var retryRequest = CreateKeyedBrowserTelemetryRequest("unknown-batch", body);
            using var retry = await client.SendAsync(retryRequest);

            Assert.Equal(HttpStatusCode.Accepted, retry.StatusCode);
            var retried = await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
                .GetAllAsync(CancellationToken.None);
            Assert.Equal(3, retried.Count);
            Assert.Equal(committed.Select(sample => sample.Id).OrderBy(id => id),
                retried.Select(sample => sample.Id).OrderBy(id => id));
            Assert.All(retried, sample => Assert.Equal(originalObservedAt, sample.ObservedAt));
            Assert.Equal(1, writer.WriteAttempts);
            var completed = Assert.Single(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>()
                .GetAllAsync(CancellationToken.None));
            Assert.Equal(TelemetryBatchCommitState.Committed, completed.CommitState);
            Assert.Equal(originalObservedAt, completed.ObservedAt);
            Assert.Equal(factory.Clock.UtcNow, completed.EvaluatedAt);
            Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>()
                .GetAllAsync(CancellationToken.None));
            Assert.DoesNotContain(await factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>()
                .GetAllAsync(CancellationToken.None), audit => audit.Action.StartsWith("observability.alert_",
                    StringComparison.Ordinal));
        }
        finally { Directory.Delete(sampleRoot, recursive: true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Browser_batch_unknown_commit_retry_with_different_or_shorter_payload_returns_409_without_writes(
        bool shorterPayload)
    {
        var sampleRoot = NewTelemetryTestRoot();
        var writer = new FaultingAtomicDocumentWriter { FailAfterReplaceOnce = true };
        try
        {
            using var factory = new OperationsWebApplicationFactory("Staging", true,
                configureTestServices: services =>
                {
                    services.RemoveAll<JsonDocumentStore<TelemetrySample>>();
                    services.AddSingleton(new JsonDocumentStore<TelemetrySample>(
                        Path.Combine(sampleRoot, "samples.json"), atomicWriter: writer));
                });
            using var client = factory.CreateClient();
            var service = factory.Services.GetRequiredService<ObservabilityService>();
            await SaveTelemetrySloAsync(service, "conflict_api", "api.request", 0.5m);
            var originalBody = CreateTelemetryBatchBody(false, true);
            var conflictingBody = shorterPayload
                ? CreateTelemetryBatchBody(false)
                : CreateTelemetryBatchBody(true, true);
            using var firstRequest = CreateKeyedBrowserTelemetryRequest("conflict-batch", originalBody);

            using var first = await client.SendAsync(firstRequest);

            Assert.Equal(HttpStatusCode.ServiceUnavailable, first.StatusCode);
            await AssertStorageUnavailableAsync(first);
            var sampleStore = factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>();
            var before = await sampleStore.GetAllAsync(CancellationToken.None);
            var beforeJson = JsonSerializer.Serialize(before);
            var writesBeforeConflict = writer.WriteAttempts;
            using var conflictRequest = CreateKeyedBrowserTelemetryRequest("conflict-batch", conflictingBody);

            using var conflict = await client.SendAsync(conflictRequest);

            Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
            await AssertIdempotencyConflictAsync(conflict);
            Assert.Equal(beforeJson, JsonSerializer.Serialize(await sampleStore.GetAllAsync(CancellationToken.None)));
            Assert.Equal(writesBeforeConflict, writer.WriteAttempts);
            var pending = Assert.Single(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>()
                .GetAllAsync(CancellationToken.None));
            Assert.Equal(TelemetryBatchCommitState.Pending, pending.CommitState);
            Assert.Null(pending.EvaluatedAt);
            Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>()
                .GetAllAsync(CancellationToken.None));
        }
        finally { Directory.Delete(sampleRoot, recursive: true); }
    }

    [Fact]
    public async Task Browser_batch_recovery_validates_unknown_commit_without_duplicating_samples()
    {
        var sampleRoot = NewTelemetryTestRoot();
        var writer = new FaultingAtomicDocumentWriter { FailAfterReplaceOnce = true };
        try
        {
            using var factory = new OperationsWebApplicationFactory("Staging", true, useMutableClock: true,
                configureTestServices: services =>
                {
                    services.RemoveAll<JsonDocumentStore<TelemetrySample>>();
                    services.AddSingleton(new JsonDocumentStore<TelemetrySample>(
                        Path.Combine(sampleRoot, "samples.json"), atomicWriter: writer));
                });
            using var client = factory.CreateClient();
            var service = factory.Services.GetRequiredService<ObservabilityService>();
            await SaveTelemetrySloAsync(service, "recovery_api", "api.request", 0.5m);
            var body = CreateTelemetryBatchBody(false, false);
            var originalObservedAt = factory.Clock.UtcNow;
            await File.WriteAllTextAsync(Path.Combine(sampleRoot, "samples.json"), JsonSerializer.Serialize(
                new Dictionary<string, TelemetrySample>
                {
                    ["authoritative"] = new()
                    {
                        Id = "authoritative", Metric = "api.request", Value = 1, Success = false,
                        ServiceName = "api", ObservedAt = originalObservedAt
                    }
                }), CancellationToken.None);
            using var firstRequest = CreateKeyedBrowserTelemetryRequest("recovery-batch", body);

            using var first = await client.SendAsync(firstRequest);

            Assert.Equal(HttpStatusCode.ServiceUnavailable, first.StatusCode);
            await AssertStorageUnavailableAsync(first);
            var sampleStore = factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>();
            var committed = await sampleStore.GetAllAsync(CancellationToken.None);
            factory.Clock.UtcNow = originalObservedAt.AddHours(1);

            await service.RecoverPendingBatchesAsync(CancellationToken.None);

            var recovered = await sampleStore.GetAllAsync(CancellationToken.None);
            Assert.Equal(3, recovered.Count);
            Assert.Equal(committed.Select(sample => sample.Id).OrderBy(id => id),
                recovered.Select(sample => sample.Id).OrderBy(id => id));
            Assert.All(recovered, sample => Assert.Equal(originalObservedAt, sample.ObservedAt));
            Assert.Equal(1, writer.WriteAttempts);
            var completed = Assert.Single(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>()
                .GetAllAsync(CancellationToken.None));
            Assert.Equal(TelemetryBatchCommitState.Committed, completed.CommitState);
            Assert.NotNull(completed.EvaluatedAt);
            Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>()
                .GetAllAsync(CancellationToken.None));

            using var retryRequest = CreateKeyedBrowserTelemetryRequest("recovery-batch", body);
            using var retry = await client.SendAsync(retryRequest);

            Assert.Equal(HttpStatusCode.Accepted, retry.StatusCode);
            Assert.DoesNotContain(await factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>()
                .GetAllAsync(CancellationToken.None), audit => audit.Action.StartsWith("observability.alert_",
                    StringComparison.Ordinal));
        }
        finally { Directory.Delete(sampleRoot, recursive: true); }
    }

    [Fact]
    public async Task Browser_storage_permission_failure_returns_sanitized_503_not_403()
    {
        var sampleRoot = NewTelemetryTestRoot();
        var writer = new FaultingAtomicDocumentWriter { UnauthorizedOnce = true };
        try
        {
            using var factory = new OperationsWebApplicationFactory("Staging", true,
                configureTestServices: services =>
                {
                    services.RemoveAll<JsonDocumentStore<TelemetrySample>>();
                    services.AddSingleton(new JsonDocumentStore<TelemetrySample>(
                        Path.Combine(sampleRoot, "samples.json"), atomicWriter: writer));
                });
            using var client = factory.CreateClient();
            using var request = CreateBrowserTelemetryRequest("operations-tests-only",
                CreateTelemetryBatchBody(true));

            using var response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            await AssertStorageUnavailableAsync(response);
            var body = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain("sensitive", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(sampleRoot, body, StringComparison.OrdinalIgnoreCase);
            Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
                .GetAllAsync(CancellationToken.None));
        }
        finally { Directory.Delete(sampleRoot, recursive: true); }
    }

    [Fact]
    public async Task Genuine_operator_authorization_failure_remains_403()
    {
        using var factory = CreateFactory("Staging", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "Ops Viewer"));
        using var request = new HttpRequestMessage(HttpMethod.Post, "/ops/observability/samples")
        {
            Content = new StringContent(
                """{"metric":"api.request","value":1,"success":true,"serviceName":"browser"}""",
                Encoding.UTF8, "application/json")
        };
        request.Headers.Add("Idempotency-Key", "forbidden-sample");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private static async Task SaveTelemetrySloAsync(ObservabilityService service, string name, string metric,
        decimal target)
    {
        await service.SaveSloAsync(new SloUpsertRequest
        {
            Name = name,
            Metric = metric,
            Target = target,
            WindowDays = 30,
            MinimumSampleCount = 1
        }, "operator", null, null, CancellationToken.None);
    }

    private static string CreateTelemetryBatchBody(params bool[] successes) =>
        JsonSerializer.Serialize(new
        {
            serviceName = "browser",
            samples = successes.Select((success, index) => new
            {
                metric = "api.request",
                value = 1,
                success,
                traceId = $"trace-{index}"
            })
        });

    private static HttpRequestMessage CreateKeyedBrowserTelemetryRequest(string key, string body)
    {
        var request = CreateBrowserTelemetryRequest("operations-tests-only", body);
        request.Headers.Add("Idempotency-Key", key);
        return request;
    }

    private static async Task AssertStorageUnavailableAsync(HttpResponseMessage response)
    {
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var error = document.RootElement.GetProperty("error");
        Assert.Equal("STORAGE_UNAVAILABLE", error.GetProperty("code").GetString());
        Assert.True(error.GetProperty("retryable").GetBoolean());
        Assert.Equal("Operations storage is temporarily unavailable.", error.GetProperty("message").GetString());
    }

    private static async Task AssertIdempotencyConflictAsync(HttpResponseMessage response)
    {
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var error = document.RootElement.GetProperty("error");
        Assert.Equal("IDEMPOTENCY_CONFLICT", error.GetProperty("code").GetString());
        Assert.False(error.GetProperty("retryable").GetBoolean());
    }

    private static string NewTelemetryTestRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), $"regent-telemetry-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        return root;
    }

    private static void AssertNoTelemetryTempFiles(string root) =>
        Assert.Empty(Directory.GetFiles(root, "*.tmp", SearchOption.AllDirectories));

    private sealed class FaultingAtomicDocumentWriter : AtomicDocumentWriter
    {
        public int WriteAttempts { get; private set; }
        public int FailOnWriteNumber { get; set; }
        public int BlockOnWriteNumber { get; set; }
        public TaskCompletionSource WriteStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseWrite { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool CancelDuringWrite { get; set; }
        public bool IgnoreCancellationOnBlock { get; set; }
        public CancellationTokenSource? CancellationSource { get; set; }
        public bool FailAfterReplaceOnce { get; set; }
        public bool UnauthorizedOnce { get; set; }
        public bool FailAllWrites { get; set; }

        protected override async Task WriteTemporaryAsync(string path, string contents,
            CancellationToken cancellationToken)
        {
            WriteAttempts++;
            if (FailAllWrites || WriteAttempts == FailOnWriteNumber) throw new IOException("Simulated atomic write failure.");
            if (WriteAttempts == BlockOnWriteNumber)
            {
                WriteStarted.TrySetResult();
                if (IgnoreCancellationOnBlock) await ReleaseWrite.Task;
                else await ReleaseWrite.Task.WaitAsync(cancellationToken);
            }
            if (UnauthorizedOnce)
            {
                UnauthorizedOnce = false;
                throw new UnauthorizedAccessException("Sensitive storage detail.");
            }
            if (CancelDuringWrite)
            {
                await File.WriteAllTextAsync(path, contents[..(contents.Length / 2)], cancellationToken);
                CancellationSource!.Cancel();
                cancellationToken.ThrowIfCancellationRequested();
            }
            await base.WriteTemporaryAsync(path, contents, cancellationToken);
        }

        protected override async Task CommitReplacementAsync(string temporaryPath, string path,
            CancellationToken cancellationToken)
        {
            await base.CommitReplacementAsync(temporaryPath, path, cancellationToken);
            if (FailAfterReplaceOnce)
            {
                FailAfterReplaceOnce = false;
                throw new IOException("Simulated failure after atomic replacement.");
            }
        }
    }
}
