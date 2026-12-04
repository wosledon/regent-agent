using System.Text.Json.Serialization;

namespace RegentAgent.Contracts.Operations;

public sealed class ObservabilityProfile
{
    public string Mode { get; set; } = "local";
    public string ServiceName { get; set; } = "regent-agent";
    public bool ElasticEnabled { get; set; }
    public int MetricIntervalSeconds { get; set; } = 15;
}

public sealed record ElasticsearchIndexDto(string Name, long? Documents, string? StoreSize);

public sealed record ElasticsearchStatusDto(
    bool Configured,
    bool Reachable,
    string? ClusterName,
    string? Status,
    string? Version,
    int? Nodes,
    int? ActivePrimaryShards,
    IReadOnlyList<ElasticsearchIndexDto> Indices,
    DateTimeOffset CheckedAt,
    string? Error = null);

public sealed class SloUpsertRequest
{
    public string Name { get; set; } = string.Empty;
    public string Metric { get; set; } = string.Empty;
    public decimal Target { get; set; }
    public int WindowDays { get; set; } = 30;
    public int MinimumSampleCount { get; set; } = 5;
    public string Dimension { get; set; } = "Global";
    public string? TenantId { get; set; }
    public string? ServiceName { get; set; }
    public int? ExpectedVersion { get; set; }
}

public sealed class SloDefinition
{
    public string Name { get; set; } = string.Empty;
    public string Metric { get; set; } = string.Empty;
    public decimal Target { get; set; }
    public int WindowDays { get; set; } = 30;
    public int MinimumSampleCount { get; set; } = 5;
    public string Dimension { get; set; } = "Global";
    public string? TenantId { get; set; }
    public string? ServiceName { get; set; }
    public int Version { get; set; } = 1;
    public bool Deleted { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class TelemetrySample : ILegacyStorageKeyedDocument
{
    public string Id { get; set; } = string.Empty;
    public string Metric { get; set; } = string.Empty;
    public decimal Value { get; set; }
    public bool Success { get; set; } = true;
    public DateTimeOffset ObservedAt { get; set; }
    public string TenantId { get; set; } = string.Empty;
    public string ServiceName { get; set; } = string.Empty;
    public string? TraceId { get; set; }
    public string? Detail { get; set; }
    public string? Release { get; set; }
    // Server-owned trust marker. Public browser samples never participate in authoritative SLO evaluation.
    public bool Untrusted { get; set; }

    void ILegacyStorageKeyedDocument.RestoreStorageIdentity(string id) => Id = id;
}

public sealed record SloEvaluationDto(
    string Name,
    decimal? Actual,
    decimal Target,
    bool? Passed,
    decimal? ErrorBudgetRemaining,
    string Level = "Unknown",
    Guid? AlertId = null,
    [property: JsonPropertyName("evaluated_at")] DateTimeOffset? EvaluatedAt = null,
    string Id = "",
    string Fingerprint = "",
    string Dimension = "Global",
    string TenantId = "",
    string ServiceName = "",
    string Status = "Unknown",
    int SampleCount = 0,
    int MinimumSampleCount = 0,
    bool WindowSatisfied = false,
    string? AlertStatus = null,
    bool AlertSynchronized = false);

public sealed record SloEvaluationSnapshot(
    [property: JsonPropertyName("items")] IReadOnlyList<SloEvaluationDto> Items,
    [property: JsonPropertyName("snapshot_at")] DateTimeOffset SnapshotAt,
    [property: JsonPropertyName("next_cursor")] string? NextCursor = null,
    [property: JsonPropertyName("matched_total")] int MatchedTotal = 0,
    [property: JsonPropertyName("truncated")] bool Truncated = false);

public sealed record SloDefinitionSnapshot(
    [property: JsonPropertyName("items")] IReadOnlyList<SloDefinition> Items,
    [property: JsonPropertyName("snapshot_at")] DateTimeOffset SnapshotAt,
    [property: JsonPropertyName("next_cursor")] string? NextCursor = null,
    [property: JsonPropertyName("matched_total")] int MatchedTotal = 0,
    [property: JsonPropertyName("truncated")] bool Truncated = false);

public sealed class AlertHistoryEntry
{
    public DateTimeOffset At { get; set; }
    public string Actor { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string? Message { get; set; }
    [property: JsonPropertyName("request_id")]
    public string? RequestId { get; set; }
    [property: JsonPropertyName("sub_action")]
    public string? SubAction { get; set; }
    [property: JsonPropertyName("silence_id")]
    public Guid? SilenceId { get; set; }
}

public sealed class AlertRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string TenantId { get; set; } = string.Empty;
    public string ServiceName { get; set; } = string.Empty;
    public string SloName { get; set; } = string.Empty;
    public string Fingerprint { get; set; } = string.Empty;
    public string Level { get; set; } = "L1";
    public string Status { get; set; } = "Firing";
    public string Message { get; set; } = string.Empty;
    public string Runbook { get; set; } = "observability://runbook";
    public string? TraceId { get; set; }
    public string Owner { get; set; } = "SRE";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? AcknowledgedAt { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public string? AcknowledgedBy { get; set; }
    public string? Resolution { get; set; }
    public string? ResolvedBy { get; set; }
    public int SloVersion { get; set; }
    public bool RecoveryObserved { get; set; }
    public long Revision { get; set; }
    public IReadOnlyList<AlertHistoryEntry> History { get; set; } = [];
}

public sealed record AlertPage(
    [property: JsonPropertyName("items")] IReadOnlyList<AlertRecord> Items,
    [property: JsonPropertyName("snapshot_at")] DateTimeOffset SnapshotAt,
    [property: JsonPropertyName("next_cursor")] string? NextCursor = null,
    [property: JsonPropertyName("matched_total")] int MatchedTotal = 0,
    [property: JsonPropertyName("truncated")] bool Truncated = false);

public sealed class AlertSilenceRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Fingerprint { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public string ApprovedBy { get; set; } = string.Empty;
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public string? RevokedBy { get; set; }
    public long Revision { get; set; }
}

public sealed record AlertSilencePage(
    [property: JsonPropertyName("items")] IReadOnlyList<AlertSilenceRecord> Items,
    [property: JsonPropertyName("snapshot_at")] DateTimeOffset SnapshotAt,
    [property: JsonPropertyName("next_cursor")] string? NextCursor = null,
    [property: JsonPropertyName("matched_total")] int MatchedTotal = 0,
    [property: JsonPropertyName("truncated")] bool Truncated = false);

public sealed record AlertAcknowledgementRequest(string Operator);
public sealed record AlertResolutionRequest(
    [property: JsonPropertyName("resolution")] string Resolution);
public sealed record AlertSilenceRequest(string Fingerprint, string Reason, int Minutes);

public sealed class BrowserTelemetrySample
{
    public string Metric { get; set; } = string.Empty;
    public decimal Value { get; set; }
    public bool Success { get; set; } = true;
    public string ServiceName { get; set; } = string.Empty;
    public string? TraceId { get; set; }
    public string? Detail { get; set; }
}

public sealed record BrowserTelemetryBatch(string ServiceName,
    IReadOnlyList<BrowserTelemetrySample> Samples, string? Release = null);
