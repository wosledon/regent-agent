using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RegentAgent.Contracts.Operations;
using RegentAgent.Storage;

namespace RegentAgent.Operations;

internal static class OpsAuditWriter
{
    public static OpsAuditRecord Create(
        TimeProvider clock,
        string operatorId,
        string action,
        string target,
        string? requestId,
        string? reason = null,
        string? beforeStatus = null,
        string? afterStatus = null,
        string? id = null,
        BackupProfileAuditState? beforeState = null,
        BackupProfileAuditState? afterState = null,
        IReadOnlyDictionary<string, string?>? details = null,
        DateTimeOffset? createdAt = null)
    {
        var auditId = id ?? Guid.NewGuid().ToString("N");
        Validate(auditId, operatorId, action, target, requestId);
        return Minimize(new OpsAuditRecord(auditId, operatorId, action, target, createdAt ?? clock.GetUtcNow())
        {
            RequestId = requestId,
            Reason = reason,
            BeforeStatus = beforeStatus,
            AfterStatus = afterStatus,
            BeforeState = beforeState,
            AfterState = afterState,
            Details = details
        });
    }

    public static Task WriteAsync(
        JsonDocumentStore<OpsAuditRecord> audits,
        TimeProvider clock,
        string operatorId,
        string action,
        string target,
        string? requestId,
        CancellationToken cancellationToken,
        string? reason = null,
        string? beforeStatus = null,
        string? afterStatus = null,
        string? id = null,
        BackupProfileAuditState? beforeState = null,
        BackupProfileAuditState? afterState = null,
        IReadOnlyDictionary<string, string?>? details = null,
        DateTimeOffset? createdAt = null) =>
        WriteAsync(audits, Create(clock, operatorId, action, target, requestId, reason, beforeStatus, afterStatus,
            id, beforeState, afterState, details, createdAt), cancellationToken);

    public static async Task WriteAsync(JsonDocumentStore<OpsAuditRecord> audits, OpsAuditRecord record,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(audits);
        ArgumentNullException.ThrowIfNull(record);
        Validate(record.Id, record.OperatorId, record.Action, record.Target, record.RequestId);
        var minimized = Minimize(record);
        var canonical = CanonicalJson(minimized);
        var existing = await audits.GetAsync(record.Id, cancellationToken);
        if (existing is not null && string.Equals(CanonicalJson(existing), canonical, StringComparison.Ordinal))
            return;
        await audits.MutateAsync(record.Id, current =>
        {
            if (current is null) return minimized;
            var minimizedCurrent = Minimize(current);
            if (!string.Equals(CanonicalJson(minimizedCurrent), canonical, StringComparison.Ordinal))
                throw new OpsRequestException(StatusCodes.Status409Conflict, OpsErrorCodes.IdempotencyConflict,
                    "The audit ID is already associated with a different payload.");
            return minimizedCurrent;
        }, cancellationToken);
    }

    internal static async Task<int> MinimizeStoreAsync(JsonDocumentStore<OpsAuditRecord> audits,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(audits);
        var changed = 0;
        foreach (var record in await audits.GetAllAsync(cancellationToken))
        {
            var minimized = Minimize(record);
            if (string.Equals(CanonicalJson(record), CanonicalJson(minimized), StringComparison.Ordinal))
                continue;
            await audits.PutAsync(record.Id, minimized, cancellationToken);
            changed++;
        }
        return changed;
    }

    internal static OpsAuditRecord Minimize(OpsAuditRecord record)
    {
        var rawReason = record.Reason;
        var reasonRecorded = record.ReasonRecorded || !string.IsNullOrWhiteSpace(rawReason)
            || IsSha256(record.ReasonSha256);
        var reasonSha256 = IsSha256(record.ReasonSha256)
            ? record.ReasonSha256!.ToLowerInvariant()
            : !string.IsNullOrWhiteSpace(rawReason) ? Hash(rawReason) : null;
        return record with
        {
            Reason = null,
            ReasonRecorded = reasonRecorded,
            ReasonSha256 = reasonSha256,
            Details = SanitizeDetails(record.Details),
            BeforeState = MinimizeState(record.BeforeState),
            AfterState = MinimizeState(record.AfterState)
        };
    }

    private static BackupProfileAuditState? MinimizeState(BackupProfileAuditState? state)
    {
        if (state is null) return null;
        var schedule = state.Schedule?.Trim().ToLowerInvariant() switch
        {
            "daily" => "daily",
            "weekly" => "weekly",
            "monthly" => "monthly",
            "quarterly" => "quarterly",
            _ => null
        };
        if (schedule is null || state.RetentionDays is < 0 or > 3650) return null;
        var canonicalComponents = BackupProfileRules.CanonicalComponents(state.Components);
        if (canonicalComponents is null && !string.IsNullOrWhiteSpace(state.Components)) return null;
        var components = canonicalComponents ?? string.Empty;
        var hash = IsSha256(state.TargetRefSha256)
            ? state.TargetRefSha256!.ToLowerInvariant()
            : !string.IsNullOrWhiteSpace(state.TargetRef) ? Hash(state.TargetRef) : null;
        return new BackupProfileAuditState(state.Enabled, components, state.RetentionDays, schedule)
        {
            TargetRefSha256 = hash
        };
    }

