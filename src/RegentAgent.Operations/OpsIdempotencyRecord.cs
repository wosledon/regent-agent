using RegentAgent.Contracts;

namespace RegentAgent.Operations;

public sealed record OpsIdempotencyRecord : ILegacyStorageKeyedDocument
{
    public string RecordId { get; set; } = string.Empty;
    public string ScopeId { get; init; } = string.Empty;
    public string RequestHash { get; init; } = string.Empty;
    public string State { get; init; } = OpsIdempotencyState.InProgress;
    public int StatusCode { get; init; }
    public string? ContentType { get; init; }
    public string? ResponseBodyBase64 { get; init; }
    public bool Replayable { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }
    public DateTimeOffset? CompletedAt { get; init; }
    public DateTimeOffset? UnknownAt { get; init; }

    string IStorageKeyedDocument.Id => RecordId;

    void ILegacyStorageKeyedDocument.RestoreStorageIdentity(string id) => RecordId = id;
}

public static class OpsIdempotencyState
{
    public const string InProgress = "InProgress";
    public const string Completed = "Completed";
    public const string Failed = "Failed";
    public const string Unknown = "Unknown";
}
