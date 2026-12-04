using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Routing;
using RegentAgent.Contracts.Operations;
using RegentAgent.Storage;

namespace RegentAgent.Operations;

public sealed class OpsIdempotencyMiddleware(
    RequestDelegate next,
    JsonDocumentStore<OpsIdempotencyRecord> records,
    TimeProvider clock)
{
    private const int MaximumKeyLength = 200;
    private const int MaximumRequestBodyBytes = 1024 * 1024;
    private const int MaximumCapturedResponseBytes = 1024 * 1024;
    private static readonly TimeSpan TerminalRetention = TimeSpan.FromHours(24);
    private static readonly TimeSpan StaleReservationAfter = TimeSpan.FromMinutes(15);
    private static readonly string[] HashedHeaders =
        ["If-Match", "X-Resolution", "Content-Type", "Accept", "Accept-Language", "X-CSRF-Token"];

    private readonly SemaphoreSlim recordGate = new(1, 1);

    public async Task InvokeAsync(HttpContext context)
    {
        var path = NormalizePath(context);
        var isWrite = !HttpMethods.IsGet(context.Request.Method)
            && !HttpMethods.IsHead(context.Request.Method)
            && !HttpMethods.IsOptions(context.Request.Method);
        if (!isWrite || (!path.Equals("/ops", StringComparison.OrdinalIgnoreCase)
                && !path.StartsWith("/ops/", StringComparison.OrdinalIgnoreCase))
            || IsIdempotencyExempt(path))
        {
            await next(context);
            return;
        }

        var operatorId = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(operatorId))
        {
            await ProblemAsync(context, StatusCodes.Status403Forbidden, "FORBIDDEN", "An authenticated operator is required.");
            return;
        }
        var key = context.Request.Headers["Idempotency-Key"].ToString();
        if (string.IsNullOrWhiteSpace(key) || key.Length > MaximumKeyLength)
        {
            await ProblemAsync(context, StatusCodes.Status400BadRequest, OpsErrorCodes.InvalidArgument,
                "Idempotency-Key is required and must be at most 200 characters.");
            return;
        }

        var body = await ReadRequestBodyAsync(context);
        if (body is null)
        {
            await ProblemAsync(context, StatusCodes.Status400BadRequest, OpsErrorCodes.InvalidArgument,
                "The request body is too large.");
            return;
        }
        var method = context.Request.Method.ToUpperInvariant();
        var query = context.Request.QueryString.Value ?? string.Empty;
        var scopeId = HashParts(operatorId, method, path, query);
        var requestHash = HashRequest(operatorId, method, path, query, body, context.Request.Headers);
        var recordId = HashParts(scopeId, key);
        var reservation = await ReserveAsync(recordId, scopeId, requestHash, context.RequestAborted,
            IsRestoreApprovalPath(path));
        if (reservation.Kind == ReservationKind.Replay)
        {
            await ReplayAsync(context, reservation.Record);
            return;
        }
        if (reservation.Kind == ReservationKind.InProgress)
        {
            await ProblemAsync(context, StatusCodes.Status409Conflict, OpsErrorCodes.IdempotencyInProgress,
                "The original request is still in progress or has an unknown result.", retryable: false);
            return;
        }

        var originalBody = context.Response.Body;
        await using var capture = new OpsResponseCaptureStream(originalBody, MaximumCapturedResponseBytes);
        context.Response.Body = capture;
        try
        {
            await next(context);
            var succeeded = context.Response.StatusCode is >= 200 and < 300;
            await CompleteAsync(recordId, requestHash, succeeded, context.Response.StatusCode,
                context.Response.ContentType, capture, context.RequestAborted);
        }
        catch (Exception exception)
        {
            if (!context.Response.HasStarted && GetDeterministicFailureStatus(exception) is { } statusCode)
                await CompleteAsync(recordId, requestHash, false, statusCode, null, capture,
                    CancellationToken.None);
            else
                await MarkUnknownAsync(recordId, requestHash);
            throw;
        }
        finally
        {
            context.Response.Body = originalBody;
        }
    }

    private async Task<Reservation> ReserveAsync(string recordId, string scopeId, string requestHash,
        CancellationToken cancellationToken, bool recoverable)
    {
        await recordGate.WaitAsync(cancellationToken);
        try
        {
            await PruneTerminalRecordsCoreAsync(cancellationToken);
            var now = clock.GetUtcNow();
            var kind = ReservationKind.Reserved;
            var record = await records.MutateAsync(recordId, current =>
            {
                if (current is null)
                {
                    return new OpsIdempotencyRecord
                    {
                        RecordId = recordId,
                        ScopeId = scopeId,
                        RequestHash = requestHash,
                        State = OpsIdempotencyState.InProgress,
                        CreatedAt = now,
                        UpdatedAt = now
                    };
                }
                if (!string.Equals(current.RequestHash, requestHash, StringComparison.Ordinal))
                    throw new OpsRequestException(StatusCodes.Status409Conflict, OpsErrorCodes.IdempotencyConflict,
                        "The idempotency key was already used with a different request.");
                if (string.IsNullOrEmpty(current.RecordId))
                    current = current with { RecordId = recordId };
                if (current.State == OpsIdempotencyState.Failed)
                {
                    kind = ReservationKind.Reserved;
                    return current with
                    {
                        State = OpsIdempotencyState.InProgress,
                        StatusCode = 0,
                        ContentType = null,
                        ResponseBodyBase64 = null,
                        Replayable = false,
                        CompletedAt = null,
                        UnknownAt = null,
                        UpdatedAt = now
                    };
                }
                if (current.State == OpsIdempotencyState.InProgress)
                {
                    kind = recoverable ? ReservationKind.Recover : ReservationKind.InProgress;
                    var lastActivity = current.UpdatedAt == default ? current.CreatedAt : current.UpdatedAt;
                    if (lastActivity != default && now - lastActivity >= StaleReservationAfter)
                        return current with
                        {
                            State = OpsIdempotencyState.Unknown,
                            UpdatedAt = now,
                            UnknownAt = now
                        };
                    return current;
                }
                if (current.State == OpsIdempotencyState.Unknown)
                {
                    kind = recoverable ? ReservationKind.Recover : ReservationKind.InProgress;
                    return current;
                }
                if (!current.Replayable)
                    throw new OpsRequestException(StatusCodes.Status409Conflict, OpsErrorCodes.IdempotencyInProgress,
                        "The completed response was too large to replay safely.");
                kind = ReservationKind.Replay;
                return current;
            }, cancellationToken);
            return new Reservation(kind, record);
        }
        finally
        {
            recordGate.Release();
        }
    }

    private async Task PruneTerminalRecordsCoreAsync(CancellationToken cancellationToken)
    {
        var cutoff = clock.GetUtcNow() - TerminalRetention;
        var expired = (await records.GetAllAsync(cancellationToken))
            .Where(record => record.State is OpsIdempotencyState.Completed or OpsIdempotencyState.Failed
                && (record.CompletedAt ?? record.CreatedAt) < cutoff)
            .ToArray();
        foreach (var record in expired)
            if (!string.IsNullOrEmpty(record.RecordId))
                await records.DeleteAsync(record.RecordId, cancellationToken);
    }

    private async Task CompleteAsync(string recordId, string requestHash, bool succeeded, int statusCode,
        string? contentType, OpsResponseCaptureStream capture, CancellationToken cancellationToken)
    {
        var responseBody = succeeded && !capture.TooLarge ? capture.ToCapturedBytes() : [];
        await records.MutateAsync(recordId, current =>
        {
            if (current is null || !string.Equals(current.RequestHash, requestHash, StringComparison.Ordinal))
                return current ?? throw new InvalidOperationException("The idempotency record is missing.");
            if (current.State is not (OpsIdempotencyState.InProgress or OpsIdempotencyState.Unknown))
                return current;
            var completedAt = clock.GetUtcNow();
            var state = succeeded
                ? OpsIdempotencyState.Completed
                : IsKnownSafeFailureStatus(statusCode) ? OpsIdempotencyState.Failed : OpsIdempotencyState.Unknown;
            return current with
            {
                State = state,
                StatusCode = succeeded ? statusCode : 0,
                ContentType = succeeded ? contentType : null,
                ResponseBodyBase64 = succeeded && !capture.TooLarge ? Convert.ToBase64String(responseBody) : null,
                Replayable = succeeded && !capture.TooLarge,
                CompletedAt = state == OpsIdempotencyState.Unknown ? null : completedAt,
                UnknownAt = state == OpsIdempotencyState.Unknown ? completedAt : null,
                UpdatedAt = completedAt
            };
        }, cancellationToken);
    }

    private async Task MarkUnknownAsync(string recordId, string requestHash)
    {
        await records.MutateAsync(recordId, current =>
        {
            if (current is null || !string.Equals(current.RequestHash, requestHash, StringComparison.Ordinal))
                return current ?? throw new InvalidOperationException("The idempotency record is missing.");
            if (current.State is OpsIdempotencyState.Completed or OpsIdempotencyState.Failed)
                return current;
            var unknownAt = clock.GetUtcNow();
            return current with
            {
                State = OpsIdempotencyState.Unknown,
                StatusCode = 0,
                ContentType = null,
                ResponseBodyBase64 = null,
                Replayable = false,
                CompletedAt = null,
                UnknownAt = unknownAt,
                UpdatedAt = unknownAt
            };
        }, CancellationToken.None);
    }

    private static bool IsKnownSafeFailureStatus(int statusCode) =>
        statusCode is >= 400 and < 500 && statusCode != StatusCodes.Status408RequestTimeout;

    private static int? GetDeterministicFailureStatus(Exception exception) =>
        exception switch
        {
            // Profile validation returns 422 before acquiring a mutation lease or writing state.
            OpsRequestException { StatusCode: StatusCodes.Status422UnprocessableEntity } =>
                StatusCodes.Status422UnprocessableEntity,
            BadHttpRequestException { StatusCode: >= 400 and < 500 } badRequest => badRequest.StatusCode,
            JsonException => StatusCodes.Status400BadRequest,
            _ => null
        };

    private static async Task ReplayAsync(HttpContext context, OpsIdempotencyRecord record)
    {
        context.Response.StatusCode = record.StatusCode;
        if (!string.IsNullOrWhiteSpace(record.ContentType)) context.Response.ContentType = record.ContentType;
        context.Response.Headers["Idempotency-Replayed"] = "true";
        if (!string.IsNullOrEmpty(record.ResponseBodyBase64))
            await context.Response.Body.WriteAsync(Convert.FromBase64String(record.ResponseBodyBase64), context.RequestAborted);
    }

    private static async Task<byte[]?> ReadRequestBodyAsync(HttpContext context)
    {
        if (context.Request.ContentLength > MaximumRequestBodyBytes)
            return null;
        context.Request.EnableBuffering();
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        while (true)
        {
            var remaining = MaximumRequestBodyBytes + 1 - (int)buffer.Length;
            var read = await context.Request.Body.ReadAsync(chunk.AsMemory(0, Math.Min(chunk.Length, remaining)),
                context.RequestAborted);
            if (read == 0)
                break;
            buffer.Write(chunk, 0, read);
            if (buffer.Length > MaximumRequestBodyBytes)
                return null;
        }
        var body = buffer.ToArray();
        context.Request.Body.Position = 0;
        return body;
    }

    private static string HashRequest(string operatorId, string method, string path, string query, byte[] body,
        IHeaderDictionary headers)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Append(hash, operatorId);
        Append(hash, method);
        Append(hash, path);
        Append(hash, query);
        foreach (var name in HashedHeaders)
        {
            Append(hash, name);
            Append(hash, headers[name].ToString());
        }
        hash.AppendData(body);
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    private static string HashParts(params string[] values)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var value in values) Append(hash, value);
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    private static void Append(IncrementalHash hash, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        hash.AppendData(BitConverter.GetBytes(bytes.Length));
        hash.AppendData(bytes);
    }

    private static bool IsIdempotencyExempt(string path) =>
        path.Equals("/ops/auth/me", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/ops/backup-profile/validate", StringComparison.OrdinalIgnoreCase);

    private static bool IsRestoreApprovalPath(string path)
    {
        if (path.Equals("/ops/restores/{id}/approve", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/ops/restores/{id:guid}/approve", StringComparison.OrdinalIgnoreCase))
            return true;
        var segments = path.Split('/');
        return segments.Length == 5
            && segments[0].Length == 0
            && segments[1].Equals("ops", StringComparison.OrdinalIgnoreCase)
            && segments[2].Equals("restores", StringComparison.OrdinalIgnoreCase)
            && Guid.TryParse(segments[3], out _)
            && segments[4].Equals("approve", StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizePath(HttpContext context)
    {
        var value = string.IsNullOrWhiteSpace(context.Request.Path.Value)
            ? "/"
            : context.Request.Path.Value.TrimEnd('/');
        if (value.Length == 0)
            value = "/";
        if (context.GetEndpoint() is not RouteEndpoint endpoint)
            return value;
        var template = endpoint.RoutePattern.RawText;
        if (string.IsNullOrWhiteSpace(template))
            return value;

        var segments = value.Split('/');
        var templateSegments = template.Split('/');
        if (segments.Length != templateSegments.Length)
            return value;

        for (var index = 0; index < segments.Length; index++)
        {
            if (IsLiteralRouteSegment(templateSegments[index]))
                segments[index] = templateSegments[index];
        }
        return string.Join('/', segments);
    }

    private static bool IsLiteralRouteSegment(string segment) =>
        !segment.Contains('{') && !segment.Contains('}');

    private static Task ProblemAsync(HttpContext context, int status, string code, string message,
        bool retryable = false) =>
        OpsErrorWriter.WriteAsync(context, status, code, message, retryable);

    private enum ReservationKind { Reserved, Replay, InProgress, Recover }

    private sealed record Reservation(ReservationKind Kind, OpsIdempotencyRecord Record);
}
