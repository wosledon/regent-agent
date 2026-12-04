using RegentAgent.Contracts.Operations;
using RegentAgent.Operations;

namespace RegentAgent.Operations.Tests;

public sealed class OpsCursorSignerTests
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";

    [Fact]
    public void Issued_cursor_round_trips_with_canonical_base64url()
    {
        var signer = new OpsCursorSigner();
        var snapshotId = Guid.NewGuid();
        var snapshotAt = DateTimeOffset.Parse("2026-01-01T00:00:00Z");
        var lastKey = new OpsCursorKey("alpha", null, null, "stable-id");
        var cursor = signer.Issue("operator", "alerts", "status=Active", "updatedAt", "desc",
            snapshotId, snapshotAt, lastKey);

        var restored = signer.Read(cursor, "operator", "alerts", "status=Active", "updatedAt", "desc");

        Assert.Equal(snapshotId, restored.SnapshotId);
        Assert.Equal(snapshotAt, restored.SnapshotAt);
        Assert.Equal(lastKey, restored.LastKey);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Non_canonical_pad_bits_are_rejected(bool mutatePayload)
    {
        var signer = new OpsCursorSigner();
        var cursor = signer.Issue("operator", "alerts", "", "updatedAt", "desc", Guid.NewGuid(),
            DateTimeOffset.Parse("2026-01-01T00:00:00Z"), new OpsCursorKey("alpha", null, null, "stable-id"));
        var parts = cursor.Split('.');
        var index = mutatePayload ? 0 : 1;
        parts[index] = MutateFinalPadBits(parts[index]);

        var failure = Assert.Throws<OpsRequestException>(() => signer.Read(
            string.Join('.', parts), "operator", "alerts", "", "updatedAt", "desc"));

        Assert.Equal(OpsErrorCodes.InvalidCursor, failure.Code);
    }

    [Fact]
    public void Padded_base64_is_rejected()
    {
        var signer = new OpsCursorSigner();
        var cursor = signer.Issue("operator", "alerts", "", "updatedAt", "desc", Guid.NewGuid(),
            DateTimeOffset.Parse("2026-01-01T00:00:00Z"), new OpsCursorKey("alpha", null, null, "stable-id"));

        var failure = Assert.Throws<OpsRequestException>(() => signer.Read(
            cursor + "=", "operator", "alerts", "", "updatedAt", "desc"));

        Assert.Equal(OpsErrorCodes.InvalidCursor, failure.Code);
    }

    private static string MutateFinalPadBits(string value)
    {
        var finalIndex = Alphabet.IndexOf(value[^1]);
        Assert.True(finalIndex >= 0);
        return value[..^1] + Alphabet[finalIndex + 1];
    }
}
