using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RegentAgent.Contracts.Operations;
using RegentAgent.Storage;

namespace RegentAgent.Operations;

public sealed record BackupSourceOptions(string RootPath);

public sealed class OperationsService(
    JsonDocumentStore<TenantAccount> tenants,
    JsonDocumentStore<SupportGrantRecord> grants,
    JsonDocumentStore<BackupProfileRecord> backups,
    JsonDocumentStore<OpsAuditRecord> audits,
    JsonDocumentStore<BackupJobRecord> backupJobs,
    JsonDocumentStore<RestoreJobRecord> restoreJobs,
    IObjectStore objects,
    TimeProvider clock,
    OpsCursorSigner cursorSigner,
    OpsSnapshotStore snapshots,
    JsonDocumentStore<SupportGrantDecisionRecord> grantDecisions,
    BackupSourceOptions? sources = null,
    JsonDocumentStore<SupportGrantApprovalRecord>? supportApprovals = null)
{
    private const string BackupStateGatePrefix = "backup-state:";
    public const string DemoApprovalReference = "demo-tenant-approval";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        if ((await tenants.GetAllAsync(cancellationToken)).Count == 0)
        {
            var now = clock.GetUtcNow();
            await tenants.PutAsync("demo", new TenantAccount("demo", "Regent Demo", "Active", 4, 1)
            {
                UpdatedAt = now
            }, cancellationToken);
        }
        if ((await backups.GetAllAsync(cancellationToken)).Count == 0)
            await backups.PutAsync("default", DefaultProfile(), cancellationToken);
        if (supportApprovals is not null)
        {
            var now = clock.GetUtcNow();
            var existing = await supportApprovals.GetAsync(DemoApprovalReference, cancellationToken);
            if (existing is null || existing.ExpiresAt <= now)
                await supportApprovals.PutAsync(DemoApprovalReference, new SupportGrantApprovalRecord(
                    DemoApprovalReference, "demo", "read-only", now.AddMinutes(30), "demo-tenant-owner", now),
                    cancellationToken);
        }
    }

    public Task<TenantPage> TenantsAsync(OpsListQuery query, string operatorId, CancellationToken cancellationToken) =>
        PageTenantsAsync(query, operatorId, cancellationToken);

    public async Task<GrantPage> GrantsAsync(OpsListQuery query, string operatorId, CancellationToken cancellationToken,
        string? requestId = null)
    {
        await ReconcileGrantDecisionsAsync(cancellationToken, requestId);
        return await PageGrantsAsync(query, operatorId, cancellationToken);
    }

    public async Task<TenantDetailDto> GetTenantDetailAsync(string tenantId, CancellationToken cancellationToken,
        string? requestId = null, bool canReadSupport = false, bool canReadAudit = false)
    {
        if (canReadSupport)
            await ReconcileGrantDecisionsAsync(cancellationToken, requestId);
        var account = await tenants.GetAsync(tenantId, cancellationToken)
            ?? throw new KeyNotFoundException("Tenant not found.");
        var tenantGrants = canReadSupport
            ? (await grants.GetAllAsync(cancellationToken))
                .Where(grant => grant.TenantId == tenantId)
                .OrderByDescending(grant => grant.CreatedAt)
                .ToArray()
            : [];
        var grantHistory = tenantGrants.Take(100).ToArray();
        var grantIds = tenantGrants.Select(grant => grant.Id).ToHashSet(StringComparer.Ordinal);
        var recentAudit = canReadAudit
            ? (await audits.GetAllAsync(cancellationToken))
                .Where(audit => string.Equals(OpsAuditProjection.ResolveTenantId(audit), tenantId, StringComparison.Ordinal)
                    || grantIds.Contains(audit.Target))
                .OrderByDescending(audit => audit.CreatedAt)
                .ThenByDescending(audit => audit.Id, StringComparer.Ordinal)
                .Take(20)
                .Select(OpsAuditProjection.Summarize)
                .ToArray()
            : [];
        return new TenantDetailDto(account, grantHistory, recentAudit);
    }

    public async Task<IReadOnlyList<BackupProfileRecord>> BackupsAsync(CancellationToken cancellationToken) =>
        (await backups.GetAllAsync(cancellationToken)).OrderBy(profile => profile.Id, StringComparer.Ordinal).ToArray();

    public async Task<BackupJobPage> BackupJobsAsync(string? profileId, int? limit, string? cursor,
        string operatorId, CancellationToken cancellationToken)
    {
        var jobs = await backupJobs.GetAllAsync(cancellationToken);
        var page = await PageRecordsAsync(jobs, operatorId, "backup-jobs", profileId, limit, cursor,
            job => string.Equals(job.ProfileId, profileId?.Trim(), StringComparison.Ordinal),
            job => job.Id.ToString(), job => job.CompletedAt ?? job.StartedAt,
            job => new OpsCursorKey(null, null, job.StartedAt, job.Id.ToString()), cancellationToken);
        return new BackupJobPage(page.Items, page.NextCursor, page.SnapshotAt, page.MatchedTotal, page.Truncated);
    }

    public async Task<RestoreJobPage> RestoreJobsAsync(string? profileId, int? limit, string? cursor,
        string operatorId, CancellationToken cancellationToken)
    {
        var jobs = await restoreJobs.GetAllAsync(cancellationToken);
        var page = await PageRecordsAsync(jobs, operatorId, "restore-jobs", profileId, limit, cursor,
            job => string.Equals(job.ProfileId, profileId?.Trim(), StringComparison.Ordinal),
            job => job.Id.ToString(), job => job.VerifiedAt ?? job.ApprovedAt ?? job.RequestedAt,
            job => new OpsCursorKey(null, null, job.RequestedAt, job.Id.ToString()), cancellationToken);
        return new RestoreJobPage(page.Items, page.NextCursor, page.SnapshotAt, page.MatchedTotal, page.Truncated);
    }

    private async Task<PagedRecords<T>> PageRecordsAsync<T>(IReadOnlyList<T> source, string operatorId,
        string resource, string? profileId, int? limit, string? cursor, Func<T, bool> matchesProfile,
        Func<T, string> idSelector, Func<T, DateTimeOffset> changedAtSelector, Func<T, OpsCursorKey> keySelector,
        CancellationToken cancellationToken)
    {
        var normalizedProfileId = string.IsNullOrWhiteSpace(profileId) ? null : profileId.Trim();
        if (normalizedProfileId is { Length: > 200 }) throw new OpsRequestException(StatusCodes.Status400BadRequest,
            OpsErrorCodes.InvalidArgument, "profile_id must be at most 200 characters.");
        var normalizedLimit = limit ?? 50;
        if (normalizedLimit is < 1 or > 100) throw new OpsRequestException(StatusCodes.Status400BadRequest,
            OpsErrorCodes.InvalidArgument, "Limit must be between 1 and 100.");
        var filters = $"{resource}:{normalizedProfileId ?? "*"}";
        var now = clock.GetUtcNow();
        var cursorData = string.IsNullOrWhiteSpace(cursor) ? null : cursorSigner.Read(cursor.Trim(), operatorId,
            resource, filters, "timestamp", "desc");
        IEnumerable<T> sorted;
        OpsListSnapshot snapshot;
        if (cursorData is null)
        {
            var snapshotAt = now;
            var filtered = source.Where(record => (normalizedProfileId is null || matchesProfile(record))
                && changedAtSelector(record) <= snapshotAt).ToArray();
            sorted = SortRecords(filtered, keySelector);
            var snapshotId = snapshots.Create(snapshotAt, sorted.Select(idSelector).ToArray(), filtered.Length);
            snapshot = RequireSnapshot(snapshotId);
        }
        else
        {
            ValidateCursorTime(cursorData, now);
            snapshot = RequireSnapshot(cursorData.SnapshotId.ToString("N"));
            if (snapshot.SnapshotAt != cursorData.SnapshotAt) throw InvalidCursor();
            var ids = snapshot.Ids.ToHashSet(StringComparer.Ordinal);
            sorted = SortRecords(source.Where(record => ids.Contains(idSelector(record))
                && (normalizedProfileId is null || matchesProfile(record))
                && changedAtSelector(record) <= snapshot.SnapshotAt), keySelector)
                .Where(record => CompareCursorKeys(keySelector(record), cursorData.LastKey, "timestamp", "desc") > 0);
        }

        var remaining = sorted.ToArray();
        var items = remaining.Take(normalizedLimit).ToArray();
        var nextCursor = remaining.Length > items.Length && items.Length > 0
            ? cursorSigner.Issue(operatorId, resource, filters, "timestamp", "desc", Guid.Parse(snapshot.Id),
                snapshot.SnapshotAt, keySelector(items[^1]))
            : null;
        return new PagedRecords<T>(items, nextCursor, snapshot.SnapshotAt, snapshot.MatchedTotal, nextCursor is not null);
    }

    private static IEnumerable<T> SortRecords<T>(IEnumerable<T> source, Func<T, OpsCursorKey> keySelector) =>
        source.OrderBy(keySelector, Comparer<OpsCursorKey>.Create((left, right) =>
            CompareCursorKeys(left, right, "timestamp", "desc")));

    private sealed record PagedRecords<T>(IReadOnlyList<T> Items, string? NextCursor, DateTimeOffset SnapshotAt,
        int MatchedTotal, bool Truncated);

    private async Task<TenantPage> PageTenantsAsync(OpsListQuery query, string operatorId,
        CancellationToken cancellationToken)
    {
        var normalized = NormalizeQuery(query, "tenants", ["id", "name", "status", "employees", "runnerCount", "updatedAt", "version"],
            "name", "asc", ["Active", "Suspended"]);
        var now = clock.GetUtcNow();
        var cursor = string.IsNullOrWhiteSpace(normalized.Cursor) ? null : cursorSigner.Read(normalized.Cursor, operatorId,
            "tenants", normalized.Filters, normalized.Sort, normalized.Direction);
        OpsListSnapshot snapshot;
        IEnumerable<TenantAccount> sorted;
        if (cursor is null)
        {
            var all = (await tenants.GetAllAsync(cancellationToken)).Where(tenant => tenant.UpdatedAt <= now).ToArray();
            sorted = SortTenants(all.Where(MatchesTenantFilter), normalized.Sort, normalized.Direction);
            var summary = SummarizeTenants(all);
            var snapshotId = snapshots.Create(now, sorted.Select(tenant => tenant.Id).ToArray(), sorted.Count(), summary);
            snapshot = RequireSnapshot(snapshotId);
        }
        else
        {
            ValidateCursorTime(cursor, now);
            snapshot = RequireSnapshot(cursor.SnapshotId.ToString("N"));
            if (snapshot.SnapshotAt != cursor.SnapshotAt || snapshot.TenantSummary is null) throw InvalidCursor();
            var ids = snapshot.Ids.ToHashSet(StringComparer.Ordinal);
            var current = (await tenants.GetAllAsync(cancellationToken))
                .Where(tenant => ids.Contains(tenant.Id) && tenant.UpdatedAt <= snapshot.SnapshotAt)
                .Where(MatchesTenantFilter);
            sorted = SortTenants(current, normalized.Sort, normalized.Direction)
                .Where(tenant => CompareCursorKeys(TenantCursorKey(tenant, normalized.Sort), cursor.LastKey,
                    normalized.Sort, normalized.Direction) > 0);
        }

        var remaining = sorted.ToArray();
        var items = remaining.Take(normalized.Limit).ToArray();
        var nextCursor = remaining.Length > items.Length && items.Length > 0
            ? cursorSigner.Issue(operatorId, "tenants", normalized.Filters, normalized.Sort, normalized.Direction,
                Guid.Parse(snapshot.Id), snapshot.SnapshotAt, TenantCursorKey(items[^1], normalized.Sort))
            : null;
        return new TenantPage(items, nextCursor, snapshot.SnapshotAt, snapshot.MatchedTotal, snapshot.TenantSummary!);

        bool MatchesTenantFilter(TenantAccount tenant) =>
            (normalized.Status is null || tenant.Status.Equals(normalized.Status, StringComparison.OrdinalIgnoreCase))
            && (normalized.Search.Length == 0
                || tenant.Name.Contains(normalized.Search, StringComparison.OrdinalIgnoreCase)
                || tenant.Id.Contains(normalized.Search, StringComparison.OrdinalIgnoreCase));
    }

    private sealed record NormalizedQuery(string Search, string? Status, string Sort, string Direction, int Limit,
        string? Cursor, string Filters);

    private static NormalizedQuery NormalizeQuery(OpsListQuery query, string resource, IReadOnlyList<string> sorts,
        string defaultSort, string defaultDirection, IReadOnlyList<string> statuses)
    {
        var normalized = OpsCursorPager.Normalize(query, resource, sorts, defaultSort, defaultDirection, statuses);
        return new NormalizedQuery(normalized.Search, normalized.Status, normalized.Sort, normalized.Direction,
            normalized.Limit, normalized.Cursor, normalized.Filters);
    }

    private async Task<GrantPage> PageGrantsAsync(OpsListQuery query, string operatorId,
        CancellationToken cancellationToken)
    {
        var normalized = NormalizeQuery(query, "grants", ["id", "tenantId", "operatorId", "scope", "status", "expiresAt", "createdAt"],
            "createdAt", "desc", ["Pending", "Active", "Expired", "Revoked"]);
        var now = clock.GetUtcNow();
        var cursor = string.IsNullOrWhiteSpace(normalized.Cursor) ? null : cursorSigner.Read(normalized.Cursor, operatorId,
            "grants", normalized.Filters, normalized.Sort, normalized.Direction);
        OpsListSnapshot snapshot;
        IEnumerable<SupportGrantRecord> sorted;
        if (cursor is null)
        {
            var all = (await grants.GetAllAsync(cancellationToken))
                .Where(grant => GrantChangedAt(grant) <= now).ToArray();
            sorted = SortGrants(all.Where(grant => MatchesGrantFilter(grant, now)), now, normalized.Sort, normalized.Direction);
            var summary = SummarizeGrants(all, now);
            var snapshotId = snapshots.Create(now, sorted.Select(grant => grant.Id).ToArray(), sorted.Count(),
                grantSummary: summary);
            snapshot = RequireSnapshot(snapshotId);
        }
        else
        {
            ValidateCursorTime(cursor, now);
            snapshot = RequireSnapshot(cursor.SnapshotId.ToString("N"));
            if (snapshot.SnapshotAt != cursor.SnapshotAt || snapshot.GrantSummary is null) throw InvalidCursor();
            var ids = snapshot.Ids.ToHashSet(StringComparer.Ordinal);
            var current = (await grants.GetAllAsync(cancellationToken))
                .Where(grant => ids.Contains(grant.Id) && GrantChangedAt(grant) <= snapshot.SnapshotAt)
                .Where(grant => MatchesGrantFilter(grant, snapshot.SnapshotAt));
            sorted = SortGrants(current, snapshot.SnapshotAt, normalized.Sort, normalized.Direction)
                .Where(grant => CompareCursorKeys(GrantCursorKey(grant, snapshot.SnapshotAt, normalized.Sort),
                    cursor.LastKey, normalized.Sort, normalized.Direction) > 0);
        }

        var remaining = sorted.ToArray();
        var items = remaining.Take(normalized.Limit).ToArray();
        var nextCursor = remaining.Length > items.Length && items.Length > 0
            ? cursorSigner.Issue(operatorId, "grants", normalized.Filters, normalized.Sort, normalized.Direction,
                Guid.Parse(snapshot.Id), snapshot.SnapshotAt,
                GrantCursorKey(items[^1], snapshot.SnapshotAt, normalized.Sort))
            : null;
        return new GrantPage(items, nextCursor, snapshot.SnapshotAt, snapshot.MatchedTotal, snapshot.GrantSummary!);

        bool MatchesGrantFilter(SupportGrantRecord grant, DateTimeOffset at) =>
            (normalized.Status is null || EffectiveGrantStatus(grant, at).Equals(normalized.Status, StringComparison.OrdinalIgnoreCase))
            && (normalized.Search.Length == 0
                || grant.Id.Contains(normalized.Search, StringComparison.OrdinalIgnoreCase)
                || grant.TenantId.Contains(normalized.Search, StringComparison.OrdinalIgnoreCase)
                || grant.OperatorId.Contains(normalized.Search, StringComparison.OrdinalIgnoreCase)
                || grant.Scope.Contains(normalized.Search, StringComparison.OrdinalIgnoreCase)
                || (grant.ApprovalRef?.Contains(normalized.Search, StringComparison.OrdinalIgnoreCase) ?? false));
    }

    private static string EffectiveGrantStatus(SupportGrantRecord grant, DateTimeOffset now) =>
        (grant.Status is "Pending" or "Active") && grant.ExpiresAt <= now ? "Expired" : grant.Status;

    private static DateTimeOffset GrantChangedAt(SupportGrantRecord grant) =>
        new[] { grant.CreatedAt, grant.ApprovedAt, grant.RevokedAt }.Max(value => value ?? DateTimeOffset.MinValue);

    private static IEnumerable<TenantAccount> SortTenants(IEnumerable<TenantAccount> source, string sort, string direction) =>
        source.OrderBy(tenant => TenantCursorKey(tenant, sort),
            Comparer<OpsCursorKey>.Create((left, right) => CompareCursorKeys(left, right, sort, direction)));

    private static IEnumerable<SupportGrantRecord> SortGrants(IEnumerable<SupportGrantRecord> source,
        DateTimeOffset snapshotAt, string sort, string direction) =>
        source.OrderBy(grant => GrantCursorKey(grant, snapshotAt, sort),
            Comparer<OpsCursorKey>.Create((left, right) => CompareCursorKeys(left, right, sort, direction)));

    private static OpsCursorKey TenantCursorKey(TenantAccount tenant, string sort) => sort switch
    {
        "id" => new(tenant.Id, null, null, tenant.Id),
        "status" => new(tenant.Status, null, null, tenant.Id),
        "employees" => new(null, tenant.Employees, null, tenant.Id),
        "runnerCount" => new(null, tenant.RunnerCount, null, tenant.Id),
        "updatedAt" => new(null, null, tenant.UpdatedAt, tenant.Id),
        "version" => new(null, tenant.Version, null, tenant.Id),
        _ => new(tenant.Name, null, null, tenant.Id)
    };

    private static OpsCursorKey GrantCursorKey(SupportGrantRecord grant, DateTimeOffset snapshotAt, string sort) => sort switch
    {
        "id" => new(grant.Id, null, null, grant.Id),
        "tenantId" => new(grant.TenantId, null, null, grant.Id),
        "operatorId" => new(grant.OperatorId, null, null, grant.Id),
        "scope" => new(grant.Scope, null, null, grant.Id),
        "status" => new(EffectiveGrantStatus(grant, snapshotAt), null, null, grant.Id),
        "expiresAt" => new(null, null, grant.ExpiresAt, grant.Id),
        _ => new(null, null, grant.CreatedAt, grant.Id)
    };

    private static int CompareCursorKeys(OpsCursorKey left, OpsCursorKey right, string sort, string direction) =>
        OpsCursorPager.Compare(left, right, sort, direction);

    private static TenantListSummary SummarizeTenants(IEnumerable<TenantAccount> source)
    {
        var records = source.ToArray();
        return new TenantListSummary(
            records.Count(tenant => tenant.Status.Equals("Active", StringComparison.OrdinalIgnoreCase)),
            records.Count(tenant => tenant.Status.Equals("Suspended", StringComparison.OrdinalIgnoreCase)),
            records.Sum(tenant => tenant.Employees),
            records.Sum(tenant => tenant.RunnerCount));
    }

    private static GrantListSummary SummarizeGrants(IEnumerable<SupportGrantRecord> source, DateTimeOffset snapshotAt)
    {
        var records = source.ToArray();
        var statuses = records.Select(grant => EffectiveGrantStatus(grant, snapshotAt)).ToArray();
        return new GrantListSummary(
            statuses.Count(status => status == "Pending"),
            statuses.Count(status => status == "Active"),
            statuses.Count(status => status == "Expired"),
            statuses.Count(status => status == "Revoked"),
            records.Length);
    }

    private OpsListSnapshot RequireSnapshot(string id) =>
        snapshots.TryGet(id, out var snapshot) ? snapshot : throw InvalidCursor();

    private static void ValidateCursorTime(CursorData cursor, DateTimeOffset now)
    {
        if (cursor.SnapshotAt > now.AddMinutes(1) || now - cursor.SnapshotAt > TimeSpan.FromHours(1)) throw InvalidCursor();
    }

    private static OpsRequestException InvalidCursor() =>
        new(StatusCodes.Status400BadRequest, OpsErrorCodes.InvalidCursor, "The pagination cursor is invalid.");

    public Task<SupportGrantRecord> CreateGrantAsync(string tenantId, string operatorId, string scope, int minutes,
        CancellationToken cancellationToken) => CreateGrantAsync(tenantId, operatorId, scope, minutes, null, cancellationToken);

    public async Task<SupportGrantRecord> CreateGrantAsync(string tenantId, string operatorId, string scope, int minutes,
        string? approvalRef, CancellationToken cancellationToken, string? requestId = null)
    {
        if (await tenants.GetAsync(tenantId, cancellationToken) is null)
            throw new KeyNotFoundException("Tenant not found.");
        scope = string.IsNullOrWhiteSpace(scope) ? "read-only" : scope.Trim().ToLowerInvariant();
        if (scope is not ("read-only" or "diagnostics"))
            throw new InvalidOperationException("Support grant scope is not allowed.");
        if (minutes is < 1 or > 30) throw new InvalidOperationException("Support grant duration must be between 1 and 30 minutes.");
        var approval = await RequireTenantApprovalAsync(tenantId, scope, approvalRef, cancellationToken);
        var now = clock.GetUtcNow();
        var remainingMinutes = (int)Math.Floor((approval.ExpiresAt - now).TotalMinutes);
        if (remainingMinutes < 1) throw new InvalidOperationException("Tenant approval expires too soon to issue a grant.");
        var grant = new SupportGrantRecord(Guid.NewGuid().ToString("N"), tenantId, operatorId, scope,
            now.AddMinutes(Math.Min(minutes, remainingMinutes)), "Pending")
        {
            ApprovalRef = approval.Reference,
            CreatedAt = now
        };
        await grants.PutAsync(grant.Id, grant, cancellationToken);
        await AuditAsync(operatorId, "support_grant.created", tenantId, cancellationToken, requestId: requestId,
            details: GrantAuditDetails(grant, "created"));
        return grant;
    }

    public async Task<SupportGrantApprovalRecord> IssueTenantApprovalAsync(string tenantId, string scope,
        string approvedBy, int minutes, CancellationToken cancellationToken)
    {
        if (await tenants.GetAsync(tenantId, cancellationToken) is null)
            throw new KeyNotFoundException("Tenant not found.");
        scope = string.IsNullOrWhiteSpace(scope) ? "read-only" : scope.Trim().ToLowerInvariant();
        if (scope is not ("read-only" or "diagnostics") || minutes is < 1 or > 30 || string.IsNullOrWhiteSpace(approvedBy))
            throw new InvalidOperationException("Tenant approval scope, duration and approver are invalid.");
        if (supportApprovals is null) throw new InvalidOperationException("Tenant approval storage is unavailable.");
        var now = clock.GetUtcNow();
        var approval = new SupportGrantApprovalRecord(Guid.NewGuid().ToString("N"), tenantId, scope,
            now.AddMinutes(minutes), approvedBy, now);
        await supportApprovals.PutAsync(approval.Reference, approval, cancellationToken);
        return approval;
    }

    public async Task<SupportGrantRecord> ApproveGrantAsync(string id, string operatorId,
        CancellationToken cancellationToken, string? requestId = null)
    {
        await ReconcileGrantDecisionsAsync(cancellationToken, requestId);
        var grant = await grants.GetAsync(id, cancellationToken) ?? throw new KeyNotFoundException("Grant not found.");
        if (string.IsNullOrWhiteSpace(operatorId) || operatorId.Equals(grant.OperatorId, StringComparison.OrdinalIgnoreCase))
            throw new OpsRequestException(StatusCodes.Status409Conflict, OpsErrorCodes.SelfApprovalForbidden,
                "A different authorized approver is required.");

        var existing = string.IsNullOrWhiteSpace(grant.ApprovalRef)
            ? null
            : await grantDecisions.GetAsync(grant.ApprovalRef, cancellationToken);
        if (existing is not null)
        {
            if (existing.Grant.Id != grant.Id || existing.Status != "Active") throw InvalidGrantTransition();
            return await MaterializeGrantDecisionAsync(existing, cancellationToken, requestId);
        }
        if (grant.Status == "Active") return grant;
        if (grant.Status != "Pending") throw InvalidGrantTransition();
        var now = clock.GetUtcNow();
        if (grant.ExpiresAt <= now) throw new OpsRequestException(StatusCodes.Status409Conflict,
            OpsErrorCodes.GrantExpired, "Expired grants cannot be approved.");
        var approval = await RequireTenantApprovalAsync(grant.TenantId, grant.Scope, grant.ApprovalRef, cancellationToken);
        var approvals = supportApprovals!;
        var decision = await grantDecisions.MutateAsync(approval.Reference, async current =>
        {
            if (current is not null)
            {
                if (current.Grant.Id == grant.Id) return current;
                throw InvalidGrantTransition();
            }
            var decisionAt = clock.GetUtcNow();
            if (grant.ExpiresAt <= decisionAt)
                throw new OpsRequestException(StatusCodes.Status409Conflict, OpsErrorCodes.GrantExpired,
                    "Expired grants cannot be approved.");
            var currentApproval = await approvals.GetAsync(approval.Reference, cancellationToken);
            ValidateTenantApproval(currentApproval, grant.TenantId, grant.Scope, decisionAt);
            var active = grant with { Status = "Active", ApprovedBy = operatorId, ApprovedAt = decisionAt };
            return new SupportGrantDecisionRecord(approval.Reference, active, "Active", operatorId, decisionAt)
            {
                RequestId = requestId
            };
        }, cancellationToken);
        return await MaterializeGrantDecisionAsync(decision, cancellationToken, requestId);
    }

    private async Task<SupportGrantApprovalRecord> RequireTenantApprovalAsync(string tenantId, string scope,
        string? approvalRef, CancellationToken cancellationToken)
    {
        if (supportApprovals is null || string.IsNullOrWhiteSpace(approvalRef))
            throw new InvalidOperationException("A tenant-issued approval reference is required.");
        var approval = await supportApprovals.GetAsync(approvalRef, cancellationToken);
        var validApproval = ValidateTenantApproval(approval, tenantId, scope, clock.GetUtcNow());
        if (await grantDecisions.GetAsync(approvalRef, cancellationToken) is not null)
            throw new InvalidOperationException("Tenant approval is invalid, expired, consumed or does not match the requested scope.");
        return validApproval;
    }

    private static SupportGrantApprovalRecord ValidateTenantApproval(SupportGrantApprovalRecord? approval,
        string tenantId, string scope, DateTimeOffset now)
    {
        if (approval is null || approval.Used || approval.ExpiresAt <= now
            || approval.TenantId != tenantId || approval.Scope != scope)
            throw new InvalidOperationException("Tenant approval is invalid, expired, consumed or does not match the requested scope.");
        return approval;
    }

    private async Task ReconcileGrantDecisionsAsync(CancellationToken cancellationToken, string? requestId = null)
    {
        foreach (var decision in await grantDecisions.GetAllAsync(cancellationToken))
            await MaterializeGrantDecisionAsync(decision, cancellationToken, requestId);
    }

    private async Task<SupportGrantRecord> MaterializeGrantDecisionAsync(SupportGrantDecisionRecord decision,
        CancellationToken cancellationToken, string? requestId = null)
    {
        var grant = decision.Status == "Revoked"
            ? decision.Grant with { Status = "Revoked", RevokedAt = decision.RevokedAt, RevokedBy = decision.RevokedBy }
            : decision.Grant;
        var projected = await grants.MutateAsync(grant.Id, current =>
        {
            if (current is null) return grant;
            if (current.Status == "Revoked" && decision.Status != "Revoked") throw InvalidGrantTransition();
            if (decision.Status == "Revoked" && current.Status is "Pending" or "Active" or "Expired" or "Revoked") return grant;
            if (decision.Status == "Active" && current.Status is "Pending" or "Active") return grant;
            throw InvalidGrantTransition();
        }, cancellationToken);
        if (supportApprovals is not null)
        {
            await supportApprovals.MutateAsync(decision.ApprovalRef, current => current is null
                ? throw new InvalidOperationException("Tenant approval is missing.")
                : current with
                {
                    Used = true,
                    ConsumedByGrantId = grant.Id,
                    ConsumedAt = decision.ApprovedAt
                }, cancellationToken);
        }
        var auditRequestId = decision.Status == "Revoked"
            ? decision.RevocationRequestId ?? decision.RequestId ?? requestId
            : decision.RequestId ?? requestId;
        var auditCreatedAt = decision.Status == "Revoked" ? decision.RevokedAt : decision.ApprovedAt;
        if (decision.Status == "Revoked")
        {
            var auditId = $"support-grant-revoked:{decision.ApprovalRef}";
            if (await audits.GetAsync(auditId, cancellationToken) is null)
                await AuditAsync(decision.RevokedBy ?? string.Empty, "support_grant.revoked", grant.Id, cancellationToken,
                    id: auditId, requestId: auditRequestId, details: GrantAuditDetails(grant, "revoked"),
                    createdAt: auditCreatedAt);
        }
        else
        {
            var auditId = $"support-grant-approved:{decision.ApprovalRef}";
            if (await audits.GetAsync(auditId, cancellationToken) is null)
                await AuditAsync(decision.ApprovedBy, "support_grant.approved", grant.Id, cancellationToken,
                    id: auditId, requestId: auditRequestId, details: GrantAuditDetails(grant, "approved"),
                    createdAt: auditCreatedAt);
        }
        return projected;
    }

    private static OpsRequestException InvalidGrantTransition() =>
        new(StatusCodes.Status409Conflict, OpsErrorCodes.InvalidTransition, "The support grant transition is not allowed.");

    public async Task<TenantAccount> SetTenantStatusAsync(string tenantId, TenantStatusRequest request, string ifMatch,
        string operatorId, CancellationToken cancellationToken, string? requestId = null)
    {
        if (request.Status is not ("Active" or "Suspended")) throw new OpsRequestException(StatusCodes.Status400BadRequest,
            OpsErrorCodes.InvalidArgument, "Invalid tenant status.");
        var reason = request.Reason?.Trim() ?? string.Empty;
        if (reason.Length is 0 or > 500) throw new OpsRequestException(StatusCodes.Status400BadRequest,
            OpsErrorCodes.InvalidArgument, "A reason between 1 and 500 characters is required.");
        if (request.Version < 1) throw new OpsRequestException(StatusCodes.Status400BadRequest,
            OpsErrorCodes.InvalidArgument, "A positive tenant version is required.");
        var expectedVersion = ParseIfMatch(ifMatch);
        if (expectedVersion != request.Version) throw VersionConflict();
        string? beforeStatus = null;
        var tenant = await tenants.MutateAsync(tenantId, current =>
        {
            if (current is null) throw new KeyNotFoundException("Tenant not found.");
            if (current.Version != expectedVersion) throw VersionConflict();
            beforeStatus = current.Status;
            return current with
            {
                Status = request.Status,
                StatusReason = reason,
                Version = current.Version + 1,
                UpdatedAt = clock.GetUtcNow()
            };
        }, cancellationToken);
        await AuditAsync(operatorId, "tenant.status_changed", tenantId, cancellationToken, reason, beforeStatus,
            request.Status, requestId: requestId, details: new Dictionary<string, string?>
            {
                ["tenant_id"] = tenantId,
                ["version"] = tenant.Version.ToString(),
                ["previous_version"] = request.Version.ToString()
            });
        return tenant;
    }

    private static int ParseIfMatch(string? value) => OpsConcurrency.ParseIfMatch(value);

    private static OpsRequestException VersionConflict() => OpsConcurrency.VersionConflict("tenant");

    private static OpsRequestException BackupVersionConflict() => OpsConcurrency.VersionConflict("backup profile");

    public async Task RevokeGrantAsync(string id, string operatorId, CancellationToken cancellationToken,
        string? requestId = null)
    {
        await ReconcileGrantDecisionsAsync(cancellationToken, requestId);
        var grant = await grants.GetAsync(id, cancellationToken) ?? throw new KeyNotFoundException("Grant not found.");
        if (grant.Status == "Revoked") return;
        var effectiveStatus = EffectiveGrantStatus(grant, clock.GetUtcNow());
        if (effectiveStatus is not ("Active" or "Expired")) throw InvalidGrantTransition();
        if (string.IsNullOrWhiteSpace(grant.ApprovalRef))
        {
            var revokedAt = clock.GetUtcNow();
            await grants.MutateAsync(id, current =>
            {
                if (current is null) throw new KeyNotFoundException("Grant not found.");
                if (current.Status == "Revoked") return current;
                if (EffectiveGrantStatus(current, revokedAt) is not ("Active" or "Expired")) throw InvalidGrantTransition();
                return current with { Status = "Revoked", RevokedAt = revokedAt, RevokedBy = operatorId };
            }, cancellationToken);
            await AuditAsync(operatorId, "support_grant.revoked", id, cancellationToken, requestId: requestId,
                details: GrantAuditDetails(grant with { Status = "Revoked", RevokedAt = revokedAt, RevokedBy = operatorId },
                    "revoked"), createdAt: revokedAt);
            return;
        }

        var now = clock.GetUtcNow();
        var decision = await grantDecisions.MutateAsync(grant.ApprovalRef, current =>
        {
            if (current is not null)
            {
                if (current.Grant.Id != grant.Id) throw InvalidGrantTransition();
                return current.Status == "Revoked" ? current : current with
                {
                    Status = "Revoked",
                    RevokedAt = now,
                    RevokedBy = operatorId,
                    RevocationRequestId = requestId
                };
            }
            return new SupportGrantDecisionRecord(grant.ApprovalRef, grant, "Revoked", grant.ApprovedBy ?? operatorId,
                grant.ApprovedAt ?? now, now, operatorId)
            {
                RevocationRequestId = requestId
            };
        }, cancellationToken);
        await MaterializeGrantDecisionAsync(decision, cancellationToken, requestId);
    }

    public BackupProfileValidationResult ValidateBackupProfile(BackupProfileRecord profile) =>
        BackupProfileRules.Validate(profile);

    public async Task<BackupProfileRecord> ConfigureBackupAsync(BackupProfileUpdateRequest request, string ifMatch,
        string operatorId, CancellationToken cancellationToken, string? requestId = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        var reason = request.Reason?.Trim() ?? string.Empty;
        if (reason.Length is 0 or > 500) throw new OpsRequestException(StatusCodes.Status400BadRequest,
            OpsErrorCodes.InvalidArgument, "A change reason between 1 and 500 characters is required.");
        if (request.ExpectedVersion < 1) throw new OpsRequestException(StatusCodes.Status400BadRequest,
            OpsErrorCodes.InvalidArgument, "A positive expected backup profile version is required.");
        var expectedVersion = ParseIfMatch(ifMatch);
        if (expectedVersion != request.ExpectedVersion) throw BackupVersionConflict();
        var requestedProfile = request.Profile ?? throw new OpsRequestException(StatusCodes.Status400BadRequest,
            OpsErrorCodes.InvalidArgument, "A full backup profile is required.");
        ValidateBackupProfileIdLength(requestedProfile.Id);
        var validation = BackupProfileRules.Validate(requestedProfile);
        if (!validation.Valid) throw new OpsRequestException(StatusCodes.Status422UnprocessableEntity,
            validation.Issues[0].Code, validation.Issues[0].Message);

        var stateLease = await AcquireBackupStateLeaseAsync(requestedProfile.Id, cancellationToken);
        try
        {
            var loaded = await RequireBackupProfileAsync(requestedProfile.Id, cancellationToken);
            if (loaded.Version != expectedVersion) throw BackupVersionConflict();

            BackupProfileRecord? before = null;
            var updated = await backups.MutateAsync(requestedProfile.Id, current =>
            {
                if (current is null) throw new KeyNotFoundException("Backup profile not found.");
                if (current.Version != expectedVersion) throw BackupVersionConflict();
                before = current;
                return requestedProfile with { Version = current.Version + 1 };
            }, cancellationToken);
            await AuditAsync(operatorId, "backup.profile_updated", updated.Id, cancellationToken, reason,
                beforeState: before is null ? null : BackupProfileRules.AuditState(before),
                afterState: BackupProfileRules.AuditState(updated), requestId: requestId,
                details: new Dictionary<string, string?>
                {
                    ["profile_id"] = updated.Id,
                    ["profile_version"] = updated.Version.ToString(),
                    ["components"] = updated.Components
                });
            return updated;
        }
        finally
        {
            stateLease.Dispose();
        }
    }

    public async Task<IReadOnlyList<BackupJobRecord>> RunBackupAsync(string profileId, string operatorId,
        CancellationToken cancellationToken, string? requestId = null)
    {
        if (string.IsNullOrWhiteSpace(profileId))
            throw new OpsRequestException(StatusCodes.Status400BadRequest, OpsErrorCodes.InvalidArgument,
                "A backup profile ID is required.");
        var stateLease = await AcquireBackupStateLeaseAsync(profileId, cancellationToken);
        try
        {
            var profile = await RequireBackupProfileAsync(profileId, cancellationToken);
            if (!profile.Enabled) throw new InvalidOperationException("Backup profile is disabled.");
            var components = BackupProfileRules.EnabledComponents(profile);
            if (components.Length == 0) throw new InvalidOperationException("No backup components are enabled.");
            var backupSetId = Guid.NewGuid();
            var snapshotAt = clock.GetUtcNow();
            var retentionUntil = snapshotAt.AddDays(profile.RetentionDays);
            var jobs = new List<BackupJobRecord>();
            foreach (var component in components)
            {
                var job = new BackupJobRecord
                {
                    ProfileId = profileId, BackupSetId = backupSetId, SnapshotAt = snapshotAt,
                    EvidenceScope = BackupProfileRules.LocalEvidenceScope, TargetRef = string.Empty,
                    ProfileVersion = profile.Version, Component = component,
                    Scope = "Deployment", TenantId = null, Status = "Running", StartedAt = clock.GetUtcNow(),
                    RetentionUntil = retentionUntil
                };
                try
                {
                    var files = ComponentFiles(component);
                    if (component != "rustfs" && files.Count == 0)
                        throw new InvalidOperationException($"No verified {component} snapshot is available; configure its backup connector.");
                    var manifest = JsonSerializer.SerializeToUtf8Bytes(new
                    {
                        backup_id = job.Id, backup_set_id = backupSetId, snapshot_at = snapshotAt,
                        evidence_scope = BackupProfileRules.LocalEvidenceScope, target_ref = string.Empty,
                        profile_id = profileId, profile_version = profile.Version,
                        component, scope = "Deployment", tenant_id = (string?)null,
                        mode = "local-evidence", created_at = job.StartedAt, files
                    }, JsonOptions);
                    var key = $"backups/{profileId}/{job.Id:N}/{component}.json";
                    await using var stream = new MemoryStream(manifest);
                    var stored = await objects.PutAsync(new ObjectUploadRequest(key, stream, "application/json"), cancellationToken);
                    job.ManifestRef = stored.ObjectKey;
                    job.SnapshotRef = key;
                    job.Sha256 = stored.Sha256;
                    job.Status = "Completed";
                }
                catch (Exception exception)
                {
                    job.Status = "Blocked";
                    job.Error = exception.Message;
                }
                job.CompletedAt = clock.GetUtcNow();
                await backupJobs.PutAsync(job.Id.ToString(), job, cancellationToken);
                jobs.Add(job);
            }
            if (profile.Offsite)
            {
                var offsiteJob = new BackupJobRecord
                {
                    ProfileId = profileId, BackupSetId = backupSetId, SnapshotAt = snapshotAt,
                    EvidenceScope = BackupProfileRules.OffsiteEvidenceScope, TargetRef = profile.TargetRef,
                    ProfileVersion = profile.Version, Component = BackupProfileRules.OffsiteComponent,
                    Scope = "Deployment", TenantId = null, Status = "Blocked", StartedAt = clock.GetUtcNow(),
                    CompletedAt = clock.GetUtcNow(), RetentionUntil = retentionUntil,
                    Error = "No offsite backup connector is implemented."
                };
                await backupJobs.PutAsync(offsiteJob.Id.ToString(), offsiteJob, cancellationToken);
                jobs.Add(offsiteJob);
            }
            await AuditAsync(operatorId, "backup.run", profileId, cancellationToken, requestId: requestId,
                details: new Dictionary<string, string?>
                {
                    ["profile_id"] = profileId,
                    ["profile_version"] = profile.Version.ToString(),
                    ["backup_set_id"] = backupSetId.ToString("N"),
                    ["components"] = string.Join(',', components),
                    ["target_ref_sha256"] = BackupProfileRules.AuditState(profile).TargetRefSha256
                });
            return jobs;
        }
        finally
        {
            stateLease.Dispose();
        }
    }

    public async Task<BackupCoverageDto> GetCoverageAsync(string profileId, CancellationToken cancellationToken)
    {
        using var stateLease = await TryAcquireBackupStateLeaseAsync(profileId, cancellationToken);
        if (stateLease is null)
            return BackupCoverageCalculator.NotConfigured(profileId, false, clock.GetUtcNow());
        var profile = await FindBackupProfileAsync(profileId, cancellationToken);
        if (profile is null)
            return BackupCoverageCalculator.NotConfigured(profileId, false, clock.GetUtcNow());
        var jobs = await backupJobs.GetAllAsync(cancellationToken);
        var restores = await restoreJobs.GetAllAsync(cancellationToken);
        return BackupCoverageCalculator.Calculate(profile, jobs, restores, clock.GetUtcNow());
    }

    public async Task<RestoreJobRecord> RequestRestoreAsync(RestoreRequest request, string operatorId,
        CancellationToken cancellationToken, string? requestId = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.BackupIds is null || request.BackupIds.Count == 0 || string.IsNullOrWhiteSpace(operatorId)
            || request.Scope is not ("Full" or "Tenant"))
            throw new OpsRequestException(StatusCodes.Status400BadRequest, OpsErrorCodes.InvalidArgument,
                "Restore requires backups, scope and an authenticated requester.");
        if (request.BackupIds.Distinct().Count() != request.BackupIds.Count)
            throw new OpsRequestException(StatusCodes.Status400BadRequest, OpsErrorCodes.InvalidArgument,
                "Restore backup IDs must be unique.");
        var tenantId = request.TenantId?.Trim();
        if (request.Scope == "Full" && !string.IsNullOrEmpty(tenantId))
            throw new OpsRequestException(StatusCodes.Status400BadRequest, OpsErrorCodes.InvalidArgument,
                "Full restore must not include a tenant ID.");
        if (request.Scope == "Tenant" && string.IsNullOrEmpty(tenantId))
            throw new OpsRequestException(StatusCodes.Status400BadRequest, OpsErrorCodes.TenantRequired,
                "Tenant restore requires a tenant ID.");
        if (request.Scope == "Tenant" && await tenants.GetAsync(tenantId!, cancellationToken) is null)
            throw new OpsRequestException(StatusCodes.Status404NotFound, OpsErrorCodes.TenantNotFound,
                "Tenant not found.");

        var initialJobs = await backupJobs.GetAllAsync(cancellationToken);
        var initialSelection = SelectBackupSet(initialJobs, request.BackupIds);
        var stateLease = await AcquireBackupStateLeaseAsync(initialSelection[0].ProfileId, cancellationToken);
        try
        {
            var jobs = await backupJobs.GetAllAsync(cancellationToken);
            var selectedJobs = SelectBackupSet(jobs, request.BackupIds);
            var profileId = selectedJobs[0].ProfileId;
            var profile = await RequireBackupProfileAsync(profileId, cancellationToken);
            var profileValidation = BackupProfileRules.Validate(profile);
            if (!profileValidation.Valid)
                throw new OpsRequestException(StatusCodes.Status422UnprocessableEntity,
                    profileValidation.Issues[0].Code, profileValidation.Issues[0].Message);
            if (selectedJobs.Any(job => job.ProfileVersion != profile.Version))
                throw new OpsRequestException(StatusCodes.Status409Conflict, OpsErrorCodes.RestoreEvidenceStale,
                    "The selected backup evidence belongs to a stale backup profile version.");

            var restore = new RestoreJobRecord
            {
                ProfileId = profileId,
                BackupIds = selectedJobs.Select(job => job.Id).ToArray(),
                ProfileVersion = profile.Version,
                ProfileComponents = BackupProfileRules.EnabledComponents(profile),
                BackupComponents = selectedJobs.Select(job => job.Component).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                Scope = request.Scope,
                TenantId = request.Scope == "Tenant" ? tenantId : null,
                ApprovalRef = $"restore:{Guid.NewGuid():N}",
                Requester = operatorId,
                RequestedAt = clock.GetUtcNow()
            };
            await RestoreEvidenceValidator.ValidateAsync(restore, profile, jobs, tenants, objects, cancellationToken);
            await restoreJobs.PutAsync(restore.Id.ToString(), restore, cancellationToken);
            await AuditAsync(operatorId, "backup.restore_requested", restore.Id.ToString(), cancellationToken,
                details: new Dictionary<string, string?>
                {
                    ["request_id"] = requestId,
                    ["restore_id"] = restore.Id.ToString("N"),
                    ["profile_id"] = profileId,
                    ["profile_version"] = restore.ProfileVersion?.ToString(),
                    ["backup_set_id"] = selectedJobs[0].BackupSetId?.ToString("N"),
                    ["components"] = string.Join(',', restore.ProfileComponents),
                    ["scope"] = restore.Scope,
                    ["tenant_id"] = restore.TenantId,
                    ["backup_ids"] = string.Join(',', restore.BackupIds)
                }, requestId: requestId);
            return restore;
        }
        finally
        {
            stateLease.Dispose();
        }
    }

    public async Task<RestoreJobRecord> ApproveRestoreAsync(Guid id, RestoreApprovalRequest request,
        string operatorId, CancellationToken cancellationToken, string? requestId = null)
    {
        var snapshot = await restoreJobs.GetAsync(id.ToString(), cancellationToken)
            ?? throw new KeyNotFoundException("Restore job not found.");
        var stateLease = await AcquireBackupStateLeaseAsync(snapshot.ProfileId, cancellationToken);
        try
        {
            var current = await restoreJobs.GetAsync(id.ToString(), cancellationToken)
                ?? throw new KeyNotFoundException("Restore job not found.");
            var profile = await RequireBackupProfileAsync(current.ProfileId, cancellationToken);
            var approval = ValidateApprovalRequest(current, request, operatorId);
            if (current.Status == RestoreJobStates.Verified)
            {
                if (!ApprovalMatches(current, approval)) throw InvalidRestoreTransition();
                await AuditRestoreVerifiedAsync(current, operatorId, cancellationToken, requestId);
                return current;
            }
            if (current.Status != RestoreJobStates.PendingApproval
                && current.Status != RestoreJobStates.ApprovalAttempted)
                throw InvalidRestoreTransition();
            if (current.Status == RestoreJobStates.ApprovalAttempted && !ApprovalMatches(current, approval))
                throw new OpsRequestException(StatusCodes.Status409Conflict, OpsErrorCodes.IdempotencyConflict,
                    "The restore approval attempt was already started with different evidence.");

            var allJobs = await backupJobs.GetAllAsync(cancellationToken);
            await RestoreEvidenceValidator.ValidateAsync(current, profile, allJobs, tenants, objects, cancellationToken);

            if (current.Status == RestoreJobStates.PendingApproval)
            {
                var now = clock.GetUtcNow();
                var attempt = current;
                attempt.Status = RestoreJobStates.ApprovalAttempted;
                attempt.Approver = approval.OperatorId;
                attempt.ApprovedAt = now;
                attempt.Resolution = approval.Resolution;
                attempt.EvidenceRef = approval.EvidenceRef;
                attempt.EvidenceSha256 = Convert.ToHexString(
                    SHA256.HashData(Encoding.UTF8.GetBytes(approval.EvidenceRef))).ToLowerInvariant();
                attempt.VerificationMode = approval.VerificationMode;
                attempt.ApprovalAttemptId = Guid.NewGuid();
                attempt.ApprovalRequestHash = approval.RequestHash;
                attempt.MeasurementStatus = RestoreMeasurementStatuses.NotMeasured;
                attempt.RpoActualMinutes = null;
                attempt.RtoActualMinutes = null;
                attempt.ReportSha256 = Convert.ToHexString(SHA256.HashData(BuildRestoreReport(attempt))).ToLowerInvariant();
                attempt.Error = "Approval report publication requires reconciliation.";
                current = await restoreJobs.MutateAsync(id.ToString(), existing =>
                {
                    if (existing?.Status != RestoreJobStates.PendingApproval) throw InvalidRestoreTransition();
                    return attempt;
                }, cancellationToken);
            }

            if (!current.ApprovalAttemptId.HasValue || string.IsNullOrWhiteSpace(current.ReportSha256))
                throw InvalidRestoreTransition();
            var report = BuildRestoreReport(current);
            if (!string.Equals(Convert.ToHexString(SHA256.HashData(report)).ToLowerInvariant(),
                    current.ReportSha256, StringComparison.OrdinalIgnoreCase))
                throw new OpsRequestException(StatusCodes.Status409Conflict, OpsErrorCodes.ChecksumMismatch,
                    "The persisted restore approval attempt is inconsistent.");
            var reportKey = RestoreReportKey(current.Id, current.ApprovalAttemptId.Value);
            var stored = await EnsureRestoreReportAsync(reportKey, report, current.ReportSha256, cancellationToken);
            var verified = await restoreJobs.MutateAsync(id.ToString(), existing =>
            {
                if (existing?.Status != RestoreJobStates.ApprovalAttempted
                    || existing.ApprovalAttemptId != current.ApprovalAttemptId)
                    throw InvalidRestoreTransition();
                existing.Status = RestoreJobStates.Verified;
                existing.VerifiedAt = existing.ApprovedAt;
                existing.ReportRef = stored.ObjectKey;
                existing.Error = null;
                return existing;
            }, cancellationToken);
            await AuditRestoreVerifiedAsync(verified, operatorId, cancellationToken, requestId);
            return verified;
        }
        finally
        {
            stateLease.Dispose();
        }
    }

    private static RestoreApprovalCommand ValidateApprovalRequest(RestoreJobRecord restore,
        RestoreApprovalRequest? request, string operatorId)
    {
        if (string.IsNullOrWhiteSpace(operatorId)
            || operatorId.Equals(restore.Requester, StringComparison.OrdinalIgnoreCase))
            throw new OpsRequestException(StatusCodes.Status409Conflict, OpsErrorCodes.SelfApprovalForbidden,
                "A different authorized approver is required.");
        if (request is null) throw MissingRestoreEvidence();
        var resolution = request.Resolution?.Trim() ?? string.Empty;
        var evidenceRef = request.EvidenceRef?.Trim() ?? string.Empty;
        if (resolution.Length == 0 || evidenceRef.Length == 0) throw MissingRestoreEvidence();
        if (resolution.Length > 2000 || evidenceRef.Length > 2000)
            throw new OpsRequestException(StatusCodes.Status400BadRequest, OpsErrorCodes.InvalidArgument,
                "Resolution and evidence reference must be at most 2000 characters.");
        if (request.VerificationMode != "isolated-manifest")
            throw new OpsRequestException(StatusCodes.Status409Conflict, OpsErrorCodes.UnsupportedVerificationMode,
                "Only isolated-manifest restore verification is supported.");
        var requestHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(new[] { operatorId, resolution, evidenceRef, request.VerificationMode }))))
            .ToLowerInvariant();
        return new RestoreApprovalCommand(operatorId, resolution, evidenceRef, request.VerificationMode, requestHash);
    }

    private static bool ApprovalMatches(RestoreJobRecord restore, RestoreApprovalCommand approval) =>
        string.Equals(restore.Approver, approval.OperatorId, StringComparison.Ordinal)
        && string.Equals(restore.ApprovalRequestHash, approval.RequestHash, StringComparison.Ordinal);

    private static byte[] BuildRestoreReport(RestoreJobRecord restore) =>
        JsonSerializer.SerializeToUtf8Bytes(new
        {
            restore_id = restore.Id,
            approval_ref = restore.ApprovalRef,
            approved_at = restore.ApprovedAt ?? throw new InvalidOperationException("Approval time is missing."),
            verified_at = restore.ApprovedAt ?? throw new InvalidOperationException("Approval time is missing."),
            profile_id = restore.ProfileId,
            profile_version = restore.ProfileVersion,
            profile_components = restore.ProfileComponents,
            backup_components = restore.BackupComponents,
            scope = restore.Scope,
            tenant_id = restore.TenantId,
            backup_ids = restore.BackupIds,
            evidence_ref = restore.EvidenceRef,
            evidence_sha256 = restore.EvidenceSha256,
            verification_mode = restore.VerificationMode,
            measurement_status = restore.MeasurementStatus,
            resolution = restore.Resolution,
            rpo_actual_minutes = restore.RpoActualMinutes,
            rto_actual_minutes = restore.RtoActualMinutes
        }, JsonOptions);

    private async Task<StoredObject> EnsureRestoreReportAsync(string objectKey, byte[] report,
        string expectedSha256, CancellationToken cancellationToken)
    {
        await using var existingStream = await objects.OpenReadAsync(objectKey, cancellationToken);
        if (existingStream is not null)
        {
            using var existingHash = SHA256.Create();
            var existingDigest = Convert.ToHexString(await existingHash.ComputeHashAsync(existingStream, cancellationToken))
                .ToLowerInvariant();
            if (!string.Equals(existingDigest, expectedSha256, StringComparison.OrdinalIgnoreCase))
                throw new OpsRequestException(StatusCodes.Status409Conflict, OpsErrorCodes.ChecksumMismatch,
                    "The published restore report checksum does not match the approval attempt.");
            return new StoredObject(objectKey, existingStream.Length, "application/json", existingDigest,
                clock.GetUtcNow());
        }

        await using var uploadStream = new MemoryStream(report);
        var stored = await objects.PutAsync(new ObjectUploadRequest(objectKey, uploadStream, "application/json"),
            cancellationToken);
        if (!string.Equals(stored.Sha256, expectedSha256, StringComparison.OrdinalIgnoreCase))
            throw new OpsRequestException(StatusCodes.Status409Conflict, OpsErrorCodes.ChecksumMismatch,
                "The uploaded restore report checksum does not match the approval attempt.");
        return stored;
    }

    private static string RestoreReportKey(Guid restoreId, Guid attemptId) =>
        $"restores/{restoreId:N}/attempts/{attemptId:N}/report.json";

    private async Task AuditRestoreVerifiedAsync(RestoreJobRecord restore, string operatorId,
        CancellationToken cancellationToken, string? requestId = null)
    {
        var auditId = $"restore-verified-{restore.ApprovalAttemptId:N}";
        if (await audits.GetAsync(auditId, cancellationToken) is not null) return;
        var selectedJobs = (await backupJobs.GetAllAsync(cancellationToken))
            .Where(job => restore.BackupIds.Contains(job.Id))
            .ToArray();
        var components = selectedJobs.Length > 0
            ? selectedJobs.Select(job => job.Component).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
            : restore.BackupComponents;
        await AuditAsync(operatorId, "backup.restore_verified", restore.Id.ToString(), cancellationToken,
            id: auditId,
            details: new Dictionary<string, string?>
            {
                ["request_id"] = requestId,
                ["restore_id"] = restore.Id.ToString("N"),
                ["profile_id"] = restore.ProfileId,
                ["profile_version"] = restore.ProfileVersion?.ToString(),
                ["backup_set_id"] = selectedJobs.FirstOrDefault()?.BackupSetId?.ToString("N"),
                ["components"] = string.Join(',', components),
                ["backup_ids"] = string.Join(',', restore.BackupIds),
                ["scope"] = restore.Scope,
                ["tenant_id"] = restore.TenantId,
                ["evidence_sha256"] = restore.EvidenceSha256,
                ["verification_mode"] = restore.VerificationMode,
                ["report_ref"] = restore.ReportRef,
                ["report_sha256"] = restore.ReportSha256
            }, requestId: requestId, createdAt: restore.VerifiedAt ?? restore.ApprovedAt);
    }

    private static IReadOnlyList<BackupJobRecord> SelectBackupSet(IReadOnlyList<BackupJobRecord> jobs,
        IReadOnlyList<Guid> backupIds)
    {
        var selected = new List<BackupJobRecord>();
        foreach (var id in backupIds.Distinct())
        {
            var job = jobs.FirstOrDefault(candidate => candidate.Id == id
                && string.Equals(candidate.Status, "Completed", StringComparison.OrdinalIgnoreCase));
            if (job is null) throw new InvalidOperationException("A selected backup is missing or incomplete.");
            selected.Add(job);
        }
        if (selected.Count == 0) throw new InvalidOperationException("A restore request must select a backup set.");
        var profileId = selected[0].ProfileId;
        if (selected.Any(job => !string.Equals(job.ProfileId, profileId, StringComparison.Ordinal)))
            throw new InvalidOperationException("A restore set cannot mix backup profiles.");
        if (selected.Any(job => !job.BackupSetId.HasValue)
            || selected.Select(job => job.BackupSetId).Distinct().Count() != 1)
            throw new InvalidOperationException("A restore request must select one completed, non-legacy backup set.");
        return selected;
    }

    private static void ValidateBackupProfileIdLength(string? profileId)
    {
        if (profileId is { Length: > BackupProfileRules.MaximumIdentityLength })
            throw new OpsRequestException(StatusCodes.Status400BadRequest, OpsErrorCodes.InvalidArgument,
                $"profile_id must be at most {BackupProfileRules.MaximumIdentityLength} characters.");
    }

    private async Task<BackupProfileRecord?> FindBackupProfileAsync(string profileId, CancellationToken cancellationToken)
    {
        ValidateBackupProfileIdLength(profileId);
        return await backups.GetAsync(profileId, cancellationToken);
    }

    private async Task<BackupProfileRecord> RequireBackupProfileAsync(string profileId, CancellationToken cancellationToken) =>
        await FindBackupProfileAsync(profileId, cancellationToken) ?? throw BackupProfileNotFound();

    private async Task<IDisposable?> TryAcquireBackupStateLeaseAsync(string profileId, CancellationToken cancellationToken)
    {
        if (await FindBackupProfileAsync(profileId, cancellationToken) is null) return null;
        return await OpsConcurrency.AcquireAsync($"{BackupStateGatePrefix}{profileId}", cancellationToken);
    }

    private async Task<IDisposable> AcquireBackupStateLeaseAsync(string profileId, CancellationToken cancellationToken) =>
        await TryAcquireBackupStateLeaseAsync(profileId, cancellationToken) ?? throw BackupProfileNotFound();

    private static KeyNotFoundException BackupProfileNotFound() => new("Backup profile not found.");

    private sealed record RestoreApprovalCommand(string OperatorId, string Resolution, string EvidenceRef,
        string VerificationMode, string RequestHash);

    private static OpsRequestException MissingRestoreEvidence() =>
        new(StatusCodes.Status409Conflict, OpsErrorCodes.RestoreEvidenceRequired,
            "A non-empty resolution and evidence reference are required.");

    private static OpsRequestException InvalidRestoreTransition() =>
        new(StatusCodes.Status409Conflict, OpsErrorCodes.InvalidTransition,
            "The restore transition is not allowed.");

    private static BackupProfileRecord DefaultProfile() => new("default", "local", false, "none", 0);

    private List<object> ComponentFiles(string component)
    {
        var root = sources?.RootPath ?? "data";
        var objectRoot = Path.Combine(root, "objects");
        if (component == "rustfs" && !Directory.Exists(objectRoot))
            throw new InvalidOperationException("RustFS source is not configured; an explicitly verified object store is required.");
        var paths = component switch
        {
            "postgres" => Directory.Exists(root) ? Directory.GetFiles(root, "*.db", SearchOption.AllDirectories) : [],
            "postgres_pitr" => Directory.Exists(root) ? Directory.GetFiles(root, "*wal*", SearchOption.AllDirectories) : [],
            "rustfs" => Directory.GetFiles(objectRoot, "*", SearchOption.AllDirectories)
                .Where(path => !string.Equals(Path.GetFileName(path), ".snapshot-verified", StringComparison.Ordinal)).ToArray(),
            "keyvault" => File.Exists(Path.Combine(root, "keyvault.json")) ? [Path.Combine(root, "keyvault.json")] : [],
            _ => []
        };
        if (component == "rustfs" && paths.Length == 0 && !File.Exists(Path.Combine(objectRoot, ".snapshot-verified")))
            throw new InvalidOperationException("An empty RustFS store requires an explicit verified-snapshot marker.");
        return paths.Where(path => !path.Contains("master.key", StringComparison.OrdinalIgnoreCase)).Select(path =>
        {
            using var stream = File.OpenRead(path);
            var info = new FileInfo(path);
            return (object)new { path, length = info.Length, sha256 = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant() };
        }).ToList();
    }

    private static IReadOnlyDictionary<string, string?> GrantAuditDetails(SupportGrantRecord grant, string decision) =>
        new Dictionary<string, string?>
        {
            ["grant_id"] = grant.Id,
            ["tenant_id"] = grant.TenantId,
            ["scope"] = grant.Scope,
            ["approval_ref"] = grant.ApprovalRef,
            ["decision"] = decision,
            ["expires_at"] = grant.ExpiresAt.ToString("O")
        };

    private Task AuditAsync(string operatorId, string action, string target, CancellationToken cancellationToken,
        string? reason = null, string? beforeStatus = null, string? afterStatus = null, string? id = null,
        BackupProfileAuditState? beforeState = null, BackupProfileAuditState? afterState = null,
        IReadOnlyDictionary<string, string?>? details = null, string? requestId = null,
        DateTimeOffset? createdAt = null) =>
        OpsAuditWriter.WriteAsync(audits, clock, operatorId, action, target, requestId, cancellationToken,
            reason, beforeStatus, afterStatus, id, beforeState, afterState, details, createdAt);
}
