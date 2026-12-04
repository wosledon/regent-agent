using System.Text.Json.Serialization;

namespace RegentAgent.Contracts.Operations;

public sealed record TenantAccount(string Id, string Name, string Status, int Employees, int RunnerCount)
{
    public int Version { get; init; } = 1;
    public string? StatusReason { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }
}

public sealed record SupportGrantRecord(string Id, string TenantId, string OperatorId, string Scope,
    DateTimeOffset ExpiresAt, string Status)
{
    public string? ApprovalRef { get; init; }
    public string? ApprovedBy { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? ApprovedAt { get; init; }
    public DateTimeOffset? RevokedAt { get; init; }
    public string? RevokedBy { get; init; }
}

public sealed record SupportGrantApprovalRecord(string Reference, string TenantId, string Scope,
    DateTimeOffset ExpiresAt, string ApprovedBy, DateTimeOffset ApprovedAt, bool Used = false)
{
    public string? ConsumedByGrantId { get; init; }
    public DateTimeOffset? ConsumedAt { get; init; }
}

public sealed record SupportGrantDecisionRecord(
    string ApprovalRef,
    SupportGrantRecord Grant,
    string Status,
    string ApprovedBy,
    DateTimeOffset ApprovedAt,
    DateTimeOffset? RevokedAt = null,
    string? RevokedBy = null)
{
    public string? RequestId { get; init; }
    public string? RevocationRequestId { get; init; }
}

public sealed record OpsAuditRecord(string Id, string OperatorId, string Action, string Target, DateTimeOffset CreatedAt)
{
    public string? RequestId { get; init; }
    public string? Reason { get; init; }
    public bool ReasonRecorded { get; init; }
    public string? ReasonSha256 { get; init; }
    public string? BeforeStatus { get; init; }
    public string? AfterStatus { get; init; }
    public BackupProfileAuditState? BeforeState { get; init; }
    public BackupProfileAuditState? AfterState { get; init; }
    public IReadOnlyDictionary<string, string?>? Details { get; init; }
}

public sealed record TenantStatusRequest(string Status, string Reason, int Version);

public sealed record TenantDetailDto(
    TenantAccount Account,
    IReadOnlyList<SupportGrantRecord> SupportGrants,
    IReadOnlyList<OpsAuditSummaryDto> RecentAuditEvents);

public sealed record TenantListSummary(
    [property: JsonPropertyName("active")] int Active,
    [property: JsonPropertyName("suspended")] int Suspended,
    [property: JsonPropertyName("totalEmployees")] int TotalEmployees,
    [property: JsonPropertyName("totalRunners")] int TotalRunners);

public sealed record GrantListSummary(
    [property: JsonPropertyName("pending")] int Pending,
    [property: JsonPropertyName("active")] int Active,
    [property: JsonPropertyName("expired")] int Expired,
    [property: JsonPropertyName("revoked")] int Revoked,
    [property: JsonPropertyName("total")] int Total);

public sealed record TenantPage(
    [property: JsonPropertyName("items")] IReadOnlyList<TenantAccount> Items,
    [property: JsonPropertyName("next_cursor")] string? NextCursor,
    [property: JsonPropertyName("snapshot_at")] DateTimeOffset SnapshotAt,
    [property: JsonPropertyName("matched_total")] int MatchedTotal,
    [property: JsonPropertyName("summary")] TenantListSummary Summary);

public sealed record GrantPage(
    [property: JsonPropertyName("items")] IReadOnlyList<SupportGrantRecord> Items,
    [property: JsonPropertyName("next_cursor")] string? NextCursor,
    [property: JsonPropertyName("snapshot_at")] DateTimeOffset SnapshotAt,
    [property: JsonPropertyName("matched_total")] int MatchedTotal,
    [property: JsonPropertyName("summary")] GrantListSummary Summary);

public sealed record OpsListQuery(
    string? Search = null,
    string? Status = null,
    string? Sort = null,
    string? Direction = null,
    int? Limit = null,
    string? Cursor = null);

public static class OpsErrorCodes
{
    public const string InvalidArgument = "INVALID_ARGUMENT";
    public const string InvalidCursor = "INVALID_CURSOR";
    public const string IdempotencyConflict = "IDEMPOTENCY_CONFLICT";
    public const string IdempotencyInProgress = "IDEMPOTENCY_IN_PROGRESS";
    public const string TelemetryBackpressure = "TELEMETRY_BACKPRESSURE";
    public const string MutationConflict = "MUTATION_CONFLICT";
    public const string InvalidTransition = "INVALID_TRANSITION";
    public const string DuplicateActiveSilence = "DUPLICATE_ACTIVE_SILENCE";
    public const string SelfApprovalForbidden = "SELF_APPROVAL_FORBIDDEN";
    public const string GrantExpired = "GRANT_EXPIRED";
    public const string VersionConflict = "VERSION_CONFLICT";
    public const string EvaluationStale = "EVALUATION_STALE";
    public const string TenantRequired = "TENANT_REQUIRED";
    public const string TenantNotFound = "TENANT_NOT_FOUND";
    public const string UnsupportedScope = "UNSUPPORTED_SCOPE";
    public const string TenantScopeUnsupported = "TENANT_SCOPE_UNSUPPORTED";
    public const string RestoreEvidenceRequired = "RESTORE_EVIDENCE_REQUIRED";
    public const string RestoreNotConfigured = "RESTORE_NOT_CONFIGURED";
    public const string RestoreEvidenceStale = "RESTORE_EVIDENCE_STALE";
    public const string RestoreComponentMismatch = "RESTORE_COMPONENT_MISMATCH";
    public const string UnsupportedVerificationMode = "UNSUPPORTED_VERIFICATION_MODE";
    public const string ChecksumMismatch = "CHECKSUM_MISMATCH";
}
