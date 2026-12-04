using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using RegentAgent.Contracts.Operations;

namespace RegentAgent.Operations;

internal static class OpsAuditProjection
{
    private const int IdentifierLength = OpsAuditContractLimits.IdentifierLength;
    private const int ReferenceLength = OpsAuditContractLimits.EvidenceReferenceLength;
    private const int StatusLength = OpsAuditContractLimits.StatusLength;
    private static readonly Regex SafeIdentifierRegex = new(
        OpsAuditContractLimits.SafeIdentifierPattern, RegexOptions.CultureInvariant);
    private static readonly Regex SafeReferenceRegex = new(
        OpsAuditContractLimits.SafeReferencePattern, RegexOptions.CultureInvariant);
    private static readonly Regex SafeTargetRegex = new(
        OpsAuditContractLimits.SafeTargetPattern, RegexOptions.CultureInvariant);

    public static OpsAuditSummaryDto Summarize(OpsAuditRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return new OpsAuditSummaryDto(
            SafeIdentifier(record.Id) ?? InvalidAuditId(record.Id),
            SafeIdentifier(record.OperatorId),
            SafeIdentifier(record.Action),
            SafeTarget(record.Target),
            ResolveTenantId(record),
            record.CreatedAt,
            SafeIdentifier(record.RequestId),
            SafeStatus(record.BeforeStatus),
            SafeStatus(record.AfterStatus),
            record.ReasonRecorded || !string.IsNullOrWhiteSpace(record.Reason));
    }

    public static OpsAuditDetailDto Detail(OpsAuditRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var summary = Summarize(record);
        return new OpsAuditDetailDto(
            summary.Id,
            summary.OperatorId,
            summary.Action,
            summary.Target,
            summary.TenantId,
            summary.CreatedAt,
            summary.RequestId,
            summary.BeforeStatus,
            summary.AfterStatus,
            summary.ReasonRecorded,
            SchemaVersion: 1,
            ReasonSha256(summary, record),
            ProjectEvidence(record));
    }

    public static string? ResolveTenantId(OpsAuditRecord record)
    {
        var fromDetails = SafeIdentifier(Detail(record, "tenant_id"));
        if (fromDetails is not null) return fromDetails;
        if (record.Action?.StartsWith("tenant.", StringComparison.OrdinalIgnoreCase) == true
            || string.Equals(record.Action, "support_grant.created", StringComparison.OrdinalIgnoreCase))
            return SafeTarget(record.Target);
        return null;
    }

