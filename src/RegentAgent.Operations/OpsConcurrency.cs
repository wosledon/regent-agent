using RegentAgent.Contracts.Operations;

namespace RegentAgent.Operations;

internal static class OpsConcurrency
{
    private static readonly object GatesLock = new();
    private static readonly Dictionary<string, GateEntry> Gates = new(StringComparer.Ordinal);

    public static async Task<IDisposable> AcquireAsync(string key, CancellationToken cancellationToken)
    {
        GateEntry entry;
        lock (GatesLock)
        {
            if (!Gates.TryGetValue(key, out entry!))
            {
                entry = new GateEntry();
                Gates.Add(key, entry);
            }
            entry.References++;
        }
        try
        {
            await entry.Gate.WaitAsync(cancellationToken);
            return new GateLease(key, entry);
        }
        catch
        {
            Release(key, entry);
            throw;
        }
    }

    public static int ParseIfMatch(string? value)
    {
        if (value is null || value.Length < 3 || value[0] != '"' || value[^1] != '"')
            throw OpsValidation.InvalidArgument("If-Match must be a strong quoted positive integer.");
        var text = value[1..^1];
        if (text.Length == 0 || text[0] == '0' || text.Any(character => character is < '0' or > '9')
            || !int.TryParse(text, out var version) || version < 1)
            throw OpsValidation.InvalidArgument("If-Match must be a strong quoted positive integer.");
        return version;
    }

    public static OpsRequestException VersionConflict(string resource) =>
        new(StatusCodes.Status412PreconditionFailed, OpsErrorCodes.VersionConflict,
            $"The {resource} version is stale.");

    private static void Release(string key, GateEntry entry)
    {
        lock (GatesLock)
        {
            entry.References--;
            if (entry.References == 0 && Gates.TryGetValue(key, out var current)
                && ReferenceEquals(current, entry))
                Gates.Remove(key);
        }
    }

    private sealed class GateEntry
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public int References { get; set; }
    }

    private sealed class GateLease(string key, GateEntry entry) : IDisposable
    {
        private bool disposed;

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            entry.Gate.Release();
            Release(key, entry);
        }
    }
}
