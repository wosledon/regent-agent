using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using RegentAgent.Contracts.Operations;
using RegentAgent.Storage;

namespace RegentAgent.Operations;

public sealed class OpsAuditReadService(
    JsonDocumentStore<OpsAuditRecord> audits,
    OpsCursorPager cursorPager,
    OpsMutationJournal journal,
    TimeProvider clock)
{
    private const string Resource = "audit";
    private static readonly string[] Sorts = ["createdAt", "operatorId", "action", "target", "id"];
    private static readonly Regex UtcTimestampPattern = new(
        OpsAuditContractLimits.UtcTimestampPattern, RegexOptions.CultureInvariant);

    public Task<OpsAuditPageDto> ListAsync(OpsAuditHttpQuery query, string operatorId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        return ListAsync(Parse(query), operatorId, cancellationToken);
    }

    public async Task<OpsAuditPageDto> ListAsync(OpsAuditQuery query, string operatorId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        operatorId = OpsValidation.OperatorId(operatorId);
        var normalized = Normalize(query);
        await journal.ReconcileAsync(cancellationToken);
        var records = await audits.GetAllAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var projected = records.Select(OpsAuditProjection.Summarize).ToArray();
        var matched = projected.Where(record => record.CreatedAt <= now && Matches(record, normalized)).ToArray();
        var page = await cursorPager.PageAsync(matched, normalized.Query, operatorId, Resource,
            record => record.Id, record => CursorKey(record, normalized.Query.Sort), cancellationToken,
            useRowSnapshots: true);
        return new OpsAuditPageDto(page.Items, page.NextCursor, page.SnapshotAt, page.MatchedTotal, page.Truncated);
    }

    public async Task<OpsAuditDetailDto> GetAsync(string id, CancellationToken cancellationToken)
    {
        var safeId = OpsAuditProjection.SafeIdentifier(id);
        if (safeId is null) throw new KeyNotFoundException("Audit event not found.");
        await journal.ReconcileAsync(cancellationToken);
        var record = await audits.GetAsync(safeId, cancellationToken)
            ?? throw new KeyNotFoundException("Audit event not found.");
        return OpsAuditProjection.Detail(record);
    }

    private static bool Matches(OpsAuditSummaryDto record, NormalizedAuditQuery query)
    {
        if (query.Operator is not null && !string.Equals(record.OperatorId, query.Operator, StringComparison.OrdinalIgnoreCase))
            return false;
        if (query.Action is not null && !string.Equals(record.Action, query.Action, StringComparison.OrdinalIgnoreCase))
            return false;
        if (query.Target is not null && !(record.Target?.Contains(query.Target, StringComparison.OrdinalIgnoreCase) ?? false))
            return false;
        if (query.RequestId is not null && !string.Equals(record.RequestId, query.RequestId, StringComparison.Ordinal))
            return false;
        if (query.TenantId is not null && !string.Equals(record.TenantId, query.TenantId, StringComparison.Ordinal))
            return false;
        if (query.From is not null && record.CreatedAt < query.From) return false;
        if (query.To is not null && record.CreatedAt >= query.To) return false;
        return true;
    }

    private static OpsCursorKey CursorKey(OpsAuditSummaryDto record, string sort) => sort switch
    {
        "createdAt" => new(null, null, record.CreatedAt, record.Id),
        "operatorId" => new(record.OperatorId ?? string.Empty, null, null, record.Id),
        "action" => new(record.Action ?? string.Empty, null, null, record.Id),
        "target" => new(record.Target ?? string.Empty, null, null, record.Id),
        "id" => new(record.Id, null, null, record.Id),
        _ => throw new InvalidOperationException("Unsupported audit sort.")
    };

    private static OpsAuditQuery Parse(OpsAuditHttpQuery query) =>
        new(query.Operator, query.Action, query.Target, query.RequestId, query.TenantId,
            ParseTimestamp(query.From, "from"), ParseTimestamp(query.To, "to"), query.Sort, query.Direction,
            ParseLimit(query.Limit), query.Cursor);

    private static DateTimeOffset? ParseTimestamp(string? value, string field)
    {
        if (value is null) return null;
        if (value.Length > 40 || !UtcTimestampPattern.IsMatch(value)
            || !DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var parsed))
            throw OpsValidation.InvalidArgument($"{field} must be a valid UTC timestamp.");
        return parsed;
    }

    private static int? ParseLimit(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (value.Length is < 1 or > 3 || value[0] == '0' || value.Any(character => !char.IsAsciiDigit(character))
            || !int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
            || parsed is < 1 or > 100)
            throw OpsValidation.InvalidArgument("limit must be an integer between 1 and 100.");
        return parsed;
    }

    private static NormalizedAuditQuery Normalize(OpsAuditQuery query)
    {
        var operatorFilter = Optional(query.Operator, "operator", 200)?.ToLowerInvariant();
        var action = Optional(query.Action, "action", 200)?.ToLowerInvariant();
        var target = Optional(query.Target, "target", 500)?.ToLowerInvariant();
        var requestId = Optional(query.RequestId, "requestId", 200);
        var tenantId = Optional(query.TenantId, "tenantId", 200);
        var from = UtcBoundary(query.From, "from");
        var to = UtcBoundary(query.To, "to");
        if (from is not null && to is not null && from >= to)
            throw OpsValidation.InvalidArgument("from must be earlier than to.");

        var sort = string.IsNullOrWhiteSpace(query.Sort) ? "createdAt" : query.Sort.Trim();
        if (query.Sort is not null && (query.Sort.Length > 32 || query.Sort.Any(char.IsControl)))
            throw OpsValidation.InvalidArgument("sort must be at most 32 characters and contain no control characters.");
        if (!Sorts.Contains(sort, StringComparer.OrdinalIgnoreCase))
            throw OpsValidation.InvalidArgument("Sort field is not allowed.");
        sort = Sorts.First(value => value.Equals(sort, StringComparison.OrdinalIgnoreCase));
        var direction = string.IsNullOrWhiteSpace(query.Direction) ? "desc" : query.Direction.Trim().ToLowerInvariant();
        if (query.Direction is not null && (query.Direction.Length > 8 || query.Direction.Any(char.IsControl)))
            throw OpsValidation.InvalidArgument("direction must be at most 8 characters and contain no control characters.");
        if (direction is not ("asc" or "desc"))
            throw OpsValidation.InvalidArgument("Sort direction is not allowed.");
        var limit = OpsValidation.ListLimit(query.Limit);
        var cursor = Optional(query.Cursor, "cursor", 8192);
        var filters = JsonSerializer.Serialize(new
        {
            operator_id = operatorFilter,
            action,
            target,
            request_id = requestId,
            tenant_id = tenantId,
            from = from?.ToString("O"),
            to = to?.ToString("O")
        });
        var normalized = new NormalizedOpsQuery(string.Empty, null, sort, direction, limit, cursor, filters);
        return new NormalizedAuditQuery(normalized, operatorFilter, action, target, requestId, tenantId, from, to);
    }

    private static DateTimeOffset? UtcBoundary(DateTimeOffset? value, string field)
    {
        if (value is not { } boundary) return null;
        if (boundary.Offset != TimeSpan.Zero)
            throw OpsValidation.InvalidArgument($"{field} must be a UTC timestamp.");
        return boundary;
    }

    private static string? Optional(string? value, string field, int maximumLength)
    {
        if (value is null) return null;
        if (value.Length > maximumLength || value.Any(char.IsControl))
            throw OpsValidation.InvalidArgument($"{field} must be at most {maximumLength} characters and contain no control characters.");
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private sealed record NormalizedAuditQuery(
        NormalizedOpsQuery Query,
        string? Operator,
        string? Action,
        string? Target,
        string? RequestId,
        string? TenantId,
        DateTimeOffset? From,
        DateTimeOffset? To);
}
