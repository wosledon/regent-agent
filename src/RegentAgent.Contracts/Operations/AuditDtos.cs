using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RegentAgent.Contracts.Operations;

public static class OpsAuditContractLimits
{
    public const int IdentifierLength = 256;
    public const int EvidenceReferenceLength = 1000;
    public const int StatusLength = 64;
    public const int MaximumComponents = 6;
    public const int MaximumBackupIds = 100;
    public const int MaximumEvidenceReferences = 32;
    public const int ComponentLength = 64;
    public const int BackupIdLength = 64;
    public const int HashLength = 64;
    public const string Sha256Pattern = "^[0-9a-f]{64}(?![\\s\\S])";
    public const string UtcTimestampPattern =
        @"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d{1,7})?(Z|\+00:00)(?![\s\S])";
    public const string SafeIdentifierPattern =
        @"^[^\s/\\?#\u0000-\u001F\u007F-\u009F\u2028\u2029]+(?![\s\S])";
    public const string SafeTargetPattern =
        @"^(?!.*[\s/\\?#@\u0000-\u001F\u007F-\u009F\u2028\u2029])(?!(?:[jJ][aA][vV][aA][sS][cC][rR][iI][pP][tT]|[vV][bB][sS][cC][rR][iI][pP][tT]|[dD][aA][tT][aA]|[fF][iI][lL][eE]|[bB][lL][oO][bB]):)[^\s/\\?#@\u0000-\u001F\u007F-\u009F\u2028\u2029]+(?![\s\S])";
    public const string SafeReferencePattern =
        @"^(?!.*[\s?#\\\u0000-\u001F\u007F-\u009F\u2028\u2029])(?!.*%(?:2[eE]|2[fF]|5[cC]))(?!.*[^:]//)(?!\/)(?!.*@)(?!(?:.*\/)?\.{1,2}(?:\/|(?![\s\S])))(?:(?:https|evidence|postmortem|audit|object|s3):\/\/[^/]+(?:\/[^/]*)?|[^/:]+(?:\/[^/]*)*)(?![\s\S])";
}

public sealed record OpsAuditQuery(
    string? Operator = null,
    string? Action = null,
    string? Target = null,
    string? RequestId = null,
    string? TenantId = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null,
    string? Sort = null,
    string? Direction = null,
    int? Limit = null,
    string? Cursor = null);

public sealed record OpsAuditHttpQuery(
    string? Operator = null,
    string? Action = null,
    string? Target = null,
    string? RequestId = null,
    string? TenantId = null,
    string? From = null,
    string? To = null,
    string? Sort = null,
    string? Direction = null,
    string? Limit = null,
    string? Cursor = null);

public sealed record OpsAuditPageDto(
    [property: JsonPropertyName("items")] IReadOnlyList<OpsAuditSummaryDto> Items,
    [property: JsonPropertyName("next_cursor")] string? NextCursor,
    [property: JsonPropertyName("snapshot_at")] DateTimeOffset SnapshotAt,
    [property: JsonPropertyName("matched_total")] int MatchedTotal,
    [property: JsonPropertyName("truncated")] bool Truncated);

public sealed record OpsAuditSummaryDto(
    [property: JsonPropertyName("id")] [MinLength(1), MaxLength(OpsAuditContractLimits.IdentifierLength), RegularExpression(OpsAuditContractLimits.SafeIdentifierPattern)] string Id,
    [property: JsonPropertyName("operator_id")] [MaxLength(OpsAuditContractLimits.IdentifierLength), RegularExpression(OpsAuditContractLimits.SafeIdentifierPattern)] string? OperatorId,
    [property: JsonPropertyName("action")] [MaxLength(OpsAuditContractLimits.IdentifierLength), RegularExpression(OpsAuditContractLimits.SafeIdentifierPattern)] string? Action,
    [property: JsonPropertyName("target")] [MaxLength(OpsAuditContractLimits.IdentifierLength),
        RegularExpression(OpsAuditContractLimits.SafeTargetPattern)] string? Target,
    [property: JsonPropertyName("tenant_id")] [MaxLength(OpsAuditContractLimits.IdentifierLength), RegularExpression(OpsAuditContractLimits.SafeIdentifierPattern)] string? TenantId,
    [property: JsonPropertyName("created_at")] DateTimeOffset CreatedAt,
    [property: JsonPropertyName("request_id")] [MaxLength(OpsAuditContractLimits.IdentifierLength), RegularExpression(OpsAuditContractLimits.SafeIdentifierPattern)] string? RequestId,
    [property: JsonPropertyName("before_status")] [MaxLength(OpsAuditContractLimits.StatusLength)] string? BeforeStatus,
    [property: JsonPropertyName("after_status")] [MaxLength(OpsAuditContractLimits.StatusLength)] string? AfterStatus,
    [property: JsonPropertyName("reason_recorded")] bool ReasonRecorded);

