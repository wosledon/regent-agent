using System.Security.Cryptography;
using RegentAgent.Contracts.Operations;
using RegentAgent.Storage;

namespace RegentAgent.Operations;

internal static class RestoreEvidenceValidator
{
    public static async Task<IReadOnlyList<BackupJobRecord>> ValidateAsync(RestoreJobRecord restore,
        BackupProfileRecord profile, IReadOnlyList<BackupJobRecord> allJobs,
        JsonDocumentStore<TenantAccount> tenants, IObjectStore objects, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(restore);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(allJobs);

        var profileValidation = BackupProfileRules.Validate(profile);
        if (!profileValidation.Valid)
            throw ProfileValidationError(profileValidation);

        if (!profile.Enabled || BackupProfileRules.EnabledComponents(profile).Length == 0)
            throw new OpsRequestException(StatusCodes.Status409Conflict, OpsErrorCodes.RestoreNotConfigured,
                "Restore requires an enabled backup profile with at least one component.");
        if (restore.ProfileVersion != profile.Version)
            throw new OpsRequestException(StatusCodes.Status409Conflict, OpsErrorCodes.RestoreEvidenceStale,
                "The restore request is bound to a stale backup profile version.");

        var currentComponents = BackupProfileRules.EnabledComponents(profile)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var boundComponents = restore.ProfileComponents?
            .Where(component => !string.IsNullOrWhiteSpace(component))
            .ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        if (!currentComponents.SetEquals(boundComponents))
            throw new OpsRequestException(StatusCodes.Status409Conflict, OpsErrorCodes.RestoreComponentMismatch,
                "The backup profile components changed after the restore was requested.");

        var requestedIds = restore.BackupIds?.ToArray() ?? [];
        if (requestedIds.Length == 0 || requestedIds.Distinct().Count() != requestedIds.Length)
            throw new OpsRequestException(StatusCodes.Status409Conflict, OpsErrorCodes.ChecksumMismatch,
                "The restore request does not identify a valid backup set.");

        var jobs = requestedIds.Select(id => allJobs.FirstOrDefault(job => job.Id == id)).ToArray();
        if (jobs.Any(job => job is null))
            throw new OpsRequestException(StatusCodes.Status409Conflict, OpsErrorCodes.ChecksumMismatch,
                "A selected backup manifest is missing.");
        var selectedJobs = jobs.Cast<BackupJobRecord>().ToArray();
        if (selectedJobs.Any(job => !string.Equals(job.Status, "Completed", StringComparison.OrdinalIgnoreCase))
            || selectedJobs.Any(job => !string.Equals(job.ProfileId, restore.ProfileId, StringComparison.Ordinal))
            || selectedJobs.Any(job => job.ProfileVersion != profile.Version)
            || selectedJobs.Any(job => !job.BackupSetId.HasValue)
            || selectedJobs.Select(job => job.BackupSetId).Distinct().Count() != 1)
            throw new OpsRequestException(StatusCodes.Status409Conflict, OpsErrorCodes.RestoreEvidenceStale,
                "The selected backup evidence no longer matches the requested profile and backup set.");
        if (selectedJobs.Any(job => !string.Equals(job.EvidenceScope, BackupProfileRules.LocalEvidenceScope,
                StringComparison.OrdinalIgnoreCase)))
            throw new OpsRequestException(StatusCodes.Status409Conflict, OpsErrorCodes.UnsupportedScope,
                "Current restore verification supports local backup evidence only.");
        if (selectedJobs.Any(job => !job.SnapshotAt.HasValue)
            || selectedJobs.Select(job => job.SnapshotAt).Distinct().Count() != 1)
            throw new OpsRequestException(StatusCodes.Status409Conflict, OpsErrorCodes.RestoreEvidenceStale,
                "The selected backup evidence must share one non-null recovery-point timestamp.");

        var tenantId = restore.TenantId?.Trim();
        if (restore.Scope == "Full")
        {
            if (!string.IsNullOrEmpty(tenantId) || selectedJobs.Any(job =>
                    !string.Equals(job.Scope, "Deployment", StringComparison.OrdinalIgnoreCase)
                    || !string.IsNullOrEmpty(job.TenantId)))
                throw new OpsRequestException(StatusCodes.Status409Conflict, OpsErrorCodes.UnsupportedScope,
                    "Full restore requires deployment-scoped backup evidence.");
        }
        else if (restore.Scope == "Tenant")
        {
            if (selectedJobs.Any(job => !string.Equals(job.Scope, "Tenant", StringComparison.OrdinalIgnoreCase)))
                throw new OpsRequestException(StatusCodes.Status409Conflict, OpsErrorCodes.UnsupportedScope,
                    "Tenant restore requires tenant-scoped backup evidence.");
            if (string.IsNullOrEmpty(tenantId)
                || await tenants.GetAsync(tenantId, cancellationToken) is null
                || selectedJobs.Any(job => !string.Equals(job.TenantId, tenantId, StringComparison.Ordinal)))
                throw new OpsRequestException(StatusCodes.Status409Conflict, OpsErrorCodes.TenantScopeUnsupported,
                    "Every selected backup must match the requested tenant scope.");
        }
        else
        {
            throw new OpsRequestException(StatusCodes.Status409Conflict, OpsErrorCodes.UnsupportedScope,
                "Restore scope must be Full or Tenant.");
        }

        var selectedComponents = selectedJobs.Select(job => job.Component)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var boundBackupComponents = restore.BackupComponents?
            .Where(component => !string.IsNullOrWhiteSpace(component))
            .ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        if (!selectedComponents.SetEquals(boundBackupComponents))
            throw new OpsRequestException(StatusCodes.Status409Conflict, OpsErrorCodes.RestoreComponentMismatch,
                "The selected backup components changed after the restore was requested.");
        if (selectedComponents.Count == 0 || !selectedComponents.IsSubsetOf(currentComponents)
            || (restore.Scope == "Full" && !currentComponents.IsSubsetOf(selectedComponents)))
            throw new OpsRequestException(StatusCodes.Status409Conflict, OpsErrorCodes.RestoreComponentMismatch,
                "The selected backup evidence does not cover the bound profile components.");

        foreach (var job in selectedJobs)
        {
            if (string.IsNullOrWhiteSpace(job.ManifestRef) || string.IsNullOrWhiteSpace(job.Sha256))
                throw new OpsRequestException(StatusCodes.Status409Conflict, OpsErrorCodes.ChecksumMismatch,
                    $"Backup manifest missing for {job.Component}.");
            await using var stream = await objects.OpenReadAsync(job.ManifestRef, cancellationToken)
                ?? throw new OpsRequestException(StatusCodes.Status409Conflict, OpsErrorCodes.ChecksumMismatch,
                    $"Backup manifest missing for {job.Component}.");
            using var hash = SHA256.Create();
            var digest = Convert.ToHexString(await hash.ComputeHashAsync(stream, cancellationToken)).ToLowerInvariant();
            if (!string.Equals(digest, job.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new OpsRequestException(StatusCodes.Status409Conflict, OpsErrorCodes.ChecksumMismatch,
                    $"Backup checksum mismatch for {job.Component}.");
        }

        return selectedJobs;
    }

    private static OpsRequestException ProfileValidationError(BackupProfileValidationResult validation) =>
        new(StatusCodes.Status422UnprocessableEntity, validation.Issues[0].Code, validation.Issues[0].Message);
}