    private static IReadOnlyDictionary<string, string?>? SanitizeDetails(
        IReadOnlyDictionary<string, string?>? details)
    {
        if (details is null) return null;
        var sanitized = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in details)
        {
            if (string.IsNullOrWhiteSpace(key)) continue;
            var normalizedKey = key.Trim().ToLowerInvariant();
            switch (normalizedKey)
            {
                case "target_ref":
                    AddHash(sanitized, "target_ref_sha256", value);
                    break;
                case "target_ref_sha256":
                case "evidence_sha256":
                    AddSha256(sanitized, normalizedKey, value);
                    break;
                case "evidence_refs":
                    AddSafeList(sanitized, normalizedKey, value,
                        OpsAuditContractLimits.MaximumEvidenceReferences,
                        candidate => OpsAuditProjection.SafeReference(candidate,
                            OpsAuditContractLimits.EvidenceReferenceLength));
                    break;
                case "backup_ids":
                    var backupIds = OpsAuditProjection.SafeGuids(value);
                    if (backupIds is not null) sanitized[normalizedKey] = string.Join(',', backupIds);
                    break;
                case "components":
                    var components = BackupProfileRules.CanonicalComponents(value);
                    if (!string.IsNullOrEmpty(components)) sanitized[normalizedKey] = components;
                    break;
                case "profile_version":
                    if (int.TryParse(value, NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture,
                            out var version) && version > 0)
                        sanitized[normalizedKey] = version.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    break;
                case "scope":
                    AddChoice(sanitized, normalizedKey, value, "read-only", "diagnostics", "Full", "Tenant");
                    break;
                case "decision":
                    AddChoice(sanitized, normalizedKey, value, "created", "approved", "revoked");
                    break;
                case "severity":
                    AddUpperChoice(sanitized, normalizedKey, value, "SEV1", "SEV2", "SEV3", "SEV4");
                    break;
                case "level":
                    AddUpperChoice(sanitized, normalizedKey, value, "L1", "L2", "L3");
                    break;
                case "outcome":
                    AddLowerChoice(sanitized, normalizedKey, value, "applied", "skipped", "conflicting");
                    break;
                case "verification_mode":
                    AddChoice(sanitized, normalizedKey, value, "isolated-manifest");
                    break;
                case "tenant_id":
                case "grant_id":
                case "profile_id":
                case "backup_set_id":
                case "incident_id":
                case "alert_id":
                case "applicable_silence_id":
                case "slo_name":
                case "fingerprint":
                case "service_name":
                case "sub_action":
                case "mutation_id":
                case "state_kind":
                case "source_audit_id":
                case "source_action":
                    AddIdentifier(sanitized, normalizedKey, value);
                    break;
                case "approval_ref":
                case "report_ref":
                case "postmortem_ref":
                case "evidence_ref":
                    AddReference(sanitized, normalizedKey, value);
                    break;
            }
        }
        return sanitized;
    }

    private static void AddHash(IDictionary<string, string?> details, string key, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)) details[key] = Hash(value);
    }

    private static void AddSha256(IDictionary<string, string?> details, string key, string? value)
    {
        if (IsSha256(value)) details[key] = value!.ToLowerInvariant();
    }

    private static void AddIdentifier(IDictionary<string, string?> details, string key, string? value)
    {
        var safe = OpsAuditProjection.SafeIdentifier(value);
        if (safe is not null) details[key] = safe;
    }

    private static void AddReference(IDictionary<string, string?> details, string key, string? value)
    {
        var safe = OpsAuditProjection.SafeReference(value, OpsAuditContractLimits.EvidenceReferenceLength);
        if (safe is not null) details[key] = safe;
    }

    private static void AddSafeList(IDictionary<string, string?> details, string key, string? value,
        int maximumItems, Func<string, string?> sanitize)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        var candidates = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (candidates.Length == 0 || candidates.Length > maximumItems) return;
        var safe = candidates.Select(sanitize).Where(candidate => candidate is not null)
            .Select(candidate => candidate!).ToArray();
        if (safe.Length > 0) details[key] = string.Join(',', safe);
    }

    private static void AddChoice(IDictionary<string, string?> details, string key, string? value,
        params string[] allowed)
    {
        if (value is not null && allowed.Contains(value, StringComparer.Ordinal)) details[key] = value;
    }

    private static void AddUpperChoice(IDictionary<string, string?> details, string key, string? value,
        params string[] allowed)
    {
        var normalized = value?.Trim().ToUpperInvariant();
        if (normalized is not null && allowed.Contains(normalized, StringComparer.Ordinal)) details[key] = normalized;
    }

    private static void AddLowerChoice(IDictionary<string, string?> details, string key, string? value,
        params string[] allowed)
    {
        var normalized = value?.Trim().ToLowerInvariant();
        if (normalized is not null && allowed.Contains(normalized, StringComparer.Ordinal)) details[key] = normalized;
    }

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private static bool IsSha256(string? value) =>
        value is { Length: 64 } && value.All(Uri.IsHexDigit);

    private static void Validate(string id, string operatorId, string action, string target, string? requestId)
    {
        if (OpsAuditProjection.SafeIdentifier(id) is null
            || OpsAuditProjection.SafeIdentifier(operatorId) is null
            || OpsAuditProjection.SafeIdentifier(action) is null
            || OpsAuditProjection.SafeTarget(target) is null
            || (requestId is not null && OpsAuditProjection.SafeIdentifier(requestId) is null))
            throw new ArgumentException("Audit identifiers must be non-empty, bounded, and free of unsafe characters.");
    }

    private static string CanonicalJson(OpsAuditRecord record)
    {
        var node = JsonNode.Parse(JsonSerializer.Serialize(record))
            ?? throw new InvalidOperationException("Audit payload is missing.");
        return Canonicalize(node)!.ToJsonString();
    }

    private static JsonNode? Canonicalize(JsonNode? node)
    {
        if (node is JsonObject obj)
            return new JsonObject(obj.OrderBy(property => property.Key, StringComparer.Ordinal)
                .Select(property => new KeyValuePair<string, JsonNode?>(property.Key, Canonicalize(property.Value))));
        if (node is JsonArray array) return new JsonArray(array.Select(Canonicalize).ToArray());
        return node?.DeepClone();
    }
}
