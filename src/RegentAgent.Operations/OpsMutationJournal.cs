using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using RegentAgent.Contracts;
using RegentAgent.Contracts.Operations;
using RegentAgent.Storage;

namespace RegentAgent.Operations;

public sealed record OpsMutationRecord : IStorageKeyedDocument
{
    public string Id { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public string PayloadHash { get; set; } = string.Empty;
    public IReadOnlyList<OpsStateMutation> States { get; set; } = [];
    public IReadOnlyList<OpsAuditRecord> Audits { get; set; } = [];
    public DateTimeOffset? QuarantinedAt { get; set; }
    public string? QuarantineReason { get; set; }
    public int? QuarantinedStateIndex { get; set; }
}

public sealed class OpsStateMutation
{
    public string Kind { get; set; } = string.Empty;
    public string TargetId { get; set; } = string.Empty;
    public long Revision { get; set; }
    public bool CreateOnly { get; set; }
    public string? StateJson { get; set; }
    public string? StateSha256 { get; set; }
    public bool SensitiveStateMinimized { get; set; }
    public IReadOnlyList<string> AuditIds { get; set; } = [];
}

public sealed class OpsMutationJournal(
    JsonDocumentStore<OpsMutationRecord> mutations,
    JsonDocumentStore<AlertRecord> alerts,
    JsonDocumentStore<AlertSilenceRecord> silences,
    JsonDocumentStore<SloDefinition> slos,
    JsonDocumentStore<PlatformIncident> incidents,
    JsonDocumentStore<OpsAuditRecord> audits,
    TimeProvider clock,
    ILogger<OpsMutationJournal>? logger = null)
{
    private readonly SemaphoreSlim gate = new(1, 1);

    private enum StateApplyOutcome
    {
        Applied,
        Skipped,
        Conflicting
    }

    private sealed record StateApplyResult(
        OpsStateMutation State,
        StateApplyOutcome Outcome,
        string Reason,
        object? Value = null,
        bool WriteRequired = false);

    private sealed class PreflightState
    {
        public Dictionary<string, AlertRecord> Alerts { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, AlertSilenceRecord> Silences { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, SloDefinition> Slos { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, PlatformIncident> Incidents { get; } = new(StringComparer.Ordinal);
        public List<AlertRecord> PendingAlerts { get; } = [];
    }

    public async Task ReconcileAsync(CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            await ReconcileCoreAsync(cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task CommitAsync(string mutationId, IReadOnlyList<OpsStateMutation> states,
        IReadOnlyList<OpsAuditRecord> auditRecords, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(mutationId)) throw new ArgumentException("Mutation ID is required.", nameof(mutationId));
        ArgumentNullException.ThrowIfNull(states);
        ArgumentNullException.ThrowIfNull(auditRecords);
        var payloadHash = PayloadHashFor(states, auditRecords);
        await gate.WaitAsync(cancellationToken);
        try
        {
            var existing = await mutations.GetAsync(mutationId, cancellationToken);
            if (existing is not null)
            {
                var existingHash = string.IsNullOrWhiteSpace(existing.PayloadHash)
                    ? PayloadHashFor(existing.States, existing.Audits)
                    : existing.PayloadHash;
                if (!string.Equals(existingHash, payloadHash, StringComparison.Ordinal))
                    throw new OpsRequestException(StatusCodes.Status409Conflict, OpsErrorCodes.MutationConflict,
                        "The mutation ID is already associated with a different payload.");
                await CommitCoreAsync(existing, cancellationToken);
                return;
            }

            await ReconcileCoreAsync(cancellationToken);
            var record = new OpsMutationRecord
            {
                Id = mutationId,
                CreatedAt = clock.GetUtcNow(),
                PayloadHash = payloadHash,
                States = states,
                Audits = auditRecords
            };
            await mutations.PutAsync(mutationId, MinimizeRecordForStorage(record), cancellationToken);
            await CommitCoreAsync(record, cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    public static string MutationId(string operationId, IReadOnlyList<OpsStateMutation> states,
        IReadOnlyList<OpsAuditRecord> auditRecords)
    {
        if (string.IsNullOrWhiteSpace(operationId)) throw new ArgumentException("Operation ID is required.", nameof(operationId));
        return $"{operationId}:{PayloadHashFor(states, auditRecords)}";
    }

    public static OpsStateMutation State(string kind, string targetId, long revision, object state,
        bool createOnly = false, IReadOnlyList<string>? auditIds = null)
    {
        var stateJson = JsonSerializer.Serialize(state);
        return new OpsStateMutation
        {
            Kind = kind,
            TargetId = targetId,
            Revision = revision,
            CreateOnly = createOnly,
            StateJson = stateJson,
            StateSha256 = Hash(stateJson),
            AuditIds = auditIds ?? []
        };
    }

    private async Task ReconcileCoreAsync(CancellationToken cancellationToken)
    {
        var pending = (await mutations.GetAllAsync(cancellationToken))
            .OrderBy(record => record.CreatedAt)
            .ThenBy(record => record.Id, StringComparer.Ordinal)
            .ToArray();
        foreach (var record in pending)
        {
            var stored = MinimizeRecordForStorage(record);
            if (!string.Equals(CanonicalJson(record), CanonicalJson(stored), StringComparison.Ordinal))
                await mutations.PutAsync(record.Id, stored, cancellationToken);

            if (record.QuarantinedAt is not null)
            {
                await ReportQuarantinedConflictAsync(record, record.QuarantinedStateIndex, cancellationToken);
                continue;
            }

            try
            {
                await CommitCoreAsync(record, cancellationToken);
            }
            catch (OpsRequestException exception) when (exception.Code == OpsErrorCodes.MutationConflict)
            {
                // Conflicts are quarantined deterministically and must not block unrelated recovery.
            }
        }
    }

    private async Task CommitCoreAsync(OpsMutationRecord record, CancellationToken cancellationToken)
    {
        var results = new List<StateApplyResult>(record.States.Count);
        var preflight = new PreflightState();
        foreach (var state in record.States)
        {
            var result = await EvaluateStateAsync(state, preflight, cancellationToken);
            results.Add(result);
            TrackPendingState(preflight, result);
        }

        var conflictIndex = results.FindIndex(result => result.Outcome == StateApplyOutcome.Conflicting);
        if (conflictIndex >= 0)
        {
            var conflict = results[conflictIndex];
            await QuarantineAsync(record, conflictIndex, conflict.Reason, cancellationToken);
            throw new OpsRequestException(StatusCodes.Status409Conflict, OpsErrorCodes.MutationConflict,
                conflict.Reason);
        }

        foreach (var result in results.Where(result => result.WriteRequired))
            await WriteStateAsync(result, cancellationToken);

        var handledAuditIds = new HashSet<string>(StringComparer.Ordinal);
        var suppressedAuditIds = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < results.Count; index++)
        {
            var result = results[index];
            var associatedAudits = AssociatedAudits(record, result.State);
            foreach (var audit in associatedAudits)
            {
                handledAuditIds.Add(audit.Id);
                if (result.Outcome == StateApplyOutcome.Applied)
                    await OpsAuditWriter.WriteAsync(audits, audit, cancellationToken);
            }
            if (result.Outcome != StateApplyOutcome.Applied)
            {
                foreach (var auditId in result.State.AuditIds) suppressedAuditIds.Add(auditId);
                await WriteStateOutcomeAuditAsync(record, index, result,
                    associatedAudits.FirstOrDefault(), cancellationToken);
            }
        }
        foreach (var audit in record.Audits.Where(audit => !handledAuditIds.Contains(audit.Id)
                     && !suppressedAuditIds.Contains(audit.Id)))
            await OpsAuditWriter.WriteAsync(audits, audit, cancellationToken);
        await mutations.DeleteAsync(record.Id, cancellationToken);
    }

    private async Task QuarantineAsync(OpsMutationRecord record, int stateIndex, string reason,
        CancellationToken cancellationToken)
    {
        if (record.QuarantinedAt is null)
        {
            record = record with
            {
                QuarantinedAt = clock.GetUtcNow(),
                QuarantineReason = reason,
                QuarantinedStateIndex = stateIndex
            };
            await mutations.PutAsync(record.Id, MinimizeRecordForStorage(record), cancellationToken);
        }
        await ReportQuarantinedConflictAsync(record, record.QuarantinedStateIndex, cancellationToken);
    }

    private async Task ReportQuarantinedConflictAsync(OpsMutationRecord record, int? stateIndex,
        CancellationToken cancellationToken)
    {
        if (stateIndex is not { } index || index < 0 || index >= record.States.Count) return;
        var state = record.States[index];
        var result = new StateApplyResult(state, StateApplyOutcome.Conflicting,
            record.QuarantineReason ?? "The mutation is quarantined for manual reconciliation.");
        try
        {
            await WriteStateOutcomeAuditAsync(record, index, result,
                AssociatedAudits(record, state).FirstOrDefault(), cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException
                                          && !cancellationToken.IsCancellationRequested)
        {
            logger?.LogWarning(exception,
                "Operations mutation {MutationId} was quarantined at state {StateIndex}.",
                record.Id, index);
        }
    }

    private static OpsAuditRecord[] AssociatedAudits(OpsMutationRecord mutation, OpsStateMutation state) =>
        state.AuditIds.Count > 0
            ? mutation.Audits.Where(audit => state.AuditIds.Contains(audit.Id, StringComparer.Ordinal)).ToArray()
            : mutation.Audits.Where(audit => string.Equals(audit.Target, state.TargetId,
                StringComparison.Ordinal)).ToArray();

    private Task WriteStateOutcomeAuditAsync(OpsMutationRecord mutation, int stateIndex,
        StateApplyResult result, OpsAuditRecord? sourceAudit, CancellationToken cancellationToken)
    {
        var outcome = result.Outcome.ToString().ToLowerInvariant();
        var createdAt = sourceAudit?.CreatedAt is { } sourceCreatedAt && sourceCreatedAt != default
            ? sourceCreatedAt
            : mutation.CreatedAt;
        var audit = OpsAuditWriter.Create(clock, sourceAudit?.OperatorId ?? "system", "ops.state_skipped",
            result.State.TargetId, sourceAudit?.RequestId, result.Reason,
            id: StateOutcomeAuditId(mutation, stateIndex), details: new Dictionary<string, string?>
            {
                ["outcome"] = outcome,
                ["state_kind"] = result.State.Kind,
                ["state_revision"] = result.State.Revision.ToString(),
                ["source_audit_id"] = sourceAudit?.Id,
                ["source_action"] = sourceAudit?.Action
            }, createdAt: createdAt);
        return OpsAuditWriter.WriteAsync(audits, audit, cancellationToken);
    }

    private static string StateOutcomeAuditId(OpsMutationRecord mutation, int stateIndex) =>
        $"ops.state_skipped:{mutation.Id}:{stateIndex}";

    private static string PayloadHashFor(IReadOnlyList<OpsStateMutation> states,
        IReadOnlyList<OpsAuditRecord> audits)
    {
        var payload = new
        {
            states = states.Select(state => new
            {
                state.Kind,
                state.TargetId,
                state.Revision,
                state.CreateOnly,
                state_hash = state.StateSha256 ?? Hash(state.StateJson ?? string.Empty),
                state.AuditIds
            }),
            audits = audits.Select(OpsAuditWriter.Minimize)
        };
        return Hash(CanonicalJson(payload));
    }

    private static OpsMutationRecord MinimizeRecordForStorage(OpsMutationRecord record) => record with
    {
        States = record.States.Select(MinimizeStateForStorage).ToArray(),
        Audits = record.Audits.Select(OpsAuditWriter.Minimize).ToArray()
    };

    private static OpsStateMutation MinimizeStateForStorage(OpsStateMutation state)
    {
        if (!IsSensitiveKind(state.Kind) || state.SensitiveStateMinimized) return state;
        var original = state.StateJson ?? throw new InvalidOperationException("Mutation state is missing.");
        var node = JsonNode.Parse(original) as JsonObject
            ?? throw new InvalidOperationException("Mutation state must be a JSON object.");
        string[] allowedProperties = state.Kind switch
        {
            "alert.put" => ["Id", "Fingerprint", "Status", "Revision"],
            "silence.put" => ["Id", "Fingerprint", "RevokedAt", "Revision"],
            "incident.put" => ["Id", "Status", "Revision"],
            _ => []
        };
        var minimal = new JsonObject();
        foreach (var property in node)
        {
            if (allowedProperties.Contains(property.Key, StringComparer.OrdinalIgnoreCase))
                minimal[property.Key] = property.Value?.DeepClone();
        }
        return new OpsStateMutation
        {
            Kind = state.Kind,
            TargetId = state.TargetId,
            Revision = state.Revision,
            CreateOnly = state.CreateOnly,
            StateJson = minimal.ToJsonString(),
            StateSha256 = state.StateSha256 ?? Hash(original),
            SensitiveStateMinimized = true,
            AuditIds = state.AuditIds
        };
    }

    private static bool IsSensitiveKind(string kind) => kind is "alert.put" or "silence.put" or "incident.put";

    private async Task<StateApplyResult> EvaluateStateAsync(OpsStateMutation state,
        PreflightState preflight, CancellationToken cancellationToken)
    {
        if (state.SensitiveStateMinimized && IsSensitiveKind(state.Kind))
            return await EvaluateMinimizedStateAsync(state, preflight, cancellationToken);
        return state.Kind switch
        {
            "alert.put" => await EvaluateAlertAsync(state, preflight, cancellationToken),
            "silence.put" => await EvaluateSilenceAsync(state, preflight, cancellationToken),
            "slo.put" => await EvaluateSloAsync(state, preflight, cancellationToken),
            "incident.put" => await EvaluateIncidentAsync(state, preflight, cancellationToken),
            _ => throw new InvalidOperationException("Unsupported Operations mutation kind.")
        };
    }

    private async Task<StateApplyResult> EvaluateMinimizedStateAsync(OpsStateMutation state,
        PreflightState preflight, CancellationToken cancellationToken)
    {
        object? current = state.Kind switch
        {
            "alert.put" => preflight.Alerts.GetValueOrDefault(state.TargetId)
                ?? await alerts.GetAsync(state.TargetId, cancellationToken),
            "silence.put" => preflight.Silences.GetValueOrDefault(state.TargetId)
                ?? await silences.GetAsync(state.TargetId, cancellationToken),
            "incident.put" => preflight.Incidents.GetValueOrDefault(state.TargetId)
                ?? await incidents.GetAsync(state.TargetId, cancellationToken),
            _ => throw new InvalidOperationException("Unsupported sensitive Operations mutation kind.")
        };
        if (current is null)
            return new(state, StateApplyOutcome.Conflicting,
                "Sensitive mutation state is unavailable for recovery; manual reconciliation is required.");
        if (state.Kind == "alert.put" && state.CreateOnly)
            return StatesEqual(current, state)
                ? new(state, StateApplyOutcome.Applied, "Alert creation was already applied.")
                : new(state, StateApplyOutcome.Skipped, "Alert target already exists with a different state.");
        if (CurrentRevision(current) < state.Revision)
            return new(state, StateApplyOutcome.Conflicting,
                "Sensitive mutation state is unavailable for recovery; manual reconciliation is required.");
        return StatesEqual(current, state)
            ? new(state, StateApplyOutcome.Applied, "State mutation was already applied.")
            : new(state, StateApplyOutcome.Skipped,
                $"State revision {CurrentRevision(current)} supersedes revision {state.Revision}.");
    }

    private async Task<StateApplyResult> EvaluateAlertAsync(OpsStateMutation state,
        PreflightState preflight, CancellationToken cancellationToken)
    {
        var alert = JsonSerializer.Deserialize<AlertRecord>(state.StateJson!)
            ?? throw new InvalidOperationException("Alert mutation state is missing.");
        var current = preflight.Alerts.GetValueOrDefault(state.TargetId)
            ?? await alerts.GetAsync(state.TargetId, cancellationToken);
        if (state.CreateOnly)
        {
            if (current is not null)
                return StatesEqual(current, state)
                    ? new(state, StateApplyOutcome.Applied, "Alert creation was already applied.")
                    : new(state, StateApplyOutcome.Skipped, "Alert target already exists with a different state.");
            var duplicate = (await alerts.GetAllAsync(cancellationToken)).Concat(preflight.PendingAlerts).Any(item =>
                string.Equals(item.Fingerprint, alert.Fingerprint, StringComparison.Ordinal)
                && item.Status != "Resolved");
            if (duplicate)
                return new(state, StateApplyOutcome.Conflicting,
                    "An active alert already exists for this fingerprint.");
        }
        else if (current is not null)
        {
            if (current.Revision >= alert.Revision)
                return StatesEqual(current, state)
                    ? new(state, StateApplyOutcome.Applied, "Alert mutation was already applied.")
                    : new(state, StateApplyOutcome.Skipped,
                        $"Alert revision {current.Revision} supersedes revision {alert.Revision}.");
            if (current.Status == "Resolved")
                return new(state, StateApplyOutcome.Conflicting,
                    "Resolved alerts cannot be changed by a later mutation.");
        }
        return new(state, StateApplyOutcome.Applied, "Alert mutation applied.", alert, WriteRequired: true);
    }

    private async Task<StateApplyResult> EvaluateSilenceAsync(OpsStateMutation state,
        PreflightState preflight, CancellationToken cancellationToken)
    {
        var silence = JsonSerializer.Deserialize<AlertSilenceRecord>(state.StateJson!)
            ?? throw new InvalidOperationException("Silence mutation state is missing.");
        var current = preflight.Silences.GetValueOrDefault(state.TargetId)
            ?? await silences.GetAsync(state.TargetId, cancellationToken);
        if (current is not null && current.Revision >= silence.Revision)
            return StatesEqual(current, state)
                ? new(state, StateApplyOutcome.Applied, "Silence mutation was already applied.")
                : new(state, StateApplyOutcome.Skipped,
                    $"Silence revision {current.Revision} supersedes revision {silence.Revision}.");
        return new(state, StateApplyOutcome.Applied, "Silence mutation applied.", silence, WriteRequired: true);
    }

    private async Task<StateApplyResult> EvaluateSloAsync(OpsStateMutation state,
        PreflightState preflight, CancellationToken cancellationToken)
    {
        var slo = JsonSerializer.Deserialize<SloDefinition>(state.StateJson!)
            ?? throw new InvalidOperationException("SLO mutation state is missing.");
        var current = preflight.Slos.GetValueOrDefault(state.TargetId)
            ?? await slos.GetAsync(state.TargetId, cancellationToken);
        if (current is not null && current.Version >= slo.Version)
            return StatesEqual(current, state)
                ? new(state, StateApplyOutcome.Applied, "SLO mutation was already applied.")
                : new(state, StateApplyOutcome.Skipped,
                    $"SLO version {current.Version} supersedes version {slo.Version}.");
        return new(state, StateApplyOutcome.Applied, "SLO mutation applied.", slo, WriteRequired: true);
    }

    private async Task<StateApplyResult> EvaluateIncidentAsync(OpsStateMutation state,
        PreflightState preflight, CancellationToken cancellationToken)
    {
        var incident = JsonSerializer.Deserialize<PlatformIncident>(state.StateJson!)
            ?? throw new InvalidOperationException("Incident mutation state is missing.");
        var current = preflight.Incidents.GetValueOrDefault(state.TargetId)
            ?? await incidents.GetAsync(state.TargetId, cancellationToken);
        if (current is not null && current.Revision >= incident.Revision)
            return StatesEqual(current, state)
                ? new(state, StateApplyOutcome.Applied, "Incident mutation was already applied.")
                : new(state, StateApplyOutcome.Skipped,
                    $"Incident revision {current.Revision} supersedes revision {incident.Revision}.");
        return new(state, StateApplyOutcome.Applied, "Incident mutation applied.", incident, WriteRequired: true);
    }

    private static void TrackPendingState(PreflightState preflight, StateApplyResult result)
    {
        if (!result.WriteRequired) return;
        switch (result.Value)
        {
            case AlertRecord alert:
                preflight.Alerts[result.State.TargetId] = alert;
                preflight.PendingAlerts.Add(alert);
                break;
            case AlertSilenceRecord silence:
                preflight.Silences[result.State.TargetId] = silence;
                break;
            case SloDefinition slo:
                preflight.Slos[result.State.TargetId] = slo;
                break;
            case PlatformIncident incident:
                preflight.Incidents[result.State.TargetId] = incident;
                break;
        }
    }

    private async Task WriteStateAsync(StateApplyResult result, CancellationToken cancellationToken)
    {
        switch (result.State.Kind)
        {
            case "alert.put":
                await WriteAlertAsync((AlertRecord)result.Value!);
                break;
            case "silence.put":
                await WriteSilenceAsync((AlertSilenceRecord)result.Value!);
                break;
            case "slo.put":
                await WriteSloAsync((SloDefinition)result.Value!);
                break;
            case "incident.put":
                await WriteIncidentAsync((PlatformIncident)result.Value!);
                break;
            default:
                throw new InvalidOperationException("Unsupported Operations mutation kind.");
        }

        Task WriteAlertAsync(AlertRecord alert) => alerts.PutAsync(result.State.TargetId, alert, cancellationToken);
        Task WriteSilenceAsync(AlertSilenceRecord silence) => silences.PutAsync(result.State.TargetId, silence, cancellationToken);
        Task WriteSloAsync(SloDefinition slo) => slos.PutAsync(result.State.TargetId, slo, cancellationToken);
        Task WriteIncidentAsync(PlatformIncident incident) => incidents.PutAsync(result.State.TargetId, incident, cancellationToken);
    }

    private static long CurrentRevision(object state) => state switch
    {
        AlertRecord alert => alert.Revision,
        AlertSilenceRecord silence => silence.Revision,
        PlatformIncident incident => incident.Revision,
        _ => throw new InvalidOperationException("Unsupported Operations mutation state.")
    };

    private static bool StatesEqual(object? current, OpsStateMutation state)
    {
        if (current is null || string.IsNullOrWhiteSpace(state.StateJson)) return false;
        var currentJson = JsonSerializer.Serialize(current);
        if (!string.IsNullOrWhiteSpace(state.StateSha256))
            return string.Equals(Hash(currentJson), state.StateSha256, StringComparison.OrdinalIgnoreCase);
        return JsonNode.DeepEquals(Canonicalize(JsonNode.Parse(currentJson)), Canonicalize(JsonNode.Parse(state.StateJson)));
    }

    private static string CanonicalJson(object value)
    {
        var node = JsonNode.Parse(JsonSerializer.Serialize(value))
            ?? throw new InvalidOperationException("Mutation payload is missing.");
        return Canonicalize(node)!.ToJsonString();
    }

    private static JsonNode? Canonicalize(JsonNode? node)
    {
        if (node is null) return null;
        if (node is JsonObject obj)
            return new JsonObject(obj.OrderBy(property => property.Key, StringComparer.Ordinal)
                .Select(property => new KeyValuePair<string, JsonNode?>(property.Key, Canonicalize(property.Value))));
        if (node is JsonArray array)
            return new JsonArray(array.Select(Canonicalize).ToArray());
        return node.DeepClone();
    }

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
}
