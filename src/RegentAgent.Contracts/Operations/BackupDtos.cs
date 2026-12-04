using System.Text.Json.Serialization;

namespace RegentAgent.Contracts.Operations;

public sealed record BackupProfileRecord(string Id, string DeploymentId, bool Enabled, string Components, int RetentionDays)
{
    public bool PostgresFull { get; init; }
    public bool PostgresPitr { get; init; }
    public bool RustFs { get; init; }
    public bool KeyVault { get; init; }
    public bool Offsite { get; init; }
    public bool RestoreDrills { get; init; }
    public string Schedule { get; init; } = "daily";
    public string TargetRef { get; init; } = string.Empty;
    public int Version { get; init; } = 1;
}

public sealed record BackupProfileUpdateRequest(BackupProfileRecord Profile, int ExpectedVersion, string Reason);

public sealed record BackupProfileValidationIssue(string Code, string Message, string? Field = null);

public sealed record BackupProfileValidationResult(
    bool Valid,
    IReadOnlyList<BackupProfileValidationIssue> Issues);

public sealed record BackupProfileAuditState(
    bool Enabled,
    string Components,
    int RetentionDays,
    string Schedule,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TargetRef = null)
{
    public string? TargetRefSha256 { get; init; }
}

public sealed class BackupJobRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string ProfileId { get; set; } = "default";
    public Guid? BackupSetId { get; set; }
    public DateTimeOffset? SnapshotAt { get; set; }
    public string EvidenceScope { get; set; } = string.Empty;
    public string TargetRef { get; set; } = string.Empty;
    public int ProfileVersion { get; set; }
    public string Component { get; set; } = string.Empty;
    public string Scope { get; set; } = "Deployment";
    public string? TenantId { get; set; }
    public string Status { get; set; } = "Pending";
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public string SnapshotRef { get; set; } = string.Empty;
    public string ManifestRef { get; set; } = string.Empty;
    public string Sha256 { get; set; } = string.Empty;
    public DateTimeOffset? RetentionUntil { get; set; }
    public string? Error { get; set; }
}

public sealed class RestoreJobRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string ProfileId { get; set; } = "default";
    public IReadOnlyList<Guid> BackupIds { get; set; } = [];
    public int? ProfileVersion { get; set; }
    public IReadOnlyList<string> ProfileComponents { get; set; } = [];
    public IReadOnlyList<string> BackupComponents { get; set; } = [];
    public string Scope { get; set; } = "Full";
    public string? TenantId { get; set; }
    public string ApprovalRef { get; set; } = string.Empty;
    public string Requester { get; set; } = string.Empty;
    public string? Approver { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public string? Resolution { get; set; }
    public string? EvidenceRef { get; set; }
    public string? EvidenceSha256 { get; set; }
    public string? VerificationMode { get; set; }
    public string MeasurementStatus { get; set; } = RestoreMeasurementStatuses.NotMeasured;
    public Guid? ApprovalAttemptId { get; set; }
    public string ApprovalRequestHash { get; set; } = string.Empty;
    public string? ReportSha256 { get; set; }
    public string Status { get; set; } = RestoreJobStates.PendingApproval;
    public DateTimeOffset RequestedAt { get; set; }
    public DateTimeOffset? VerifiedAt { get; set; }
    public int? RpoActualMinutes { get; set; }
    public int? RtoActualMinutes { get; set; }
    public string ReportRef { get; set; } = string.Empty;
    public string? Error { get; set; }
}

public static class RestoreJobStates
{
    public const string PendingApproval = "PendingApproval";
    public const string ApprovalAttempted = "ApprovalAttempted";
    public const string Verified = "Verified";
}

public static class RestoreMeasurementStatuses
{
    public const string NotMeasured = "not_measured";
    public const string Measured = "measured";
}

public sealed record BackupCoverageDto(
    string ProfileId,
    bool Enabled,
    string Status,
    IReadOnlyList<string> EnabledComponents,
    DateTimeOffset? LastSuccessfulAt,
    int? EffectiveRpoMinutes,
    int? EffectiveRtoMinutes,
    string RpoStatus,
    string RtoStatus,
    IReadOnlyDictionary<string, int?>? ComponentRtoMinutes = null,
    int? TargetRpoMinutes = null,
    int? TargetRtoMinutes = null,
    DateTimeOffset? LastSuccessfulSnapshotAt = null,
    DateTimeOffset? LastVerifiedFullRestoreAt = null,
    DateTimeOffset? SnapshotAt = null,
    string EvidenceScope = "local",
    string OffsiteStatus = "not_configured",
    DateTimeOffset? LastOffsiteVerifiedAt = null);

public sealed record BackupRunRequest(string ProfileId = "default");
public sealed record RestoreRequest(IReadOnlyList<Guid> BackupIds, string Scope, string? TenantId = null);
public sealed record RestoreApprovalRequest(string Resolution, string EvidenceRef, string VerificationMode);

public sealed record BackupJobPage(
    [property: JsonPropertyName("items")] IReadOnlyList<BackupJobRecord> Items,
    [property: JsonPropertyName("next_cursor")] string? NextCursor,
    [property: JsonPropertyName("snapshot_at")] DateTimeOffset SnapshotAt,
    [property: JsonPropertyName("matched_total")] int MatchedTotal,
    [property: JsonPropertyName("truncated")] bool Truncated);

public sealed record RestoreJobPage(
    [property: JsonPropertyName("items")] IReadOnlyList<RestoreJobRecord> Items,
    [property: JsonPropertyName("next_cursor")] string? NextCursor,
    [property: JsonPropertyName("snapshot_at")] DateTimeOffset SnapshotAt,
    [property: JsonPropertyName("matched_total")] int MatchedTotal,
    [property: JsonPropertyName("truncated")] bool Truncated);
