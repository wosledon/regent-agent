using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using RegentAgent.Contracts.Operations;

namespace RegentAgent.Operations;

public sealed class OpsSnapshotStore(TimeProvider clock)
{
    private static readonly TimeSpan Retention = TimeSpan.FromHours(1);
    private const int MaximumSnapshots = 256;
    internal const int MaximumSnapshotRows = 50_000;
    internal const long MaximumSnapshotBytes = 64L * 1024 * 1024;
    private readonly ConcurrentDictionary<string, OpsListSnapshot> snapshots = new(StringComparer.Ordinal);
    private readonly object sync = new();
    private long nextSequence;
    private long retainedRows;
    private long retainedBytes;

    internal int SnapshotCount { get { lock (sync) return snapshots.Count; } }
    internal long SnapshotRowCount { get { lock (sync) return retainedRows; } }
    internal long SnapshotByteCount { get { lock (sync) return retainedBytes; } }

    public string Create(DateTimeOffset snapshotAt, IReadOnlyCollection<string> ids, int matchedTotal,
        TenantListSummary? tenantSummary = null, GrantListSummary? grantSummary = null,
        IReadOnlyDictionary<string, OpsCursorKey>? sortKeys = null,
        IReadOnlyDictionary<string, object>? rows = null)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var immutableIds = ids.ToArray();
        var immutableSortKeys = sortKeys is null
            ? null
            : new ReadOnlyDictionary<string, OpsCursorKey>(new Dictionary<string, OpsCursorKey>(sortKeys, StringComparer.Ordinal));
        var immutableRows = rows is null
            ? null
            : new ReadOnlyDictionary<string, object>(new Dictionary<string, object>(rows, StringComparer.Ordinal));
        var rowCount = (long)immutableIds.Length + (immutableSortKeys?.Count ?? 0) + (immutableRows?.Count ?? 0);
        var byteCount = EstimateBytes(immutableIds, immutableSortKeys, immutableRows);
        lock (sync)
        {
            if (rowCount > MaximumSnapshotRows || byteCount > MaximumSnapshotBytes)
                throw new OpsRequestException(StatusCodes.Status413PayloadTooLarge,
                    OpsErrorCodes.InvalidArgument, "The result snapshot exceeds the Operations snapshot limit.");
            Prune();
            while (snapshots.Count > 0
                   && (snapshots.Count >= MaximumSnapshots
                       || retainedRows + rowCount > MaximumSnapshotRows
                       || retainedBytes + byteCount > MaximumSnapshotBytes))
            {
                RemoveOldest();
            }
            var id = Guid.NewGuid().ToString("N");
            var sequence = ++nextSequence;
            snapshots[id] = new OpsListSnapshot(id, snapshotAt, immutableIds, matchedTotal, tenantSummary,
                grantSummary, immutableSortKeys, immutableRows, sequence, rowCount, byteCount);
            retainedRows += rowCount;
            retainedBytes += byteCount;
            return id;
        }
    }

    public bool TryGet(string id, out OpsListSnapshot snapshot)
    {
        lock (sync)
        {
            if (snapshots.TryGetValue(id, out var value) && clock.GetUtcNow() - value.SnapshotAt <= Retention)
            {
                snapshot = value;
                return true;
            }
            if (value is not null) Remove(id, value);
            snapshot = null!;
            return false;
        }
    }

    private void Prune()
    {
        var cutoff = clock.GetUtcNow() - Retention;
        foreach (var pair in snapshots.Where(pair => pair.Value.SnapshotAt < cutoff).ToArray())
            Remove(pair.Key, pair.Value);
    }

    private void RemoveOldest()
    {
        var oldest = snapshots.OrderBy(pair => pair.Value.SnapshotAt)
            .ThenBy(pair => pair.Value.Sequence)
            .First();
        Remove(oldest.Key, oldest.Value);
    }

    private void Remove(string id, OpsListSnapshot snapshot)
    {
        if (!snapshots.TryRemove(id, out _)) return;
        retainedRows -= snapshot.RowCount;
        retainedBytes -= snapshot.ByteCount;
    }

    private static long EstimateBytes(IReadOnlyList<string> ids,
        IReadOnlyDictionary<string, OpsCursorKey>? sortKeys,
        IReadOnlyDictionary<string, object>? rows)
    {
        long bytes = 256;
        foreach (var id in ids)
            bytes += 64 + Encoding.UTF8.GetByteCount(id);
        if (sortKeys is not null)
        {
            foreach (var (id, key) in sortKeys)
                bytes += 128 + Encoding.UTF8.GetByteCount(id) + Encoding.UTF8.GetByteCount(key.Id)
                         + Encoding.UTF8.GetByteCount(key.Text ?? string.Empty);
        }
        if (rows is not null)
        {
            foreach (var (id, row) in rows)
                bytes += 128 + Encoding.UTF8.GetByteCount(id) + JsonSerializer.SerializeToUtf8Bytes(row).Length;
        }
        return bytes;
    }
}

public sealed class OpsListSnapshot(
    string id,
    DateTimeOffset snapshotAt,
    IReadOnlyList<string> ids,
    int matchedTotal,
    TenantListSummary? tenantSummary,
    GrantListSummary? grantSummary,
    IReadOnlyDictionary<string, OpsCursorKey>? sortKeys,
    IReadOnlyDictionary<string, object>? rowSnapshots = null,
    long sequence = 0,
    long rowCount = 0,
    long byteCount = 0)
{
    public string Id { get; } = id;
    public DateTimeOffset SnapshotAt { get; } = snapshotAt;
    public IReadOnlyList<string> Ids { get; } = ids;
    public int MatchedTotal { get; } = matchedTotal;
    public TenantListSummary? TenantSummary { get; } = tenantSummary;
    public GrantListSummary? GrantSummary { get; } = grantSummary;
    public IReadOnlyDictionary<string, OpsCursorKey>? SortKeys { get; } = sortKeys;
    public IReadOnlyDictionary<string, object>? RowSnapshots { get; } = rowSnapshots;
    internal long Sequence { get; } = sequence;
    internal long RowCount { get; } = rowCount;
    internal long ByteCount { get; } = byteCount;
}
