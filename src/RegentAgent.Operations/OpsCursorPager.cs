using RegentAgent.Contracts.Operations;

namespace RegentAgent.Operations;

public sealed class OpsCursorPager(TimeProvider clock, OpsCursorSigner cursorSigner, OpsSnapshotStore snapshots)
{
    public static NormalizedOpsQuery Normalize(OpsListQuery query, string resource, IReadOnlyList<string> sorts,
        string defaultSort, string defaultDirection, IReadOnlyList<string>? statuses = null)
    {
        var search = (query.Search ?? string.Empty).Trim().ToLowerInvariant();
        if (search.Length > 100) throw OpsValidation.InvalidArgument("Search must be at most 100 characters.");
        var status = (query.Status ?? string.Empty).Trim();
        if (status.Length > 0)
        {
            if (statuses is null || !statuses.Contains(status, StringComparer.OrdinalIgnoreCase))
                throw OpsValidation.InvalidArgument("Status filter is not allowed.");
            status = statuses.First(value => string.Equals(value, status, StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            status = null;
        }

        var sort = string.IsNullOrWhiteSpace(query.Sort) ? defaultSort : query.Sort.Trim();
        if (!sorts.Contains(sort, StringComparer.OrdinalIgnoreCase))
            throw OpsValidation.InvalidArgument("Sort field is not allowed.");
        sort = sorts.First(value => string.Equals(value, sort, StringComparison.OrdinalIgnoreCase));
        var direction = string.IsNullOrWhiteSpace(query.Direction) ? defaultDirection : query.Direction.Trim().ToLowerInvariant();
        if (direction is not ("asc" or "desc"))
            throw OpsValidation.InvalidArgument("Sort direction is not allowed.");
        var limit = OpsValidation.ListLimit(query.Limit);
        var cursor = string.IsNullOrWhiteSpace(query.Cursor) ? null : query.Cursor.Trim();
        var filters = $"{resource}:{search}\n{status ?? "*"}";
        return new NormalizedOpsQuery(search, status, sort, direction, limit, cursor, filters);
    }

    public async Task<OpsPage<T>> PageAsync<T>(IReadOnlyList<T> source, NormalizedOpsQuery query,
        string operatorId, string resource, Func<T, string> idSelector, Func<T, OpsCursorKey> keySelector,
        CancellationToken cancellationToken, bool useRowSnapshots = false)
    {
        var now = clock.GetUtcNow();
        var cursor = query.Cursor is null ? null : cursorSigner.Read(query.Cursor, operatorId, resource,
            query.Filters, query.Sort, query.Direction);
        var entries = source.Select(item => new PagedItem<T>(item, idSelector(item), keySelector(item))).ToArray();
        IEnumerable<PagedItem<T>> sorted;
        OpsListSnapshot snapshot;
        if (cursor is null)
        {
            sorted = entries.OrderBy(item => item.Key, Comparer<OpsCursorKey>.Create((left, right) =>
                Compare(left, right, query.Sort, query.Direction))).ToArray();
            var snapshotId = snapshots.Create(now, sorted.Select(item => item.Id).ToArray(), source.Count,
                sortKeys: sorted.ToDictionary(item => item.Id, item => item.Key, StringComparer.Ordinal),
                rows: useRowSnapshots
                    ? sorted.ToDictionary(item => item.Id,
                        item => item.Item is null ? throw new InvalidOperationException("Snapshot rows cannot be null.") : (object)item.Item,
                        StringComparer.Ordinal)
                    : null);
            snapshot = RequireSnapshot(snapshotId);
        }
        else
        {
            ValidateCursorTime(cursor, now);
            snapshot = RequireSnapshot(cursor.SnapshotId.ToString("N"));
            if (snapshot.SnapshotAt != cursor.SnapshotAt || snapshot.SortKeys is null) throw InvalidCursor();
            if (useRowSnapshots)
            {
                if (snapshot.RowSnapshots is null) throw InvalidCursor();
                sorted = snapshot.Ids.Select(id =>
                    {
                        if (!snapshot.RowSnapshots.TryGetValue(id, out var row)
                            || !snapshot.SortKeys.TryGetValue(id, out var key)) throw InvalidCursor();
                        return new PagedItem<T>((T)row, id, key);
                    })
                    .OrderBy(item => item.Key, Comparer<OpsCursorKey>.Create((left, right) =>
                        Compare(left, right, query.Sort, query.Direction)))
                    .Where(item => Compare(item.Key, cursor.LastKey, query.Sort, query.Direction) > 0);
            }
            else
            {
                var ids = snapshot.Ids.ToHashSet(StringComparer.Ordinal);
                sorted = entries.Where(item => ids.Contains(item.Id))
                    .Select(item => new PagedItem<T>(item.Item, item.Id, snapshot.SortKeys[item.Id]))
                    .OrderBy(item => item.Key, Comparer<OpsCursorKey>.Create((left, right) =>
                        Compare(left, right, query.Sort, query.Direction)))
                    .Where(item => Compare(item.Key, cursor.LastKey, query.Sort, query.Direction) > 0);
            }
        }

        var remaining = sorted.ToArray();
        var pageItems = remaining.Take(query.Limit).ToArray();
        var items = pageItems.Select(item => item.Item).ToArray();
        var nextCursor = remaining.Length > items.Length && items.Length > 0
            ? cursorSigner.Issue(operatorId, resource, query.Filters, query.Sort, query.Direction,
                Guid.Parse(snapshot.Id), snapshot.SnapshotAt, pageItems[^1].Key)
            : null;
        return new OpsPage<T>(items, nextCursor, snapshot.SnapshotAt, snapshot.MatchedTotal, nextCursor is not null);
    }

    private sealed record PagedItem<T>(T Item, string Id, OpsCursorKey Key);

    public static int Compare(OpsCursorKey left, OpsCursorKey right, string sort, string direction)
    {
        int comparison;
        if (left.Text is not null || right.Text is not null)
        {
            var comparer = sort == "name" ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
            comparison = comparer.Compare(left.Text, right.Text);
        }
        else if (left.Number is not null || right.Number is not null)
        {
            comparison = (left.Number ?? 0).CompareTo(right.Number ?? 0);
        }
        else
        {
            comparison = (left.Timestamp ?? DateTimeOffset.MinValue).CompareTo(right.Timestamp ?? DateTimeOffset.MinValue);
        }
        if (comparison == 0) comparison = StringComparer.Ordinal.Compare(left.Id, right.Id);
        return direction == "desc" ? -comparison : comparison;
    }

    private OpsListSnapshot RequireSnapshot(string id)
    {
        if (snapshots.TryGet(id, out var snapshot)) return snapshot;
        throw InvalidCursor();
    }

    private static void ValidateCursorTime(CursorData cursor, DateTimeOffset now)
    {
        if (cursor.SnapshotAt > now.AddMinutes(1) || now - cursor.SnapshotAt > TimeSpan.FromHours(1))
            throw InvalidCursor();
    }

    private static OpsRequestException InvalidCursor() =>
        new(StatusCodes.Status400BadRequest, OpsErrorCodes.InvalidCursor, "The pagination cursor is invalid.");
}

public sealed record NormalizedOpsQuery(string Search, string? Status, string Sort, string Direction,
    int Limit, string? Cursor, string Filters);

public sealed record OpsPage<T>(IReadOnlyList<T> Items, string? NextCursor, DateTimeOffset SnapshotAt,
    int MatchedTotal, bool Truncated);
