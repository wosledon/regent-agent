using System.Net;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using RegentAgent.Contracts.Operations;
using RegentAgent.Operations;
using RegentAgent.Storage;
using Xunit;

namespace RegentAgent.Operations.Tests;

public sealed partial class OperationsApiTests
{
    [Fact]
    public async Task Unknown_backup_run_update_and_coverage_ids_do_not_retain_state_gates()
    {
        using var factory = new OperationsWebApplicationFactory("Development", true);
        var service = factory.Services.GetRequiredService<OperationsService>();
        Assert.Null(typeof(OperationsService).GetField("BackupStateGates",
            BindingFlags.Static | BindingFlags.NonPublic));
        const int UnknownProfileCount = 32;
        var unknownProfileIds = Enumerable.Range(0, UnknownProfileCount)
            .Select(_ => $"unknown-{Guid.NewGuid():N}")
            .ToArray();

        for (var attempt = 0; attempt < 2; attempt++)
        {
            foreach (var profileId in unknownProfileIds)
            {
                var coverage = await service.GetCoverageAsync(profileId, CancellationToken.None);
                Assert.Equal("not_configured", coverage.Status);
                await Assert.ThrowsAsync<KeyNotFoundException>(() =>
                    service.RunBackupAsync(profileId, "operator", CancellationToken.None));
                var update = new BackupProfileUpdateRequest(
                    new BackupProfileRecord(profileId, "local", false, "none", 0), 1, "Unknown profile");
                await Assert.ThrowsAsync<KeyNotFoundException>(() =>
                    service.ConfigureBackupAsync(update, "\"1\"", "operator", CancellationToken.None));
            }
        }

        var gateKeys = GetOpsConcurrencyGateKeys();
        Assert.All(unknownProfileIds, profileId => AssertBackupGateNotRetained(gateKeys, profileId));
    }

    private static string[] GetOpsConcurrencyGateKeys()
    {
        var gatesField = typeof(OpsConcurrency).GetField("Gates", BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Operations concurrency gates are not available for verification.");
        var lockField = typeof(OpsConcurrency).GetField("GatesLock", BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Operations concurrency gate lock is not available for verification.");
        var gates = Assert.IsAssignableFrom<System.Collections.IDictionary>(gatesField.GetValue(null));
        var gatesLock = lockField.GetValue(null)
            ?? throw new InvalidOperationException("Operations concurrency gate lock is not available for verification.");
        lock (gatesLock)
        {
            return gates.Keys.Cast<string>().ToArray();
        }
    }

    private static void AssertBackupGateNotRetained(IEnumerable<string> gateKeys, string profileId) =>
        Assert.DoesNotContain(gateKeys, key => key.Contains(profileId, StringComparison.Ordinal));

    [Fact]
    public async Task Overlong_backup_profile_ids_return_bad_request_without_retaining_state_gates()
    {
        using var factory = new OperationsWebApplicationFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var profileId = new string('x', 201);

        using var coverage = await client.GetAsync($"/ops/backup-coverage/{profileId}");
        using var run = await SendWriteAsync(client, "POST", "/ops/backups/run",
            $$"""{"profileId":"{{profileId}}"}""");
        var profile = new
        {
            id = profileId, deploymentId = "local", enabled = false, components = "none", retentionDays = 0
        };
        using var update = await SendWriteAsync(client, "PUT", "/ops/backup-profile",
            JsonSerializer.Serialize(new { profile, expectedVersion = 1, reason = "Overlong profile ID" }),
            new Dictionary<string, string> { ["If-Match"] = "\"1\"" });

        Assert.Equal(HttpStatusCode.BadRequest, coverage.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, run.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, update.StatusCode);
        AssertBackupGateNotRetained(GetOpsConcurrencyGateKeys(), profileId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Restore_paths_validate_profile_ids_before_retaining_state_gates(bool overlong)
    {
        using var factory = new OperationsWebApplicationFactory("Development", true);
        var service = factory.Services.GetRequiredService<OperationsService>();
        var profileId = overlong ? new string('x', 201) : $"unknown-{Guid.NewGuid():N}";
        var backupId = Guid.NewGuid();
        await factory.Services.GetRequiredService<JsonDocumentStore<BackupJobRecord>>().PutAsync(
            backupId.ToString(), new BackupJobRecord
            {
                Id = backupId, ProfileId = profileId, BackupSetId = Guid.NewGuid(), Component = "rustfs",
                Status = "Completed"
            }, CancellationToken.None);
        var restoreId = Guid.NewGuid();
        await factory.Services.GetRequiredService<JsonDocumentStore<RestoreJobRecord>>().PutAsync(
            restoreId.ToString(), new RestoreJobRecord
            {
                Id = restoreId, ProfileId = profileId, BackupIds = [backupId], Requester = "requester",
                Status = RestoreJobStates.PendingApproval, RequestedAt = DateTimeOffset.UtcNow
            }, CancellationToken.None);
        var approval = new RestoreApprovalRequest("Verified", "evidence://restore", "isolated-manifest");

        if (overlong)
        {
            var requestError = await Assert.ThrowsAsync<OpsRequestException>(() =>
                service.RequestRestoreAsync(new RestoreRequest([backupId], "Full"), "requester", CancellationToken.None));
            var approvalError = await Assert.ThrowsAsync<OpsRequestException>(() =>
                service.ApproveRestoreAsync(restoreId, approval, "approver", CancellationToken.None));
            Assert.Equal(StatusCodes.Status400BadRequest, requestError.StatusCode);
            Assert.Equal(StatusCodes.Status400BadRequest, approvalError.StatusCode);
        }
        else
        {
            await Assert.ThrowsAsync<KeyNotFoundException>(() =>
                service.RequestRestoreAsync(new RestoreRequest([backupId], "Full"), "requester", CancellationToken.None));
            await Assert.ThrowsAsync<KeyNotFoundException>(() =>
                service.ApproveRestoreAsync(restoreId, approval, "approver", CancellationToken.None));
        }

        AssertBackupGateNotRetained(GetOpsConcurrencyGateKeys(), profileId);
    }

    [Fact]
    public async Task Restore_request_rejects_duplicate_backup_ids_instead_of_normalizing_them()
    {
        using var factory = new OperationsWebApplicationFactory("Development", true);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", CreateCookie(factory, "SRE"));
        var backup = Assert.Single(await CreateCompletedBackupSetAsync(factory, client, includeKeyVault: false));

        using var response = await SendWriteAsync(client, "POST", "/ops/restores",
            $$"""{"backupIds":["{{backup.Id}}","{{backup.Id}}"],"scope":"Full"}""");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("INVALID_ARGUMENT", document.RootElement.GetProperty("error").GetProperty("code").GetString());
        Assert.Empty(await factory.Services.GetRequiredService<JsonDocumentStore<RestoreJobRecord>>()
            .GetAllAsync(CancellationToken.None));
        var audits = await factory.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>()
            .GetAllAsync(CancellationToken.None);
        Assert.DoesNotContain(audits, audit => audit.Action == "backup.restore_requested");
    }
}
