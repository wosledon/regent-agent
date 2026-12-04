using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using RegentAgent.Contracts.Operations;
using RegentAgent.Operations;
using RegentAgent.Storage;
using Xunit;

namespace RegentAgent.Operations.Tests;

public sealed partial class OperationsApiTests
{
    [Fact]
    public async Task Browser_batch_key_reuse_after_intent_prune_conflicts_without_new_pending_record()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true, useMutableClock: true);
        using var client = factory.CreateClient();
        var body = CreateTelemetryBatchBody(true);
        using var firstRequest = CreateKeyedBrowserTelemetryRequest("expired-completed-key", body);

        using var first = await client.SendAsync(firstRequest);

        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        var sampleStore = factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>();
        var before = JsonSerializer.Serialize(await sampleStore.GetAllAsync(CancellationToken.None));
        factory.Clock.UtcNow = factory.Clock.UtcNow.AddHours(25);
        using var retryRequest = CreateKeyedBrowserTelemetryRequest("expired-completed-key", body);

        using var retry = await client.SendAsync(retryRequest);

        Assert.Equal(HttpStatusCode.Conflict, retry.StatusCode);
        await AssertIdempotencyConflictAsync(retry);
        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>()
            .GetAllAsync(CancellationToken.None));
        Assert.Equal(before, JsonSerializer.Serialize(await sampleStore.GetAllAsync(CancellationToken.None)));

        await factory.Services.GetRequiredService<ObservabilityService>()
            .RecoverPendingBatchesAsync(CancellationToken.None);
        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>()
            .GetAllAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Record_sample_ignores_repeated_caller_ids_and_preserves_history()
    {
        using var factory = CreateFactory("Staging", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var firstBody = JsonSerializer.Serialize(new
        {
            id = "caller-controlled-id", metric = "api.request", value = 1, success = true, serviceName = "browser"
        });
        var secondBody = JsonSerializer.Serialize(new
        {
            id = "caller-controlled-id", metric = "api.request", value = 2, success = false, serviceName = "browser"
        });

        foreach (var body in new[] { firstBody, secondBody })
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/ops/observability/samples")
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
            request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }

        var stored = await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
            .GetAllAsync(CancellationToken.None);
        Assert.Equal(2, stored.Count);
        Assert.Equal(2, stored.Select(sample => sample.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.All(stored, sample => Assert.NotEqual("caller-controlled-id", sample.Id));
        Assert.Contains(stored, sample => sample.Value == 1 && sample.Success);
        Assert.Contains(stored, sample => sample.Value == 2 && !sample.Success);
    }

    [Theory]
    [InlineData("telemetry-samples.json")]
    [InlineData("telemetry-batches.json")]
    [InlineData("alerts.json")]
    public async Task Corrupt_telemetry_storage_returns_sanitized_503(string fileName)
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        using var client = factory.CreateClient();
        if (fileName == "alerts.json") await SaveTelemetrySloAsync(
            factory.Services.GetRequiredService<ObservabilityService>(), "corrupt_alert_api", "api.request", 0.5m);
        var path = Path.Combine(factory.DataPath, fileName);
        await File.WriteAllTextAsync(path, "{ corrupt storage", CancellationToken.None);
        using var request = CreateBrowserTelemetryRequest("operations-tests-only", CreateTelemetryBatchBody(true));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        await AssertStorageUnavailableAsync(response);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(path, body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("corrupt storage", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("JsonException", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Corrupt_json_document_is_wrapped_as_storage_unavailable()
    {
        var root = NewTelemetryTestRoot();
        try
        {
            var path = Path.Combine(root, "samples.json");
            await File.WriteAllTextAsync(path, "{ corrupt storage", CancellationToken.None);
            var store = new JsonDocumentStore<TelemetrySample>(path);

            var failure = await Assert.ThrowsAsync<JsonStorageException>(() =>
                store.GetAllAsync(CancellationToken.None));

            Assert.IsAssignableFrom<JsonException>(failure.InnerException);
            Assert.DoesNotContain(path, failure.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Startup_survives_corrupt_pending_batch_storage()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        await File.WriteAllTextAsync(Path.Combine(factory.DataPath, "telemetry-batches.json"),
            "{ corrupt storage", CancellationToken.None);

        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Startup_quarantines_irreconcilable_batch_and_recovers_valid_pending_batch()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        var now = DateTimeOffset.UtcNow;
        var sample = new TelemetrySample
        {
            Id = "valid-sample", Metric = "api.request", Value = 1, Success = true,
            ServiceName = "browser", ObservedAt = now
        };
        var valid = CreatePendingBatch("valid-batch", now, sample);
        var invalid = new TelemetryBatchRecord
        {
            Id = "invalid-batch", IdempotencyKey = "invalid-key", PayloadHash = "invalid",
            SampleIds = ["duplicate", "duplicate"], ObservedAt = now, CreatedAt = now,
            CommitState = TelemetryBatchCommitState.Pending
        };
        await File.WriteAllTextAsync(Path.Combine(factory.DataPath, "telemetry-batches.json"),
            JsonSerializer.Serialize(new Dictionary<string, TelemetryBatchRecord>
            {
                [invalid.Id] = invalid,
                [valid.Id] = valid
            }), CancellationToken.None);

        using var client = factory.CreateClient();
        using var ready = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        var batches = await factory.Services.GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>()
            .GetAllAsync(CancellationToken.None);
        var recovered = Assert.Single(batches, batch => batch.Id == valid.Id);
        Assert.Equal(TelemetryBatchCommitState.Committed, recovered.CommitState);
        Assert.NotNull(recovered.EvaluatedAt);
        var quarantined = Assert.Single(batches, batch => batch.Id == invalid.Id);
        Assert.NotNull(quarantined.QuarantinedAt);
        Assert.Equal("intent_conflict", quarantined.QuarantineReason);
        var recoveredSample = Assert.Single(await factory.Services
            .GetRequiredService<JsonDocumentStore<TelemetrySample>>().GetAllAsync(CancellationToken.None));
        Assert.Equal(sample.Id, recoveredSample.Id);
        Assert.True(recoveredSample.Untrusted);
    }

    [Fact]
    public async Task Startup_quarantine_removes_partial_intent_samples_before_later_evaluation()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true, useMutableClock: true);
        var now = factory.Clock.UtcNow;
        var first = new TelemetrySample
        {
            Id = "s1", Metric = "api.request", Value = 1, Success = false,
            ServiceName = "browser", ObservedAt = now
        };
        var second = new TelemetrySample
        {
            Id = "s2", Metric = "api.request", Value = 1, Success = true,
            ServiceName = "browser", ObservedAt = now
        };
        var unrelated = new TelemetrySample
        {
            Id = "unrelated", Metric = "api.request", Value = 1, Success = true,
            ServiceName = "browser", ObservedAt = now
        };
        var pending = CreatePendingBatch("partial-batch", now, first, second);
        await File.WriteAllTextAsync(Path.Combine(factory.DataPath, "telemetry-batches.json"),
            JsonSerializer.Serialize(new Dictionary<string, TelemetryBatchRecord> { [pending.Id] = pending }),
            CancellationToken.None);
        await File.WriteAllTextAsync(Path.Combine(factory.DataPath, "telemetry-samples.json"),
            JsonSerializer.Serialize(new Dictionary<string, TelemetrySample>
            {
                [first.Id] = first,
                [unrelated.Id] = unrelated
            }), CancellationToken.None);

        using var client = factory.CreateClient();
        using var ready = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        var quarantined = Assert.Single(await factory.Services
            .GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>().GetAllAsync(CancellationToken.None));
        Assert.NotNull(quarantined.QuarantinedAt);
        Assert.Equal("intent_conflict", quarantined.QuarantineReason);
        var remaining = await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
            .GetAllAsync(CancellationToken.None);
        Assert.Equal(unrelated.Id, Assert.Single(remaining).Id);
        var service = factory.Services.GetRequiredService<ObservabilityService>();
        await SaveTelemetrySloAsync(service, "partial_api", "api.request", 0.75m);
        var evaluation = Assert.Single((await service.GetEvaluationSnapshotAsync(new OpsListQuery(), "system",
            CancellationToken.None)).Items);
        Assert.Equal(1, evaluation.SampleCount);
        Assert.Equal("Healthy", evaluation.Status);
    }

    [Fact]
    public async Task Startup_quarantine_removes_mismatched_payload_sample_before_later_evaluation()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true, useMutableClock: true);
        var now = factory.Clock.UtcNow;
        var intended = new TelemetrySample
        {
            Id = "s1", Metric = "api.request", Value = 1, Success = true,
            ServiceName = "browser", ObservedAt = now
        };
        var mismatched = new TelemetrySample
        {
            Id = "s1", Metric = "api.request", Value = 1, Success = false,
            ServiceName = "browser", ObservedAt = now
        };
        var unrelated = new TelemetrySample
        {
            Id = "unrelated", Metric = "api.request", Value = 1, Success = true,
            ServiceName = "browser", ObservedAt = now
        };
        var pending = CreatePendingBatch("mismatched-batch", now, intended);
        await File.WriteAllTextAsync(Path.Combine(factory.DataPath, "telemetry-batches.json"),
            JsonSerializer.Serialize(new Dictionary<string, TelemetryBatchRecord> { [pending.Id] = pending }),
            CancellationToken.None);
        await File.WriteAllTextAsync(Path.Combine(factory.DataPath, "telemetry-samples.json"),
            JsonSerializer.Serialize(new Dictionary<string, TelemetrySample>
            {
                [mismatched.Id] = mismatched,
                [unrelated.Id] = unrelated
            }), CancellationToken.None);

        using var client = factory.CreateClient();
        using var ready = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        var quarantined = Assert.Single(await factory.Services
            .GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>().GetAllAsync(CancellationToken.None));
        Assert.NotNull(quarantined.QuarantinedAt);
        Assert.Equal("intent_conflict", quarantined.QuarantineReason);
        var remaining = await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
            .GetAllAsync(CancellationToken.None);
        Assert.Equal(unrelated.Id, Assert.Single(remaining).Id);
        var service = factory.Services.GetRequiredService<ObservabilityService>();
        await SaveTelemetrySloAsync(service, "mismatched_api", "api.request", 0.75m);
        var evaluation = Assert.Single((await service.GetEvaluationSnapshotAsync(new OpsListQuery(), "system",
            CancellationToken.None)).Items);
        Assert.Equal(1, evaluation.SampleCount);
        Assert.Equal("Healthy", evaluation.Status);
    }

    [Fact]
    public async Task Failed_quarantine_sample_cleanup_keeps_residual_rows_permanently_excluded()
    {
        var sampleRoot = NewTelemetryTestRoot();
        var writer = new FaultingAtomicDocumentWriter { FailAllWrites = true };
        try
        {
            using var factory = new OperationsWebApplicationFactory("Staging", true, useMutableClock: true,
                configureTestServices: services =>
                {
                    services.RemoveAll<JsonDocumentStore<TelemetrySample>>();
                    services.AddSingleton(new JsonDocumentStore<TelemetrySample>(
                        Path.Combine(sampleRoot, "telemetry-samples.json"), atomicWriter: writer));
                });
            var now = factory.Clock.UtcNow;
            var first = new TelemetrySample
            {
                Id = "s1", Metric = "api.request", Value = 1, Success = false,
                ServiceName = "browser", ObservedAt = now
            };
            var second = new TelemetrySample
            {
                Id = "s2", Metric = "api.request", Value = 1, Success = true,
                ServiceName = "browser", ObservedAt = now
            };
            var unrelated = new TelemetrySample
            {
                Id = "unrelated", Metric = "api.request", Value = 1, Success = true,
                ServiceName = "browser", ObservedAt = now
            };
            var pending = CreatePendingBatch("cleanup-failure-batch", now, first, second);
            await File.WriteAllTextAsync(Path.Combine(factory.DataPath, "telemetry-batches.json"),
                JsonSerializer.Serialize(new Dictionary<string, TelemetryBatchRecord> { [pending.Id] = pending }),
                CancellationToken.None);
            await File.WriteAllTextAsync(Path.Combine(sampleRoot, "telemetry-samples.json"),
                JsonSerializer.Serialize(new Dictionary<string, TelemetrySample>
                {
                    [first.Id] = first,
                    [unrelated.Id] = unrelated
                }), CancellationToken.None);

            using var client = factory.CreateClient();
            using var ready = await client.GetAsync("/health/ready");
            var service = factory.Services.GetRequiredService<ObservabilityService>();
            await SaveTelemetrySloAsync(service, "cleanup_failure_api", "api.request", 0.75m);

            Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
            Assert.NotNull(Assert.Single(await factory.Services
                .GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>().GetAllAsync(CancellationToken.None))
                .QuarantinedAt);
            Assert.Equal(2, (await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
                .GetAllAsync(CancellationToken.None)).Count);
            var evaluation = Assert.Single((await service.GetEvaluationSnapshotAsync(new OpsListQuery(), "system",
                CancellationToken.None)).Items);
            Assert.Equal(1, evaluation.SampleCount);
            Assert.Equal("Healthy", evaluation.Status);

            factory.Clock.UtcNow = now.AddHours(25);
            await service.RecoverPendingBatchesAsync(CancellationToken.None);

            Assert.Single(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>()
                .GetAllAsync(CancellationToken.None));
            evaluation = Assert.Single((await service.GetEvaluationSnapshotAsync(new OpsListQuery(), "system",
                CancellationToken.None)).Items);
            Assert.Equal(1, evaluation.SampleCount);
        }
        finally { Directory.Delete(sampleRoot, recursive: true); }
    }

    [Fact]
    public async Task Startup_quarantine_write_failure_is_logged_per_record_and_retried_later()
    {
        var batchRoot = NewTelemetryTestRoot();
        var writer = new FaultingAtomicDocumentWriter { FailAllWrites = true };
        var logs = new CollectingLoggerProvider();
        try
        {
            using var factory = new OperationsWebApplicationFactory("Staging", true, useMutableClock: true,
                configureTestServices: services =>
                {
                    services.RemoveAll<JsonDocumentStore<TelemetryBatchRecord>>();
                    services.AddSingleton(new JsonDocumentStore<TelemetryBatchRecord>(
                        Path.Combine(batchRoot, "telemetry-batches.json"), atomicWriter: writer));
                });
            var now = factory.Clock.UtcNow;
            var sample = new TelemetrySample
            {
                Id = "valid-sample", Metric = "api.request", Value = 1, Success = true,
                ServiceName = "browser", ObservedAt = now
            };
            var valid = CreatePendingBatch("valid-batch", now, sample);
            var invalid = new TelemetryBatchRecord
            {
                Id = "duplicate-batch", IdempotencyKey = "duplicate-key", PayloadHash = "invalid",
                SampleIds = ["duplicate", "duplicate"], ObservedAt = now, CreatedAt = now,
                CommitState = TelemetryBatchCommitState.Pending
            };
            await File.WriteAllTextAsync(Path.Combine(batchRoot, "telemetry-batches.json"),
                JsonSerializer.Serialize(new Dictionary<string, TelemetryBatchRecord>
                {
                    [invalid.Id] = invalid,
                    [valid.Id] = valid
                }), CancellationToken.None);
            using var restarted = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                services.AddSingleton<ILoggerProvider>(logs)));

            using var client = restarted.CreateClient();
            using var ready = await client.GetAsync("/health/ready");

            Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
            Assert.Contains(logs.Messages, message => message.Contains("duplicate-batch quarantine failed",
                StringComparison.Ordinal));
            var pending = await restarted.Services.GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>()
                .GetAllAsync(CancellationToken.None);
            Assert.Equal(2, pending.Count);
            Assert.All(pending, record => Assert.Null(record.QuarantinedAt));
            Assert.Equal(sample.Id, Assert.Single(await restarted.Services
                .GetRequiredService<JsonDocumentStore<TelemetrySample>>().GetAllAsync(CancellationToken.None)).Id);

            writer.FailAllWrites = false;
            await restarted.Services.GetRequiredService<ObservabilityService>()
                .RecoverPendingBatchesAsync(CancellationToken.None);

            var recovered = await restarted.Services.GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>()
                .GetAllAsync(CancellationToken.None);
            Assert.NotNull(Assert.Single(recovered, record => record.Id == invalid.Id).QuarantinedAt);
            Assert.NotNull(Assert.Single(recovered, record => record.Id == valid.Id).EvaluatedAt);
        }
        finally { Directory.Delete(batchRoot, recursive: true); }
    }

    [Fact]
    public async Task Startup_pending_browser_batch_completion_does_not_touch_alert_storage()
    {
        var alertRoot = NewTelemetryTestRoot();
        var writer = new FaultingAtomicDocumentWriter { FailAllWrites = true };
        try
        {
            using var factory = new OperationsWebApplicationFactory("Staging", true,
                configureTestServices: services =>
                {
                    services.RemoveAll<JsonDocumentStore<AlertRecord>>();
                    services.AddSingleton(new JsonDocumentStore<AlertRecord>(
                        Path.Combine(alertRoot, "alerts.json"), atomicWriter: writer));
                });
            var now = DateTimeOffset.UtcNow;
            var sample = new TelemetrySample
            {
                Id = "startup-sample", Metric = "api.request", Value = 1, Success = false,
                ServiceName = "browser", ObservedAt = now
            };
            var batch = CreatePendingBatch("startup-batch", now, sample);
            await File.WriteAllTextAsync(Path.Combine(factory.DataPath, "telemetry-batches.json"),
                JsonSerializer.Serialize(new Dictionary<string, TelemetryBatchRecord> { [batch.Id] = batch }),
                CancellationToken.None);
            await File.WriteAllTextAsync(Path.Combine(factory.DataPath, "telemetry-samples.json"),
                JsonSerializer.Serialize(new Dictionary<string, TelemetrySample>
                {
                    ["authoritative"] = new()
                    {
                        Id = "authoritative", Metric = "api.request", Value = 1, Success = false,
                        ServiceName = "api", ObservedAt = now
                    }
                }), CancellationToken.None);
            await File.WriteAllTextAsync(Path.Combine(factory.DataPath, "slos.json"),
                JsonSerializer.Serialize(new Dictionary<string, SloDefinition>
                {
                    ["startup_api"] = new()
                    {
                        Name = "startup_api", Metric = "api.request", Target = 0.5m,
                        WindowDays = 30, MinimumSampleCount = 1, Dimension = "Global", Version = 1
                    }
                }), CancellationToken.None);

            using var client = factory.CreateClient();
            using var ready = await client.GetAsync("/health/ready");

            Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
            Assert.Equal(0, writer.WriteAttempts);
            var completed = Assert.Single(await factory.Services
                .GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>().GetAllAsync(CancellationToken.None));
            Assert.Equal(TelemetryBatchCommitState.Committed, completed.CommitState);
            Assert.NotNull(completed.EvaluatedAt);
            Assert.Equal(2, (await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
                .GetAllAsync(CancellationToken.None)).Count);
            Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>()
                .GetAllAsync(CancellationToken.None));
        }
        finally { Directory.Delete(alertRoot, recursive: true); }
    }

    [Fact]
    public async Task Sample_retention_keeps_only_the_documented_thirty_day_window()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true, useMutableClock: true);
        var service = factory.Services.GetRequiredService<ObservabilityService>();
        var start = factory.Clock.UtcNow;

        for (var day = 0; day < 40; day++)
        {
            factory.Clock.UtcNow = start.AddDays(day);
            await service.RecordSampleAsync(new TelemetrySample
            {
                Metric = $"retention.{day}", Value = day, Success = true, ServiceName = "browser"
            }, CancellationToken.None);
        }

        var stored = await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
            .GetAllAsync(CancellationToken.None);
        Assert.Equal(30, stored.Count);
        Assert.DoesNotContain(stored, sample => sample.Metric == "retention.0");
        Assert.DoesNotContain(stored, sample => sample.Metric == "retention.9");
        Assert.Contains(stored, sample => sample.Metric == "retention.10");
        Assert.Contains(stored, sample => sample.Metric == "retention.39");
    }

    [Fact]
    public async Task Sample_retention_quarantines_old_pending_intents_and_deletes_expired_samples()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true, useMutableClock: true);
        var service = factory.Services.GetRequiredService<ObservabilityService>();
        var sampleStore = factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>();
        var observedAt = factory.Clock.UtcNow;
        var protectedSample = new TelemetrySample
        {
            Id = "protected-sample", Metric = "api.request", Value = 1, Success = true,
            ServiceName = "browser", ObservedAt = observedAt
        };
        await sampleStore.PutAllAsync(new Dictionary<string, TelemetrySample>
        {
            [protectedSample.Id] = protectedSample,
            ["expired-sample"] = new()
            {
                Id = "expired-sample", Metric = "api.request", Value = 1, Success = true,
                ServiceName = "browser", ObservedAt = observedAt
            }
        }, CancellationToken.None);
        await factory.Services.GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>()
            .PutAsync("pending-batch", CreatePendingBatch("pending-batch", observedAt, protectedSample),
                CancellationToken.None);
        factory.Clock.UtcNow = observedAt.AddDays(31);

        await service.RecordSampleAsync(new TelemetrySample
        {
            Metric = "fresh.sample", Value = 1, Success = true, ServiceName = "browser"
        }, CancellationToken.None);

        var stored = await sampleStore.GetAllAsync(CancellationToken.None);
        Assert.DoesNotContain(stored, sample => sample.Id == protectedSample.Id);
        Assert.Contains(stored, sample => sample.Metric == "fresh.sample");
        Assert.DoesNotContain(stored, sample => sample.Id == "expired-sample");
        var batch = Assert.Single(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>()
            .GetAllAsync(CancellationToken.None));
        Assert.NotNull(batch.QuarantinedAt);
        Assert.Equal("retention_expired", batch.QuarantineReason);
    }

    [Fact]
    public async Task Sample_retention_prune_is_atomic_on_storage_failure()
    {
        var sampleRoot = NewTelemetryTestRoot();
        var writer = new FaultingAtomicDocumentWriter();
        try
        {
            using var factory = new OperationsWebApplicationFactory("Staging", true, useMutableClock: true,
                configureTestServices: services =>
                {
                    services.RemoveAll<JsonDocumentStore<TelemetrySample>>();
                    services.AddSingleton(new JsonDocumentStore<TelemetrySample>(
                        Path.Combine(sampleRoot, "samples.json"), atomicWriter: writer));
                });
            var sampleStore = factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>();
            var observedAt = factory.Clock.UtcNow;
            await sampleStore.PutAsync("expired", new TelemetrySample
            {
                Id = "expired", Metric = "api.request", Value = 1, Success = true,
                ServiceName = "browser", ObservedAt = observedAt
            }, CancellationToken.None);
            writer.FailOnWriteNumber = writer.WriteAttempts + 1;
            factory.Clock.UtcNow = observedAt.AddDays(31);

            await Assert.ThrowsAsync<JsonStorageException>(() => factory.Services
                .GetRequiredService<ObservabilityService>().RecordSampleAsync(new TelemetrySample
                {
                    Metric = "fresh.sample", Value = 1, Success = true, ServiceName = "browser"
                }, CancellationToken.None));

            var stored = await sampleStore.GetAllAsync(CancellationToken.None);
            Assert.Equal("expired", Assert.Single(stored).Id);
            Assert.Equal(2, writer.WriteAttempts);
            AssertNoTelemetryTempFiles(sampleRoot);
        }
        finally { Directory.Delete(sampleRoot, recursive: true); }
    }

    [Fact]
    public async Task Browser_batch_response_loss_retry_uses_stable_caller_key_without_duplicate_evaluation()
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
            await SaveTelemetrySloAsync(service, "response_loss_api", "api.request", 0.5m);
            await File.WriteAllTextAsync(Path.Combine(sampleRoot, "samples.json"), JsonSerializer.Serialize(
                new Dictionary<string, TelemetrySample>
                {
                    ["authoritative"] = new()
                    {
                        Id = "authoritative", Metric = "api.request", Value = 1, Success = false,
                        ServiceName = "api", ObservedAt = DateTimeOffset.UtcNow
                    }
                }), CancellationToken.None);
            const string key = "123e4567-e89b-42d3-a456-426614174000";
            var body = CreateTelemetryBatchBody(false);
            using var firstRequest = CreateKeyedBrowserTelemetryRequest(key, body);

            using var first = await client.SendAsync(firstRequest);

            Assert.Equal(HttpStatusCode.ServiceUnavailable, first.StatusCode);
            await AssertStorageUnavailableAsync(first);
            using var retryRequest = CreateKeyedBrowserTelemetryRequest(key, body);

            using var retry = await client.SendAsync(retryRequest);

            Assert.Equal(HttpStatusCode.Accepted, retry.StatusCode);
            Assert.Equal(2, (await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
                .GetAllAsync(CancellationToken.None)).Count);
            Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>()
                .GetAllAsync(CancellationToken.None));
            Assert.DoesNotContain(await factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>()
                .GetAllAsync(CancellationToken.None), audit => audit.Action.StartsWith("observability.alert_",
                    StringComparison.Ordinal));
            var completed = Assert.Single(await factory.Services
                .GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>().GetAllAsync(CancellationToken.None));
            Assert.NotNull(completed.EvaluatedAt);
        }
        finally { Directory.Delete(sampleRoot, recursive: true); }
    }

    [Fact]
    public async Task Startup_quarantines_payloadless_pending_intent_without_matching_samples()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        var now = DateTimeOffset.UtcNow;
        var pending = new TelemetryBatchRecord
        {
            Id = "payloadless-batch",
            IdempotencyKey = "payloadless-key",
            PayloadHash = "unavailable",
            SampleIds = ["missing-sample"],
            Samples = null,
            ObservedAt = now,
            CreatedAt = now,
            CommitState = TelemetryBatchCommitState.Pending
        };
        await File.WriteAllTextAsync(Path.Combine(factory.DataPath, "telemetry-batches.json"),
            JsonSerializer.Serialize(new Dictionary<string, TelemetryBatchRecord> { [pending.Id] = pending }),
            CancellationToken.None);

        using var client = factory.CreateClient();
        using var ready = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        var quarantined = Assert.Single(await factory.Services
            .GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>().GetAllAsync(CancellationToken.None));
        Assert.NotNull(quarantined.QuarantinedAt);
        Assert.Equal("payload_unavailable", quarantined.QuarantineReason);
        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
            .GetAllAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Startup_recovery_does_not_materialize_samples_older_than_retention()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true);
        var expiredAt = DateTimeOffset.UtcNow.AddDays(-31);
        var sample = new TelemetrySample
        {
            Id = "expired-recovery-sample",
            Metric = "api.request",
            Value = 1,
            Success = true,
            ServiceName = "browser",
            ObservedAt = expiredAt
        };
        var pending = CreatePendingBatch("expired-recovery-batch", expiredAt, sample);
        await File.WriteAllTextAsync(Path.Combine(factory.DataPath, "telemetry-batches.json"),
            JsonSerializer.Serialize(new Dictionary<string, TelemetryBatchRecord> { [pending.Id] = pending }),
            CancellationToken.None);

        using var client = factory.CreateClient();
        using var ready = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
            .GetAllAsync(CancellationToken.None));
        var quarantined = Assert.Single(await factory.Services
            .GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>().GetAllAsync(CancellationToken.None));
        Assert.NotNull(quarantined.QuarantinedAt);
        Assert.Equal("retention_expired", quarantined.QuarantineReason);
    }

    [Fact]
    public async Task Retry_of_expired_pending_intent_returns_accepted_without_recreating_samples()
    {
        var sampleRoot = NewTelemetryTestRoot();
        var writer = new FaultingAtomicDocumentWriter { FailAllWrites = true };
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
            await SaveTelemetrySloAsync(service, "expired_retry_api", "api.request", 0.5m);
            var body = CreateTelemetryBatchBody(false);
            using var firstRequest = CreateKeyedBrowserTelemetryRequest("expired-retry-batch", body);

            using var first = await client.SendAsync(firstRequest);

            Assert.Equal(HttpStatusCode.ServiceUnavailable, first.StatusCode);
            writer.FailAllWrites = false;
            factory.Clock.UtcNow = factory.Clock.UtcNow.AddDays(31);
            using var retryRequest = CreateKeyedBrowserTelemetryRequest("expired-retry-batch", body);

            using var retry = await client.SendAsync(retryRequest);

            Assert.Equal(HttpStatusCode.Accepted, retry.StatusCode);
            Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
                .GetAllAsync(CancellationToken.None));
            var quarantined = Assert.Single(await factory.Services
                .GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>().GetAllAsync(CancellationToken.None));
            Assert.NotNull(quarantined.QuarantinedAt);
            Assert.Equal("retention_expired", quarantined.QuarantineReason);
        }
        finally { Directory.Delete(sampleRoot, recursive: true); }
    }

    [Fact]
    public async Task Thirty_day_completion_outage_is_bounded_and_terminal_records_are_pruned()
    {
        var batchRoot = NewTelemetryTestRoot();
        var writer = new FaultingAtomicDocumentWriter { FailAllWrites = true };
        try
        {
            using var factory = new OperationsWebApplicationFactory("Staging", true, useMutableClock: true,
                configureTestServices: services =>
                {
                    services.RemoveAll<JsonDocumentStore<TelemetryBatchRecord>>();
                    services.AddSingleton(new JsonDocumentStore<TelemetryBatchRecord>(
                        Path.Combine(batchRoot, "telemetry-batches.json"), atomicWriter: writer));
                });
            var now = factory.Clock.UtcNow;
            var records = new Dictionary<string, TelemetryBatchRecord>(StringComparer.Ordinal);
            var outageSamples = new List<TelemetrySample>();
            for (var index = 0; index < 3; index++)
            {
                var sample = new TelemetrySample
                {
                    Id = $"outage-sample-{index}", Metric = "api.request", Value = 1, Success = false,
                    ServiceName = "browser", ObservedAt = now
                };
                outageSamples.Add(sample);
                records[$"outage-{index}"] = CreatePendingBatch($"outage-{index}", now, sample);
            }
            await File.WriteAllTextAsync(Path.Combine(batchRoot, "telemetry-batches.json"),
                JsonSerializer.Serialize(records), CancellationToken.None);
            await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
                .PutAllAsync(outageSamples.ToDictionary(sample => sample.Id, StringComparer.Ordinal),
                    CancellationToken.None);
            var service = CreateTelemetryService(factory, new TelemetryQueueOptions
            {
                PendingBatchLimit = 3,
                PendingSampleLimit = 3,
                PendingPayloadByteLimit = 1024 * 1024,
                PendingAgeLimit = TimeSpan.FromHours(24),
                TerminalRetention = TimeSpan.FromHours(24)
            });

            var backpressure = await Assert.ThrowsAsync<OpsRequestException>(() => service.RecordBrowserBatchAsync(
                new BrowserTelemetryBatch("browser",
                [
                    new BrowserTelemetrySample
                    {
                        Metric = "api.request", Value = 1, Success = false, ServiceName = "browser"
                    }
                ]), null, "outage-overflow", CancellationToken.None));
            Assert.Equal(StatusCodes.Status503ServiceUnavailable, backpressure.StatusCode);
            Assert.Equal(OpsErrorCodes.TelemetryBackpressure, backpressure.Code);
            Assert.True(backpressure.Retryable);
            Assert.Equal(3, (await factory.Services.GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>()
                .GetAllAsync(CancellationToken.None)).Count);
            Assert.Equal(3, (await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
                .GetAllAsync(CancellationToken.None)).Count);

            writer.FailAllWrites = false;
            factory.Clock.UtcNow = factory.Clock.UtcNow.AddDays(31);
            await service.RecoverPendingBatchesAsync(CancellationToken.None);

            var quarantined = await factory.Services.GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>()
                .GetAllAsync(CancellationToken.None);
            Assert.Equal(3, quarantined.Count);
            Assert.All(quarantined, record =>
            {
                Assert.NotNull(record.QuarantinedAt);
                Assert.Equal("retention_expired", record.QuarantineReason);
            });
            Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
                .GetAllAsync(CancellationToken.None));

            factory.Clock.UtcNow = factory.Clock.UtcNow.AddHours(25);
            await service.RecoverPendingBatchesAsync(CancellationToken.None);
            Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>()
                .GetAllAsync(CancellationToken.None));
        }
        finally { Directory.Delete(batchRoot, recursive: true); }
    }

    [Fact]
    public async Task Pending_sample_limit_returns_backpressure_without_creating_an_intent()
    {
        var sampleRoot = NewTelemetryTestRoot();
        var writer = new FaultingAtomicDocumentWriter { FailAllWrites = true };
        try
        {
            using var factory = new OperationsWebApplicationFactory("Staging", true, useMutableClock: true,
                configureTestServices: services =>
                {
                    services.RemoveAll<JsonDocumentStore<TelemetrySample>>();
                    services.AddSingleton(new JsonDocumentStore<TelemetrySample>(
                        Path.Combine(sampleRoot, "samples.json"), atomicWriter: writer));
                });
            var service = CreateTelemetryService(factory, new TelemetryQueueOptions
            {
                PendingBatchLimit = 10,
                PendingSampleLimit = 2,
                PendingPayloadByteLimit = 1024 * 1024
            });
            var batches = factory.Services.GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>();
            var now = factory.Clock.UtcNow;
            var existing = CreatePendingBatch("existing", now,
                new TelemetrySample
                {
                    Id = "one", Metric = "api.request", Value = 1, Success = true,
                    ServiceName = "browser", ObservedAt = now
                },
                new TelemetrySample
                {
                    Id = "two", Metric = "api.request", Value = 1, Success = true,
                    ServiceName = "browser", ObservedAt = now
                });
            await batches.PutAsync("existing", existing, CancellationToken.None);

            var failure = await Assert.ThrowsAsync<OpsRequestException>(() => service.RecordBrowserBatchAsync(
                new BrowserTelemetryBatch("browser",
                [
                    new BrowserTelemetrySample { Metric = "api.request", Value = 1, Success = true }
                ]), null, "sample-limit-key", CancellationToken.None));

            Assert.Equal(StatusCodes.Status503ServiceUnavailable, failure.StatusCode);
            Assert.Equal(OpsErrorCodes.TelemetryBackpressure, failure.Code);
            Assert.True(failure.Retryable);
            Assert.Equal("existing", Assert.Single(await batches.GetAllAsync(CancellationToken.None)).Id);
            Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
                .GetAllAsync(CancellationToken.None));
        }
        finally { Directory.Delete(sampleRoot, recursive: true); }
    }

    [Fact]
    public async Task Pending_byte_limit_accounts_for_server_assigned_identity_and_timestamp()
    {
        var sampleRoot = NewTelemetryTestRoot();
        var writer = new FaultingAtomicDocumentWriter { FailAllWrites = true };
        try
        {
            using var factory = new OperationsWebApplicationFactory("Staging", true, useMutableClock: true,
                configureTestServices: services =>
                {
                    services.RemoveAll<JsonDocumentStore<TelemetrySample>>();
                    services.AddSingleton(new JsonDocumentStore<TelemetrySample>(
                        Path.Combine(sampleRoot, "samples.json"), atomicWriter: writer));
                });
            var now = factory.Clock.UtcNow;
            var existingSample = new TelemetrySample
            {
                Id = "existing-sample",
                Metric = "api.request",
                Value = 1,
                Success = true,
                ServiceName = "browser",
                ObservedAt = now
            };
            const string key = "byte-limit-key";
            var batchId = $"telemetry:{TelemetryHash(key)}";
            var incomingSample = new TelemetrySample
            {
                Id = TelemetryHash($"{batchId}:0"),
                Metric = "api.request",
                Value = 1,
                Success = true,
                ServiceName = "browser",
                ObservedAt = now,
                Untrusted = true
            };
            var existingBytes = JsonSerializer.SerializeToUtf8Bytes(new[] { existingSample }).Length;
            var incomingBytes = JsonSerializer.SerializeToUtf8Bytes(new[] { incomingSample }).Length;
            var service = CreateTelemetryService(factory, new TelemetryQueueOptions
            {
                PendingBatchLimit = 10,
                PendingSampleLimit = 10,
                PendingPayloadByteLimit = existingBytes + incomingBytes - 1
            });
            var batches = factory.Services.GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>();
            await batches.PutAsync("existing", CreatePendingBatch("existing", now, existingSample),
                CancellationToken.None);

            var failure = await Assert.ThrowsAsync<OpsRequestException>(() => service.RecordBrowserBatchAsync(
                new BrowserTelemetryBatch("browser",
                [
                    new BrowserTelemetrySample { Metric = "api.request", Value = 1, Success = true }
                ]), null, key, CancellationToken.None));

            Assert.Equal(StatusCodes.Status503ServiceUnavailable, failure.StatusCode);
            Assert.Equal(OpsErrorCodes.TelemetryBackpressure, failure.Code);
            Assert.Equal("existing", Assert.Single(await batches.GetAllAsync(CancellationToken.None)).Id);
            Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
                .GetAllAsync(CancellationToken.None));
        }
        finally { Directory.Delete(sampleRoot, recursive: true); }
    }

    [Fact]
    public async Task Pending_age_limit_quarantines_old_intents_and_prunes_terminal_records()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true, useMutableClock: true);
        var now = factory.Clock.UtcNow;
        var service = CreateTelemetryService(factory, new TelemetryQueueOptions
        {
            PendingBatchLimit = 10,
            PendingSampleLimit = 10,
            PendingPayloadByteLimit = 1024 * 1024,
            PendingAgeLimit = TimeSpan.FromHours(1),
            TerminalRetention = TimeSpan.FromHours(1)
        });
        var batches = factory.Services.GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>();
        var expiredAt = now.AddHours(-2);
        await batches.PutAllAsync(new Dictionary<string, TelemetryBatchRecord>
        {
            ["old-pending"] = CreatePendingBatch("old-pending", expiredAt, new TelemetrySample
            {
                Id = "old-sample", Metric = "api.request", Value = 1, Success = true,
                ServiceName = "browser", ObservedAt = expiredAt
            }),
            ["completed"] = new()
            {
                Id = "completed", CreatedAt = expiredAt, ObservedAt = expiredAt,
                CommitState = TelemetryBatchCommitState.Committed, EvaluatedAt = expiredAt
            },
            ["quarantined"] = new()
            {
                Id = "quarantined", CreatedAt = expiredAt, ObservedAt = expiredAt,
                QuarantinedAt = expiredAt, QuarantineReason = "payload_unavailable"
            }
        }, CancellationToken.None);

        await service.RecordBrowserBatchAsync(new BrowserTelemetryBatch("browser",
            [
                new BrowserTelemetrySample { Metric = "api.request", Value = 1, Success = true }
            ]), null, "fresh-after-age-limit", CancellationToken.None);

        var stored = await batches.GetAllAsync(CancellationToken.None);
        var old = Assert.Single(stored, record => record.Id == "old-pending");
        Assert.NotNull(old.QuarantinedAt);
        Assert.Equal("retention_expired", old.QuarantineReason);
        Assert.NotNull(Assert.Single(stored, record => record.Id != "old-pending").EvaluatedAt);
        Assert.DoesNotContain(stored, record => record.Id is "completed" or "quarantined");
        var sample = Assert.Single(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
            .GetAllAsync(CancellationToken.None));
        Assert.NotEqual("old-sample", sample.Id);
    }

    [Fact]
    public async Task Successful_intake_recovers_batches_stranded_by_startup_storage_failure()
    {
        var batchRoot = NewTelemetryTestRoot();
        var writer = new FaultingAtomicDocumentWriter { FailAllWrites = true };
        try
        {
            using var factory = new OperationsWebApplicationFactory("Staging", true, useMutableClock: true,
                configureTestServices: services =>
                {
                    services.RemoveAll<JsonDocumentStore<TelemetryBatchRecord>>();
                    services.AddSingleton(new JsonDocumentStore<TelemetryBatchRecord>(
                        Path.Combine(batchRoot, "telemetry-batches.json"), atomicWriter: writer));
                });
            var now = factory.Clock.UtcNow;
            var strandedSample = new TelemetrySample
            {
                Id = "startup-stranded-sample", Metric = "api.request", Value = 1, Success = true,
                ServiceName = "browser", ObservedAt = now, Untrusted = true
            };
            var stranded = CreatePendingBatch("startup-stranded-batch", now, strandedSample);
            await File.WriteAllTextAsync(Path.Combine(batchRoot, "telemetry-batches.json"),
                JsonSerializer.Serialize(new Dictionary<string, TelemetryBatchRecord> { [stranded.Id] = stranded }),
                CancellationToken.None);

            using var client = factory.CreateClient();
            using var ready = await client.GetAsync("/health/ready");
            Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
            writer.FailAllWrites = false;
            using var request = CreateKeyedBrowserTelemetryRequest("after-startup-recovery",
                CreateTelemetryBatchBody(true));

            using var response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            var batches = await factory.Services.GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>()
                .GetAllAsync(CancellationToken.None);
            Assert.Equal(2, batches.Count);
            Assert.All(batches, batch => Assert.NotNull(batch.EvaluatedAt));
            var samples = await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
                .GetAllAsync(CancellationToken.None);
            Assert.Equal(2, samples.Count);
            Assert.All(samples, sample => Assert.True(sample.Untrusted));
            Assert.Contains(samples, sample => sample.Id == strandedSample.Id);
        }
        finally { Directory.Delete(batchRoot, recursive: true); }
    }

    [Fact]
    public async Task Failed_committed_marker_keeps_residual_samples_excluded_until_batch_resolution()
    {
        var batchRoot = NewTelemetryTestRoot();
        var writer = new FaultingAtomicDocumentWriter();
        try
        {
            using var factory = new OperationsWebApplicationFactory("Staging", true, useMutableClock: true,
                configureTestServices: services =>
                {
                    services.RemoveAll<JsonDocumentStore<TelemetryBatchRecord>>();
                    services.AddSingleton(new JsonDocumentStore<TelemetryBatchRecord>(
                        Path.Combine(batchRoot, "telemetry-batches.json"), atomicWriter: writer));
                });
            using var client = factory.CreateClient();
            var service = factory.Services.GetRequiredService<ObservabilityService>();
            await SaveTelemetrySloAsync(service, "failed_marker_api", "api.request", 0.5m);
            writer.FailOnWriteNumber = 2;
            using var request = CreateKeyedBrowserTelemetryRequest("failed-marker-batch",
                CreateTelemetryBatchBody(false));

            using var response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            await AssertStorageUnavailableAsync(response);
            var pending = Assert.Single(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>()
                .GetAllAsync(CancellationToken.None));
            Assert.Equal(TelemetryBatchCommitState.Pending, pending.CommitState);
            Assert.Null(pending.EvaluatedAt);
            var sampleStore = factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>();
            var residual = Assert.Single(await sampleStore.GetAllAsync(CancellationToken.None));
            Assert.True(residual.Untrusted);

            // A legacy or externally repaired row may lack the trust marker; the unresolved intent must still fail closed.
            residual.Untrusted = false;
            await sampleStore.PutAsync(residual.Id, residual, CancellationToken.None);
            var evaluation = Assert.Single((await service.GetEvaluationSnapshotAsync(new OpsListQuery(), "system",
                CancellationToken.None)).Items);
            Assert.Equal(0, evaluation.SampleCount);
            Assert.Equal("Unknown", evaluation.Status);

            writer.FailOnWriteNumber = 0;
            await service.RecoverPendingBatchesAsync(CancellationToken.None);

            var completed = Assert.Single(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>()
                .GetAllAsync(CancellationToken.None));
            Assert.Equal(TelemetryBatchCommitState.Committed, completed.CommitState);
            Assert.NotNull(completed.EvaluatedAt);
            Assert.True(Assert.Single(await sampleStore.GetAllAsync(CancellationToken.None)).Untrusted);
        }
        finally { Directory.Delete(batchRoot, recursive: true); }
    }

    [Fact]
    public async Task Failed_quarantine_keeps_partial_intent_samples_excluded_from_evaluation()
    {
        var batchRoot = NewTelemetryTestRoot();
        var writer = new FaultingAtomicDocumentWriter { FailAllWrites = true };
        try
        {
            using var factory = new OperationsWebApplicationFactory("Staging", true, useMutableClock: true,
                configureTestServices: services =>
                {
                    services.RemoveAll<JsonDocumentStore<TelemetryBatchRecord>>();
                    services.AddSingleton(new JsonDocumentStore<TelemetryBatchRecord>(
                        Path.Combine(batchRoot, "telemetry-batches.json"), atomicWriter: writer));
                });
            using var client = factory.CreateClient();
            var service = factory.Services.GetRequiredService<ObservabilityService>();
            var now = factory.Clock.UtcNow;
            var intended = new TelemetrySample
            {
                Id = "partial-owned", Metric = "api.request", Value = 1, Success = false,
                ServiceName = "browser", ObservedAt = now
            };
            var missing = new TelemetrySample
            {
                Id = "partial-missing", Metric = "api.request", Value = 1, Success = true,
                ServiceName = "browser", ObservedAt = now
            };
            var pending = CreatePendingBatch("partial-failed-quarantine", now, intended, missing);
            await File.WriteAllTextAsync(Path.Combine(batchRoot, "telemetry-batches.json"),
                JsonSerializer.Serialize(new Dictionary<string, TelemetryBatchRecord> { [pending.Id] = pending }),
                CancellationToken.None);
            var mismatched = new TelemetrySample
            {
                Id = intended.Id, Metric = intended.Metric, Value = intended.Value, Success = true,
                ServiceName = intended.ServiceName, ObservedAt = now, Untrusted = false
            };
            var sampleStore = factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>();
            await sampleStore.PutAsync(mismatched.Id, mismatched, CancellationToken.None);

            await service.RecoverPendingBatchesAsync(CancellationToken.None);

            var unresolved = Assert.Single(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>()
                .GetAllAsync(CancellationToken.None));
            Assert.Null(unresolved.QuarantinedAt);
            Assert.Null(unresolved.EvaluatedAt);
            Assert.Single(await sampleStore.GetAllAsync(CancellationToken.None));
            await SaveTelemetrySloAsync(service, "failed_quarantine_api", "api.request", 0.75m);
            var evaluation = Assert.Single((await service.GetEvaluationSnapshotAsync(new OpsListQuery(), "system",
                CancellationToken.None)).Items);
            Assert.Equal(0, evaluation.SampleCount);
            Assert.Equal("Unknown", evaluation.Status);
        }
        finally { Directory.Delete(batchRoot, recursive: true); }
    }

    [Fact]
    public async Task Evaluation_snapshot_waits_for_quarantine_between_batch_and_sample_reads()
    {
        var batchRoot = NewTelemetryTestRoot();
        var writer = new FaultingAtomicDocumentWriter();
        try
        {
            using var factory = new OperationsWebApplicationFactory("Staging", true, useMutableClock: true,
                configureTestServices: services =>
                {
                    services.RemoveAll<JsonDocumentStore<TelemetryBatchRecord>>();
                    services.AddSingleton(new JsonDocumentStore<TelemetryBatchRecord>(
                        Path.Combine(batchRoot, "telemetry-batches.json"), atomicWriter: writer));
                });
            using var client = factory.CreateClient();
            var service = factory.Services.GetRequiredService<ObservabilityService>();
            await SaveTelemetrySloAsync(service, "quarantine_race_api", "api.request", 0.75m);
            var now = factory.Clock.UtcNow;
            var intended = new TelemetrySample
            {
                Id = "race-owned", Metric = "api.request", Value = 1, Success = false,
                ServiceName = "browser", ObservedAt = now
            };
            var missing = new TelemetrySample
            {
                Id = "race-missing", Metric = "api.request", Value = 1, Success = true,
                ServiceName = "browser", ObservedAt = now
            };
            var pending = CreatePendingBatch("quarantine-race", now, intended, missing);
            await File.WriteAllTextAsync(Path.Combine(batchRoot, "telemetry-batches.json"),
                JsonSerializer.Serialize(new Dictionary<string, TelemetryBatchRecord> { [pending.Id] = pending }),
                CancellationToken.None);
            var mismatched = new TelemetrySample
            {
                Id = intended.Id, Metric = intended.Metric, Value = intended.Value, Success = true,
                ServiceName = intended.ServiceName, ObservedAt = now, Untrusted = false
            };
            await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
                .PutAsync(mismatched.Id, mismatched, CancellationToken.None);
            writer.BlockOnWriteNumber = writer.WriteAttempts + 1;
            var recovery = service.RecoverPendingBatchesAsync(CancellationToken.None);
            await writer.WriteStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

            var snapshotReadClock = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            factory.Clock.OnGetUtcNow = () => snapshotReadClock.TrySetResult();
            var snapshot = service.GetEvaluationSnapshotAsync(new OpsListQuery(), "system", CancellationToken.None);
            var readBeforeQuarantine = await Task.WhenAny(snapshotReadClock.Task, Task.Delay(500))
                == snapshotReadClock.Task;
            writer.ReleaseWrite.TrySetResult();
            await recovery;
            var result = await snapshot;

            Assert.False(readBeforeQuarantine);
            Assert.Equal(0, Assert.Single(result.Items).SampleCount);
            Assert.NotNull(Assert.Single(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>()
                .GetAllAsync(CancellationToken.None)).QuarantinedAt);
        }
        finally { Directory.Delete(batchRoot, recursive: true); }
    }

    [Fact]
    public async Task Startup_survives_batch_identity_mismatch_and_evaluation_fails_closed()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true, useMutableClock: true);
        var now = factory.Clock.UtcNow;
        var sample = new TelemetrySample
        {
            Id = "mismatch-sample", Metric = "api.request", Value = 1, Success = true,
            ServiceName = "api", ObservedAt = now
        };
        var batch = CreatePendingBatch("document-id", now, sample);
        await File.WriteAllTextAsync(Path.Combine(factory.DataPath, "telemetry-batches.json"),
            JsonSerializer.Serialize(new Dictionary<string, TelemetryBatchRecord> { ["storage-key"] = batch }),
            CancellationToken.None);
        await File.WriteAllTextAsync(Path.Combine(factory.DataPath, "telemetry-samples.json"),
            JsonSerializer.Serialize(new Dictionary<string, TelemetrySample> { [sample.Id] = sample }),
            CancellationToken.None);

        using var client = factory.CreateClient();
        using var ready = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        var service = factory.Services.GetRequiredService<ObservabilityService>();
        await SaveTelemetrySloAsync(service, "mismatch_api", "api.request", 0.75m);
        await Assert.ThrowsAsync<JsonStorageException>(() => service.GetEvaluationSnapshotAsync(new OpsListQuery(),
            "system", CancellationToken.None));
    }

    [Fact]
    public async Task Pending_capacity_rejection_recovers_recoverable_batches_before_rechecking()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true, useMutableClock: true);
        var service = CreateTelemetryService(factory, new TelemetryQueueOptions
        {
            PendingBatchLimit = 1,
            PendingSampleLimit = 10,
            PendingPayloadByteLimit = 1024 * 1024
        });
        var now = factory.Clock.UtcNow;
        var recoverable = new TelemetrySample
        {
            Id = "recover-before-capacity", Metric = "api.request", Value = 1, Success = true,
            ServiceName = "browser", ObservedAt = now, Untrusted = true
        };
        await factory.Services.GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>()
            .PutAsync("recover-before-capacity", CreatePendingBatch("recover-before-capacity", now, recoverable),
                CancellationToken.None);

        await service.RecordBrowserBatchAsync(new BrowserTelemetryBatch("browser",
            [new BrowserTelemetrySample { Metric = "api.request", Value = 1, Success = true }]),
            null, "fresh-after-capacity-recovery", CancellationToken.None);

        var batches = await factory.Services.GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>()
            .GetAllAsync(CancellationToken.None);
        Assert.Equal(2, batches.Count);
        Assert.All(batches, batch => Assert.NotNull(batch.EvaluatedAt));
        Assert.Equal(2, (await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
            .GetAllAsync(CancellationToken.None)).Count);
    }

    [Fact]
    public async Task Ambiguous_duplicate_intent_ids_exclude_every_distinct_candidate_from_evaluation()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true, useMutableClock: true);
        using var client = factory.CreateClient();
        var service = factory.Services.GetRequiredService<ObservabilityService>();
        await SaveTelemetrySloAsync(service, "ambiguous_intent_api", "api.request", 0.75m);
        var now = factory.Clock.UtcNow;
        await factory.Services.GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>()
            .PutAsync("ambiguous-intent", new TelemetryBatchRecord
            {
                Id = "ambiguous-intent",
                SampleIds = ["shared", "shared", "other-candidate"],
                ObservedAt = now,
                CreatedAt = now,
                QuarantinedAt = now,
                QuarantineReason = "intent_conflict"
            }, CancellationToken.None);
        await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
            .PutAsync("other-candidate", new TelemetrySample
            {
                Id = "other-candidate", Metric = "api.request", Value = 1, Success = false,
                ServiceName = "api", ObservedAt = now, Untrusted = false
            }, CancellationToken.None);

        var evaluation = Assert.Single((await service.GetEvaluationSnapshotAsync(new OpsListQuery(), "system",
            CancellationToken.None)).Items);

        Assert.Equal(0, evaluation.SampleCount);
        Assert.Equal("Unknown", evaluation.Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Storage_timeout_releases_gate_and_blocks_overlapping_writes(bool recovery)
    {
        var sampleRoot = NewTelemetryTestRoot();
        var writer = new FaultingAtomicDocumentWriter();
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
            var service = CreateTelemetryService(factory, new TelemetryQueueOptions
            {
                StorageTimeout = TimeSpan.FromMilliseconds(100)
            });
            if (recovery)
            {
                var now = factory.Clock.UtcNow;
                var pendingSample = new TelemetrySample
                {
                    Id = "timeout-recovery-sample", Metric = "api.request", Value = 1, Success = true,
                    ServiceName = "browser", ObservedAt = now, Untrusted = true
                };
                await factory.Services.GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>()
                    .PutAsync("timeout-recovery", CreatePendingBatch("timeout-recovery", now, pendingSample),
                        CancellationToken.None);
            }

            writer.BlockOnWriteNumber = 1;
            writer.IgnoreCancellationOnBlock = true;
            var first = recovery
                ? service.RecoverPendingBatchesAsync(CancellationToken.None)
                : service.RecordBrowserBatchAsync(new BrowserTelemetryBatch("browser",
                    [new BrowserTelemetrySample { Metric = "api.request", Value = 1, Success = true }]),
                    null, "timeout-first", CancellationToken.None);

            await Assert.ThrowsAsync<JsonStorageException>(() => first.WaitAsync(TimeSpan.FromSeconds(5)));
            using var overlapCancellation = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            var overlap = recovery
                ? service.RecoverPendingBatchesAsync(overlapCancellation.Token)
                : service.RecordBrowserBatchAsync(new BrowserTelemetryBatch("browser",
                    [new BrowserTelemetrySample { Metric = "api.request", Value = 1, Success = true }]),
                    null, "timeout-overlap", overlapCancellation.Token);
            await Assert.ThrowsAsync<JsonStorageException>(() => overlap.WaitAsync(TimeSpan.FromSeconds(1)));
            Assert.Equal(1, writer.WriteAttempts);

            writer.ReleaseWrite.TrySetResult();
            await WaitForTelemetryStorageAsync(service);
            if (recovery) await service.RecoverPendingBatchesAsync(CancellationToken.None);
            else await service.RecordBrowserBatchAsync(new BrowserTelemetryBatch("browser",
                [new BrowserTelemetrySample { Metric = "api.request", Value = 1, Success = true }]),
                null, "timeout-after-release", CancellationToken.None);
        }
        finally
        {
            writer.ReleaseWrite.TrySetResult();
            Directory.Delete(sampleRoot, recursive: true);
        }
    }

    [Fact]
    public async Task Uncertain_quarantine_write_rereads_and_cleans_owned_samples()
    {
        var batchRoot = NewTelemetryTestRoot();
        var writer = new FaultingAtomicDocumentWriter();
        try
        {
            using var factory = new OperationsWebApplicationFactory("Staging", true, useMutableClock: true,
                configureTestServices: services =>
                {
                    services.RemoveAll<JsonDocumentStore<TelemetryBatchRecord>>();
                    services.AddSingleton(new JsonDocumentStore<TelemetryBatchRecord>(
                        Path.Combine(batchRoot, "telemetry-batches.json"), atomicWriter: writer));
                });
            using var client = factory.CreateClient();
            var service = factory.Services.GetRequiredService<ObservabilityService>();
            var now = factory.Clock.UtcNow;
            var intended = new TelemetrySample
            {
                Id = "uncertain-owned", Metric = "api.request", Value = 1, Success = false,
                ServiceName = "browser", ObservedAt = now
            };
            var missing = new TelemetrySample
            {
                Id = "uncertain-missing", Metric = "api.request", Value = 1, Success = true,
                ServiceName = "browser", ObservedAt = now
            };
            var pending = CreatePendingBatch("uncertain-quarantine", now, intended, missing);
            await File.WriteAllTextAsync(Path.Combine(batchRoot, "telemetry-batches.json"),
                JsonSerializer.Serialize(new Dictionary<string, TelemetryBatchRecord> { [pending.Id] = pending }),
                CancellationToken.None);
            await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
                .PutAsync(intended.Id, new TelemetrySample
                {
                    Id = intended.Id, Metric = intended.Metric, Value = intended.Value, Success = true,
                    ServiceName = intended.ServiceName, ObservedAt = now, Untrusted = false
                }, CancellationToken.None);
            writer.FailAfterReplaceOnce = true;

            await service.RecoverPendingBatchesAsync(CancellationToken.None);

            var quarantined = Assert.Single(await factory.Services
                .GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>().GetAllAsync(CancellationToken.None));
            Assert.NotNull(quarantined.QuarantinedAt);
            Assert.Equal("intent_conflict", quarantined.QuarantineReason);
            Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
                .GetAllAsync(CancellationToken.None));
        }
        finally { Directory.Delete(batchRoot, recursive: true); }
    }

    [Fact]
    public async Task Maintenance_sweeps_residual_samples_for_quarantined_intents()
    {
        using var factory = new OperationsWebApplicationFactory("Staging", true, useMutableClock: true);
        using var client = factory.CreateClient();
        var service = factory.Services.GetRequiredService<ObservabilityService>();
        var now = factory.Clock.UtcNow;
        await factory.Services.GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>()
            .PutAsync("quarantined-residual", new TelemetryBatchRecord
            {
                Id = "quarantined-residual",
                SampleIds = ["residual-owned"],
                ObservedAt = now,
                CreatedAt = now,
                QuarantinedAt = now,
                QuarantineReason = "intent_conflict"
            }, CancellationToken.None);
        await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
            .PutAsync("residual-owned", new TelemetrySample
            {
                Id = "residual-owned", Metric = "api.request", Value = 1, Success = true,
                ServiceName = "browser", ObservedAt = now, Untrusted = true
            }, CancellationToken.None);

        await service.RecoverPendingBatchesAsync(CancellationToken.None);

        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>()
            .GetAllAsync(CancellationToken.None));
    }

    private static async Task WaitForTelemetryStorageAsync(ObservabilityService service)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            try
            {
                await service.GetEvaluationSnapshotAsync(new OpsListQuery(), "system", CancellationToken.None);
                return;
            }
            catch (JsonStorageException)
            {
                await Task.Delay(10);
            }
        }
        throw new JsonStorageException("Operations document storage is unavailable.",
            new TimeoutException("The unresolved telemetry storage operation did not complete."));
    }

    private static ObservabilityService CreateTelemetryService(OperationsWebApplicationFactory factory,
        TelemetryQueueOptions options) => new(
        factory.Services.GetRequiredService<JsonDocumentStore<SloDefinition>>(),
        factory.Services.GetRequiredService<JsonDocumentStore<TelemetrySample>>(),
        factory.Services.GetRequiredService<JsonDocumentStore<AlertRecord>>(),
        factory.Services.GetRequiredService<JsonDocumentStore<AlertSilenceRecord>>(),
        factory.Clock,
        audits: factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>(),
        journal: factory.Services.GetRequiredService<OpsMutationJournal>(),
        batches: factory.Services.GetRequiredService<JsonDocumentStore<TelemetryBatchRecord>>(),
        telemetryOptions: options);

    private static TelemetryBatchRecord CreatePendingBatch(string id, DateTimeOffset observedAt,
        params TelemetrySample[] samples) => new()
    {
        Id = id,
        IdempotencyKey = id,
        PayloadHash = BatchPayloadHash(samples),
        SampleIds = samples.Select(sample => sample.Id).ToArray(),
        Samples = samples,
        ObservedAt = observedAt,
        CreatedAt = observedAt,
        CommitState = TelemetryBatchCommitState.Pending
    };

    private static string BatchPayloadHash(IReadOnlyList<TelemetrySample> samples) =>
        TelemetryHash(JsonSerializer.Serialize(samples.Select(sample => new
        {
            sample.Metric, sample.Value, sample.Success, sample.ServiceName, sample.TenantId, sample.TraceId,
            sample.Detail, sample.Release
        })));

    private static string TelemetryHash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
}
