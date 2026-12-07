using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RegentAgent.AgentIdentity;
using RegentAgent.Contracts.Runtime;
using RegentAgent.ControlPlane.Data;
using RegentAgent.Storage;

namespace RegentAgent.ControlPlane.Application;

public sealed class TaskExecutionService(RegentDbContext db, IObjectStore objects, TimeProvider clock,
    AuditIntegrityService audit, AgentAssignmentTokenService assignmentTokens,
    DeliveryRuntimeProjectionService deliveryProjection, ModelOperationsService? models = null)
{
    public async Task<TaskClaim?> ClaimAsync(string runnerId, Guid tenantId, CancellationToken cancellationToken)
    {
        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(cancellationToken)
            : null;
        var now = clock.GetUtcNow();
        var candidates = await db.Tasks.Where(x => x.TenantId == tenantId &&
            (x.Status == "Pending" || x.Status == "Assigned" || x.Status == "InProgress")
            && x.AssigneeEmployeeId != null
            && !db.Employees.Any(employee => employee.TenantId == tenantId
                && employee.State == RegentAgent.Contracts.Enums.EmployeeState.Terminated
                && employee.Id == x.AssigneeEmployeeId))
            .ToListAsync(cancellationToken);
        var task = candidates.Where(x => x.Status == "Pending").OrderBy(x => x.UpdatedAt).FirstOrDefault()
            ?? candidates.Where(x => x.Status == "Assigned" && (x.LeaseExpiresAt is null || x.LeaseExpiresAt <= now))
                .OrderBy(x => x.UpdatedAt).FirstOrDefault()
            ?? candidates.Where(x => x.Status == "InProgress" && x.LeaseExpiresAt is not null && x.LeaseExpiresAt <= now)
                .OrderBy(x => x.LeaseExpiresAt).FirstOrDefault();
        if (task is null)
        {
            if (transaction is not null) await transaction.CommitAsync(cancellationToken);
            return null;
        }

        var employee = await ResolveEmployeeAsync(tenantId, task.AssigneeEmployeeId, cancellationToken);
        var period = db.EmploymentPeriods.Local.FirstOrDefault(x => x.TenantId == tenantId
            && x.EmployeeId == employee.Id && x.EndedAt == null)
            ?? await db.EmploymentPeriods.AsNoTracking().FirstOrDefaultAsync(
                x => x.TenantId == tenantId && x.EmployeeId == employee.Id && x.EndedAt == null, cancellationToken)
            ?? throw new InvalidOperationException("Active employment is required to issue an assignment token.");
        task.Assignee = employee.DisplayName;
        task.AssigneeEmployeeId = employee.Id;
        task.AccountableEmployeeId ??= employee.Id;
        task.Status = "InProgress";
        task.LeaseOwner = runnerId;
        task.LeaseToken = Guid.NewGuid().ToString("N");
        task.LeaseExpiresAt = now.AddMinutes(2);
        task.Attempt += 1;
        task.Version++;
        task.UpdatedAt = now;
        var delegation = await db.TaskCoordinations.SingleOrDefaultAsync(x => x.TenantId == tenantId
            && x.TaskId == task.Id && x.Kind == "Delegation" && x.Status == "Accepted"
            && x.TargetEmployeeId == employee.Id, cancellationToken);
        if (delegation is not null)
        {
            delegation.Status = "InProgress";
            delegation.UpdatedAt = now;
            delegation.Version++;
        }
        await db.SaveChangesAsync(cancellationToken);
        if (transaction is not null) await transaction.CommitAsync(cancellationToken);
        await deliveryProjection.MarkRuntimeClaimedAsync(tenantId, task.Id, cancellationToken);
        var scopes = new HashSet<string>(AgentScopes.Baseline, StringComparer.OrdinalIgnoreCase);
        var position = await db.Positions.AsNoTracking().SingleOrDefaultAsync(
            x => x.TenantId == tenantId && x.Id == period.PositionId, cancellationToken);
        if (position is not null)
            foreach (var capability in JsonSerializer.Deserialize<string[]>(position.CapabilitiesJson) ?? [])
                scopes.Add(capability);
        var scopeArray = scopes.ToArray();
        var assignment = assignmentTokens.Issue(new AgentAssignmentRequest(tenantId, employee.Id, task.Id, runnerId, scopeArray, period.Id));
        var modelRoute = await ResolveModelRouteAsync(tenantId, employee.Id, cancellationToken);
        return new TaskClaim(task.Id, task.Title, task.TaskType, task.ProjectId, task.LeaseToken,
            task.LeaseExpiresAt.Value, tenantId, employee.Id, assignment.Token, assignment.Identity.ExpiresAt,
            scopeArray, runnerId, modelRoute);
    }

    private async Task<TaskModelRoute?> ResolveModelRouteAsync(Guid tenantId, Guid employeeId,
        CancellationToken cancellationToken)
    {
        if (models is null) return null;
        var pool = await models.GetAsync(tenantId, cancellationToken);
        var binding = pool.Bindings.FirstOrDefault(candidate => candidate.EmployeeId == employeeId
            && candidate.Status == "Active");
        if (binding is null) return null;
        var entry = pool.Catalog.FirstOrDefault(candidate => candidate.Provider == binding.Provider
            && candidate.ModelId == binding.ModelId);
        if (entry is null || entry.Protocol is not ("OpenAI" or "Anthropic")) return null;
        var connection = pool.Providers.FirstOrDefault(candidate =>
            candidate.Provider.Equals(binding.Provider, StringComparison.OrdinalIgnoreCase)
            || candidate.ProviderId.Equals(binding.Provider, StringComparison.OrdinalIgnoreCase));
        if (connection is null || connection.Status != "Ready" || string.IsNullOrWhiteSpace(connection.KeyRef))
            return null;
        return new TaskModelRoute(entry.Protocol == "Anthropic" ? "anthropic" : "openai", entry.ModelId,
            entry.Protocol, connection.KeyRef, connection.BaseUrl, entry.InputPricePerMillion,
            entry.OutputPricePerMillion, entry.Currency, entry.Version);
    }

    public async Task<bool> CheckpointAsync(Guid taskId, TaskCheckpoint checkpoint, Guid tenantId,
        CancellationToken cancellationToken)
    {
        var task = await db.Tasks.SingleOrDefaultAsync(x => x.TenantId == tenantId && x.Id == taskId, cancellationToken);
        if (task is null || task.LeaseToken != checkpoint.LeaseToken || task.Status == "Interrupted"
            || task.LeaseExpiresAt <= clock.GetUtcNow()) return false;
        task.CheckpointJson = checkpoint.CheckpointJson;
        task.LeaseExpiresAt = clock.GetUtcNow().AddMinutes(2);
        task.Version++;
        task.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> CompleteAsync(Guid taskId, TaskCompletion completion, Guid tenantId,
        CancellationToken cancellationToken)
    {
        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(cancellationToken)
            : null;
        var task = await db.Tasks.SingleOrDefaultAsync(x => x.TenantId == tenantId && x.Id == taskId, cancellationToken);
        if (task is null || task.LeaseToken != completion.LeaseToken || task.Status == "Interrupted"
            || task.LeaseExpiresAt <= clock.GetUtcNow())
        {
            return false;
        }

        task.Status = completion.Status == "Failed" ? "Failed" : "Done";
        task.LeaseOwner = null;
        task.LeaseToken = null;
        task.LeaseExpiresAt = null;
        task.CheckpointJson = null;
        task.Version++;
        task.UpdatedAt = clock.GetUtcNow();
        var delegation = await db.TaskCoordinations.SingleOrDefaultAsync(x => x.TenantId == tenantId
            && x.TaskId == task.Id && x.Kind == "Delegation" && x.Status == "InProgress"
            && x.TargetEmployeeId == task.AssigneeEmployeeId, cancellationToken);
        if (delegation is not null)
        {
            delegation.Status = "Completed";
            delegation.CompletedAt = delegation.UpdatedAt = clock.GetUtcNow();
            delegation.Version++;
        }
        var project = await db.Projects.AsNoTracking().SingleAsync(x => x.TenantId == tenantId && x.Id == task.ProjectId, cancellationToken);
        var employee = await ResolveEmployeeAsync(tenantId, task.AssigneeEmployeeId, cancellationToken);

        var workId = Guid.NewGuid();
        db.WorkEntries.Add(new WorkEntryRecord
        {
            Id = workId, TenantId = tenantId, EmployeeId = employee.Id, TaskId = task.Id,
            OccurredAt = clock.GetUtcNow(), Title = task.Title, EventType = "task.completed",
            Status = task.Status, NextAction = task.Status == "Done" ? null : "Review failure",
            CostMinor = task.CostMinor, Currency = task.Currency,
            EvidenceJson = JsonSerializer.Serialize(completion.EvidenceRefs)
        });

        var artifactId = Guid.NewGuid();
        var objectKey = $"tenants/{tenantId}/projects/{task.ProjectId}/artifacts/{artifactId}";
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(completion.Output));
        var stored = await objects.PutAsync(new ObjectUploadRequest(objectKey, stream, "text/markdown"), cancellationToken);
        db.Artifacts.Add(new ArtifactRecord
        {
            Id = artifactId, TenantId = tenantId, ProjectId = task.ProjectId, TaskId = task.Id,
            ObjectKey = objectKey, Hash = stored.Sha256, ContentType = stored.ContentType,
            Length = stored.Length, UploadState = "Ready", CreatedAt = clock.GetUtcNow()
        });

        await audit.AppendAsync(tenantId, "task.completed", employee.DisplayName,
            new { task_id = task.Id, status = task.Status, artifact_id = artifactId, project = project.Name }, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        if (transaction is not null) await transaction.CommitAsync(cancellationToken);
        await deliveryProjection.MarkRuntimeCompletedAsync(tenantId, task.Id, cancellationToken);
        return true;
    }

    private async Task<EmployeeRecord> ResolveEmployeeAsync(Guid tenantId, Guid? employeeId,
        CancellationToken cancellationToken)
    {
        if (employeeId is not { } id)
            throw new InvalidOperationException("Task must be explicitly assigned to a stable employee before execution.");
        var employee = await db.Employees.SingleOrDefaultAsync(
            x => x.TenantId == tenantId && x.Id == id, cancellationToken)
            ?? throw new KeyNotFoundException("Assigned employee not found.");
        if (employee.State == RegentAgent.Contracts.Enums.EmployeeState.Terminated)
            throw new InvalidOperationException("Terminated employees cannot execute tasks.");
        await EnsureActiveEmploymentAsync(employee, cancellationToken);
        return employee;
    }

    private async Task EnsureActiveEmploymentAsync(EmployeeRecord employee, CancellationToken cancellationToken)
    {
        if (await db.EmploymentPeriods.AnyAsync(x => x.TenantId == employee.TenantId
                && x.EmployeeId == employee.Id && x.EndedAt == null, cancellationToken))
            return;
        var position = await db.Positions.FirstOrDefaultAsync(x => x.TenantId == employee.TenantId
            && x.Name == "Runner", cancellationToken);
        if (position is null)
        {
            position = new PositionRecord
            {
                Id = Guid.NewGuid(), TenantId = employee.TenantId, Name = "Runner",
                Responsibilities = "Execute assigned runtime work.", Status = "Filled"
            };
            position.Path = PositionPath.Root(position.Id);
            db.Positions.Add(position);
        }
        employee.Position = position.Name;
        db.EmploymentPeriods.Add(new EmploymentPeriodRecord
        {
            Id = Guid.NewGuid(), TenantId = employee.TenantId, EmployeeId = employee.Id,
            PositionId = position.Id, Kind = "Primary", StartedAt = clock.GetUtcNow()
        });
    }
}
