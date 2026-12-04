using RegentAgent.Contracts;
using RegentAgent.Contracts.Operations;

namespace RegentAgent.Operations;

public enum TelemetryBatchCommitState
{
    Pending,
    Committed
}

public sealed record TelemetryBatchRecord : IStorageKeyedDocument
{
    public string Id { get; set; } = string.Empty;
    public string? IdempotencyKey { get; set; }
    public string PayloadHash { get; set; } = string.Empty;
    public IReadOnlyList<string> SampleIds { get; set; } = [];
    public IReadOnlyList<TelemetrySample>? Samples { get; set; }
    public DateTimeOffset ObservedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public TelemetryBatchCommitState CommitState { get; set; }
    public DateTimeOffset? EvaluatedAt { get; set; }
    public DateTimeOffset? QuarantinedAt { get; set; }
    public string? QuarantineReason { get; set; }
}
