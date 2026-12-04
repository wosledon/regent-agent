using System.Collections.Concurrent;
using System.Security;
using System.Text.Json;
using RegentAgent.Contracts;
using RegentAgent.Contracts.Operations;

namespace RegentAgent.Storage;

public sealed class JsonDocumentStore<T> : IDocumentStore<T>, ITenantJsonDocumentStore where T : class
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    private readonly string path;
    private readonly SemaphoreSlim gate;
    private readonly ITenantPurgeStateProvider? purgeState;
    private readonly IAtomicDocumentWriter atomicWriter;
    private readonly JsonSerializerOptions? jsonOptions;

    public JsonDocumentStore(string path, ITenantPurgeStateProvider? purgeState = null,
        IAtomicDocumentWriter? atomicWriter = null, JsonSerializerOptions? jsonOptions = null)
    {
        this.path = Path.GetFullPath(path);
        this.purgeState = purgeState;
        this.atomicWriter = atomicWriter ?? new AtomicDocumentWriter();
        this.jsonOptions = jsonOptions;
        // Different adapters can resolve the same module file; serialize by path, not by wrapper instance.
        gate = Gates.GetOrAdd(this.path, _ => new SemaphoreSlim(1, 1));
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(this.path)!);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SecurityException)
        {
            throw new JsonStorageException("Operations document storage is unavailable.", exception);
        }
    }

    public async Task<IReadOnlyList<T>> GetAllAsync(CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try { return (await LoadAsync(cancellationToken)).Values.ToArray(); }
        finally { gate.Release(); }
    }

    public async Task<T?> GetAsync(string id, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try { return (await LoadAsync(cancellationToken)).GetValueOrDefault(id); }
        finally { gate.Release(); }
    }

    public async Task<T> GetOrAddAsync(string id, Func<T> valueFactory, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            var values = await LoadAsync(cancellationToken);
            if (values.TryGetValue(id, out var existing) && existing is not null) return existing;
            var created = valueFactory();
            ValidateEntry(id, created);
            using var admission = await EnterWriteAsync(id, created, cancellationToken);
            values[id] = created;
            await SaveAsync(values, cancellationToken);
            return created;
        }
        finally { gate.Release(); }
    }

    public async Task<T> MutateAsync(string id, Func<T?, T> mutation, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            var values = await LoadAsync(cancellationToken);
            var current = values.GetValueOrDefault(id);
            using var admission = await EnterWriteAsync(id, current, cancellationToken);
            var next = mutation(current);
            ValidateEntry(id, next);
            using var resultAdmission = admission is null ? await EnterWriteAsync(id, next, cancellationToken) : null;
            values[id] = next;
            await SaveAsync(values, cancellationToken);
            return next;
        }
        finally { gate.Release(); }
    }

    public async Task<T> MutateAsync(string id, Func<T?, Task<T>> mutation, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            var values = await LoadAsync(cancellationToken);
            var current = values.GetValueOrDefault(id);
            using var admission = await EnterWriteAsync(id, current, cancellationToken);
            var next = await mutation(current);
            ValidateEntry(id, next);
            using var resultAdmission = admission is null ? await EnterWriteAsync(id, next, cancellationToken) : null;
            values[id] = next;
            await SaveAsync(values, cancellationToken);
            return next;
        }
        finally { gate.Release(); }
    }

    public async Task PutAsync(string id, T value, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(value);
        ValidateEntry(id, value);
        using var admission = await EnterWriteAsync(id, value, cancellationToken);
        await gate.WaitAsync(cancellationToken);
        try
        {
            var values = await LoadAsync(cancellationToken);
            values[id] = value;
            await SaveAsync(values, cancellationToken);
        }
        finally { gate.Release(); }
    }

    public async Task PutAllAsync(IReadOnlyDictionary<string, T> values, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Count == 0) return;

        var admissions = new List<IDisposable?>(values.Count);
        try
        {
            foreach (var (id, value) in values)
            {
                ArgumentNullException.ThrowIfNull(value);
                ValidateEntry(id, value);
                admissions.Add(await EnterWriteAsync(id, value, cancellationToken));
            }

            await gate.WaitAsync(cancellationToken);
            try
            {
                var stored = await LoadAsync(cancellationToken);
                foreach (var (id, value) in values) stored[id] = value;
                await SaveAsync(stored, cancellationToken);
            }
            finally { gate.Release(); }
        }
        finally
        {
            for (var index = admissions.Count - 1; index >= 0; index--) admissions[index]?.Dispose();
        }
    }

    public async Task<int> DeleteAllAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count == 0) return 0;

        await gate.WaitAsync(cancellationToken);
        try
        {
            var values = await LoadAsync(cancellationToken);
            var existingIds = ids.Distinct(StringComparer.Ordinal).Where(values.ContainsKey).ToArray();
            if (existingIds.Length == 0) return 0;

            var admissions = new List<IDisposable?>(existingIds.Length);
            try
            {
                foreach (var id in existingIds)
                    admissions.Add(await EnterWriteAsync(id, values[id], cancellationToken));
                foreach (var id in existingIds) values.Remove(id);
                await SaveAsync(values, cancellationToken);
                return existingIds.Length;
            }
            finally
            {
                for (var index = admissions.Count - 1; index >= 0; index--) admissions[index]?.Dispose();
            }
        }
        finally { gate.Release(); }
    }

    public async Task<bool> DeleteAsync(string id, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            var values = await LoadAsync(cancellationToken);
            if (!values.TryGetValue(id, out var value)) return false;
            using var admission = await EnterWriteAsync(id, value, cancellationToken);
            values.Remove(id);
            await SaveAsync(values, cancellationToken);
            return true;
        }
        finally { gate.Release(); }
    }

    public async Task<int> DeleteTenantAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            var values = await LoadAsync(cancellationToken);
            var keys = values.Where(x => BelongsToTenant(x.Key, x.Value, tenantId)).Select(x => x.Key).ToArray();
            foreach (var key in keys) values.Remove(key);
            if (keys.Length > 0) await SaveAsync(values, cancellationToken);
            return keys.Length;
        }
        finally { gate.Release(); }
    }

    private Task<IDisposable?> EnterWriteAsync(string id, object? value,
        CancellationToken cancellationToken)
    {
        if (TryResolveTenantId(id, value) is not { } tenantId) return Task.FromResult<IDisposable?>(null);
        return purgeState is null
            ? Task.FromResult<IDisposable?>(TenantPurgeFence.EnterWriteAsync(tenantId, cancellationToken)
                .GetAwaiter().GetResult())
            : EnterWriteWithPurgeStateAsync(tenantId, cancellationToken);
    }

    private async Task<IDisposable?> EnterWriteWithPurgeStateAsync(Guid tenantId,
        CancellationToken cancellationToken)
    {
        await TenantPurgeFence.CheckPersistedPurgeAsync(tenantId, cancellationToken, purgeState);
        return await TenantPurgeFence.EnterWriteAsync(tenantId, cancellationToken);
    }

    private static Guid? TryResolveTenantId(string key, object? value)
    {
        var valueTenantId = value?.GetType().GetProperty("TenantId")?.GetValue(value) switch
        {
            Guid id when id != Guid.Empty => id,
            string text when Guid.TryParse(text, out var id) && id != Guid.Empty => id,
            _ => (Guid?)null
        };
        if (valueTenantId is { } tenantId) return tenantId;
        if (Guid.TryParse(key, out var keyTenantId)) return keyTenantId;
        var separator = key.IndexOf(':');
        return separator > 0 && Guid.TryParse(key[..separator], out var prefixedTenantId)
            ? prefixedTenantId : null;
    }

    private static bool BelongsToTenant(string key, T value, Guid tenantId) =>
        TryResolveTenantId(key, value) == tenantId;

    private Task<Dictionary<string, T>> LoadAsync(CancellationToken cancellationToken) =>
        StorageOperationAsync(async () =>
        {
            var values = new Dictionary<string, T>(StringComparer.Ordinal);
            FileAttributes attributes;
            try
            {
                attributes = File.GetAttributes(path);
            }
            catch (FileNotFoundException)
            {
                return values;
            }
            catch (DirectoryNotFoundException)
            {
                // A missing store is empty; a non-directory parent is an inaccessible storage path.
                if (File.Exists(Path.GetDirectoryName(path))) throw new IOException("Operations document storage parent is not a directory.");
                return values;
            }
            if ((attributes & FileAttributes.Directory) != 0)
                throw new IOException("Operations document storage path is a directory.");
            var json = await File.ReadAllTextAsync(path, cancellationToken);
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new JsonException("Operations document storage must contain a JSON object.");

            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (property.Value.ValueKind == JsonValueKind.Null)
                    throw new JsonException("Operations document storage contains a null document.");
                if (values.ContainsKey(property.Name))
                    throw new JsonException("Operations document storage contains a duplicate document key.");
                var value = DeserializeEntry(property.Name, property.Value);
                ValidateEntry(property.Name, value);
                values.Add(property.Name, value);
            }
            return values;
        });

    private T DeserializeEntry(string key, JsonElement element)
    {
        var value = element.Deserialize<T>(jsonOptions)
            ?? throw new JsonException("Operations document storage contains an invalid document mapping.");
        // Legacy adapters restore only a missing identity; an explicit nonempty mismatch still fails closed.
        if (value is ILegacyStorageKeyedDocument legacy && string.IsNullOrEmpty(legacy.Id))
            legacy.RestoreStorageIdentity(key);
        // Rows written before trust provenance existed cannot be assumed to be authoritative.
        if (value is TelemetrySample sample
            && !element.EnumerateObject().Any(property =>
                property.Name.Equals("Untrusted", StringComparison.OrdinalIgnoreCase)))
            sample.Untrusted = true;
        return value;
    }

    private static void ValidateEntry(string key, T value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value is IStorageKeyedDocument keyed
            && !string.Equals(key, keyed.Id, StringComparison.Ordinal))
            throw new JsonStorageException("Operations document storage is unavailable.",
                new JsonException("Operations document storage key does not match the document identity."));
    }

    private Task SaveAsync(Dictionary<string, T> values, CancellationToken cancellationToken) =>
        StorageOperationAsync(async () =>
        {
            await atomicWriter.ReplaceAsync(path, JsonSerializer.Serialize(values, jsonOptions), cancellationToken);
            return true;
        });

    private static async Task<TResult> StorageOperationAsync<TResult>(Func<Task<TResult>> operation)
    {
        try
        {
            return await operation();
        }
        catch (Exception exception) when (exception is not JsonStorageException
            && exception is JsonException or IOException or UnauthorizedAccessException or SecurityException)
        {
            throw new JsonStorageException("Operations document storage is unavailable.", exception);
        }
    }
}
