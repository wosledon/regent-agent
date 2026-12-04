using RegentAgent.Contracts.Operations;

namespace RegentAgent.Operations;

public static class BackupCoverageCalculator
{
    public static BackupCoverageDto Calculate(BackupProfileRecord profile, IReadOnlyList<BackupJobRecord> jobs,
        IReadOnlyList<RestoreJobRecord> restores, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var components = BackupProfileRules.EnabledComponents(profile);
        if (!profile.Enabled || components.Length == 0)
            return NotConfigured(profile.Id, profile.Enabled, now);

        var targetRpo = components.Max(component => Target(component).RpoMinutes);
        var targetRto = components.Max(component => Target(component).RtoMinutes);
        var requiredComponents = components.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var eligibleLocalJobs = jobs.Where(job => job.ProfileId == profile.Id
            && string.Equals(job.Scope, "Deployment", StringComparison.OrdinalIgnoreCase)
            && string.IsNullOrEmpty(job.TenantId)
            && string.Equals(job.EvidenceScope, BackupProfileRules.LocalEvidenceScope, StringComparison.OrdinalIgnoreCase)
            && string.Equals(job.Status, "Completed", StringComparison.OrdinalIgnoreCase)
            && job.ProfileVersion == profile.Version
            && job.BackupSetId.HasValue).ToArray();

        var latestSnapshot = eligibleLocalJobs
            .GroupBy(job => job.BackupSetId)
            .Where(group => requiredComponents.IsSubsetOf(group.Select(job => job.Component)
                .ToHashSet(StringComparer.OrdinalIgnoreCase))
                && HasSharedSnapshot(group))
            .OrderByDescending(group => group.First().SnapshotAt)
            .ThenBy(group => group.Min(job => job.Id))
            .FirstOrDefault();
        var lastSuccessfulSnapshotAt = latestSnapshot?.First().SnapshotAt;
        var effectiveRpo = lastSuccessfulSnapshotAt is null
            ? (int?)null
            : Math.Max(0, (int)Math.Ceiling((now - lastSuccessfulSnapshotAt.Value).TotalMinutes));
        var rpoStatus = effectiveRpo is null
            ? "unverified"
            : effectiveRpo.Value > targetRpo ? "missed" : "measured";

        var eligibleRestores = restores.Where(restore => restore.ProfileId == profile.Id
            && string.Equals(restore.Status, RestoreJobStates.Verified, StringComparison.OrdinalIgnoreCase)
            && string.Equals(restore.Scope, "Full", StringComparison.OrdinalIgnoreCase)
            && restore.VerifiedAt.HasValue
            && restore.RtoActualMinutes.HasValue
            && restore.MeasurementStatus == RestoreMeasurementStatuses.Measured
            && restore.VerificationMode == "isolated-restore"
            && !string.IsNullOrWhiteSpace(restore.ReportRef)).ToArray();
        var lastFullRestore = eligibleRestores
            .OrderByDescending(restore => restore.VerifiedAt)
            .FirstOrDefault(restore => QualifiesFullRestore(restore, eligibleLocalJobs, requiredComponents));
        var effectiveRto = lastFullRestore?.RtoActualMinutes;
        var rtoStatus = effectiveRto is null
            ? "unverified"
            : effectiveRto.Value > targetRto ? "missed" : "measured";

        var evidenceScope = BackupProfileRules.LocalEvidenceScope;
        var offsiteStatus = BackupProfileRules.OffsiteNotConfigured;
        DateTimeOffset? lastOffsiteVerifiedAt = null;
        if (profile.Offsite)
        {
            var matchingOffsite = latestSnapshot is null
                ? null
                : jobs.Where(job => job.ProfileId == profile.Id
                    && job.ProfileVersion == profile.Version
                    && job.BackupSetId == latestSnapshot.Key
                    && job.SnapshotAt == latestSnapshot.First().SnapshotAt
                    && string.Equals(job.Component, BackupProfileRules.OffsiteComponent, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(job.Scope, "Deployment", StringComparison.OrdinalIgnoreCase)
                    && string.IsNullOrEmpty(job.TenantId)
                    && string.Equals(job.EvidenceScope, BackupProfileRules.OffsiteEvidenceScope, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(job.Status, "Completed", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(job.TargetRef, profile.TargetRef, StringComparison.Ordinal)
                    && !string.IsNullOrWhiteSpace(job.ManifestRef)
                    && !string.IsNullOrWhiteSpace(job.Sha256))
                    .OrderByDescending(job => job.CompletedAt)
                    .ThenBy(job => job.Id)
                    .FirstOrDefault();
            if (matchingOffsite is null)
            {
                offsiteStatus = BackupProfileRules.OffsiteUnverified;
            }
            else
            {
                offsiteStatus = BackupProfileRules.OffsiteVerified;
                evidenceScope = BackupProfileRules.LocalAndOffsiteEvidenceScope;
                lastOffsiteVerifiedAt = matchingOffsite.CompletedAt ?? matchingOffsite.SnapshotAt;
            }
        }

        var status = offsiteStatus == BackupProfileRules.OffsiteUnverified
            ? "unverified"
            : rpoStatus == "missed" || rtoStatus == "missed"
                ? "missed"
                : rpoStatus == "unverified" || rtoStatus == "unverified"
                    ? "unverified"
                    : "covered";
        var componentRto = components.ToDictionary(component => component, component => eligibleRestores
            .OrderByDescending(restore => restore.VerifiedAt)
            .FirstOrDefault(restore => QualifiesComponentRestore(restore, eligibleLocalJobs, component,
                profile.Version))?.RtoActualMinutes, StringComparer.OrdinalIgnoreCase);

        return new BackupCoverageDto(profile.Id, true, status, components, lastSuccessfulSnapshotAt,
            effectiveRpo, effectiveRto, rpoStatus, rtoStatus, componentRto, targetRpo, targetRto,
            lastSuccessfulSnapshotAt, lastFullRestore?.VerifiedAt, now, evidenceScope, offsiteStatus,
            lastOffsiteVerifiedAt);
    }

    public static BackupCoverageDto NotConfigured(string profileId, bool enabled, DateTimeOffset now) =>
        new(profileId, enabled, "not_configured", [], null, null, null, "not_configured", "not_configured",
            null, null, null, null, null, now, BackupProfileRules.LocalEvidenceScope,
            BackupProfileRules.OffsiteNotConfigured, null);

    private static bool HasSharedSnapshot(IEnumerable<BackupJobRecord> jobs)
    {
        var snapshots = jobs.Select(job => job.SnapshotAt).ToArray();
        return snapshots.Length > 0 && snapshots.All(snapshot => snapshot.HasValue) && snapshots.Distinct().Count() == 1;
    }

    private static bool QualifiesFullRestore(RestoreJobRecord restore, IReadOnlyList<BackupJobRecord> eligibleJobs,
        IReadOnlySet<string> requiredComponents)
    {
        var selected = SelectedJobs(restore, eligibleJobs);
        if (selected.Count == 0 || selected.Select(job => job.BackupSetId).Distinct().Count() != 1
            || !HasSharedSnapshot(selected)) return false;
        var restoredComponents = selected.Select(job => job.Component).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return requiredComponents.IsSubsetOf(restoredComponents);
    }

    private static bool QualifiesComponentRestore(RestoreJobRecord restore, IReadOnlyList<BackupJobRecord> eligibleJobs,
        string component, int profileVersion)
    {
        var selected = SelectedJobs(restore, eligibleJobs);
        return selected.Count > 0 && selected.All(job => job.ProfileVersion == profileVersion)
            && selected.Select(job => job.BackupSetId).Distinct().Count() == 1
            && HasSharedSnapshot(selected)
            && selected.Any(job => job.Component.Equals(component, StringComparison.OrdinalIgnoreCase));
    }

    private static List<BackupJobRecord> SelectedJobs(RestoreJobRecord restore, IReadOnlyList<BackupJobRecord> eligibleJobs)
    {
        if (restore.BackupIds is null || restore.BackupIds.Count == 0) return [];
        var ids = restore.BackupIds.ToHashSet();
        if (ids.Count != restore.BackupIds.Count) return [];
        var selected = eligibleJobs.Where(job => ids.Contains(job.Id)).ToList();
        return selected.Count == ids.Count ? selected : [];
    }

    private static (int RpoMinutes, int RtoMinutes) Target(string component) =>
        BackupProfileRules.TryGetTarget(component, out var rpo, out var rto)
            ? (rpo, rto)
            : throw new InvalidOperationException($"No documented RPO/RTO target for backup component {component}.");
}
