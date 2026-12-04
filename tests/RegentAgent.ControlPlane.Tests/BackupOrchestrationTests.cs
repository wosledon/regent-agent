using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RegentAgent.Contracts.Operations;
using RegentAgent.Operations;
using RegentAgent.Storage;
using Xunit;

namespace RegentAgent.ControlPlane.Tests;

public sealed class BackupOrchestrationTests
{
    [Fact]
    public async Task Disabled_profile_has_no_false_rpo_or_rto()
    {
        var root = NewRoot();
        try
        {
            var clock = new MutableTimeProvider();
            var service = CreateService(root, clock);
            await service.SeedAsync(CancellationToken.None);
            var coverage = await service.GetCoverageAsync("default", CancellationToken.None);

            Assert.False(coverage.Enabled);
            Assert.Equal("not_configured", coverage.Status);
            Assert.Equal("not_configured", coverage.RpoStatus);
            Assert.Equal("not_configured", coverage.RtoStatus);
            Assert.Null(coverage.TargetRpoMinutes);
            Assert.Null(coverage.TargetRtoMinutes);
            Assert.Null(coverage.EffectiveRpoMinutes);
            Assert.Null(coverage.EffectiveRtoMinutes);
            Assert.Null(coverage.LastSuccessfulSnapshotAt);
            Assert.Null(coverage.LastVerifiedFullRestoreAt);
            Assert.Equal(BackupProfileRules.LocalEvidenceScope, coverage.EvidenceScope);
            Assert.Equal(BackupProfileRules.OffsiteNotConfigured, coverage.OffsiteStatus);
            Assert.Null(coverage.LastOffsiteVerifiedAt);
            Assert.NotNull(coverage.SnapshotAt);
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.RunBackupAsync("default", "SRE", CancellationToken.None));
        }
        finally { Delete(root); }
    }

    [Fact]
    public async Task Coverage_uses_documented_worst_case_targets_and_missed_status_only_with_evidence()
    {
        var root = NewRoot();
        try
        {
            var clock = new MutableTimeProvider();
            var service = CreateService(root, clock);
            await service.SeedAsync(CancellationToken.None);
            await File.WriteAllTextAsync(Path.Combine(root, "source", "keyvault.json"), "{}");
            var startedAt = clock.UtcNow;
            await ConfigureAsync(service, Profile("rustfs,keyvault", rustFs: true, keyVault: true));

            var unverified = await service.GetCoverageAsync("default", CancellationToken.None);
            Assert.Equal(1440, unverified.TargetRpoMinutes);
            Assert.Equal(480, unverified.TargetRtoMinutes);
            Assert.Equal("unverified", unverified.RpoStatus);
            Assert.Equal("unverified", unverified.RtoStatus);
            Assert.Null(unverified.LastSuccessfulSnapshotAt);
            Assert.Null(unverified.LastVerifiedFullRestoreAt);

            var jobs = await service.RunBackupAsync("default", "SRE", CancellationToken.None);
            Assert.All(jobs, job =>
            {
                Assert.Equal(startedAt, job.SnapshotAt);
                Assert.Equal(BackupProfileRules.LocalEvidenceScope, job.EvidenceScope);
            });
            var snapshot = await service.GetCoverageAsync("default", CancellationToken.None);
            Assert.Equal("measured", snapshot.RpoStatus);
            Assert.Equal("unverified", snapshot.RtoStatus);
            Assert.Equal(startedAt, snapshot.LastSuccessfulSnapshotAt);
            Assert.Equal(startedAt, snapshot.LastSuccessfulAt);
            Assert.Null(snapshot.LastVerifiedFullRestoreAt);

            var restore = await service.RequestRestoreAsync(new RestoreRequest(jobs.Select(job => job.Id).ToArray(), "Full"),
                "SRE-One", CancellationToken.None);
            clock.UtcNow = startedAt.AddHours(9);
            var verified = await service.ApproveRestoreAsync(restore.Id, Evidence(), "SRE-Two", CancellationToken.None);
            Assert.Equal(RestoreMeasurementStatuses.NotMeasured, verified.MeasurementStatus);
            Assert.Null(verified.RpoActualMinutes);
            Assert.Null(verified.RtoActualMinutes);
            Assert.Equal(clock.UtcNow, verified.VerifiedAt);

            var manifestOnly = await service.GetCoverageAsync("default", CancellationToken.None);
            Assert.Equal("measured", manifestOnly.RpoStatus);
            Assert.Equal("unverified", manifestOnly.RtoStatus);
            Assert.Equal("unverified", manifestOnly.Status);
            Assert.Null(manifestOnly.EffectiveRtoMinutes);
            Assert.Null(manifestOnly.LastVerifiedFullRestoreAt);
            Assert.Null(manifestOnly.ComponentRtoMinutes?["rustfs"]);
            Assert.Null(manifestOnly.ComponentRtoMinutes?["keyvault"]);
            Assert.Equal(clock.UtcNow, manifestOnly.SnapshotAt);

            clock.UtcNow = startedAt.AddHours(25);
            var missedRpo = await service.GetCoverageAsync("default", CancellationToken.None);
            Assert.Equal("missed", missedRpo.RpoStatus);
            Assert.Equal(1500, missedRpo.EffectiveRpoMinutes);
            Assert.Equal(startedAt, missedRpo.LastSuccessfulSnapshotAt);
        }
        finally { Delete(root); }
    }

    [Fact]
    public async Task Manifest_only_restore_does_not_measure_service_rto()
    {
        var root = NewRoot();
        try
        {
            var clock = new MutableTimeProvider();
            var service = CreateService(root, clock);
            await service.SeedAsync(CancellationToken.None);
            var startedAt = clock.UtcNow;
            await ConfigureAsync(service, Profile("rustfs", rustFs: true));
            var job = Assert.Single(await service.RunBackupAsync("default", "SRE", CancellationToken.None));
            var restore = await service.RequestRestoreAsync(new RestoreRequest([job.Id], "Full"),
                "SRE-One", CancellationToken.None);
            clock.UtcNow = startedAt.AddHours(1);
            var verified = await service.ApproveRestoreAsync(restore.Id, Evidence(), "SRE-Two", CancellationToken.None);
            Assert.Equal(RestoreMeasurementStatuses.NotMeasured, verified.MeasurementStatus);
            Assert.Null(verified.RpoActualMinutes);
            Assert.Null(verified.RtoActualMinutes);

            var coverage = await service.GetCoverageAsync("default", CancellationToken.None);
            Assert.Equal("unverified", coverage.Status);
            Assert.Equal("measured", coverage.RpoStatus);
            Assert.Equal("unverified", coverage.RtoStatus);
            Assert.Equal(60, coverage.EffectiveRpoMinutes);
            Assert.Null(coverage.EffectiveRtoMinutes);
            Assert.Null(coverage.LastVerifiedFullRestoreAt);
            Assert.Null(coverage.ComponentRtoMinutes?["rustfs"]);
        }
        finally { Delete(root); }
    }

    [Fact]
    public async Task Tenant_restore_requires_tenant_evidence_and_never_proves_full_recovery()
    {
        var root = NewRoot();
        try
        {
            var service = CreateService(root);
            await service.SeedAsync(CancellationToken.None);
            await ConfigureAsync(service, Profile("rustfs", rustFs: true));
            var deploymentJob = Assert.Single(await service.RunBackupAsync("default", "SRE", CancellationToken.None));
            var jobs = new JsonDocumentStore<BackupJobRecord>(Path.Combine(root, "jobs.json"));
            var unsupported = await Assert.ThrowsAsync<OpsRequestException>(() => service.RequestRestoreAsync(
                new RestoreRequest([deploymentJob.Id], "Tenant", "demo"), "SRE-One", CancellationToken.None));
            Assert.Equal(OpsErrorCodes.UnsupportedScope, unsupported.Code);

            var tenantJob = new BackupJobRecord
            {
                ProfileId = deploymentJob.ProfileId, BackupSetId = Guid.NewGuid(),
                SnapshotAt = deploymentJob.SnapshotAt,
                EvidenceScope = BackupProfileRules.LocalEvidenceScope, TargetRef = string.Empty,
                ProfileVersion = deploymentJob.ProfileVersion, Component = deploymentJob.Component,
                Scope = "Tenant", TenantId = "demo", Status = "Completed",
                StartedAt = deploymentJob.StartedAt, CompletedAt = deploymentJob.CompletedAt,
                SnapshotRef = deploymentJob.SnapshotRef, ManifestRef = deploymentJob.ManifestRef,
                Sha256 = deploymentJob.Sha256, RetentionUntil = deploymentJob.RetentionUntil
            };
            await jobs.PutAsync(tenantJob.Id.ToString(), tenantJob, CancellationToken.None);
            var restore = await service.RequestRestoreAsync(new RestoreRequest([tenantJob.Id], "Tenant", "demo"),
                "SRE-One", CancellationToken.None);
            await service.ApproveRestoreAsync(restore.Id, Evidence(), "SRE-Two", CancellationToken.None);

            var coverage = await service.GetCoverageAsync("default", CancellationToken.None);
            Assert.Equal("unverified", coverage.RtoStatus);
            Assert.Null(coverage.EffectiveRtoMinutes);
            Assert.Null(coverage.LastVerifiedFullRestoreAt);
            Assert.Null(coverage.ComponentRtoMinutes?["rustfs"]);
        }
        finally { Delete(root); }
    }

    [Fact]
    public async Task Profile_updates_are_versioned_and_audit_the_complete_change()
    {
        var root = NewRoot();
        try
        {
            var service = CreateService(root);
            await service.SeedAsync(CancellationToken.None);
            var updated = await ConfigureAsync(service, Profile("rustfs", rustFs: true), expectedVersion: 1);
            Assert.Equal(2, updated.Version);
            var conflict = await Assert.ThrowsAsync<OpsRequestException>(() => ConfigureAsync(service,
                Profile("rustfs", rustFs: true), expectedVersion: 1));
            Assert.Equal(OpsErrorCodes.VersionConflict, conflict.Code);

            var audit = Assert.Single(await new JsonDocumentStore<OpsAuditRecord>(Path.Combine(root, "audit.json"))
                .GetAllAsync(CancellationToken.None));
            Assert.Null(audit.Reason);
            Assert.True(audit.ReasonRecorded);
            Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("Test profile change"))).ToLowerInvariant(),
                audit.ReasonSha256);
            Assert.False(audit.BeforeState!.Enabled);
            Assert.True(audit.AfterState!.Enabled);
            Assert.Equal("rustfs", audit.AfterState.Components);
        }
        finally { Delete(root); }
    }

    [Fact]
    public async Task Run_backup_shares_one_snapshot_across_staggered_components_and_manifests()
    {
        var root = NewRoot();
        try
        {
            var clock = new AdvancingTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
            var service = CreateService(root, clock);
            await service.SeedAsync(CancellationToken.None);
            await File.WriteAllTextAsync(Path.Combine(root, "source", "keyvault.json"), "{}");
            await ConfigureAsync(service, Profile("rustfs,keyvault", rustFs: true, keyVault: true));
            var snapshotAt = clock.CurrentUtcNow;

            var jobs = await service.RunBackupAsync("default", "SRE", CancellationToken.None);

            Assert.Equal(2, jobs.Count);
            Assert.All(jobs, job =>
            {
                Assert.Equal(snapshotAt, job.SnapshotAt);
                Assert.Equal(BackupProfileRules.LocalEvidenceScope, job.EvidenceScope);
            });
            Assert.Equal(2, jobs.Select(job => job.StartedAt).Distinct().Count());
            Assert.Equal(2, jobs.Select(job => job.CompletedAt).Distinct().Count());
            var objects = new LocalFileObjectStore(Path.Combine(root, "objects"));
            foreach (var job in jobs)
            {
                await using var stream = await objects.OpenReadAsync(job.ManifestRef, CancellationToken.None);
                using var manifest = await JsonDocument.ParseAsync(stream!);
                Assert.Equal(snapshotAt, manifest.RootElement.GetProperty("snapshot_at").GetDateTimeOffset());
                Assert.Equal(BackupProfileRules.LocalEvidenceScope,
                    manifest.RootElement.GetProperty("evidence_scope").GetString());
            }

            var coverageAt = clock.CurrentUtcNow;
            var coverage = await service.GetCoverageAsync("default", CancellationToken.None);
            Assert.Equal(snapshotAt, coverage.LastSuccessfulSnapshotAt);
            Assert.Equal(snapshotAt, coverage.LastSuccessfulAt);
            Assert.Equal((int)(coverageAt - snapshotAt).TotalMinutes, coverage.EffectiveRpoMinutes);
        }
        finally { Delete(root); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Restore_rejects_legacy_or_mismatched_component_snapshots(bool mismatched)
    {
        var root = NewRoot();
        try
        {
            var service = CreateService(root);
            await service.SeedAsync(CancellationToken.None);
            await File.WriteAllTextAsync(Path.Combine(root, "source", "keyvault.json"), "{}");
            await ConfigureAsync(service, Profile("rustfs,keyvault", rustFs: true, keyVault: true));
            var jobs = await service.RunBackupAsync("default", "SRE", CancellationToken.None);
            var store = new JsonDocumentStore<BackupJobRecord>(Path.Combine(root, "jobs.json"));
            var keyvault = jobs.Single(job => job.Component == "keyvault");
            keyvault.SnapshotAt = mismatched ? keyvault.SnapshotAt!.Value.AddSeconds(1) : null;
            await store.PutAsync(keyvault.Id.ToString(), keyvault, CancellationToken.None);

            var coverage = await service.GetCoverageAsync("default", CancellationToken.None);
            Assert.Equal("unverified", coverage.RpoStatus);
            Assert.Null(coverage.LastSuccessfulSnapshotAt);
            var error = await Assert.ThrowsAsync<OpsRequestException>(() => service.RequestRestoreAsync(
                new RestoreRequest(jobs.Select(job => job.Id).ToArray(), "Full"), "SRE-One", CancellationToken.None));
            Assert.Equal(OpsErrorCodes.RestoreEvidenceStale, error.Code);
        }
        finally { Delete(root); }
    }

    [Fact]
    public async Task Offsite_configuration_blocks_success_until_matching_evidence_exists()
    {
        var root = NewRoot();
        try
        {
            var clock = new MutableTimeProvider();
            var service = CreateService(root, clock);
            await service.SeedAsync(CancellationToken.None);
            await ConfigureAsync(service, Profile("rustfs,offsite", rustFs: true, offsite: true,
                targetRef: "s3://backup-target"));

            var jobs = await service.RunBackupAsync("default", "SRE", CancellationToken.None);
            var local = Assert.Single(jobs, job => job.EvidenceScope == BackupProfileRules.LocalEvidenceScope);
            var offsite = Assert.Single(jobs, job => job.EvidenceScope == BackupProfileRules.OffsiteEvidenceScope);
            Assert.Equal("Completed", local.Status);
            Assert.Equal("Blocked", offsite.Status);
            Assert.Equal(BackupProfileRules.OffsiteComponent, offsite.Component);
            Assert.Equal("s3://backup-target", offsite.TargetRef);
            Assert.Equal(local.BackupSetId, offsite.BackupSetId);
            Assert.Equal(local.SnapshotAt, offsite.SnapshotAt);

            var blocked = await service.GetCoverageAsync("default", CancellationToken.None);
            Assert.Equal("measured", blocked.RpoStatus);
            Assert.Equal("unverified", blocked.Status);
            Assert.Equal(BackupProfileRules.LocalEvidenceScope, blocked.EvidenceScope);
            Assert.Equal(BackupProfileRules.OffsiteUnverified, blocked.OffsiteStatus);
            Assert.Null(blocked.LastOffsiteVerifiedAt);

            var objects = new LocalFileObjectStore(Path.Combine(root, "objects"));
            await using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("{}"));
            var manifest = await objects.PutAsync(new ObjectUploadRequest("manifests/offsite.json", stream, "application/json"),
                CancellationToken.None);
            offsite.Status = "Completed";
            offsite.ManifestRef = manifest.ObjectKey;
            offsite.Sha256 = manifest.Sha256;
            offsite.CompletedAt = clock.UtcNow;
            var store = new JsonDocumentStore<BackupJobRecord>(Path.Combine(root, "jobs.json"));
            await store.PutAsync(offsite.Id.ToString(), offsite, CancellationToken.None);

            var verified = await service.GetCoverageAsync("default", CancellationToken.None);
            Assert.Equal(BackupProfileRules.LocalAndOffsiteEvidenceScope, verified.EvidenceScope);
            Assert.Equal(BackupProfileRules.OffsiteVerified, verified.OffsiteStatus);
            Assert.Equal(clock.UtcNow, verified.LastOffsiteVerifiedAt);
            var unsupported = await Assert.ThrowsAsync<OpsRequestException>(() => service.RequestRestoreAsync(
                new RestoreRequest([offsite.Id], "Full"), "SRE-One", CancellationToken.None));
            Assert.Equal(OpsErrorCodes.UnsupportedScope, unsupported.Code);
        }
        finally { Delete(root); }
    }

    [Fact]
    public async Task Backups_are_sorted_and_unknown_coverage_does_not_create_a_profile()
    {
        var root = NewRoot();
        try
        {
            var service = CreateService(root);
            await service.SeedAsync(CancellationToken.None);
            var profiles = new JsonDocumentStore<BackupProfileRecord>(Path.Combine(root, "profiles.json"));
            await profiles.PutAsync("z", new BackupProfileRecord("z", "local", false, "none", 0), CancellationToken.None);
            await profiles.PutAsync("a", new BackupProfileRecord("a", "local", false, "none", 0), CancellationToken.None);

            var ordered = await service.BackupsAsync(CancellationToken.None);
            Assert.Equal(new[] { "a", "default", "z" }, ordered.Select(profile => profile.Id));

            var coverage = await service.GetCoverageAsync("missing", CancellationToken.None);
            Assert.False(coverage.Enabled);
            Assert.Equal("not_configured", coverage.Status);
            Assert.Equal(BackupProfileRules.LocalEvidenceScope, coverage.EvidenceScope);
            Assert.Equal(BackupProfileRules.OffsiteNotConfigured, coverage.OffsiteStatus);
            Assert.Null(await profiles.GetAsync("missing", CancellationToken.None));
            Assert.Equal(3, (await profiles.GetAllAsync(CancellationToken.None)).Count);
        }
        finally { Delete(root); }
    }

    private static BackupProfileRecord Profile(string components, bool rustFs = false, bool keyVault = false,
        bool offsite = false, string targetRef = "") =>
        new("default", "local", true, components, 35)
        {
            RustFs = rustFs,
            KeyVault = keyVault,
            Offsite = offsite,
            TargetRef = targetRef,
            Schedule = "daily"
        };

    private static Task<BackupProfileRecord> ConfigureAsync(OperationsService service, BackupProfileRecord profile,
        int expectedVersion = 1) => service.ConfigureBackupAsync(
            new BackupProfileUpdateRequest(profile, expectedVersion, "Test profile change"),
            $"\"{expectedVersion}\"", "SRE", CancellationToken.None);

    private static RestoreApprovalRequest Evidence() =>
        new("Manifest hashes and references verified", "evidence://backup-test/manifest", "isolated-manifest");

    private static OperationsService CreateService(string root, TimeProvider? clock = null)
    {
        clock ??= TimeProvider.System;
        return new OperationsService(
            new JsonDocumentStore<TenantAccount>(Path.Combine(root, "tenants.json")),
            new JsonDocumentStore<SupportGrantRecord>(Path.Combine(root, "grants.json")),
            new JsonDocumentStore<BackupProfileRecord>(Path.Combine(root, "profiles.json")),
            new JsonDocumentStore<OpsAuditRecord>(Path.Combine(root, "audit.json")),
            new JsonDocumentStore<BackupJobRecord>(Path.Combine(root, "jobs.json")),
            new JsonDocumentStore<RestoreJobRecord>(Path.Combine(root, "restores.json")),
            new LocalFileObjectStore(Path.Combine(root, "objects")), clock,
            new OpsCursorSigner(), new OpsSnapshotStore(clock),
            new JsonDocumentStore<SupportGrantDecisionRecord>(Path.Combine(root, "grant-decisions.json")),
            sources: new BackupSourceOptions(Path.Combine(root, "source")));
    }

    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), $"backup-orchestration-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(root, "source", "objects"));
        File.WriteAllText(Path.Combine(root, "source", "objects", ".snapshot-verified"), "verified");
        return root;
    }

    private static void Delete(string root)
    {
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }

    private sealed class AdvancingTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset current = start;

        public DateTimeOffset CurrentUtcNow => current;

        public override DateTimeOffset GetUtcNow()
        {
            var value = current;
            current = current.AddMinutes(1);
            return value;
        }
    }

    private sealed class MutableTimeProvider : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => UtcNow;
    }
}