    private static string? ReasonSha256(OpsAuditSummaryDto summary, OpsAuditRecord record) =>
        summary.ReasonRecorded
            ? Sha256(record.ReasonSha256)
                ?? (!string.IsNullOrWhiteSpace(record.Reason)
                    ? Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(record.Reason))).ToLowerInvariant()
                    : null)
            : null;

    private static OpsAuditEvidenceDto ProjectEvidence(OpsAuditRecord record)
    {
        var action = record.Action ?? string.Empty;
        if (action.StartsWith("tenant.", StringComparison.OrdinalIgnoreCase))
            return new OpsAuditEvidenceDto(OpsAuditEvidenceKind.Tenant,
                TenantId: SafeIdentifier(Detail(record, "tenant_id"))
                    ?? SafeTarget(record.Target));
        if (action.StartsWith("support_grant.", StringComparison.OrdinalIgnoreCase))
            return ProjectGrant(record, action);
        if (action.StartsWith("backup.", StringComparison.OrdinalIgnoreCase))
            return ProjectBackup(record, action);
        if (action.StartsWith("incident.", StringComparison.OrdinalIgnoreCase))
            return ProjectIncident(record);
        if (action.StartsWith("observability.", StringComparison.OrdinalIgnoreCase))
            return ProjectObservability(record, action);
        if (action.Equals("ops.state_skipped", StringComparison.OrdinalIgnoreCase))
            return ProjectMutation(record);
        return new OpsAuditEvidenceDto(OpsAuditEvidenceKind.Unknown);
    }

    private static OpsAuditEvidenceDto ProjectGrant(OpsAuditRecord record, string action)
    {
        var target = SafeTarget(record.Target);
        var grantId = SafeIdentifier(Detail(record, "grant_id"))
            ?? (action.EndsWith(".approved", StringComparison.OrdinalIgnoreCase)
                || action.EndsWith(".revoked", StringComparison.OrdinalIgnoreCase) ? target : null);
        var scope = Detail(record, "scope");
        return new OpsAuditEvidenceDto(
            OpsAuditEvidenceKind.Grant,
            TenantId: SafeIdentifier(Detail(record, "tenant_id"))
                ?? (action.EndsWith(".created", StringComparison.OrdinalIgnoreCase) ? target : null),
            GrantId: grantId,
            Scope: scope is "read-only" or "diagnostics" ? scope : null,
            ApprovalRef: SafeReference(Detail(record, "approval_ref")),
            Decision: action.EndsWith(".created", StringComparison.OrdinalIgnoreCase) ? "created"
                : action.EndsWith(".approved", StringComparison.OrdinalIgnoreCase) ? "approved"
                : action.EndsWith(".revoked", StringComparison.OrdinalIgnoreCase) ? "revoked" : null);
    }

    private static OpsAuditEvidenceDto ProjectBackup(OpsAuditRecord record, string action)
    {
        var target = SafeTarget(record.Target);
        var legacyTargetRef = Detail(record, "target_ref") ?? record.AfterState?.TargetRef ?? record.BeforeState?.TargetRef;
        var targetRefSha256 = Sha256(Detail(record, "target_ref_sha256"))
            ?? Sha256(record.AfterState?.TargetRefSha256)
            ?? Sha256(record.BeforeState?.TargetRefSha256)
            ?? (string.IsNullOrWhiteSpace(legacyTargetRef)
                ? null
                : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(legacyTargetRef))).ToLowerInvariant());
        return new OpsAuditEvidenceDto(
            OpsAuditEvidenceKind.Backup,
            TenantId: SafeIdentifier(Detail(record, "tenant_id")),
            ProfileId: SafeIdentifier(Detail(record, "profile_id"))
                ?? (action is "backup.run" or "backup.profile_updated" ? target : null),
            ProfileVersion: PositiveInteger(Detail(record, "profile_version")),
            BackupSetId: SafeIdentifier(Detail(record, "backup_set_id")),
            RestoreId: action.StartsWith("backup.restore_", StringComparison.OrdinalIgnoreCase) ? target : null,
            Scope: Detail(record, "scope") is "Full" or "Tenant" ? Detail(record, "scope") : null,
            Components: SafeComponents(Detail(record, "components"))
                ?? SafeComponents(record.AfterState?.Components)
                ?? SafeComponents(record.BeforeState?.Components),
            BackupIds: SafeGuids(Detail(record, "backup_ids")),
            EvidenceSha256: Sha256(Detail(record, "evidence_sha256")),
            VerificationMode: Detail(record, "verification_mode") == "isolated-manifest" ? "isolated-manifest" : null,
            BackupTargetSha256: targetRefSha256,
            ReportRef: SafeReference(Detail(record, "report_ref")));
    }

    private static OpsAuditEvidenceDto ProjectIncident(OpsAuditRecord record)
    {
        var severity = Detail(record, "severity");
        return new OpsAuditEvidenceDto(
            OpsAuditEvidenceKind.Incident,
            IncidentId: Guid.TryParse(record.Target, out _) ? SafeTarget(record.Target) : null,
            Severity: severity is "SEV1" or "SEV2" or "SEV3" or "SEV4" ? severity : null,
            EvidenceRefs: SafeReferences(Detail(record, "evidence_refs")),
            PostmortemRef: SafeReference(Detail(record, "postmortem_ref")));
    }

    private static OpsAuditEvidenceDto ProjectObservability(OpsAuditRecord record, string action)
    {
        var level = Detail(record, "level");
        return new OpsAuditEvidenceDto(
            OpsAuditEvidenceKind.Observability,
            TenantId: SafeIdentifier(Detail(record, "tenant_id")),
            AlertId: action.Contains(".alert_", StringComparison.OrdinalIgnoreCase) && Guid.TryParse(record.Target, out _)
                ? SafeTarget(record.Target) : null,
            SloName: action.Contains(".slo_", StringComparison.OrdinalIgnoreCase)
                ? SafeTarget(record.Target) : null,
            Fingerprint: SafeIdentifier(Detail(record, "fingerprint")),
            ServiceName: SafeIdentifier(Detail(record, "service_name")),
            Level: level is "L1" or "L2" or "L3" ? level : null,
            EvidenceRef: SafeReference(Detail(record, "evidence_ref")),
            ApplicableSilenceId: Guid.TryParse(Detail(record, "applicable_silence_id"), out _)
                ? SafeIdentifier(Detail(record, "applicable_silence_id")) : null,
            SubAction: SafeIdentifier(Detail(record, "sub_action")));
    }

    private static OpsAuditEvidenceDto ProjectMutation(OpsAuditRecord record)
    {
        const string prefix = "ops.state_skipped:";
        var mutationId = record.Id.StartsWith(prefix, StringComparison.Ordinal)
            && record.Id.LastIndexOf(':') > prefix.Length
            ? record.Id[prefix.Length..record.Id.LastIndexOf(':')]
            : null;
        var outcome = Detail(record, "outcome");
        return new OpsAuditEvidenceDto(
            OpsAuditEvidenceKind.Mutation,
            MutationId: SafeIdentifier(mutationId),
            Outcome: outcome is "applied" or "skipped" or "conflicting" ? outcome : null,
            StateKind: SafeIdentifier(Detail(record, "state_kind")),
            SourceAuditId: SafeIdentifier(Detail(record, "source_audit_id")),
            SourceAction: SafeIdentifier(Detail(record, "source_action")));
    }

    private static string? Detail(OpsAuditRecord record, string key) =>
        record.Details is not null && record.Details.TryGetValue(key, out var value) ? value : null;

    internal static string? SafeIdentifier(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > IdentifierLength
            || !SafeIdentifierRegex.IsMatch(value)) return null;
        return value;
    }

    internal static string? SafeTarget(string? value, int maximumLength = IdentifierLength)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > maximumLength
            || !SafeTargetRegex.IsMatch(value)) return null;
        return value;
    }

    private static string? SafeStatus(string? value) => SafeBoundedText(value, StatusLength);

    private static string? SafeBoundedText(string? value, int maximumLength)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > maximumLength || value.Any(IsUnsafeCharacter))
            return null;
        return value;
    }

    internal static string? SafeReference(string? value, int maximumLength = ReferenceLength)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > maximumLength
            || !SafeReferenceRegex.IsMatch(value)) return null;
        return value;
    }

    private static string InvalidAuditId(string? id) =>
        $"invalid-audit-{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id ?? string.Empty))).ToLowerInvariant()}";

    private static bool IsUnsafeCharacter(char character) =>
        char.IsControl(character) || character is '\u2028' or '\u2029';

    private static int? PositiveInteger(string? value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) && parsed > 0
            ? parsed : null;

    private static string? Sha256(string? value) =>
        value is { Length: 64 } && value.All(Uri.IsHexDigit) ? value.ToLowerInvariant() : null;

    private static IReadOnlyList<string>? SafeComponents(string? value)
    {
        var canonical = BackupProfileRules.CanonicalComponents(value);
        return string.IsNullOrEmpty(canonical) ? null : canonical.Split(',');
    }

    internal static IReadOnlyList<string>? SafeGuids(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var parts = value.Split(',');
        var result = new List<string>(Math.Min(parts.Length, OpsAuditContractLimits.MaximumBackupIds));
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var part in parts)
        {
            var candidate = part.Trim();
            if (candidate.Length is 0 or > OpsAuditContractLimits.BackupIdLength
                || (!Guid.TryParseExact(candidate, "N", out var guid)
                    && !Guid.TryParseExact(candidate, "D", out guid))) return null;
            var canonical = guid.ToString("N");
            if (seen.Add(canonical)) result.Add(canonical);
        }
        return result.Count is > 0 and <= OpsAuditContractLimits.MaximumBackupIds ? result : null;
    }

    private static IReadOnlyList<string>? SafeReferences(string? value)
    {
        var values = SafeList(value, OpsAuditContractLimits.MaximumEvidenceReferences, ReferenceLength);
        if (values is null) return null;
        var references = values.Select(candidate => SafeReference(candidate)).ToArray();
        return references.All(candidate => candidate is not null)
            ? references.Select(candidate => candidate!).ToArray()
            : null;
    }

    private static IReadOnlyList<string>? SafeList(string? value, int maximumItems, int maximumItemLength = ReferenceLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var parts = value.Split(',');
        if (parts.Length > maximumItems) return null;
        var result = new List<string>(parts.Length);
        foreach (var part in parts)
        {
            var safe = SafeReference(part, maximumItemLength);
            if (safe is null) return null;
            result.Add(safe);
        }
        return result.Count == 0 ? null : result;
    }
}
