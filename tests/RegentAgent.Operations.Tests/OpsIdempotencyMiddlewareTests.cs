using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using RegentAgent.Contracts.Operations;
using RegentAgent.Operations;
using RegentAgent.Storage;
using Xunit;

namespace RegentAgent.Operations.Tests;

public sealed class OpsIdempotencyMiddlewareTests
{
    private const int MaximumRequestBodyBytes = 1024 * 1024;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Unknown_outcome_after_commit_is_not_retried(bool cancellation)
    {
        var path = NewStorePath();
        var store = new JsonDocumentStore<OpsIdempotencyRecord>(path);
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var calls = 0;
        var sideEffects = 0;
        var middleware = new OpsIdempotencyMiddleware(async context =>
        {
            Interlocked.Increment(ref calls);
            Interlocked.Increment(ref sideEffects);
            context.Response.StatusCode = StatusCodes.Status200OK;
            await Task.Yield();
            if (cancellation)
                throw new OperationCanceledException();
            throw new InvalidOperationException("The response was lost after commit.");
        }, store, TimeProvider.System);

        try
        {
            var first = CreateContext(services, "unknown-key");
            if (cancellation)
                await Assert.ThrowsAsync<OperationCanceledException>(() => middleware.InvokeAsync(first));
            else
                await Assert.ThrowsAsync<InvalidOperationException>(() => middleware.InvokeAsync(first));

            var record = Assert.Single(await store.GetAllAsync(CancellationToken.None));
            Assert.Equal(OpsIdempotencyState.Unknown, record.State);
            Assert.False(record.Replayable);

            var retry = CreateContext(services, "unknown-key");
            await middleware.InvokeAsync(retry);

            Assert.Equal(StatusCodes.Status409Conflict, retry.Response.StatusCode);
            using var document = JsonDocument.Parse(await ReadResponseAsync(retry));
            Assert.Equal("IDEMPOTENCY_IN_PROGRESS", document.RootElement.GetProperty("error").GetProperty("code").GetString());
            Assert.False(document.RootElement.GetProperty("error").GetProperty("retryable").GetBoolean());
            Assert.Equal(1, calls);
            Assert.Equal(1, sideEffects);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("unauthorized")]
    [InlineData("not-found")]
    [InlineData("ops-request")]
    public async Task Exceptions_after_commit_are_unknown_and_same_key_retry_is_not_retryable(string exceptionKind)
    {
        var path = NewStorePath();
        var store = new JsonDocumentStore<OpsIdempotencyRecord>(path);
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var calls = 0;
        var sideEffects = 0;
        var exception = exceptionKind switch
        {
            "unauthorized" => (Exception)new UnauthorizedAccessException("Access denied after commit."),
            "not-found" => new KeyNotFoundException("Resource missing after commit."),
            "ops-request" => new OpsRequestException(StatusCodes.Status400BadRequest,
                OpsErrorCodes.InvalidArgument, "Validation failed after commit."),
            _ => throw new ArgumentOutOfRangeException(nameof(exceptionKind))
        };
        var middleware = new OpsIdempotencyMiddleware(async context =>
        {
            Interlocked.Increment(ref calls);
            Interlocked.Increment(ref sideEffects);
            context.Response.StatusCode = StatusCodes.Status200OK;
            await Task.Yield();
            throw exception;
        }, store, TimeProvider.System);

        try
        {
            var first = CreateContext(services, "post-commit-exception");
            await Assert.ThrowsAsync(exception.GetType(), () => middleware.InvokeAsync(first));

            var record = Assert.Single(await store.GetAllAsync(CancellationToken.None));
            Assert.Equal(OpsIdempotencyState.Unknown, record.State);
            Assert.False(record.Replayable);

            var retry = CreateContext(services, "post-commit-exception");
            await middleware.InvokeAsync(retry);

            Assert.Equal(StatusCodes.Status409Conflict, retry.Response.StatusCode);
            using var document = JsonDocument.Parse(await ReadResponseAsync(retry));
            Assert.Equal("IDEMPOTENCY_IN_PROGRESS", document.RootElement.GetProperty("error").GetProperty("code").GetString());
            Assert.False(document.RootElement.GetProperty("error").GetProperty("retryable").GetBoolean());
            Assert.Equal(1, calls);
            Assert.Equal(1, sideEffects);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Deterministic_unprocessable_entity_exception_is_retryable_with_same_hash()
    {
        var path = NewStorePath();
        var store = new JsonDocumentStore<OpsIdempotencyRecord>(path);
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var calls = 0;
        var middleware = new OpsIdempotencyMiddleware(_ =>
        {
            Interlocked.Increment(ref calls);
            throw new OpsRequestException(StatusCodes.Status422UnprocessableEntity,
                "ENABLED_WITHOUT_COMPONENTS", "An enabled backup profile requires at least one backup component.");
        }, store, TimeProvider.System);

        try
        {
            var first = await Assert.ThrowsAsync<OpsRequestException>(() =>
                middleware.InvokeAsync(CreateContext(services, "backup-validation")));
            Assert.Equal(StatusCodes.Status422UnprocessableEntity, first.StatusCode);
            Assert.Equal(OpsIdempotencyState.Failed,
                Assert.Single(await store.GetAllAsync(CancellationToken.None)).State);

            var retry = await Assert.ThrowsAsync<OpsRequestException>(() =>
                middleware.InvokeAsync(CreateContext(services, "backup-validation")));
            Assert.Equal(StatusCodes.Status422UnprocessableEntity, retry.StatusCode);
            Assert.Equal(2, calls);

            var conflict = await Assert.ThrowsAsync<OpsRequestException>(() =>
                middleware.InvokeAsync(CreateContext(services, "backup-validation", body: new MemoryStream([1]))));
            Assert.Equal(StatusCodes.Status409Conflict, conflict.StatusCode);
            Assert.Equal(OpsErrorCodes.IdempotencyConflict, conflict.Code);
            Assert.Equal(2, calls);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(StatusCodes.Status404NotFound, OpsIdempotencyState.Failed, 2, StatusCodes.Status404NotFound)]
    [InlineData(StatusCodes.Status500InternalServerError, OpsIdempotencyState.Unknown, 1, StatusCodes.Status409Conflict)]
    public async Task Only_known_safe_returned_failures_are_retryable(int firstStatus, string expectedState,
        int expectedCalls, int retryStatus)
    {
        var path = NewStorePath();
        var store = new JsonDocumentStore<OpsIdempotencyRecord>(path);
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var calls = 0;
        var middleware = new OpsIdempotencyMiddleware(context =>
        {
            Interlocked.Increment(ref calls);
            context.Response.StatusCode = firstStatus;
            return Task.CompletedTask;
        }, store, TimeProvider.System);

        try
        {
            await middleware.InvokeAsync(CreateContext(services, "returned-failure"));
            var record = Assert.Single(await store.GetAllAsync(CancellationToken.None));
            Assert.Equal(expectedState, record.State);

            var retry = CreateContext(services, "returned-failure");
            await middleware.InvokeAsync(retry);

            Assert.Equal(retryStatus, retry.Response.StatusCode);
            Assert.Equal(expectedCalls, calls);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Stale_in_progress_reservation_becomes_unknown_and_is_never_recycled()
    {
        var path = NewStorePath();
        var store = new JsonDocumentStore<OpsIdempotencyRecord>(path);
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var clock = new MutableTimeProvider();
        var calls = 0;
        var middleware = new OpsIdempotencyMiddleware(context =>
        {
            Interlocked.Increment(ref calls);
            context.Response.StatusCode = StatusCodes.Status204NoContent;
            return Task.CompletedTask;
        }, store, clock);

        try
        {
            await middleware.InvokeAsync(CreateContext(services, "stale-key"));
            var recordId = await GetOnlyRecordIdAsync(path);
            var record = await store.GetAsync(recordId, CancellationToken.None);
            await store.PutAsync(recordId, record! with
            {
                State = OpsIdempotencyState.InProgress,
                StatusCode = 0,
                ContentType = null,
                ResponseBodyBase64 = null,
                Replayable = false,
                CompletedAt = null,
                UpdatedAt = clock.UtcNow.AddMinutes(-16)
            }, CancellationToken.None);

            var retry = CreateContext(services, "stale-key");
            await middleware.InvokeAsync(retry);
            Assert.Equal(StatusCodes.Status409Conflict, retry.Response.StatusCode);
            var stale = await store.GetAsync(recordId, CancellationToken.None);
            Assert.Equal(OpsIdempotencyState.Unknown, stale!.State);
            Assert.NotNull(stale.UnknownAt);

            var retryAgain = CreateContext(services, "stale-key");
            await middleware.InvokeAsync(retryAgain);
            Assert.Equal(StatusCodes.Status409Conflict, retryAgain.Response.StatusCode);
            Assert.Equal(OpsIdempotencyState.Unknown, (await store.GetAsync(recordId, CancellationToken.None))!.State);
            Assert.Equal(1, calls);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Terminal_records_older_than_retention_are_pruned_but_unknown_is_retained()
    {
        var path = NewStorePath();
        var store = new JsonDocumentStore<OpsIdempotencyRecord>(path);
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var clock = new MutableTimeProvider();
        var middleware = new OpsIdempotencyMiddleware(context =>
        {
            context.Response.StatusCode = context.Request.Headers["Idempotency-Key"] == "old-failed"
                ? StatusCodes.Status404NotFound
                : StatusCodes.Status204NoContent;
            return Task.CompletedTask;
        }, store, clock);
        var knownIds = new HashSet<string>(StringComparer.Ordinal);

        try
        {
            var oldCompleted = await InvokeNewRecordAsync(middleware, services, path, knownIds, "old-completed");
            var oldCompletedRecord = await store.GetAsync(oldCompleted, CancellationToken.None);
            await store.PutAsync(oldCompleted, oldCompletedRecord! with
            {
                CompletedAt = clock.UtcNow.AddHours(-25),
                UpdatedAt = clock.UtcNow.AddHours(-25)
            }, CancellationToken.None);

            var oldFailed = await InvokeNewRecordAsync(middleware, services, path, knownIds, "old-failed");
            var oldFailedRecord = await store.GetAsync(oldFailed, CancellationToken.None);
            await store.PutAsync(oldFailed, oldFailedRecord! with
            {
                CompletedAt = clock.UtcNow.AddHours(-25),
                UpdatedAt = clock.UtcNow.AddHours(-25)
            }, CancellationToken.None);

            var recentCompleted = await InvokeNewRecordAsync(middleware, services, path, knownIds, "recent-completed");
            var unknown = await InvokeNewRecordAsync(middleware, services, path, knownIds, "unknown");
            var unknownRecord = await store.GetAsync(unknown, CancellationToken.None);
            await store.PutAsync(unknown, unknownRecord! with
            {
                State = OpsIdempotencyState.Unknown,
                StatusCode = 0,
                ContentType = null,
                ResponseBodyBase64 = null,
                Replayable = false,
                CompletedAt = null,
                UnknownAt = clock.UtcNow.AddHours(-48),
                UpdatedAt = clock.UtcNow.AddHours(-48)
            }, CancellationToken.None);

            var trigger = await InvokeNewRecordAsync(middleware, services, path, knownIds, "prune-trigger");
            var remaining = (await GetRecordIdsAsync(path)).ToHashSet(StringComparer.Ordinal);

            Assert.DoesNotContain(oldCompleted, remaining);
            Assert.DoesNotContain(oldFailed, remaining);
            Assert.Contains(recentCompleted, remaining);
            Assert.Contains(unknown, remaining);
            Assert.Contains(trigger, remaining);
            Assert.Equal(3, remaining.Count);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Route_values_preserve_ordinal_case_in_scope_and_request_hash()
    {
        var path = NewStorePath();
        var store = new JsonDocumentStore<OpsIdempotencyRecord>(path);
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var calls = 0;
        var middleware = new OpsIdempotencyMiddleware(context =>
        {
            Interlocked.Increment(ref calls);
            context.Response.StatusCode = StatusCodes.Status204NoContent;
            return Task.CompletedTask;
        }, store, TimeProvider.System);

        try
        {
            var upper = CreateContext(services, "case-sensitive-tenant", "/ops/tenants/Foo/status",
                routeTemplate: "/ops/tenants/{id}/status");
            var lower = CreateContext(services, "case-sensitive-tenant", "/ops/tenants/foo/status",
                routeTemplate: "/ops/tenants/{id}/status");

            await middleware.InvokeAsync(upper);
            await middleware.InvokeAsync(lower);

            Assert.Equal(StatusCodes.Status204NoContent, upper.Response.StatusCode);
            Assert.Equal(StatusCodes.Status204NoContent, lower.Response.StatusCode);
            Assert.Equal(2, calls);
            var records = await store.GetAllAsync(CancellationToken.None);
            Assert.Equal(2, records.Count);
            Assert.Equal(2, records.Select(record => record.ScopeId).Distinct(StringComparer.Ordinal).Count());
            Assert.Equal(2, records.Select(record => record.RequestHash).Distinct(StringComparer.Ordinal).Count());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Literal_route_case_and_trailing_slash_are_canonicalized_for_replay()
    {
        var path = NewStorePath();
        var store = new JsonDocumentStore<OpsIdempotencyRecord>(path);
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var calls = 0;
        var middleware = new OpsIdempotencyMiddleware(context =>
        {
            Interlocked.Increment(ref calls);
            context.Response.StatusCode = StatusCodes.Status204NoContent;
            return Task.CompletedTask;
        }, store, TimeProvider.System);

        try
        {
            var first = CreateContext(services, "literal-case", "/ops/tenants/Foo/status",
                routeTemplate: "/ops/tenants/{id}/status");
            var replay = CreateContext(services, "literal-case", "/OPS/TENANTS/Foo/STATUS/",
                routeTemplate: "/ops/tenants/{id}/status");

            await middleware.InvokeAsync(first);
            await middleware.InvokeAsync(replay);

            Assert.Equal(StatusCodes.Status204NoContent, replay.Response.StatusCode);
            Assert.Equal("true", replay.Response.Headers["Idempotency-Replayed"].ToString());
            Assert.Equal(1, calls);
            Assert.Single(await store.GetAllAsync(CancellationToken.None));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Oversized_body_is_rejected_without_unbounded_read(bool hasContentLength)
    {
        var path = NewStorePath();
        var store = new JsonDocumentStore<OpsIdempotencyRecord>(path);
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var body = new TrackingStream(new byte[MaximumRequestBodyBytes + 1]);
        var called = false;
        var middleware = new OpsIdempotencyMiddleware(context =>
        {
            called = true;
            context.Response.StatusCode = StatusCodes.Status204NoContent;
            return Task.CompletedTask;
        }, store, TimeProvider.System);

        try
        {
            var context = CreateContext(services, "oversized-body", body: body,
                contentLength: hasContentLength ? MaximumRequestBodyBytes + 1 : null);
            await middleware.InvokeAsync(context);

            Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
            Assert.False(called);
            Assert.Equal(hasContentLength ? 0 : MaximumRequestBodyBytes + 1, body.BytesRead);
            using var document = JsonDocument.Parse(await ReadResponseAsync(context));
            Assert.Equal("INVALID_ARGUMENT", document.RootElement.GetProperty("error").GetProperty("code").GetString());
            Assert.Empty(await store.GetAllAsync(CancellationToken.None));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static DefaultHttpContext CreateContext(IServiceProvider services, string key, string path = "/ops/test",
        Stream? body = null, long? contentLength = null, string? routeTemplate = null)
    {
        var context = new DefaultHttpContext { RequestServices = services };
        context.Request.Method = "POST";
        context.Request.Path = path;
        if (routeTemplate is not null)
        {
            context.SetEndpoint(new RouteEndpoint(_ => Task.CompletedTask,
                RoutePatternFactory.Parse(routeTemplate), 0, EndpointMetadataCollection.Empty, "test"));
        }
        context.Request.Headers["Idempotency-Key"] = key;
        context.Request.Body = body ?? new MemoryStream();
        if (contentLength.HasValue)
            context.Request.ContentLength = contentLength;
        context.Response.Body = new MemoryStream();
        context.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, "operator")], "test"));
        return context;
    }

    private static async Task<string> ReadResponseAsync(HttpContext context)
    {
        context.Response.Body.Position = 0;
        using var reader = new StreamReader(context.Response.Body, leaveOpen: true);
        return await reader.ReadToEndAsync();
    }

    private static async Task<string> InvokeNewRecordAsync(OpsIdempotencyMiddleware middleware,
        IServiceProvider services, string path, HashSet<string> knownIds, string key)
    {
        await middleware.InvokeAsync(CreateContext(services, key));
        var newId = Assert.Single((await GetRecordIdsAsync(path)).Except(knownIds, StringComparer.Ordinal));
        knownIds.Add(newId);
        return newId;
    }

    private static async Task<string> GetOnlyRecordIdAsync(string path)
    {
        var ids = await GetRecordIdsAsync(path);
        return Assert.Single(ids);
    }

    private static async Task<string[]> GetRecordIdsAsync(string path)
    {
        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(path));
        return document.RootElement.EnumerateObject().Select(property => property.Name).ToArray();
    }

    private static string NewStorePath() =>
        Path.Combine(Path.GetTempPath(), $"regent-ops-idempotency-{Guid.NewGuid():N}.json");

    private sealed class MutableTimeProvider : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => UtcNow;
    }

    private sealed class TrackingStream(byte[] buffer) : MemoryStream(buffer)
    {
        public int BytesRead { get; private set; }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = await base.ReadAsync(buffer, cancellationToken);
            BytesRead += read;
            return read;
        }

        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            var read = await base.ReadAsync(buffer, offset, count, cancellationToken);
            BytesRead += read;
            return read;
        }
    }
}