public sealed record OpsAuditDetailDto(
    [property: JsonPropertyName("id")] [MinLength(1), MaxLength(OpsAuditContractLimits.IdentifierLength), RegularExpression(OpsAuditContractLimits.SafeIdentifierPattern)] string Id,
    [property: JsonPropertyName("operator_id")] [MaxLength(OpsAuditContractLimits.IdentifierLength), RegularExpression(OpsAuditContractLimits.SafeIdentifierPattern)] string? OperatorId,
    [property: JsonPropertyName("action")] [MaxLength(OpsAuditContractLimits.IdentifierLength), RegularExpression(OpsAuditContractLimits.SafeIdentifierPattern)] string? Action,
    [property: JsonPropertyName("target")] [MaxLength(OpsAuditContractLimits.IdentifierLength),
        RegularExpression(OpsAuditContractLimits.SafeTargetPattern)] string? Target,
    [property: JsonPropertyName("tenant_id")] [MaxLength(OpsAuditContractLimits.IdentifierLength), RegularExpression(OpsAuditContractLimits.SafeIdentifierPattern)] string? TenantId,
    [property: JsonPropertyName("created_at")] DateTimeOffset CreatedAt,
    [property: JsonPropertyName("request_id")] [MaxLength(OpsAuditContractLimits.IdentifierLength), RegularExpression(OpsAuditContractLimits.SafeIdentifierPattern)] string? RequestId,
    [property: JsonPropertyName("before_status")] [MaxLength(OpsAuditContractLimits.StatusLength)] string? BeforeStatus,
    [property: JsonPropertyName("after_status")] [MaxLength(OpsAuditContractLimits.StatusLength)] string? AfterStatus,
    [property: JsonPropertyName("reason_recorded")] bool ReasonRecorded,
    [property: JsonPropertyName("schema_version")] [Range(1, 1)] int SchemaVersion,
    [property: JsonPropertyName("reason_sha256")] [RegularExpression(OpsAuditContractLimits.Sha256Pattern)] string? ReasonSha256,
    [property: JsonPropertyName("evidence")] OpsAuditEvidenceDto Evidence);

[JsonConverter(typeof(OpsAuditEvidenceKindJsonConverter))]
public enum OpsAuditEvidenceKind
{
    Tenant,
    Grant,
    Backup,
    Incident,
    Observability,
    Mutation,
    Unknown
}

internal sealed class OpsAuditEvidenceKindJsonConverter : JsonConverter<OpsAuditEvidenceKind>
{
    public override OpsAuditEvidenceKind Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            return reader.GetString() switch
            {
                "tenant" => OpsAuditEvidenceKind.Tenant,
                "grant" => OpsAuditEvidenceKind.Grant,
                "backup" => OpsAuditEvidenceKind.Backup,
                "incident" => OpsAuditEvidenceKind.Incident,
                "observability" => OpsAuditEvidenceKind.Observability,
                "mutation" => OpsAuditEvidenceKind.Mutation,
                "unknown" => OpsAuditEvidenceKind.Unknown,
                _ => throw new JsonException("Unknown audit evidence kind.")
            };
        }
        throw new JsonException("Audit evidence kind must be a string.");
    }

    public override void Write(Utf8JsonWriter writer, OpsAuditEvidenceKind value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value switch
        {
            OpsAuditEvidenceKind.Tenant => "tenant",
            OpsAuditEvidenceKind.Grant => "grant",
            OpsAuditEvidenceKind.Backup => "backup",
            OpsAuditEvidenceKind.Incident => "incident",
            OpsAuditEvidenceKind.Observability => "observability",
            OpsAuditEvidenceKind.Mutation => "mutation",
            _ => "unknown"
        });
}

