using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RegentAgent.Contracts.Operations;

namespace RegentAgent.Operations;

public sealed class OpsCursorSigner
{
    private const int MaximumCursorLength = 8192;
    private readonly byte[] key = RandomNumberGenerator.GetBytes(32);

    public string Issue(string operatorId, string resource, string filters, string sort, string direction,
        Guid snapshotId, DateTimeOffset snapshotAt, OpsCursorKey lastKey)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(new CursorPayload(operatorId, resource, filters, sort,
            direction, snapshotId, snapshotAt, lastKey));
        var signature = HMACSHA256.HashData(key, payload);
        return $"{Encode(payload)}.{Encode(signature)}";
    }

    public CursorData Read(string cursor, string operatorId, string resource, string filters, string sort,
        string direction)
    {
        if (string.IsNullOrWhiteSpace(cursor) || cursor.Length > MaximumCursorLength)
            throw InvalidCursor();
        var parts = cursor.Split('.');
        if (parts.Length != 2 || parts.Any(string.IsNullOrWhiteSpace)) throw InvalidCursor();
        byte[] payload;
        byte[] signature;
        try
        {
            payload = Decode(parts[0]);
            signature = Decode(parts[1]);
        }
        catch (FormatException)
        {
            throw InvalidCursor();
        }
        var expected = HMACSHA256.HashData(key, payload);
        if (signature.Length != expected.Length || !CryptographicOperations.FixedTimeEquals(signature, expected))
            throw InvalidCursor();
        CursorPayload? value;
        try
        {
            value = JsonSerializer.Deserialize<CursorPayload>(payload);
        }
        catch (JsonException)
        {
            throw InvalidCursor();
        }
        if (value is null || value.OperatorId != operatorId || value.Resource != resource || value.Filters != filters
            || value.Sort != sort || value.Direction != direction || value.SnapshotId == Guid.Empty
            || value.SnapshotAt == default || value.LastKey is null || !value.LastKey.IsValid)
            throw InvalidCursor();
        return new CursorData(value.SnapshotId, value.SnapshotAt, value.LastKey);
    }

    private static OpsRequestException InvalidCursor() =>
        new(StatusCodes.Status400BadRequest, OpsErrorCodes.InvalidCursor, "The pagination cursor is invalid.");

    private static string Encode(byte[] value) => Convert.ToBase64String(value)
        .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Decode(string value)
    {
        if (value.Length == 0 || value.Any(character =>
                !char.IsAsciiLetterOrDigit(character) && character is not ('-' or '_')))
            throw new FormatException("Cursor parts must use canonical base64url.");
        var base64 = value.Replace('-', '+').Replace('_', '/');
        base64 = base64.PadRight((base64.Length + 3) / 4 * 4, '=');
        var decoded = Convert.FromBase64String(base64);
        // Convert.FromBase64String accepts non-zero pad bits; signed cursors require one canonical spelling.
        if (!string.Equals(Encode(decoded), value, StringComparison.Ordinal))
            throw new FormatException("Cursor parts must use canonical base64url.");
        return decoded;
    }

    private sealed record CursorPayload(string OperatorId, string Resource, string Filters, string Sort,
        string Direction, Guid SnapshotId, DateTimeOffset SnapshotAt, OpsCursorKey LastKey);
}

public sealed record CursorData(Guid SnapshotId, DateTimeOffset SnapshotAt, OpsCursorKey LastKey);

public sealed record OpsCursorKey(string? Text, long? Number, DateTimeOffset? Timestamp, string Id)
{
    public bool IsValid => !string.IsNullOrWhiteSpace(Id)
        && (ValueCount == 1);

    private int ValueCount => (Text is not null ? 1 : 0) + (Number is not null ? 1 : 0) + (Timestamp is not null ? 1 : 0);
}
