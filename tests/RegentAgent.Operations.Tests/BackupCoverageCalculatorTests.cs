using RegentAgent.Contracts.Operations;
using RegentAgent.Operations;
using Xunit;

namespace RegentAgent.Operations.Tests;

public sealed class BackupCoverageCalculatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 3, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Complete_local_set_uses_shared_snapshot_instead_of_component_time_extrema()
    {
        var snapshotAt = Now.AddHours(-2);
        var setId = Guid.NewGuid();
        var profile = Profile();
        var jobs = new[]
        {
            LocalJob("rustfs", setId, snapshotAt, snapshotAt.AddMinutes(30)),
            LocalJob("keyvault", setId, snapshotAt, snapshotAt.AddHours(1))
        };

        var coverage = BackupCoverageCalculator.Calculate(profile, jobs, [], Now);

        Assert.Equal("measured", coverage.RpoStatus);
        Assert.Equal(snapshotAt, coverage.LastSuccessfulAt);
        Assert.Equal(snapshotAt, coverage.LastSuccessfulSnapshotAt);
        Assert.Equal(120, coverage.EffectiveRpoMinutes);
        Assert.Equal("unverified", coverage.RtoStatus);
        Assert.Null(coverage.LastVerifiedFullRestoreAt);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Missing_or_mismatched_component_snapshot_is_unverified(bool mismatched)
    {
        var snapshotAt = Now.AddHours(-2);
        var setId = Guid.NewGuid();
        var rustfs = LocalJob("rustfs", setId, snapshotAt, snapshotAt.AddMinutes(30));
        var keyvault = LocalJob("keyvault", setId, snapshotAt, snapshotAt.AddHours(1));
        keyvault.SnapshotAt = mismatched ? snapshotAt.AddSeconds(1) : null;

        var coverage = BackupCoverageCalculator.Calculate(Profile(), [rustfs, keyvault], [], Now);

        Assert.Equal("unverified", coverage.RpoStatus);
        Assert.Null(coverage.LastSuccessfulAt);
        Assert.Null(coverage.LastSuccessfulSnapshotAt);
        Assert.Null(coverage.EffectiveRpoMinutes);
    }

    [Fact]
    public void Offsite_requires_matching_completed_evidence_before_expanding_evidence_scope()
    {
        var snapshotAt = Now.AddHours(-2);
        var setId = Guid.NewGuid();
        var profile = Profile(offsite: true);
        var rustfs = LocalJob("rustfs", setId, snapshotAt, snapshotAt.AddMinutes(30));
        var keyvault = LocalJob("keyvault", setId, snapshotAt, snapshotAt.AddHours(1));
        var offsite = OffsiteJob(setId, snapshotAt, profile.TargetRef);

        var blocked = BackupCoverageCalculator.Calculate(profile, [rustfs, keyvault, offsite], [], Now);
        Assert.Equal("unverified", blocked.Status);
        Assert.Equal(BackupProfileRules.LocalEvidenceScope, blocked.EvidenceScope);
        Assert.Equal(BackupProfileRules.OffsiteUnverified, blocked.OffsiteStatus);
        Assert.Null(blocked.LastOffsiteVerifiedAt);

        offsite.Status = "Completed";
        offsite.ManifestRef = "manifests/offsite.json";
        offsite.Sha256 = new string('b', 64);
        offsite.CompletedAt = snapshotAt.AddHours(2);

        var verified = BackupCoverageCalculator.Calculate(profile, [rustfs, keyvault, offsite], [], Now);
        Assert.Equal(BackupProfileRules.LocalAndOffsiteEvidenceScope, verified.EvidenceScope);
        Assert.Equal(BackupProfileRules.OffsiteVerified, verified.OffsiteStatus);
        Assert.Equal(offsite.CompletedAt, verified.LastOffsiteVerifiedAt);
    }

    [Fact]
    public void Missing_offsite_evidence_keeps_overall_status_unverified_even_when_local_rpo_is_missed()
    {
        var snapshotAt = Now.AddHours(-25);
        var setId = Guid.NewGuid();
        var profile = Profile(offsite: true);
        var jobs = new[]
        {
            LocalJob("rustfs", setId, snapshotAt, snapshotAt.AddMinutes(30)),
            LocalJob("keyvault", setId, snapshotAt, snapshotAt.AddHours(1)),
            OffsiteJob(setId, snapshotAt, profile.TargetRef)
        };

        var coverage = BackupCoverageCalculator.Calculate(profile, jobs, [], Now);

        Assert.Equal("missed", coverage.RpoStatus);
        Assert.Equal("unverified", coverage.Status);
        Assert.Equal(BackupProfileRules.LocalEvidenceScope, coverage.EvidenceScope);
        Assert.Equal(BackupProfileRules.OffsiteUnverified, coverage.OffsiteStatus);
    }

    [Theory]
    [InlineData("profile")]
    [InlineData("version")]
    [InlineData("set")]
    [InlineData("snapshot")]
    [InlineData("target")]
    [InlineData("manifest")]
    [InlineData("hash")]
    [InlineData("scope")]
    [InlineData("status")]
    public void Offsite_evidence_must_match_the_local_recovery_point_and_target(string mismatch)
    {
        var snapshotAt = Now.AddHours(-2);
        var setId = Guid.NewGuid();
        var profile = Profile(offsite: true);
        var rustfs = LocalJob("rustfs", setId, snapshotAt, snapshotAt.AddMinutes(30));
        var keyvault = LocalJob("keyvault", setId, snapshotAt, snapshotAt.AddHours(1));
        var offsite = OffsiteJob(setId, snapshotAt, profile.TargetRef);
        offsite.Status = "Completed";
        switch (mismatch)
        {
            case "profile": offsite.ProfileId = "other"; break;
            case "version": offsite.ProfileVersion++; break;
            case "set": offsite.BackupSetId = Guid.NewGuid(); break;
            case "snapshot": offsite.SnapshotAt = snapshotAt.AddSeconds(1); break;
            case "target": offsite.TargetRef = "s3://other-target"; break;
            case "manifest": offsite.ManifestRef = string.Empty; break;
            case "hash": offsite.Sha256 = string.Empty; break;
            case "scope": offsite.EvidenceScope = BackupProfileRules.LocalEvidenceScope; break;
            case "status": offsite.Status = "Blocked"; break;
        }

        var coverage = BackupCoverageCalculator.Calculate(profile, [rustfs, keyvault, offsite], [], Now);

        Assert.Equal(BackupProfileRules.LocalEvidenceScope, coverage.EvidenceScope);
        Assert.Equal(BackupProfileRules.OffsiteUnverified, coverage.OffsiteStatus);
        Assert.Null(coverage.LastOffsiteVerifiedAt);
    }

    [Fact]
    public void Isolated_manifest_verification_never_measures_service_rto()
    {
        var snapshotAt = Now.AddHours(-2);
        var setId = Guid.NewGuid();
        var jobs = new[]
        {
            LocalJob("rustfs", setId, snapshotAt, snapshotAt.AddMinutes(30)),
            LocalJob("keyvault", setId, snapshotAt, snapshotAt.AddHours(1))
        };
        var restore = new RestoreJobRecord
        {
            ProfileId = "default",
            BackupIds = jobs.Select(job => job.Id).ToArray(),
            ProfileVersion = 2,
            Scope = "Full",
            Status = RestoreJobStates.Verified,
            VerifiedAt = Now.AddMinutes(-30),
            VerificationMode = "isolated-manifest",
            MeasurementStatus = RestoreMeasurementStatuses.NotMeasured,
            RpoActualMinutes = 1,
            RtoActualMinutes = 60,
            ReportRef = "restores/report.json"
        };

        var coverage = BackupCoverageCalculator.Calculate(Profile(), jobs, [restore], Now);

        Assert.Equal("unverified", coverage.RtoStatus);
        Assert.Null(coverage.EffectiveRtoMinutes);
        Assert.Null(coverage.LastVerifiedFullRestoreAt);
        Assert.Null(coverage.ComponentRtoMinutes?["rustfs"]);
        Assert.Null(coverage.ComponentRtoMinutes?["keyvault"]);
    }

    [Fact]
    public void Future_measured_isolated_restore_can_supply_rto_evidence()
    {
        var snapshotAt = Now.AddHours(-2);
        var setId = Guid.NewGuid();
        var jobs = new[]
        {
            LocalJob("rustfs", setId, snapshotAt, snapshotAt.AddMinutes(30)),
            LocalJob("keyvault", setId, snapshotAt, snapshotAt.AddHours(1))
        };
        var restore = new RestoreJobRecord
        {
            ProfileId = "default",
            BackupIds = jobs.Select(job => job.Id).ToArray(),
            ProfileVersion = 2,
            Scope = "Full",
            Status = RestoreJobStates.Verified,
            VerifiedAt = Now.AddMinutes(-30),
            VerificationMode = "isolated-restore",
            MeasurementStatus = RestoreMeasurementStatuses.Measured,
            RtoActualMinutes = 60,
            ReportRef = "restores/report.json"
        };

        var coverage = BackupCoverageCalculator.Calculate(Profile(), jobs, [restore], Now);

        Assert.Equal("measured", coverage.RtoStatus);
        Assert.Equal(60, coverage.EffectiveRtoMinutes);
        Assert.Equal(restore.VerifiedAt, coverage.LastVerifiedFullRestoreAt);
        Assert.Equal(60, coverage.ComponentRtoMinutes?["rustfs"]);
        Assert.Equal(60, coverage.ComponentRtoMinutes?["keyvault"]);
    }

    private static BackupJobRecord OffsiteJob(Guid setId, DateTimeOffset snapshotAt, string targetRef) => new()
    {
        ProfileId = "default",
        BackupSetId = setId,
        SnapshotAt = snapshotAt,
        EvidenceScope = BackupProfileRules.OffsiteEvidenceScope,
        TargetRef = targetRef,
        ProfileVersion = 2,
        Component = BackupProfileRules.OffsiteComponent,
        Scope = "Deployment",
        Status = "Blocked",
        StartedAt = snapshotAt,
        CompletedAt = snapshotAt.AddHours(2)
    };

    private static BackupProfileRecord Profile(bool offsite = false) =>
        new("default", "local", true, offsite ? "rustfs,keyvault,offsite" : "rustfs,keyvault", 35)
        {
            RustFs = true,
            KeyVault = true,
            Offsite = offsite,
            TargetRef = offsite ? "s3://backup-target" : string.Empty,
            Schedule = "daily",
            Version = 2
        };

    private static BackupJobRecord LocalJob(string component, Guid setId, DateTimeOffset snapshotAt,
        DateTimeOffset completedAt) => new()
    {
        ProfileId = "default",
        BackupSetId = setId,
        SnapshotAt = snapshotAt,
        EvidenceScope = BackupProfileRules.LocalEvidenceScope,
        ProfileVersion = 2,
        Component = component,
        Scope = "Deployment",
        Status = "Completed",
        StartedAt = snapshotAt.AddMinutes(-5),
        CompletedAt = completedAt,
        ManifestRef = $"manifests/{component}.json",
        Sha256 = new string('a', 64)
    };
}