public sealed record OpsAuditEvidenceDto(
    [property: JsonPropertyName("kind")] OpsAuditEvidenceKind Kind,
    [property: JsonPropertyName("tenant_id")] [MaxLength(OpsAuditContractLimits.IdentifierLength), RegularExpression(OpsAuditContractLimits.SafeIdentifierPattern)] string? TenantId = null,
    [property: JsonPropertyName("grant_id")] [MaxLength(OpsAuditContractLimits.IdentifierLength), RegularExpression(OpsAuditContractLimits.SafeIdentifierPattern)] string? GrantId = null,
    [property: JsonPropertyName("scope")] [RegularExpression("^(read-only|diagnostics|Full|Tenant)$")] string? Scope = null,
    [property: JsonPropertyName("approval_ref")] [MaxLength(OpsAuditContractLimits.EvidenceReferenceLength),
        RegularExpression(OpsAuditContractLimits.SafeReferencePattern)] string? ApprovalRef = null,
    [property: JsonPropertyName("decision")] [RegularExpression("^(created|approved|revoked)$")] string? Decision = null,
    [property: JsonPropertyName("profile_id")] [MaxLength(OpsAuditContractLimits.IdentifierLength), RegularExpression(OpsAuditContractLimits.SafeIdentifierPattern)] string? ProfileId = null,
    [property: JsonPropertyName("profile_version")] [Range(1, int.MaxValue)] int? ProfileVersion = null,
    [property: JsonPropertyName("backup_set_id")] [MaxLength(OpsAuditContractLimits.IdentifierLength), RegularExpression(OpsAuditContractLimits.SafeIdentifierPattern)] string? BackupSetId = null,
    [property: JsonPropertyName("restore_id")] [MaxLength(OpsAuditContractLimits.IdentifierLength), RegularExpression(OpsAuditContractLimits.SafeIdentifierPattern)] string? RestoreId = null,
    [property: JsonPropertyName("components")] [MinLength(1), MaxLength(OpsAuditContractLimits.MaximumComponents)] IReadOnlyList<string>? Components = null,
    [property: JsonPropertyName("backup_ids")] [MinLength(1), MaxLength(OpsAuditContractLimits.MaximumBackupIds)] IReadOnlyList<string>? BackupIds = null,
    [property: JsonPropertyName("evidence_sha256")] [RegularExpression(OpsAuditContractLimits.Sha256Pattern)] string? EvidenceSha256 = null,
    [property: JsonPropertyName("verification_mode")] [RegularExpression("^isolated-manifest$")] string? VerificationMode = null,
    [property: JsonPropertyName("backup_target_sha256")] [RegularExpression(OpsAuditContractLimits.Sha256Pattern)] string? BackupTargetSha256 = null,
    [property: JsonPropertyName("report_ref")] [MaxLength(OpsAuditContractLimits.EvidenceReferenceLength),
        RegularExpression(OpsAuditContractLimits.SafeReferencePattern)] string? ReportRef = null,
    [property: JsonPropertyName("incident_id")] [MaxLength(OpsAuditContractLimits.IdentifierLength), RegularExpression(OpsAuditContractLimits.SafeIdentifierPattern)] string? IncidentId = null,
    [property: JsonPropertyName("severity")] [RegularExpression("^SEV[1-4]$")] string? Severity = null,
    [property: JsonPropertyName("evidence_refs")] [MinLength(1), MaxLength(OpsAuditContractLimits.MaximumEvidenceReferences)] IReadOnlyList<string>? EvidenceRefs = null,
    [property: JsonPropertyName("postmortem_ref")] [MaxLength(OpsAuditContractLimits.EvidenceReferenceLength),
        RegularExpression(OpsAuditContractLimits.SafeReferencePattern)] string? PostmortemRef = null,
    [property: JsonPropertyName("alert_id")] [MaxLength(OpsAuditContractLimits.IdentifierLength), RegularExpression(OpsAuditContractLimits.SafeIdentifierPattern)] string? AlertId = null,
    [property: JsonPropertyName("slo_name")] [MaxLength(OpsAuditContractLimits.IdentifierLength), RegularExpression(OpsAuditContractLimits.SafeIdentifierPattern)] string? SloName = null,
    [property: JsonPropertyName("fingerprint")] [MaxLength(OpsAuditContractLimits.IdentifierLength), RegularExpression(OpsAuditContractLimits.SafeIdentifierPattern)] string? Fingerprint = null,
    [property: JsonPropertyName("service_name")] [MaxLength(OpsAuditContractLimits.IdentifierLength), RegularExpression(OpsAuditContractLimits.SafeIdentifierPattern)] string? ServiceName = null,
    [property: JsonPropertyName("level")] [RegularExpression("^L[1-3]$")] string? Level = null,
    [property: JsonPropertyName("evidence_ref")] [MaxLength(OpsAuditContractLimits.EvidenceReferenceLength),
        RegularExpression(OpsAuditContractLimits.SafeReferencePattern)] string? EvidenceRef = null,
    [property: JsonPropertyName("applicable_silence_id")] [MaxLength(OpsAuditContractLimits.IdentifierLength), RegularExpression(OpsAuditContractLimits.SafeIdentifierPattern)] string? ApplicableSilenceId = null,
    [property: JsonPropertyName("sub_action")] [MaxLength(OpsAuditContractLimits.IdentifierLength), RegularExpression(OpsAuditContractLimits.SafeIdentifierPattern)] string? SubAction = null,
    [property: JsonPropertyName("mutation_id")] [MaxLength(OpsAuditContractLimits.IdentifierLength), RegularExpression(OpsAuditContractLimits.SafeIdentifierPattern)] string? MutationId = null,
    [property: JsonPropertyName("outcome")] [RegularExpression("^(applied|skipped|conflicting)$")] string? Outcome = null,
    [property: JsonPropertyName("state_kind")] [MaxLength(OpsAuditContractLimits.IdentifierLength), RegularExpression(OpsAuditContractLimits.SafeIdentifierPattern)] string? StateKind = null,
    [property: JsonPropertyName("source_audit_id")] [MaxLength(OpsAuditContractLimits.IdentifierLength), RegularExpression(OpsAuditContractLimits.SafeIdentifierPattern)] string? SourceAuditId = null,
    [property: JsonPropertyName("source_action")] [MaxLength(OpsAuditContractLimits.IdentifierLength), RegularExpression(OpsAuditContractLimits.SafeIdentifierPattern)] string? SourceAction = null);
