using System.Text.Json;
using RegentAgent.Contracts.Operations;
using Xunit;

namespace RegentAgent.Contracts.Tests;

public sealed class BackupContractTests
{
    [Fact]
    public void Legacy_backup_jobs_default_to_deployment_scope_without_tenant_evidence()
    {
        var job = JsonSerializer.Deserialize<BackupJobRecord>(
            """{"id":"11111111-1111-1111-1111-111111111111","profileId":"default","component":"rustfs","status":"Completed"}""",
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        Assert.Equal("Deployment", job.Scope);
        Assert.Null(job.TenantId);
        Assert.Null(job.SnapshotAt);
        Assert.Equal(string.Empty, job.EvidenceScope);
        Assert.Equal(string.Empty, job.TargetRef);
    }

    [Fact]
    public void Backup_job_contract_roundtrips_recovery_point_and_evidence_scope()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var snapshotAt = DateTimeOffset.Parse("2026-01-01T00:00:00Z");
        var job = new BackupJobRecord
        {
            ProfileId = "default",
            BackupSetId = Guid.NewGuid(),
            SnapshotAt = snapshotAt,
            EvidenceScope = "offsite",
            TargetRef = "s3://backup-target",
            ProfileVersion = 3,
            Component = "offsite",
            Status = "Completed"
        };

        var restored = JsonSerializer.Deserialize<BackupJobRecord>(JsonSerializer.Serialize(job, options), options)!;

        Assert.Equal(job.BackupSetId, restored.BackupSetId);
        Assert.Equal(snapshotAt, restored.SnapshotAt);
        Assert.Equal("offsite", restored.EvidenceScope);
        Assert.Equal("s3://backup-target", restored.TargetRef);
    }

    [Fact]
    public void Restore_scope_contract_keeps_full_and_tenant_targets_distinct()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var full = JsonSerializer.Deserialize<RestoreRequest>(
            """{"backupIds":["11111111-1111-1111-1111-111111111111"],"scope":"Full"}""", options)!;
        var tenant = JsonSerializer.Deserialize<RestoreRequest>(
            """{"backupIds":["11111111-1111-1111-1111-111111111111"],"scope":"Tenant","tenantId":"demo"}""", options)!;

        Assert.Null(full.TenantId);
        Assert.Equal("demo", tenant.TenantId);
    }

    [Fact]
    public void Restore_approval_attempt_contract_roundtrips_recovery_fields()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var attemptId = Guid.NewGuid();
        var restore = new RestoreJobRecord
        {
            Id = Guid.NewGuid(),
            ProfileId = "default",
            BackupIds = [Guid.NewGuid()],
            ProfileVersion = 3,
            ProfileComponents = ["rustfs"],
            BackupComponents = ["rustfs"],
            Status = RestoreJobStates.ApprovalAttempted,
            ApprovalAttemptId = attemptId,
            ApprovalRequestHash = new string('a', 64),
            ReportSha256 = new string('b', 64),
            VerificationMode = "isolated-manifest",
            MeasurementStatus = RestoreMeasurementStatuses.NotMeasured,
            Resolution = "Isolated verification"
        };

        var json = JsonSerializer.Serialize(restore, options);
        var restored = JsonSerializer.Deserialize<RestoreJobRecord>(json, options)!;

        Assert.Equal(3, restored.ProfileVersion);
        Assert.Equal(["rustfs"], restored.ProfileComponents);
        Assert.Equal(["rustfs"], restored.BackupComponents);
        Assert.Equal(RestoreJobStates.ApprovalAttempted, restored.Status);
        Assert.Equal(attemptId, restored.ApprovalAttemptId);
        Assert.Equal(new string('a', 64), restored.ApprovalRequestHash);
        Assert.Equal(new string('b', 64), restored.ReportSha256);
        Assert.Equal("isolated-manifest", restored.VerificationMode);
        Assert.Equal("not_measured", restored.MeasurementStatus);
        Assert.Null(restored.RpoActualMinutes);
        Assert.Null(restored.RtoActualMinutes);
        Assert.Equal("Isolated verification", restored.Resolution);
    }

    [Fact]
    public void Coverage_contract_exposes_targets_and_evidence_timestamps()
    {
        var coverage = new BackupCoverageDto("default", true, "unverified", ["rustfs"], null, null, null,
            "unverified", "unverified", null, 1440, 480, null, null,
            DateTimeOffset.UnixEpoch, EvidenceScope: "local", OffsiteStatus: "unverified",
            LastOffsiteVerifiedAt: null);
        var json = JsonSerializer.SerializeToElement(coverage, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Equal(1440, json.GetProperty("targetRpoMinutes").GetInt32());
        Assert.Equal(480, json.GetProperty("targetRtoMinutes").GetInt32());
        Assert.Equal(DateTimeOffset.UnixEpoch, json.GetProperty("snapshotAt").GetDateTimeOffset());
        Assert.True(json.TryGetProperty("lastSuccessfulSnapshotAt", out _));
        Assert.True(json.TryGetProperty("lastVerifiedFullRestoreAt", out _));
        Assert.Equal("local", json.GetProperty("evidenceScope").GetString());
        Assert.Equal("unverified", json.GetProperty("offsiteStatus").GetString());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("lastOffsiteVerifiedAt").ValueKind);
    }
}
