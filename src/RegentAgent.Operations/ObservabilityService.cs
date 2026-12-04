using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RegentAgent.Contracts.Operations;
using RegentAgent.Observability;
using RegentAgent.Storage;

namespace RegentAgent.Operations;

public sealed class ObservabilityService(
    JsonDocumentStore<SloDefinition> slos,
    JsonDocumentStore<TelemetrySample> samples,
    JsonDocumentStore<AlertRecord> alerts,
    JsonDocumentStore<AlertSilenceRecord> silences,
    TimeProvider clock,
    ObservabilityOptions? observabilityOptions = null,
    JsonDocumentStore<OpsAuditRecord>? audits = null,
    OpsMutationJournal? journal = null,
    OpsCursorPager? pager = null,
    JsonDocumentStore<TelemetryBatchRecord>? batches = null,
    ILogger<ObservabilityService>? logger = null,
    TelemetryQueueOptions? telemetryOptions = null)
{
    private static readonly TimeSpan SampleRetention = TimeSpan.FromDays(30);
    private readonly TelemetryQueueOptions queueOptions = telemetryOptions ?? new TelemetryQueueOptions();
    private readonly SemaphoreSlim sampleGate = new(1, 1);
    private Task? unresolvedStorageOperation;
    private readonly OpsCursorPager cursorPager = pager ?? new OpsCursorPager(clock, new OpsCursorSigner(), new OpsSnapshotStore(clock));
    private static readonly string[] SloSorts = ["name", "metric", "target", "windowDays", "minimumSampleCount", "version", "id"];
    private static readonly string[] AlertSorts = ["updatedAt", "createdAt", "level", "status", "sloName", "id"];
    private static readonly string[] SilenceSorts = ["expiresAt", "createdAt", "fingerprint", "id"];
    private static readonly string[] EvaluationSorts = ["name", "actual", "target", "level", "status", "id"];
    private static readonly string[] AlertStatuses = ["Firing", "Acknowledged", "Silenced", "Resolved"];
    private static readonly string[] EvaluationStatuses = ["Healthy", "Breaching", "Unknown"];

    public ObservabilityProfile GetProfile() => new()
    {
        Mode = observabilityOptions?.Profile ?? "local",
        ServiceName = observabilityOptions?.ServiceName ?? "regent-agent",
        ElasticEnabled = string.Equals(observabilityOptions?.Profile, "elastic", StringComparison.OrdinalIgnoreCase),
        MetricIntervalSeconds = observabilityOptions?.MetricIntervalSeconds ?? 15
    };

    public async Task EnsureSloAsync(SloDefinition slo, CancellationToken cancellationToken)
    {
        var normalized = NormalizeSlo(slo);
        await ReconcilePendingAsync(cancellationToken);
        if (await slos.GetAsync(normalized.Name, cancellationToken) is null)
            await SaveSloAsync(new SloUpsertRequest
            {
                Name = normalized.Name,
                Metric = normalized.Metric,
                Target = normalized.Target,
                WindowDays = normalized.WindowDays,
                MinimumSampleCount = normalized.MinimumSampleCount,
                Dimension = normalized.Dimension,
                TenantId = normalized.TenantId,
                ServiceName = normalized.ServiceName
            }, "system", null, null, cancellationToken);
    }

    public async Task<SloDefinition> SaveSloAsync(SloUpsertRequest request, string operatorId, string? requestId,
        string? ifMatch, CancellationToken cancellationToken)
    {
        var normalized = NormalizeSlo(request);
        operatorId = OpsValidation.OperatorId(operatorId);
        await ReconcilePendingAsync(cancellationToken);
        using var lease = await OpsConcurrency.AcquireAsync($"slo:{normalized.Name}", cancellationToken);
        var current = await slos.GetAsync(normalized.Name, cancellationToken);
        var exists = current is { Deleted: false };
        if (exists)
        {
            var expectedVersion = OpsConcurrency.ParseIfMatch(ifMatch);
            if (request.ExpectedVersion != expectedVersion || current!.Version != expectedVersion)
                throw OpsConcurrency.VersionConflict("SLO");
        }
        else if (!string.IsNullOrWhiteSpace(ifMatch) || request.ExpectedVersion is not null)
        {
            throw OpsConcurrency.VersionConflict("SLO");
        }

        if (exists && AttributionChanged(current!, normalized)
            && (await alerts.GetAllAsync(cancellationToken)).Any(item =>
                item.SloName == normalized.Name && item.Status != "Resolved"))
            throw new OpsRequestException(StatusCodes.Status409Conflict, OpsErrorCodes.InvalidTransition,
                "Resolve active alerts before changing the SLO metric or dimensions.");

        var saved = new SloDefinition
        {
            Name = normalized.Name,
            Metric = normalized.Metric,
            Target = normalized.Target,
            WindowDays = normalized.WindowDays,
            MinimumSampleCount = normalized.MinimumSampleCount,
            Dimension = normalized.Dimension,
            TenantId = normalized.TenantId,
            ServiceName = normalized.ServiceName,
            Version = current is null ? 1 : current.Version + 1,
            Deleted = false,
            DeletedAt = null
        };
        var action = current is null || current.Deleted ? "observability.slo_created" : "observability.slo_updated";
        var audit = CreateAudit(operatorId, action, saved.Name, requestId, $"observability.slo:{saved.Name}:{saved.Version}",
            afterStatus: "Active", details: new Dictionary<string, string?>
            {
                ["request_id"] = requestId,
                ["metric"] = saved.Metric,
                ["target"] = saved.Target.ToString(),
                ["window_days"] = saved.WindowDays.ToString(),
                ["minimum_sample_count"] = saved.MinimumSampleCount.ToString(),
                ["dimension"] = saved.Dimension,
                ["tenant_id"] = saved.TenantId,
                ["service_name"] = saved.ServiceName,
                ["version"] = saved.Version.ToString()
            });
        var state = OpsMutationJournal.State("slo.put", saved.Name, saved.Version, saved,
            createOnly: current is null, auditIds: [audit.Id]);
        if (journal is not null)
            await journal.CommitAsync(OpsMutationJournal.MutationId($"slo:{saved.Name}:{saved.Version}", [state], [audit]),
                [state], [audit], cancellationToken);
        else
        {
            await slos.PutAsync(saved.Name, saved, cancellationToken);
            if (audits is not null) await OpsAuditWriter.WriteAsync(audits, audit, cancellationToken);
        }
        return saved;
    }

    public async Task<SloDefinitionSnapshot> ListSlosAsync(OpsListQuery query, string operatorId,
        CancellationToken cancellationToken)
    {
        operatorId = OpsValidation.OperatorId(operatorId);
        await ReconcilePendingAsync(cancellationToken);
        var normalized = OpsCursorPager.Normalize(query, "slos", SloSorts, "name", "asc");
        var items = (await slos.GetAllAsync(cancellationToken))
            .Where(item => !item.Deleted)
            .Where(item => MatchesSearch(item, normalized.Search))
            .ToArray();
        var page = await cursorPager.PageAsync(items, normalized, operatorId, "slos",
            item => item.Name, item => SloCursorKey(item, normalized.Sort), cancellationToken);
        return new SloDefinitionSnapshot(page.Items, page.SnapshotAt, page.NextCursor, page.MatchedTotal, page.Truncated);
    }

    public Task<SloDefinitionSnapshot> ListSlosAsync(int? limit, CancellationToken cancellationToken) =>
        ListSlosAsync(new OpsListQuery(Limit: limit), "system", cancellationToken);

    public async Task<SloDefinition> GetSloAsync(string name, CancellationToken cancellationToken)
    {
        var normalized = OpsValidation.RequiredText(name, "SLO name", 128);
        await ReconcilePendingAsync(cancellationToken);
        var stored = await slos.GetAsync(normalized, cancellationToken);
        return stored is { Deleted: false }
            ? stored
            : throw new KeyNotFoundException("SLO definition not found.");
    }

    public async Task DeleteSloAsync(string name, string operatorId, string? requestId,
        string? ifMatch, CancellationToken cancellationToken)
    {
        var normalized = OpsValidation.RequiredText(name, "SLO name", 128);
        operatorId = OpsValidation.OperatorId(operatorId);
        await ReconcilePendingAsync(cancellationToken);
        using var lease = await OpsConcurrency.AcquireAsync($"slo:{normalized}", cancellationToken);
        var current = await slos.GetAsync(normalized, cancellationToken);
        if (current is not { Deleted: false }) throw new KeyNotFoundException("SLO definition not found.");
        var expectedVersion = OpsConcurrency.ParseIfMatch(ifMatch);
        if (current.Version != expectedVersion) throw OpsConcurrency.VersionConflict("SLO");
        var activeAlerts = (await alerts.GetAllAsync(cancellationToken))
            .Where(item => item.SloName == normalized && item.Status != "Resolved")
            .ToArray();
        if (activeAlerts.Length > 0)
            throw new OpsRequestException(StatusCodes.Status409Conflict, OpsErrorCodes.InvalidTransition,
                "Resolve or cancel active alerts before deleting the SLO.");

        var deleted = new SloDefinition
        {
            Name = current.Name,
            Metric = current.Metric,
            Target = current.Target,
            WindowDays = current.WindowDays,
            MinimumSampleCount = current.MinimumSampleCount,
            Dimension = current.Dimension,
            TenantId = current.TenantId,
            ServiceName = current.ServiceName,
            Version = current.Version + 1,
            Deleted = true,
            DeletedAt = clock.GetUtcNow()
        };
        var audit = CreateAudit(operatorId, "observability.slo_deleted", normalized, requestId,
            $"observability.slo:{normalized}:{deleted.Version}", beforeStatus: "Active", afterStatus: "Deleted",
            details: new Dictionary<string, string?>
            {
                ["request_id"] = requestId,
                ["version"] = deleted.Version.ToString(),
                ["tenant_id"] = deleted.TenantId,
                ["service_name"] = deleted.ServiceName,
                ["deleted_at"] = deleted.DeletedAt?.ToString("O")
            });
        var state = OpsMutationJournal.State("slo.put", normalized, deleted.Version, deleted,
            auditIds: [audit.Id]);
        if (journal is not null)
            await journal.CommitAsync(OpsMutationJournal.MutationId($"slo:{normalized}:{deleted.Version}", [state], [audit]),
                [state], [audit], cancellationToken);
        else
        {
            await slos.PutAsync(normalized, deleted, cancellationToken);
            if (audits is not null) await OpsAuditWriter.WriteAsync(audits, audit, cancellationToken);
        }
    }

    public async Task RecordSampleAsync(TelemetrySample sample, string? requestId,
        CancellationToken cancellationToken)
    {
        var normalized = NormalizeTelemetrySample(sample);
        await WithSampleGateAsync(async token =>
        {
            await ReconcilePendingAsync(token);
            var observedAt = clock.GetUtcNow();
            await MaintainPendingBatchesAsync(observedAt, token);
            normalized.ObservedAt = observedAt;
            normalized.Untrusted = false;
            await EnforceRetainedCapacityAsync(1, token);
            await samples.PutAsync(normalized.Id, normalized, token);
            await EvaluateAndSyncAsync(clock.GetUtcNow(), "system", requestId, token);
        }, cancellationToken);
        await RecoverStrandedPendingBatchesAsync(cancellationToken);
    }

    public Task RecordSampleAsync(TelemetrySample sample, CancellationToken cancellationToken) =>
        RecordSampleAsync(sample, null, cancellationToken);

    public Task RecordBrowserBatchAsync(BrowserTelemetryBatch batch, string? requestId,
        CancellationToken cancellationToken) =>
        RecordBrowserBatchAsync(batch, requestId, null, cancellationToken);

    public async Task RecordBrowserBatchAsync(BrowserTelemetryBatch batch, string? requestId,
        string? idempotencyKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(batch);
        var serviceName = OpsValidation.RequiredText(batch.ServiceName, "Service name", 128);
        var release = NormalizeOptionalTelemetryText(batch.Release, "Release", 128);
        if (batch.Samples is null || batch.Samples.Count is 0 or > 50)
            throw OpsValidation.InvalidArgument("Browser telemetry batch must contain between 1 and 50 samples.");
        if (!string.IsNullOrWhiteSpace(idempotencyKey) && idempotencyKey.Length > 200)
            throw OpsValidation.InvalidArgument("Idempotency-Key must be at most 200 characters.");

        // Complete validation before reconciliation or sample persistence can produce side effects.
        var normalizedSamples = new List<TelemetrySample>(batch.Samples.Count);
        foreach (var sample in batch.Samples)
        {
            if (sample is null)
                throw OpsValidation.InvalidArgument("Browser telemetry samples must not be null.");
            var normalized = NormalizeTelemetrySample(new TelemetrySample
            {
                Metric = sample.Metric,
                Value = sample.Value,
                Success = sample.Success,
                ServiceName = serviceName,
                TraceId = sample.TraceId,
                Detail = NormalizeOptionalTelemetryText(sample.Detail, "Detail", 256),
                Release = release,
                Untrusted = true
            });
            if (!BrowserTelemetryPolicy.IsAllowedMetric(normalized.Metric))
                throw OpsValidation.InvalidArgument("Browser telemetry metric is not allowed.");
            normalizedSamples.Add(normalized);
        }

        await RecordNormalizedBatchAsync(normalizedSamples, requestId, idempotencyKey, cancellationToken);
    }

    private static TelemetrySample NormalizeTelemetrySample(TelemetrySample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        // Sample IDs are server-owned; retries and caller-supplied IDs must never address historical rows.
        sample.Id = Guid.NewGuid().ToString("N");
        sample.Metric = OpsValidation.RequiredText(sample.Metric, "Metric", 128);
        sample.ServiceName = OpsValidation.RequiredText(sample.ServiceName, "Service name", 128);
        sample.TenantId = sample.TenantId?.Trim() ?? string.Empty;
        if (sample.TenantId.Length > 128 || sample.TraceId?.Length > 128 || sample.Id.Length > 128)
            throw OpsValidation.InvalidArgument("Telemetry sample identifiers are invalid.");
        sample.Detail = NormalizeOptionalTelemetryText(sample.Detail, "Detail", 256);
        sample.Release = NormalizeOptionalTelemetryText(sample.Release, "Release", 128);
        return sample;
    }

    private static string? NormalizeOptionalTelemetryText(string? value, string field, int maximumLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var normalized = value.Trim();
        return normalized.Length > maximumLength
            ? throw OpsValidation.InvalidArgument($"{field} must be at most {maximumLength} characters.")
            : normalized;
    }

    private async Task RecordNormalizedBatchAsync(IReadOnlyList<TelemetrySample> normalizedSamples,
        string? requestId, string? idempotencyKey, CancellationToken cancellationToken)
    {
        var key = string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim();
        var batchId = key is null ? Guid.NewGuid().ToString("N") : $"telemetry:{Hash(key)}";
        var payloadHash = BatchPayloadHash(normalizedSamples);
        var batchStore = batches ?? throw new InvalidOperationException("Telemetry batch storage is not configured.");

        var accepted = false;
        await WithSampleGateAsync(async token =>
        {
            // Browser samples stay isolated from evaluation, but accepting them still requires healthy downstream storage.
            await ValidateBrowserIngestStorageAsync(token);
            await ReconcilePendingAsync(token);
            var observedAt = clock.GetUtcNow();
            await MaintainPendingBatchesAsync(observedAt, token);
            var batch = await batchStore.GetAsync(batchId, token);
            if (batch is not null)
            {
                if (!string.Equals(batch.PayloadHash, payloadHash, StringComparison.Ordinal))
                    throw TelemetryBatchConflict();
            }
            else
            {
                if (key is not null)
                {
                    var deterministicIds = Enumerable.Range(0, normalizedSamples.Count)
                        .Select(index => Hash($"{batchId}:{index}")).ToArray();
                    var storedIds = (await samples.GetAllAsync(token))
                        .Select(sample => sample.Id).ToHashSet(StringComparer.Ordinal);
                    // A pruned completed intent must not be recreated when its deterministic samples still exist.
                    if (deterministicIds.Any(storedIds.Contains)) throw TelemetryBatchConflict();
                    for (var index = 0; index < normalizedSamples.Count; index++)
                        normalizedSamples[index].Id = deterministicIds[index];
                }

                foreach (var sample in normalizedSamples) sample.ObservedAt = observedAt;
                await RecoverPendingBatchesBeforeCapacityAsync(token);
                await EnforceRetainedCapacityAsync(normalizedSamples.Count, token);
                await EnforcePendingCapacityAsync(normalizedSamples, token);
                batch = new TelemetryBatchRecord
                {
                    Id = batchId,
                    IdempotencyKey = key,
                    PayloadHash = payloadHash,
                    SampleIds = normalizedSamples.Select(sample => sample.Id).ToArray(),
                    Samples = normalizedSamples.Select(CopySample).ToArray(),
                    ObservedAt = observedAt,
                    CreatedAt = observedAt,
                    CommitState = TelemetryBatchCommitState.Pending
                };
                await batchStore.PutAsync(batchId, batch, token);
            }

            if (!await EnsureBatchCommittedAsync(batch, normalizedSamples, observedAt, token))
                throw TelemetryBatchConflict();
            if (batch.EvaluatedAt is null)
            {
                // Public browser diagnostics must never trigger authoritative SLO or alert transitions.
                await CompletePendingBatchesAsync(clock.GetUtcNow(), token);
            }
            accepted = true;
        }, cancellationToken);

        if (accepted) await RecoverStrandedPendingBatchesAsync(cancellationToken);
    }

    private async Task ValidateBrowserIngestStorageAsync(CancellationToken cancellationToken)
    {
        await slos.GetAllAsync(cancellationToken);
        await alerts.GetAllAsync(cancellationToken);
        await silences.GetAllAsync(cancellationToken);
    }

    private async Task RecoverStrandedPendingBatchesAsync(CancellationToken cancellationToken)
    {
        if (batches is null) return;
        try
        {
            var hasPending = (await batches.GetAllAsync(cancellationToken)).Any(record =>
                record.EvaluatedAt is null && record.QuarantinedAt is null);
            if (hasPending) await RecoverPendingBatchesAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger?.LogWarning("Pending telemetry batch recovery after intake skipped: {Reason}",
                RecoveryFailureReason(exception));
        }
    }

    public async Task RecoverPendingBatchesAsync(CancellationToken cancellationToken)
    {
        if (batches is null) return;
        await WithSampleGateAsync(token => RecoverPendingBatchesCoreAsync(token), cancellationToken);
    }

    private async Task RecoverPendingBatchesBeforeCapacityAsync(CancellationToken cancellationToken)
    {
        if (batches is null) return;
        var hasPending = (await batches.GetAllAsync(cancellationToken)).Any(record =>
            record.EvaluatedAt is null && record.QuarantinedAt is null);
        if (hasPending) await RecoverPendingBatchesCoreAsync(cancellationToken);
    }

    private async Task RecoverPendingBatchesCoreAsync(CancellationToken cancellationToken)
    {
        if (batches is null) return;
        var now = clock.GetUtcNow();
        TelemetryBatchRecord[] pending;
        try
        {
            await MaintainPendingBatchesAsync(now, cancellationToken);
            pending = (await batches.GetAllAsync(cancellationToken))
                .Where(record => record.EvaluatedAt is null && record.QuarantinedAt is null).ToArray();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger?.LogWarning("Pending telemetry batch recovery skipped: {Reason}",
                RecoveryFailureReason(exception));
            return;
        }

        var committed = false;
        foreach (var record in pending.Take(queueOptions.PendingBatchLimit))
        {
            try
            {
                if (await EnsureBatchCommittedAsync(record, null, now, cancellationToken)) committed = true;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                var reason = RecoveryFailureReason(exception);
                logger?.LogWarning("Pending telemetry batch {BatchId} skipped: {Reason}", record.Id, reason);
                if (exception is OpsRequestException { Code: OpsErrorCodes.TelemetryBackpressure }
                    or JsonStorageException or IOException or UnauthorizedAccessException)
                    continue;
                try
                {
                    await QuarantineBatchAsync(record, reason, cancellationToken, now);
                }
                catch (Exception quarantineException) when (quarantineException is not OperationCanceledException)
                {
                    logger?.LogWarning("Pending telemetry batch {BatchId} quarantine failed: {Reason}",
                        record.Id, RecoveryFailureReason(quarantineException));
                    continue;
                }
                try
                {
                    await DeleteIntentOwnedSamplesAsync(record, cancellationToken);
                }
                catch (Exception cleanupException) when (cleanupException is not OperationCanceledException)
                {
                    logger?.LogWarning("Pending telemetry batch {BatchId} sample cleanup failed: {Reason}",
                        record.Id, RecoveryFailureReason(cleanupException));
                }
            }
        }

        if (!committed) return;
        try
        {
            await CompletePendingBatchesAsync(clock.GetUtcNow(), cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger?.LogWarning("Pending telemetry batch completion skipped: {Reason}",
                RecoveryFailureReason(exception));
        }
    }

    private async Task QuarantineBatchAsync(TelemetryBatchRecord record, string reason,
        CancellationToken cancellationToken, DateTimeOffset? quarantinedAt = null)
    {
        if (batches is null) return;
        try
        {
            await batches.PutAsync(record.Id, record with
            {
                QuarantinedAt = quarantinedAt ?? clock.GetUtcNow(),
                QuarantineReason = reason
            }, cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            try
            {
                var persisted = await batches.GetAsync(record.Id, cancellationToken);
                if (persisted is { QuarantinedAt: not null })
                    await DeleteIntentOwnedSamplesAsync(persisted, cancellationToken);
            }
            catch (Exception cleanupException) when (cleanupException is not OperationCanceledException)
            {
                logger?.LogWarning("Pending telemetry batch {BatchId} uncertain quarantine cleanup failed: {Reason}",
                    record.Id, RecoveryFailureReason(cleanupException));
            }
            throw;
        }
    }

    private async Task DeleteIntentOwnedSamplesAsync(TelemetryBatchRecord record,
        CancellationToken cancellationToken)
    {
        // Duplicate or empty identities do not establish ownership and must never broaden deletion.
        if (!HasVerifiedSampleOwnership(record)) return;
        await samples.DeleteAllAsync(record.SampleIds ?? [], cancellationToken);
    }

    private static bool HasVerifiedSampleOwnership(TelemetryBatchRecord record)
    {
        var expectedIds = record.SampleIds ?? [];
        return expectedIds.Count > 0
            && expectedIds.Distinct(StringComparer.Ordinal).Count() == expectedIds.Count;
    }

    private static IReadOnlyList<string> CandidateSampleIds(TelemetryBatchRecord record) =>
        (record.SampleIds ?? []).Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal).ToArray();

    private static string RecoveryFailureReason(Exception exception) => exception switch
    {
        OpsRequestException => "intent_conflict",
        JsonException => "corrupt_record",
        JsonStorageException { InnerException: JsonException } => "corrupt_storage",
        JsonStorageException or IOException or UnauthorizedAccessException => "storage_unavailable",
        _ => "invalid_record"
    };

    private async Task<bool> EnsureBatchCommittedAsync(TelemetryBatchRecord batch,
        IReadOnlyList<TelemetrySample>? retrySamples, DateTimeOffset? now,
        CancellationToken cancellationToken)
    {
        if (batch.QuarantinedAt is not null) return true;
        var expectedIds = (batch.SampleIds ?? []).ToArray();
        if (expectedIds.Length == 0 || expectedIds.Distinct(StringComparer.Ordinal).Count() != expectedIds.Length)
            throw TelemetryBatchConflict();

        var storedSamples = await samples.GetAllAsync(cancellationToken);
        var existing = expectedIds.Select(id => storedSamples.FirstOrDefault(sample => sample.Id == id)).ToArray();
        var existingCount = existing.Count(sample => sample is not null);
        if (existingCount == expectedIds.Length)
        {
            var committed = existing.Cast<TelemetrySample>().ToArray();
            if (!SamplesMatchIntent(batch, committed))
                throw TelemetryBatchConflict();
            var trustUpgrades = committed.Where(sample => !sample.Untrusted).ToArray();
            if (trustUpgrades.Length > 0)
            {
                foreach (var sample in trustUpgrades) sample.Untrusted = true;
                await samples.PutAllAsync(trustUpgrades.ToDictionary(sample => sample.Id, StringComparer.Ordinal),
                    cancellationToken);
            }
        }
        else if (existingCount != 0)
        {
            throw TelemetryBatchConflict();
        }

        var currentTime = now ?? clock.GetUtcNow();
        if (BatchObservedAt(batch) <= currentTime - SampleRetention)
        {
            await QuarantineBatchAsync(batch, "retention_expired", cancellationToken, currentTime);
            await samples.DeleteAllAsync(expectedIds, cancellationToken);
            return true;
        }

        if (existingCount == 0 && IsBatchCommitted(batch)) throw TelemetryBatchConflict();
        if (existingCount == 0)
        {
            var samplesToStore = batch.Samples is { } intentSamples
                ? ValidateIntentSamples(batch, intentSamples)
                : retrySamples is null ? null : BindSamplesToBatch(batch, retrySamples);
            if (samplesToStore is null)
            {
                await QuarantineBatchAsync(batch, "payload_unavailable", cancellationToken, currentTime);
                return true;
            }
            await EnforceRetainedCapacityAsync(samplesToStore.Count, cancellationToken);
            var untrustedSamples = samplesToStore.Select(sample =>
            {
                sample.Untrusted = true;
                return sample;
            }).ToArray();
            await samples.PutAllAsync(untrustedSamples.ToDictionary(sample => sample.Id, StringComparer.Ordinal),
                cancellationToken);
        }

        if (!IsBatchCommitted(batch))
            await batches!.PutAsync(batch.Id, batch with { CommitState = TelemetryBatchCommitState.Committed },
                cancellationToken);
        return true;
    }

    private static IReadOnlyList<TelemetrySample> ValidateIntentSamples(TelemetryBatchRecord batch,
        IReadOnlyList<TelemetrySample> samples)
    {
        if (!SamplesMatchIntent(batch, samples)) throw TelemetryBatchConflict();
        return samples;
    }

    private static IReadOnlyList<TelemetrySample> BindSamplesToBatch(TelemetryBatchRecord batch,
        IReadOnlyList<TelemetrySample> samples)
    {
        if (samples.Count != batch.SampleIds.Count) throw TelemetryBatchConflict();
        var observedAt = BatchObservedAt(batch);
        var bound = samples.Select((sample, index) =>
        {
            var copy = CopySample(sample);
            copy.Id = batch.SampleIds[index];
            copy.ObservedAt = observedAt;
            return copy;
        }).ToArray();
        if (!string.Equals(BatchPayloadHash(bound), batch.PayloadHash, StringComparison.Ordinal))
            throw TelemetryBatchConflict();
        return bound;
    }

    private static bool SamplesMatchIntent(TelemetryBatchRecord batch, IReadOnlyList<TelemetrySample> samples)
    {
        if (samples.Count != batch.SampleIds.Count) return false;
        var observedAt = BatchObservedAt(batch);
        for (var index = 0; index < samples.Count; index++)
            if (!string.Equals(samples[index].Id, batch.SampleIds[index], StringComparison.Ordinal)
                || samples[index].ObservedAt != observedAt) return false;
        return string.Equals(BatchPayloadHash(samples), batch.PayloadHash, StringComparison.Ordinal);
    }

    private static DateTimeOffset BatchObservedAt(TelemetryBatchRecord batch) =>
        batch.ObservedAt == default ? batch.CreatedAt : batch.ObservedAt;

    private static bool IsBatchCommitted(TelemetryBatchRecord batch) =>
        batch.CommitState == TelemetryBatchCommitState.Committed || batch.EvaluatedAt is not null;

    private static TelemetrySample CopySample(TelemetrySample sample) => new()
    {
        Id = sample.Id,
        Metric = sample.Metric,
        Value = sample.Value,
        Success = sample.Success,
        ObservedAt = sample.ObservedAt,
        TenantId = sample.TenantId,
        ServiceName = sample.ServiceName,
        TraceId = sample.TraceId,
        Detail = sample.Detail,
        Release = sample.Release,
        Untrusted = sample.Untrusted
    };

    private static OpsRequestException TelemetryBatchConflict() => new(
        StatusCodes.Status409Conflict, OpsErrorCodes.IdempotencyConflict,
        "The idempotency key was already used with a different telemetry batch.");

    private async Task MaintainPendingBatchesAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (batches is null) return;
        await PruneCompletedBatchesAsync(now, cancellationToken);
        var cutoff = now - queueOptions.PendingAgeLimit;
        var expired = (await batches.GetAllAsync(cancellationToken))
            .Where(record => record.EvaluatedAt is null && record.QuarantinedAt is null)
            .Where(record => (record.CreatedAt == default ? record.ObservedAt : record.CreatedAt) <= cutoff)
            .ToArray();
        foreach (var record in expired)
            await QuarantineBatchAsync(record, "retention_expired", cancellationToken, now);
        await CleanupQuarantinedResidualSamplesAsync(cancellationToken);
        await PruneExpiredSamplesAsync(now, cancellationToken);
    }

    private async Task CleanupQuarantinedResidualSamplesAsync(CancellationToken cancellationToken)
    {
        var quarantined = (await batches!.GetAllAsync(cancellationToken))
            .Where(record => record.QuarantinedAt is not null && HasVerifiedSampleOwnership(record))
            .ToArray();
        if (quarantined.Length == 0) return;
        var storedIds = (await samples.GetAllAsync(cancellationToken))
            .Select(sample => sample.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var record in quarantined.Where(record =>
                     CandidateSampleIds(record).Any(storedIds.Contains)))
            await DeleteIntentOwnedSamplesAsync(record, cancellationToken);
    }

    private async Task EnforceRetainedCapacityAsync(int incomingCount, CancellationToken cancellationToken)
    {
        var retainedCount = (await samples.GetAllAsync(cancellationToken)).Count;
        if (incomingCount > queueOptions.RetainedSampleLimit - retainedCount)
            throw new OpsRequestException(StatusCodes.Status503ServiceUnavailable,
                OpsErrorCodes.TelemetryBackpressure,
                "Telemetry intake is under backpressure; retry later.", true);
    }

    private async Task EnforcePendingCapacityAsync(IReadOnlyList<TelemetrySample> incoming,
        CancellationToken cancellationToken)
    {
        if (batches is null) return;
        var pending = (await batches.GetAllAsync(cancellationToken))
            .Where(record => record.EvaluatedAt is null && record.QuarantinedAt is null)
            .ToArray();
        var pendingSamples = pending.Sum(record => (long)(record.SampleIds?.Count ?? 0));
        var pendingBytes = pending.Sum(record => BatchPayloadSize(record));
        var incomingBytes = JsonSerializer.SerializeToUtf8Bytes(incoming).Length;
        if (pending.Length >= queueOptions.PendingBatchLimit
            || incoming.Count > queueOptions.PendingSampleLimit - pendingSamples
            || incomingBytes > queueOptions.PendingPayloadByteLimit - pendingBytes)
            throw new OpsRequestException(StatusCodes.Status503ServiceUnavailable,
                OpsErrorCodes.TelemetryBackpressure,
                "Telemetry intake is under backpressure; retry later.", true);
    }

    private async Task PruneCompletedBatchesAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (batches is null) return;
        var cutoff = now - queueOptions.TerminalRetention;
        var expired = (await batches.GetAllAsync(cancellationToken))
            .Where(record => (record.EvaluatedAt ?? record.QuarantinedAt) is { } terminalAt
                && terminalAt < cutoff)
            .ToArray();
        if (expired.Length == 0) return;
        var storedSampleIds = (await samples.GetAllAsync(cancellationToken))
            .Select(sample => sample.Id).ToHashSet(StringComparer.Ordinal);
        // Ambiguous intents cannot be deleted safely, so retain their exclusion until candidate rows are gone.
        var expiredIds = expired
            .Where(record => record.QuarantinedAt is null
                || !CandidateSampleIds(record).Any(storedSampleIds.Contains))
            .Select(record => record.Id).ToArray();
        if (expiredIds.Length > 0) await batches.DeleteAllAsync(expiredIds, cancellationToken);
    }

    private async Task PruneExpiredSamplesAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var cutoff = now - SampleRetention;
        var expiredIds = (await samples.GetAllAsync(cancellationToken))
            .Where(sample => sample.ObservedAt <= cutoff)
            .Select(sample => sample.Id).ToArray();
        if (expiredIds.Length > 0) await samples.DeleteAllAsync(expiredIds, cancellationToken);
    }

    private async Task CompletePendingBatchesAsync(DateTimeOffset evaluatedAt,
        CancellationToken cancellationToken)
    {
        if (batches is null) return;
        var pending = (await batches.GetAllAsync(cancellationToken))
            .Where(record => record.EvaluatedAt is null && record.QuarantinedAt is null
                && IsBatchCommitted(record)).ToArray();
        foreach (var record in pending)
            await batches.PutAsync(record.Id, record with { EvaluatedAt = evaluatedAt }, cancellationToken);
        await PruneExpiredSamplesAsync(evaluatedAt, cancellationToken);
    }

    private static string BatchPayloadHash(IReadOnlyList<TelemetrySample> samples) =>
        Hash(JsonSerializer.Serialize(samples.Select(sample => new
        {
            sample.Metric,
            sample.Value,
            sample.Success,
            sample.ServiceName,
            sample.TenantId,
            sample.TraceId,
            sample.Detail,
            sample.Release
        })));

    private static int BatchPayloadSize(TelemetryBatchRecord record) =>
        JsonSerializer.SerializeToUtf8Bytes(record.Samples ?? (object)record.SampleIds).Length;

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    public Task RecordBrowserBatchAsync(BrowserTelemetryBatch batch, CancellationToken cancellationToken) =>
        RecordBrowserBatchAsync(batch, null, cancellationToken);

    public async Task<SloEvaluationSnapshot> GetEvaluationSnapshotAsync(OpsListQuery query, string operatorId,
        CancellationToken cancellationToken)
    {
        operatorId = OpsValidation.OperatorId(operatorId);
        return await WithSampleGateAsync(async token =>
        {
            await ReconcilePendingAsync(token);
            var normalized = OpsCursorPager.Normalize(query, "evaluations", EvaluationSorts, "name", "asc",
                EvaluationStatuses);
            var evaluatedAt = clock.GetUtcNow();
            var work = await CalculateEvaluationsAsync(evaluatedAt, token);
            var currentAlerts = await alerts.GetAllAsync(token);
            var currentSilences = await silences.GetAllAsync(token);
            var evaluations = work.Select(item => ApplyReadModel(item, currentAlerts, currentSilences, evaluatedAt))
                .Where(item => MatchesEvaluationFilter(item, normalized))
                .ToArray();
            var page = await cursorPager.PageAsync(evaluations, normalized, operatorId, "evaluations",
                item => item.Id, item => EvaluationCursorKey(item, normalized.Sort), token);
            return new SloEvaluationSnapshot(page.Items, page.SnapshotAt, page.NextCursor, page.MatchedTotal,
                page.Truncated);
        }, cancellationToken);
    }

    public Task<SloEvaluationSnapshot> GetEvaluationSnapshotAsync(int? limit, CancellationToken cancellationToken) =>
        GetEvaluationSnapshotAsync(new OpsListQuery(Limit: limit), "system", cancellationToken);

    public Task<SloEvaluationSnapshot> EvaluateAndSnapshotAsync(OpsListQuery query, string operatorId,
        string? requestId, CancellationToken cancellationToken)
    {
        operatorId = OpsValidation.OperatorId(operatorId);
        return EvaluateAndSnapshotCoreAsync(query, operatorId, requestId, cancellationToken);
    }

    private async Task<SloEvaluationSnapshot> EvaluateAndSnapshotCoreAsync(OpsListQuery query, string operatorId,
        string? requestId, CancellationToken cancellationToken) =>
        await WithSampleGateAsync(
            token => EvaluateAndSnapshotCoreWithoutGateAsync(query, operatorId, requestId, token), cancellationToken);

    private async Task<SloEvaluationSnapshot> EvaluateAndSnapshotCoreWithoutGateAsync(OpsListQuery query,
        string operatorId, string? requestId, CancellationToken cancellationToken)
    {
        await ReconcilePendingAsync(cancellationToken);
        var normalized = OpsCursorPager.Normalize(query, "evaluations", EvaluationSorts, "name", "asc",
            EvaluationStatuses);
        var evaluatedAt = clock.GetUtcNow();
        var allEvaluations = await EvaluateAndSyncAsync(evaluatedAt, operatorId, requestId, cancellationToken);
        var evaluations = allEvaluations.Where(item => MatchesEvaluationFilter(item, normalized)).ToArray();
        var page = await cursorPager.PageAsync(evaluations, normalized, operatorId, "evaluations",
            item => item.Id, item => EvaluationCursorKey(item, normalized.Sort), cancellationToken);
        var audit = CreateAudit(operatorId, "observability.evaluated", "observability", requestId,
            $"observability.evaluated:{Guid.NewGuid():N}", afterStatus: "Completed",
            details: new Dictionary<string, string?>
            {
                ["request_id"] = requestId,
                ["evaluated_count"] = allEvaluations.Count.ToString(),
                ["matched_total"] = page.MatchedTotal.ToString(),
                ["truncated"] = page.Truncated.ToString().ToLowerInvariant()
            });
        if (journal is not null)
            await journal.CommitAsync(OpsMutationJournal.MutationId($"evaluation:{operatorId}:{Guid.NewGuid():N}", [], [audit]),
                [], [audit], cancellationToken);
        else if (audits is not null)
            await OpsAuditWriter.WriteAsync(audits, audit, cancellationToken);
        return new SloEvaluationSnapshot(page.Items, page.SnapshotAt, page.NextCursor, page.MatchedTotal, page.Truncated);
    }

    public Task<SloEvaluationSnapshot> EvaluateAndSnapshotAsync(CancellationToken cancellationToken) =>
        EvaluateAndSnapshotAsync(new OpsListQuery(), "system", null, cancellationToken);

    public Task<IReadOnlyList<SloEvaluationDto>> EvaluateAsync(CancellationToken cancellationToken) =>
        EvaluateAsync(null, cancellationToken);

    public async Task<IReadOnlyList<SloEvaluationDto>> EvaluateAsync(string? requestId,
        CancellationToken cancellationToken) =>
        await WithSampleGateAsync(
            token => EvaluateAndSyncAsync(clock.GetUtcNow(), "system", requestId, token), cancellationToken);

    public async Task<IReadOnlyList<AlertRecord>> ListAlertsAsync(CancellationToken cancellationToken)
    {
        await ReconcilePendingAsync(cancellationToken);
        return (await alerts.GetAllAsync(cancellationToken))
            .OrderByDescending(item => item.UpdatedAt)
            .ThenByDescending(item => item.CreatedAt)
            .ThenBy(item => item.Id)
            .ToArray();
    }

    public async Task<AlertPage> ListAlertPageAsync(OpsListQuery query, string operatorId,
        CancellationToken cancellationToken)
    {
        operatorId = OpsValidation.OperatorId(operatorId);
        await ReconcilePendingAsync(cancellationToken);
        var normalized = OpsCursorPager.Normalize(query, "alerts", AlertSorts, "updatedAt", "desc", AlertStatuses);
        var items = (await alerts.GetAllAsync(cancellationToken))
            .Where(item => MatchesAlertFilter(item, normalized))
            .ToArray();
        var page = await cursorPager.PageAsync(items, normalized, operatorId, "alerts",
            item => item.Id.ToString(), item => AlertCursorKey(item, normalized.Sort), cancellationToken);
        return new AlertPage(page.Items, page.SnapshotAt, page.NextCursor, page.MatchedTotal, page.Truncated);
    }

    public Task<AlertPage> ListAlertPageAsync(int? limit, CancellationToken cancellationToken) =>
        ListAlertPageAsync(new OpsListQuery(Limit: limit), "system", cancellationToken);

    public async Task<AlertRecord> GetAlertAsync(Guid id, CancellationToken cancellationToken)
    {
        await ReconcilePendingAsync(cancellationToken);
        return await alerts.GetAsync(id.ToString(), cancellationToken)
            ?? throw new KeyNotFoundException("Alert not found.");
    }

    public async Task AcknowledgeAlertAsync(Guid id, string operatorId, string? requestId,
        CancellationToken cancellationToken)
    {
        operatorId = OpsValidation.OperatorId(operatorId);
        await ReconcilePendingAsync(cancellationToken);
        var existing = await alerts.GetAsync(id.ToString(), cancellationToken)
            ?? throw new KeyNotFoundException("Alert not found.");
        using var lease = await OpsConcurrency.AcquireAsync($"alert:{existing.Fingerprint}", cancellationToken);
        var alert = await alerts.GetAsync(id.ToString(), cancellationToken)
            ?? throw new KeyNotFoundException("Alert not found.");
        if (alert.Status == "Resolved")
            throw OpsValidation.InvalidTransition("Resolved alerts cannot be acknowledged.");
        if (alert.Status == "Acknowledged") return;
        var beforeStatus = alert.Status;
        var now = clock.GetUtcNow();
        alert.Status = "Acknowledged";
        alert.AcknowledgedAt = now;
        alert.AcknowledgedBy = operatorId;
        alert.UpdatedAt = now;
        alert.Revision++;
        AppendHistory(alert, operatorId, "acknowledged", "Acknowledged", now, requestId);
        var audit = CreateAlertAudit(operatorId, "observability.alert_acknowledged", alert, requestId,
            beforeStatus, "Alert acknowledged.", null);
        if (journal is not null)
        {
            var state = OpsMutationJournal.State("alert.put", alert.Id.ToString(), alert.Revision, alert,
                auditIds: [audit.Id]);
            await journal.CommitAsync(OpsMutationJournal.MutationId($"alert:{alert.Id}:{alert.Revision}", [state], [audit]),
                [state], [audit], cancellationToken);
        }
        else
        {
            await alerts.PutAsync(alert.Id.ToString(), alert, cancellationToken);
            if (audits is not null) await OpsAuditWriter.WriteAsync(audits, audit, cancellationToken);
        }
    }

    public async Task ResolveAlertAsync(Guid id, AlertResolutionRequest request, string operatorId,
        string? requestId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var resolution = OpsValidation.RequiredText(request.Resolution, "Resolution", 2000);
        operatorId = OpsValidation.OperatorId(operatorId);
        await ReconcilePendingAsync(cancellationToken);
        var existing = await alerts.GetAsync(id.ToString(), cancellationToken)
            ?? throw new KeyNotFoundException("Alert not found.");
        using var lease = await OpsConcurrency.AcquireAsync($"alert:{existing.Fingerprint}", cancellationToken);
        var alert = await alerts.GetAsync(id.ToString(), cancellationToken)
            ?? throw new KeyNotFoundException("Alert not found.");
        if (alert.Status == "Resolved")
            throw OpsValidation.InvalidTransition("Alert is already resolved.");
        var beforeStatus = alert.Status;
        var now = clock.GetUtcNow();
        alert.Status = "Resolved";
        alert.Resolution = resolution;
        alert.ResolvedBy = operatorId;
        alert.ResolvedAt = now;
        alert.UpdatedAt = now;
        alert.Revision++;
        AppendHistory(alert, operatorId, "resolved", resolution, now, requestId);
        var audit = CreateAlertAudit(operatorId, "observability.alert_resolved", alert, requestId,
            beforeStatus, resolution, null);
        if (journal is not null)
        {
            var state = OpsMutationJournal.State("alert.put", alert.Id.ToString(), alert.Revision, alert,
                auditIds: [audit.Id]);
            await journal.CommitAsync(OpsMutationJournal.MutationId($"alert:{alert.Id}:{alert.Revision}", [state], [audit]),
                [state], [audit], cancellationToken);
        }
        else
        {
            await alerts.PutAsync(alert.Id.ToString(), alert, cancellationToken);
            if (audits is not null) await OpsAuditWriter.WriteAsync(audits, audit, cancellationToken);
        }
    }

    public async Task<AlertSilenceRecord> SilenceAlertAsync(AlertSilenceRequest request, string operatorId,
        string? requestId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var fingerprint = OpsValidation.RequiredText(request.Fingerprint, "Fingerprint", 256);
        var reason = OpsValidation.RequiredText(request.Reason, "Reason", 1000);
        operatorId = OpsValidation.OperatorId(operatorId);
        if (request.Minutes is < 1 or > 1440)
            throw OpsValidation.InvalidArgument("Silence expiry must be between 1 and 1440 minutes.");
        await ReconcilePendingAsync(cancellationToken);
        using var lease = await OpsConcurrency.AcquireAsync($"alert:{fingerprint}", cancellationToken);
        var now = clock.GetUtcNow();
        var duplicate = (await silences.GetAllAsync(cancellationToken)).Any(item =>
            string.Equals(item.Fingerprint, fingerprint, StringComparison.Ordinal)
            && item.RevokedAt is null && item.ExpiresAt > now);
        if (duplicate)
            throw new OpsRequestException(StatusCodes.Status409Conflict, OpsErrorCodes.DuplicateActiveSilence,
                "An active silence already exists for this fingerprint.");

        var record = new AlertSilenceRecord
        {
            Fingerprint = fingerprint,
            Reason = reason,
            ApprovedBy = operatorId,
            ExpiresAt = now.AddMinutes(request.Minutes),
            CreatedAt = now,
            Revision = 1
        };
        var silenceAudit = CreateAudit(operatorId, "observability.silence_created", record.Id.ToString(),
            requestId, $"observability.silence:{record.Id:N}:1", reason: reason,
            details: new Dictionary<string, string?>
            {
                ["request_id"] = requestId,
                ["fingerprint"] = fingerprint,
                ["expires_at"] = record.ExpiresAt.ToString("O")
            });
        var states = new List<OpsStateMutation>
        {
            OpsMutationJournal.State("silence.put", record.Id.ToString(), record.Revision, record, true,
                auditIds: [silenceAudit.Id])
        };
        var auditRecords = new List<OpsAuditRecord> { silenceAudit };
        foreach (var alert in (await alerts.GetAllAsync(cancellationToken))
                     .Where(item => item.Fingerprint == fingerprint && item.Status != "Resolved")
                     .OrderBy(item => item.CreatedAt).ThenBy(item => item.Id))
        {
            if (alert.Status == "Silenced") continue;
            var before = alert.Status;
            alert.UpdatedAt = now;
            alert.Revision++;
            if (alert.Status == "Firing") alert.Status = "Silenced";
            AppendHistory(alert, operatorId, "silence_created", reason, now, requestId);
            var audit = CreateAlertAudit(operatorId,
                alert.Status == "Silenced" ? "observability.alert_silenced" : "observability.alert_silence_recorded",
                alert, requestId, before, reason, null);
            states.Add(OpsMutationJournal.State("alert.put", alert.Id.ToString(), alert.Revision, alert,
                auditIds: [audit.Id]));
            auditRecords.Add(audit);
        }

        if (journal is not null)
            await journal.CommitAsync(OpsMutationJournal.MutationId($"silence:{record.Id:N}:1", states, auditRecords),
                states, auditRecords, cancellationToken);
        else
        {
            foreach (var state in states)
                await ApplyWithoutJournalAsync(state, cancellationToken);
            if (audits is not null)
                foreach (var audit in auditRecords)
                    await OpsAuditWriter.WriteAsync(audits, audit, cancellationToken);
        }
        return record;
    }

    public Task<AlertSilenceRecord> SilenceAlertAsync(AlertSilenceRequest request, string operatorId,
        CancellationToken cancellationToken) =>
        SilenceAlertAsync(request, operatorId, null, cancellationToken);

    public async Task<AlertSilencePage> ListActiveSilencesAsync(OpsListQuery query, string operatorId,
        CancellationToken cancellationToken)
    {
        operatorId = OpsValidation.OperatorId(operatorId);
        await ReconcilePendingAsync(cancellationToken);
        query = query with { Status = query.Status ?? "Active" };
        var normalized = OpsCursorPager.Normalize(query, "silences", SilenceSorts, "expiresAt", "asc",
            ["Active", "Revoked", "All"]);
        var now = clock.GetUtcNow();
        var items = (await silences.GetAllAsync(cancellationToken))
            .Where(item => normalized.Status == "All"
                || (normalized.Status == "Active" ? item.RevokedAt is null && item.ExpiresAt > now : item.RevokedAt is not null))
            .Where(item => MatchesSilenceFilter(item, normalized))
            .ToArray();
        var page = await cursorPager.PageAsync(items, normalized, operatorId, "silences",
            item => item.Id.ToString(), item => SilenceCursorKey(item, normalized.Sort), cancellationToken);
        return new AlertSilencePage(page.Items, page.SnapshotAt, page.NextCursor, page.MatchedTotal, page.Truncated);
    }

    public Task<AlertSilencePage> ListActiveSilencesAsync(int? limit, CancellationToken cancellationToken) =>
        ListActiveSilencesAsync(new OpsListQuery(Limit: limit), "system", cancellationToken);

    public async Task<AlertSilenceRecord> RevokeSilenceAsync(Guid id, string operatorId, string? requestId,
        CancellationToken cancellationToken)
    {
        operatorId = OpsValidation.OperatorId(operatorId);
        await ReconcilePendingAsync(cancellationToken);
        var existing = await silences.GetAsync(id.ToString(), cancellationToken)
            ?? throw new KeyNotFoundException("Silence not found.");
        using var lease = await OpsConcurrency.AcquireAsync($"alert:{existing.Fingerprint}", cancellationToken);
        var current = await silences.GetAsync(id.ToString(), cancellationToken)
            ?? throw new KeyNotFoundException("Silence not found.");
        if (current.RevokedAt is not null) return current;
        var now = clock.GetUtcNow();
        current.RevokedAt = now;
        current.RevokedBy = operatorId;
        current.Revision++;
        var applicable = (await silences.GetAllAsync(cancellationToken))
            .Where(item => item.Id != current.Id
                && item.Fingerprint == current.Fingerprint
                && item.RevokedAt is null && item.ExpiresAt > now)
            .OrderBy(item => item.ExpiresAt)
            .ThenBy(item => item.CreatedAt)
            .ThenBy(item => item.Id)
            .FirstOrDefault();
        var silenceAudit = CreateAudit(operatorId, "observability.silence_revoked", current.Id.ToString(),
            requestId, $"observability.silence:{current.Id:N}:{current.Revision}", reason: current.Reason,
            details: new Dictionary<string, string?>
            {
                ["request_id"] = requestId,
                ["fingerprint"] = current.Fingerprint,
                ["applicable_silence_id"] = applicable?.Id.ToString()
            });
        var states = new List<OpsStateMutation>
        {
            OpsMutationJournal.State("silence.put", current.Id.ToString(), current.Revision, current,
                auditIds: [silenceAudit.Id])
        };
        var auditRecords = new List<OpsAuditRecord> { silenceAudit };
        foreach (var alert in (await alerts.GetAllAsync(cancellationToken))
                     .Where(item => item.Fingerprint == current.Fingerprint && item.Status != "Resolved")
                     .OrderBy(item => item.CreatedAt).ThenBy(item => item.Id))
        {
            if (alert.Status is not ("Silenced" or "Acknowledged")) continue;
            var before = alert.Status;
            alert.UpdatedAt = now;
            alert.Revision++;
            if (alert.Status == "Silenced" && applicable is null) alert.Status = "Firing";
            var message = applicable is null
                ? $"{current.Reason} No active silence remains."
                : $"{current.Reason} Silence {applicable.Id} remains active.";
            AppendHistory(alert, operatorId, "silence_revoked", message, now, requestId,
                silenceId: applicable?.Id);
            var audit = CreateAlertAudit(operatorId,
                applicable is null ? "observability.alert_unsilenced" : "observability.alert_silence_retained",
                alert, requestId, before, message, null);
            states.Add(OpsMutationJournal.State("alert.put", alert.Id.ToString(), alert.Revision, alert,
                auditIds: [audit.Id]));
            auditRecords.Add(audit);
        }

        if (journal is not null)
            await journal.CommitAsync(OpsMutationJournal.MutationId($"silence:{current.Id:N}:{current.Revision}", states, auditRecords),
                states, auditRecords, cancellationToken);
        else
        {
            foreach (var state in states)
                await ApplyWithoutJournalAsync(state, cancellationToken);
            if (audits is not null)
                foreach (var audit in auditRecords)
                    await OpsAuditWriter.WriteAsync(audits, audit, cancellationToken);
        }
        return current;
    }

    private async Task<IReadOnlyList<SloEvaluationDto>> EvaluateAndSyncAsync(DateTimeOffset evaluatedAt,
        string operatorId, string? requestId, CancellationToken cancellationToken)
    {
        await ReconcilePendingAsync(cancellationToken);
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var work = await CalculateEvaluationsAsync(evaluatedAt, cancellationToken);
            var evaluations = new List<SloEvaluationDto>();
            var stale = false;
            foreach (var item in work)
            {
                var evaluation = await SyncAlertAsync(item, evaluatedAt, operatorId, requestId, cancellationToken);
                if (evaluation is null)
                {
                    stale = true;
                    break;
                }
                evaluations.Add(evaluation);
            }
            if (!stale)
            {
                await CompletePendingBatchesAsync(evaluatedAt, cancellationToken);
                return evaluations;
            }
        }
        throw new OpsRequestException(StatusCodes.Status409Conflict, OpsErrorCodes.EvaluationStale,
            "The SLO definitions changed during evaluation; retry the evaluation.");
    }

    private async Task<HashSet<string>> GetExcludedSampleIdsAsync(CancellationToken cancellationToken)
    {
        if (batches is null) return new HashSet<string>(StringComparer.Ordinal);
        var records = await batches.GetAllAsync(cancellationToken);
        // Exclusion is deliberately broader than deletion ownership: ambiguous duplicate IDs still fail closed.
        return records.Where(record => record.QuarantinedAt is not null || record.EvaluatedAt is null)
            .SelectMany(CandidateSampleIds)
            .ToHashSet(StringComparer.Ordinal);
    }

    internal async Task<IReadOnlyList<EvaluationWork>> CalculateEvaluationsAsync(DateTimeOffset evaluatedAt,
        CancellationToken cancellationToken)
    {
        var definitions = (await slos.GetAllAsync(cancellationToken))
            .Where(item => !item.Deleted)
            .OrderBy(item => item.Name, StringComparer.Ordinal)
            .ToArray();
        var excludedSampleIds = await GetExcludedSampleIdsAsync(cancellationToken);
        var allSamples = (await samples.GetAllAsync(cancellationToken))
            .Where(sample => !sample.Untrusted && !excludedSampleIds.Contains(sample.Id))
            .ToArray();
        var work = new List<EvaluationWork>();
        foreach (var slo in definitions)
        {
            var cutoff = evaluatedAt.AddDays(-slo.WindowDays);
            var relevant = allSamples.Where(item => item.Metric == slo.Metric
                    && item.ObservedAt >= cutoff && item.ObservedAt <= evaluatedAt
                    && (slo.Dimension == "Global"
                        || (item.TenantId == (slo.TenantId ?? string.Empty)
                            && item.ServiceName == (slo.ServiceName ?? string.Empty))))
                .OrderBy(item => item.ObservedAt)
                .ThenBy(item => item.Id, StringComparer.Ordinal)
                .ToArray();
            var tenant = slo.Dimension == "TenantService" ? slo.TenantId ?? string.Empty : string.Empty;
            var service = slo.Dimension == "TenantService" ? slo.ServiceName ?? string.Empty : string.Empty;
            var fingerprint = Fingerprint(slo.Dimension, tenant, service, slo.Name);
            var windowSatisfied = relevant.Length >= slo.MinimumSampleCount;
            decimal? actual = windowSatisfied ? (decimal)relevant.Count(item => item.Success) / relevant.Length : null;
            bool? passed = null;
            decimal? remaining = null;
            var status = "Unknown";
            if (windowSatisfied)
            {
                passed = actual >= slo.Target;
                status = passed.Value ? "Healthy" : "Breaching";
                var allowedError = 1 - slo.Target;
                var observedError = 1 - actual!.Value;
                remaining = allowedError <= 0
                    ? observedError == 0 ? 1m : 0m
                    : Math.Max(0, (allowedError - observedError) / allowedError);
            }
            var evaluation = new SloEvaluationDto(slo.Name, actual, slo.Target, passed, remaining,
                Level: "Unknown", EvaluatedAt: evaluatedAt, Id: fingerprint, Fingerprint: fingerprint,
                Dimension: slo.Dimension, TenantId: tenant, ServiceName: service, Status: status,
                SampleCount: relevant.Length, MinimumSampleCount: slo.MinimumSampleCount,
                WindowSatisfied: windowSatisfied);
            work.Add(new EvaluationWork(slo, evaluation, relevant));
        }
        return work;
    }

    internal async Task<SloEvaluationDto?> SyncAlertAsync(EvaluationWork work, DateTimeOffset now,
        string operatorId, string? requestId, CancellationToken cancellationToken)
    {
        operatorId = OpsValidation.OperatorId(operatorId);
        var calculated = work.Definition;
        var evaluation = work.Evaluation;
        using var sloLease = await OpsConcurrency.AcquireAsync($"slo:{calculated.Name}", cancellationToken);
        var current = await slos.GetAsync(calculated.Name, cancellationToken);
        if (current is not { Deleted: false }
            || current.Version != calculated.Version
            || AttributionChanged(calculated, current)
            || evaluation.Fingerprint != Fingerprint(current.Dimension, current.TenantId ?? string.Empty,
                current.ServiceName ?? string.Empty, current.Name))
            return null;

        using var alertLease = await OpsConcurrency.AcquireAsync($"alert:{evaluation.Fingerprint}", cancellationToken);
        var matching = (await alerts.GetAllAsync(cancellationToken))
            .Where(item => item.Fingerprint == evaluation.Fingerprint)
            .OrderByDescending(item => item.UpdatedAt)
            .ThenByDescending(item => item.Revision)
            .ThenBy(item => item.Id)
            .ToArray();
        var active = matching.Where(item => item.Status != "Resolved").ToArray();
        var resolved = matching.FirstOrDefault(item => item.Status == "Resolved");

        if (evaluation.Status == "Unknown")
        {
            var currentAlert = active.FirstOrDefault() ?? resolved;
            return currentAlert is null
                ? evaluation
                : evaluation with
                {
                    AlertId = currentAlert.Id,
                    AlertStatus = currentAlert.Status,
                    Level = currentAlert.Status == "Resolved" ? "Unknown" : currentAlert.Level,
                    AlertSynchronized = false
                };
        }

        if (evaluation.Status == "Healthy")
        {
            if (active.Length == 0) return evaluation with { Level = "L0", AlertSynchronized = true };
            var states = new List<OpsStateMutation>();
            var auditRecords = new List<OpsAuditRecord>();
            foreach (var alert in active)
            {
                var before = alert.Status;
                var resolution = $"SLO {current.Name} recovered to {evaluation.Actual:P2}.";
                alert.Status = "Resolved";
                alert.Resolution = resolution;
                alert.ResolvedBy = operatorId;
                alert.ResolvedAt = now;
                alert.UpdatedAt = now;
                alert.SloVersion = current.Version;
                alert.RecoveryObserved = true;
                alert.Revision++;
                AppendHistory(alert, operatorId, "resolved", resolution, now, requestId,
                    subAction: "system_auto_resolved");
                var audit = CreateAlertAudit(operatorId, "observability.alert_auto_resolved", alert, requestId,
                    before, resolution, null, "system_auto_resolved");
                states.Add(OpsMutationJournal.State("alert.put", alert.Id.ToString(), alert.Revision, alert,
                    auditIds: [audit.Id]));
                auditRecords.Add(audit);
            }
            await CommitAlertStatesAsync($"evaluation:{evaluation.Fingerprint}:{now.Ticks}:recovered", states,
                auditRecords, cancellationToken);
            return evaluation with { Level = "L0", AlertSynchronized = true };
        }

        if (resolved is not null && active.Length == 0
            && !resolved.RecoveryObserved && resolved.SloVersion == current.Version)
            return evaluation with
            {
                AlertId = resolved.Id,
                AlertStatus = resolved.Status,
                Level = "Unknown",
                AlertSynchronized = false
            };

        var level = ExpectedAlertLevel(evaluation);
        var silenced = (await silences.GetAllAsync(cancellationToken)).Any(item =>
            item.Fingerprint == evaluation.Fingerprint && item.RevokedAt is null && item.ExpiresAt > now);
        var traceId = work.Samples.LastOrDefault()?.TraceId;
        if (active.Length > 0)
        {
            var alert = active.OrderBy(item => item.CreatedAt).ThenBy(item => item.Id).First();
            var before = alert.Status;
            var nextStatus = ExpectedAlertStatus(alert.Status, silenced);
            if (IsAlertSynchronized(evaluation, alert, silenced, current.Version, traceId))
                return evaluation with
                {
                    AlertId = alert.Id,
                    AlertStatus = alert.Status,
                    Level = alert.Level,
                    AlertSynchronized = true
                };
            alert.Level = level;
            alert.Status = nextStatus;
            alert.TraceId = traceId;
            alert.SloVersion = current.Version;
            alert.UpdatedAt = now;
            alert.Revision++;
            var action = nextStatus != before ? nextStatus == "Silenced" ? "silenced" : "unsilenced" : "updated";
            var subAction = nextStatus != before ? $"system_alert_{nextStatus.ToLowerInvariant()}" : "system_alert_updated";
            AppendHistory(alert, operatorId, action, $"Level {level}; status {nextStatus}.", now, requestId,
                subAction: subAction);
            var audit = CreateAlertAudit(operatorId, "observability.alert_updated", alert, requestId, before,
                $"Level {level}; status {nextStatus}.", null, subAction);
            var state = OpsMutationJournal.State("alert.put", alert.Id.ToString(), alert.Revision, alert,
                auditIds: [audit.Id]);
            await CommitAlertStatesAsync($"alert:{alert.Id:N}:{alert.Revision}", [state], [audit], cancellationToken);
            return evaluation with
            {
                AlertId = alert.Id,
                AlertStatus = alert.Status,
                Level = alert.Level,
                AlertSynchronized = true
            };
        }

        var message = $"SLO {current.Name} actual {evaluation.Actual:P2}, target {current.Target:P2}; error budget {evaluation.ErrorBudgetRemaining:P1}.";
        var created = new AlertRecord
        {
            TenantId = evaluation.TenantId,
            ServiceName = evaluation.ServiceName,
            SloName = current.Name,
            Fingerprint = evaluation.Fingerprint,
            Level = level,
            Status = silenced ? "Silenced" : "Firing",
            TraceId = traceId,
            Message = message,
            CreatedAt = now,
            UpdatedAt = now,
            SloVersion = current.Version,
            Revision = 1,
            History = [new AlertHistoryEntry
            {
                At = now,
                Actor = operatorId,
                Action = "created",
                Status = silenced ? "Silenced" : "Firing",
                Message = message,
                RequestId = requestId,
                SubAction = "system_alert_created"
            }]
        };
        var createdAudit = CreateAlertAudit(operatorId, "observability.alert_created", created, requestId,
            null, message, null, "system_alert_created");
        var createdState = OpsMutationJournal.State("alert.put", created.Id.ToString(), created.Revision, created,
            true, auditIds: [createdAudit.Id]);
        await CommitAlertStatesAsync($"alert:{created.Id:N}:1", [createdState], [createdAudit], cancellationToken);
        return evaluation with
        {
            AlertId = created.Id,
            AlertStatus = created.Status,
            Level = created.Level,
            AlertSynchronized = true
        };
    }

    private async Task CommitAlertStatesAsync(string operationId, IReadOnlyList<OpsStateMutation> states,
        IReadOnlyList<OpsAuditRecord> auditRecords, CancellationToken cancellationToken)
    {
        if (journal is not null)
        {
            await journal.CommitAsync(OpsMutationJournal.MutationId(operationId, states, auditRecords),
                states, auditRecords, cancellationToken);
            return;
        }
        foreach (var state in states)
            await ApplyWithoutJournalAsync(state, cancellationToken);
        if (audits is not null)
            foreach (var audit in auditRecords)
                await OpsAuditWriter.WriteAsync(audits, audit, cancellationToken);
    }

    private async Task ApplyWithoutJournalAsync(OpsStateMutation state, CancellationToken cancellationToken)
    {
        switch (state.Kind)
        {
            case "alert.put":
                var alert = JsonSerializer.Deserialize<AlertRecord>(state.StateJson!)!;
                await alerts.PutAsync(state.TargetId, alert, cancellationToken);
                break;
            case "silence.put":
                var silence = JsonSerializer.Deserialize<AlertSilenceRecord>(state.StateJson!)!;
                await silences.PutAsync(state.TargetId, silence, cancellationToken);
                break;
            case "slo.put":
                var slo = JsonSerializer.Deserialize<SloDefinition>(state.StateJson!)!;
                await slos.PutAsync(state.TargetId, slo, cancellationToken);
                break;
            default:
                throw new InvalidOperationException("Unsupported Operations mutation kind.");
        }
    }

    private static SloEvaluationDto ApplyReadModel(EvaluationWork work, IReadOnlyList<AlertRecord> alerts,
        IReadOnlyList<AlertSilenceRecord> silences, DateTimeOffset now)
    {
        var evaluation = work.Evaluation;
        var matching = alerts.Where(item => item.Fingerprint == evaluation.Fingerprint)
            .OrderByDescending(item => item.UpdatedAt)
            .ThenByDescending(item => item.Revision)
            .ThenBy(item => item.Id)
            .ToArray();
        var active = matching.FirstOrDefault(item => item.Status != "Resolved");
        var resolved = matching.FirstOrDefault(item => item.Status == "Resolved");
        var effectiveSilence = silences.Any(item => item.Fingerprint == evaluation.Fingerprint
            && item.RevokedAt is null && item.ExpiresAt > now);
        var synchronized = IsAlertSynchronized(evaluation, active, effectiveSilence, work.Definition.Version,
            work.Samples.LastOrDefault()?.TraceId);
        if (active is not null)
            return evaluation with
            {
                AlertId = active.Id,
                AlertStatus = active.Status,
                Level = active.Level,
                AlertSynchronized = synchronized
            };
        if (evaluation.Status == "Healthy" && evaluation.WindowSatisfied)
            return evaluation with { Level = "L0", AlertSynchronized = true };
        return resolved is null
            ? evaluation
            : evaluation with
            {
                AlertId = resolved.Id,
                AlertStatus = resolved.Status,
                Level = "Unknown",
                AlertSynchronized = false
            };
    }

    private static bool IsAlertSynchronized(SloEvaluationDto evaluation, AlertRecord? active,
        bool effectiveSilence, int sloVersion, string? latestTraceId)
    {
        if (evaluation.Status == "Healthy") return active is null;
        if (evaluation.Status != "Breaching" || active is null) return false;
        return active.Level == ExpectedAlertLevel(evaluation)
            && active.Status == ExpectedAlertStatus(active.Status, effectiveSilence)
            && active.SloVersion == sloVersion
            && string.Equals(active.TraceId, latestTraceId, StringComparison.Ordinal);
    }

    private static string ExpectedAlertStatus(string currentStatus, bool effectiveSilence) => currentStatus switch
    {
        "Acknowledged" => "Acknowledged",
        "Silenced" when !effectiveSilence => "Firing",
        "Firing" when effectiveSilence => "Silenced",
        _ => currentStatus
    };

    private static bool MatchesSearch(SloDefinition slo, string search) =>
        search.Length == 0
        || slo.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
        || slo.Metric.Contains(search, StringComparison.OrdinalIgnoreCase)
        || slo.Dimension.Contains(search, StringComparison.OrdinalIgnoreCase)
        || (slo.TenantId?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false)
        || (slo.ServiceName?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false);

    private static bool MatchesAlertFilter(AlertRecord alert, NormalizedOpsQuery query) =>
        (query.Status is null || alert.Status == query.Status)
        && (query.Search.Length == 0
            || alert.Id.ToString().Contains(query.Search, StringComparison.OrdinalIgnoreCase)
            || alert.TenantId.Contains(query.Search, StringComparison.OrdinalIgnoreCase)
            || alert.ServiceName.Contains(query.Search, StringComparison.OrdinalIgnoreCase)
            || alert.SloName.Contains(query.Search, StringComparison.OrdinalIgnoreCase)
            || alert.Fingerprint.Contains(query.Search, StringComparison.OrdinalIgnoreCase)
            || alert.Level.Contains(query.Search, StringComparison.OrdinalIgnoreCase));

    private static bool MatchesSilenceFilter(AlertSilenceRecord silence, NormalizedOpsQuery query) =>
        query.Search.Length == 0
        || silence.Id.ToString().Contains(query.Search, StringComparison.OrdinalIgnoreCase)
        || silence.Fingerprint.Contains(query.Search, StringComparison.OrdinalIgnoreCase)
        || silence.Reason.Contains(query.Search, StringComparison.OrdinalIgnoreCase)
        || silence.ApprovedBy.Contains(query.Search, StringComparison.OrdinalIgnoreCase);

    private static bool MatchesEvaluationFilter(SloEvaluationDto evaluation, NormalizedOpsQuery query) =>
        (query.Status is null || evaluation.Status == query.Status)
        && (query.Search.Length == 0
            || evaluation.Name.Contains(query.Search, StringComparison.OrdinalIgnoreCase)
            || evaluation.Id.Contains(query.Search, StringComparison.OrdinalIgnoreCase)
            || evaluation.Fingerprint.Contains(query.Search, StringComparison.OrdinalIgnoreCase)
            || evaluation.Dimension.Contains(query.Search, StringComparison.OrdinalIgnoreCase)
            || evaluation.TenantId.Contains(query.Search, StringComparison.OrdinalIgnoreCase)
            || evaluation.ServiceName.Contains(query.Search, StringComparison.OrdinalIgnoreCase)
            || evaluation.Level.Contains(query.Search, StringComparison.OrdinalIgnoreCase));

    private static OpsCursorKey SloCursorKey(SloDefinition slo, string sort) => sort switch
    {
        "metric" => new(slo.Metric, null, null, slo.Name),
        "target" => new(null, (long)Math.Round(slo.Target * 1_000_000_000m), null, slo.Name),
        "windowDays" => new(null, slo.WindowDays, null, slo.Name),
        "minimumSampleCount" => new(null, slo.MinimumSampleCount, null, slo.Name),
        "version" => new(null, slo.Version, null, slo.Name),
        "id" => new(slo.Name, null, null, slo.Name),
        _ => new(slo.Name, null, null, slo.Name)
    };

    private static OpsCursorKey AlertCursorKey(AlertRecord alert, string sort) => sort switch
    {
        "createdAt" => new(null, null, alert.CreatedAt, alert.Id.ToString()),
        "level" => new(alert.Level, null, null, alert.Id.ToString()),
        "status" => new(alert.Status, null, null, alert.Id.ToString()),
        "sloName" => new(alert.SloName, null, null, alert.Id.ToString()),
        "id" => new(alert.Id.ToString(), null, null, alert.Id.ToString()),
        _ => new(null, null, alert.UpdatedAt, alert.Id.ToString())
    };

    private static OpsCursorKey SilenceCursorKey(AlertSilenceRecord silence, string sort) => sort switch
    {
        "createdAt" => new(null, null, silence.CreatedAt, silence.Id.ToString()),
        "fingerprint" => new(silence.Fingerprint, null, null, silence.Id.ToString()),
        "id" => new(silence.Id.ToString(), null, null, silence.Id.ToString()),
        _ => new(null, null, silence.ExpiresAt, silence.Id.ToString())
    };

    private static OpsCursorKey EvaluationCursorKey(SloEvaluationDto evaluation, string sort) => sort switch
    {
        "actual" => new(null, (long)Math.Round((evaluation.Actual ?? -1m) * 1_000_000_000m), null, evaluation.Id),
        "target" => new(null, (long)Math.Round(evaluation.Target * 1_000_000_000m), null, evaluation.Id),
        "level" => new(evaluation.Level, null, null, evaluation.Id),
        "status" => new(evaluation.Status, null, null, evaluation.Id),
        "id" => new(evaluation.Id, null, null, evaluation.Id),
        _ => new(evaluation.Name, null, null, evaluation.Id)
    };

    private OpsAuditRecord CreateAudit(string operatorId, string action, string target, string? requestId,
        string id, string? reason = null, string? beforeStatus = null, string? afterStatus = null,
        IReadOnlyDictionary<string, string?>? details = null) =>
        OpsAuditWriter.Create(clock, operatorId, action, target, requestId, reason, beforeStatus, afterStatus,
            id, details: details);

    private OpsAuditRecord CreateAlertAudit(string operatorId, string action, AlertRecord alert, string? requestId,
        string? beforeStatus, string? reason, string? evidenceRef, string? subAction = null) =>
        CreateAudit(operatorId, action, alert.Id.ToString(), requestId,
            $"{action}:{alert.Id:N}:{alert.Revision}", reason, beforeStatus, alert.Status,
            new Dictionary<string, string?>
            {
                ["request_id"] = requestId,
                ["fingerprint"] = alert.Fingerprint,
                ["slo_name"] = alert.SloName,
                ["tenant_id"] = alert.TenantId,
                ["service_name"] = alert.ServiceName,
                ["level"] = alert.Level,
                ["resolution"] = alert.Resolution,
                ["evidence_ref"] = evidenceRef,
                ["sub_action"] = subAction,
                ["slo_version"] = alert.SloVersion.ToString()
            });

    private static bool AttributionChanged(SloDefinition current, SloDefinition next) =>
        !string.Equals(current.Metric, next.Metric, StringComparison.Ordinal)
        || !string.Equals(current.Dimension, next.Dimension, StringComparison.Ordinal)
        || !string.Equals(current.TenantId, next.TenantId, StringComparison.Ordinal)
        || !string.Equals(current.ServiceName, next.ServiceName, StringComparison.Ordinal);

    private static SloDefinition NormalizeSlo(SloUpsertRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return NormalizeSlo(new SloDefinition
        {
            Name = request.Name,
            Metric = request.Metric,
            Target = request.Target,
            WindowDays = request.WindowDays,
            MinimumSampleCount = request.MinimumSampleCount,
            Dimension = request.Dimension,
            TenantId = request.TenantId,
            ServiceName = request.ServiceName
        });
    }

    private static SloDefinition NormalizeSlo(SloDefinition slo)
    {
        ArgumentNullException.ThrowIfNull(slo);
        var name = OpsValidation.RequiredText(slo.Name, "SLO name", 128);
        var metric = OpsValidation.RequiredText(slo.Metric, "Metric", 128);
        if (slo.Target is < 0 or > 1)
            throw OpsValidation.InvalidArgument("SLO target must be between 0 and 1.");
        if (slo.WindowDays is < 1 or > 366)
            throw OpsValidation.InvalidArgument("SLO window must be between 1 and 366 days.");
        if (slo.MinimumSampleCount is < 1 or > 10000)
            throw OpsValidation.InvalidArgument("Minimum sample count must be between 1 and 10000.");
        var dimension = string.IsNullOrWhiteSpace(slo.Dimension) ? "Global" : slo.Dimension.Trim();
        if (dimension.Equals("global", StringComparison.OrdinalIgnoreCase)) dimension = "Global";
        if (dimension.Equals("tenantservice", StringComparison.OrdinalIgnoreCase)) dimension = "TenantService";
        if (dimension is not ("Global" or "TenantService"))
            throw OpsValidation.InvalidArgument("SLO dimension must be Global or TenantService.");
        var tenantId = OpsValidation.OptionalText(slo.TenantId, "Tenant ID", 128);
        var serviceName = OpsValidation.OptionalText(slo.ServiceName, "Service name", 128);
        if (dimension == "Global" && (tenantId is not null || serviceName is not null))
            throw OpsValidation.InvalidArgument("Global SLOs must not specify tenant or service dimensions.");
        if (dimension == "TenantService" && (tenantId is null || serviceName is null))
            throw OpsValidation.InvalidArgument("TenantService SLOs require tenant and service dimensions.");
        return new SloDefinition
        {
            Name = name,
            Metric = metric,
            Target = slo.Target,
            WindowDays = slo.WindowDays,
            MinimumSampleCount = slo.MinimumSampleCount,
            Dimension = dimension,
            TenantId = tenantId,
            ServiceName = serviceName,
            Version = slo.Version
        };
    }

    private static void AppendHistory(AlertRecord alert, string actor, string action, string? message,
        DateTimeOffset at, string? requestId, string? subAction = null, Guid? silenceId = null) =>
        alert.History = [.. alert.History, new AlertHistoryEntry
        {
            At = at,
            Actor = actor,
            Action = action,
            Status = alert.Status,
            Message = message,
            RequestId = requestId,
            SubAction = subAction,
            SilenceId = silenceId
        }];

    private static string ExpectedAlertLevel(SloEvaluationDto evaluation) =>
        evaluation.Actual == 0 || evaluation.ErrorBudgetRemaining <= 0 ? "L3"
            : evaluation.ErrorBudgetRemaining <= 0.05m ? "L2" : "L1";

    private async Task<T> WithSampleGateAsync<T>(Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken)
    {
        await sampleGate.WaitAsync(cancellationToken);
        try
        {
            ThrowIfStorageOperationUnresolved();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(queueOptions.StorageTimeout);
            var task = operation(timeout.Token);
            try
            {
                return await task.WaitAsync(timeout.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                TrackUnresolvedStorageOperation(task);
                throw StorageTimeoutException();
            }
            catch (OperationCanceledException)
            {
                if (!task.IsCompleted) TrackUnresolvedStorageOperation(task);
                throw;
            }
            catch (Exception)
            {
                if (!task.IsCompleted) TrackUnresolvedStorageOperation(task);
                throw;
            }
        }
        finally { sampleGate.Release(); }
    }

    private async Task WithSampleGateAsync(Func<CancellationToken, Task> operation,
        CancellationToken cancellationToken)
    {
        await WithSampleGateAsync(async token =>
        {
            await operation(token);
            return true;
        }, cancellationToken);
    }

    private void ThrowIfStorageOperationUnresolved()
    {
        var unresolved = Volatile.Read(ref unresolvedStorageOperation);
        if (unresolved is not { IsCompleted: false }) return;
        throw new JsonStorageException("Operations document storage is unavailable.",
            new TimeoutException("The previous telemetry storage operation has not completed."));
    }

    private void TrackUnresolvedStorageOperation(Task task)
    {
        if (task.IsCompleted) return;
        Volatile.Write(ref unresolvedStorageOperation, task);
        _ = task.ContinueWith(completed =>
        {
            _ = completed.Exception;
            if (ReferenceEquals(Volatile.Read(ref unresolvedStorageOperation), completed))
                Volatile.Write(ref unresolvedStorageOperation, null);
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private static JsonStorageException StorageTimeoutException() => new(
        "Operations document storage is unavailable.",
        new TimeoutException("The telemetry storage operation timed out."));

    private Task ReconcilePendingAsync(CancellationToken cancellationToken) =>
        journal?.ReconcileAsync(cancellationToken) ?? Task.CompletedTask;

    private static string Fingerprint(string dimension, string tenant, string service, string slo) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(new[] { dimension, tenant, service, slo })))).ToLowerInvariant();

    internal sealed record EvaluationWork(SloDefinition Definition, SloEvaluationDto Evaluation,
        IReadOnlyList<TelemetrySample> Samples);
}
