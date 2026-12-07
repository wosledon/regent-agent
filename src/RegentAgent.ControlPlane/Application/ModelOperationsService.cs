using RegentAgent.Contracts.Models;
using RegentAgent.Providers;
using RegentAgent.Storage;

namespace RegentAgent.ControlPlane.Application;

public sealed class ModelOperationsService(JsonDocumentStore<ModelPoolState> store, TimeProvider clock,
    IModelCatalogSource? catalog = null, IProviderKeyStore? providerKeys = null)
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly IModelCatalogSource catalog = catalog ?? new LocalModelCatalogSource(clock);
    private readonly IProviderKeyStore? providerKeys = providerKeys;

    public Task SeedAsync(Guid tenantId, CancellationToken cancellationToken) =>
        MutateAsync(tenantId, async state =>
    {
        if (state.Snapshots.Count > 0) return (false, state);
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        ApplySnapshot(state, await catalog.FetchAsync(today, cancellationToken));
        return (true, state);
    }, cancellationToken);

    public async Task<ModelPoolState> GetAsync(Guid tenantId, CancellationToken cancellationToken) =>
        WithoutRawSnapshots(await MutateAsync(tenantId, state => (false, state), cancellationToken));

    public async Task<ModelPoolState> RefreshSnapshotAsync(Guid tenantId, DateOnly date, CancellationToken cancellationToken)
    {
        try
        {
            return WithoutRawSnapshots(await MutateAsync(tenantId, async state =>
            {
                if (state.Snapshots.Any(x => x.SnapshotDate == date && x.Source == catalog.SourceId)) return (false, state);
                ApplySnapshot(state, await catalog.FetchAsync(date, cancellationToken));
                state.LastCatalogError = null;
                return (true, state);
            }, cancellationToken));
        }
        catch (ModelCatalogSourceException exception)
        {
            await MarkCatalogFailureAsync(tenantId, exception, cancellationToken);
            throw;
        }
    }

    public async Task<ModelPoolState> ConnectProviderAsync(Guid tenantId, ConnectProviderRequest request,
        CancellationToken cancellationToken)
    {
        var apiKey = request.ApiKey.Trim();
        if (apiKey.Length < 8)
            throw new InvalidOperationException("A provider API key with at least 8 characters is required.");
        if (providerKeys is null)
            throw new InvalidOperationException("Provider key storage is not configured.");

        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var state = await GetAsync(tenantId, cancellationToken);
        var provider = FindProvider(state.ProviderCatalog, request.Provider);
        EnsureOnboardable(provider);
        var fetched = default(ModelCatalogSnapshot);
        if (provider is null || !state.Catalog.Any(entry => IsProvider(entry, provider)))
        {
            try { fetched = await catalog.FetchAsync(today, cancellationToken); }
            catch (ModelCatalogSourceException exception)
            {
                await MarkCatalogFailureAsync(tenantId, exception, cancellationToken);
                throw;
            }
            provider = FindProvider(fetched.Providers, request.Provider);
            EnsureOnboardable(provider);
        }
        if (provider is null) throw new InvalidOperationException("The provider is not present in the catalog.");
        var selectedProvider = provider;
        var fetchedSnapshot = fetched;

        await MutateAsync(tenantId, current =>
        {
            var connection = current.Providers.FirstOrDefault(item => IsConnection(item, selectedProvider));
            if (connection is null)
            {
                connection = new ModelProviderConnection();
                current.Providers.Add(connection);
            }
            connection.ProviderId = selectedProvider.Id;
            connection.Provider = selectedProvider.Name;
            connection.Protocol = selectedProvider.Protocol;
            connection.BaseUrl = selectedProvider.BaseUrl;
            if (connection.Status != "Ready") connection.Status = "Provisioning";
            if (fetchedSnapshot is not null)
            {
                ApplySnapshot(current, fetchedSnapshot);
                current.LastCatalogError = null;
            }
            return (true, current);
        }, cancellationToken);

        state = await GetAsync(tenantId, cancellationToken);
        var existing = state.Providers.First(item => IsConnection(item, selectedProvider));
        try
        {
            var key = await providerKeys.SaveAsync(tenantId, selectedProvider.Id, existing.KeyRef, apiKey,
                cancellationToken);
            return WithoutRawSnapshots(await MutateAsync(tenantId, current =>
            {
                var connection = current.Providers.First(item => IsConnection(item, selectedProvider));
                connection.KeyRef = key.KeyRef;
                connection.KeyVersion = key.Version;
                connection.Status = "Ready";
                connection.ModelCount = current.Catalog.Count(entry => IsProvider(entry, selectedProvider));
                connection.ConnectedAt = clock.GetUtcNow();
                return (true, current);
            }, cancellationToken));
        }
        catch
        {
            await MutateAsync(tenantId, current =>
            {
                var failed = current.Providers.FirstOrDefault(item => IsConnection(item, selectedProvider));
                if (failed is not null) failed.Status = "Failed";
                return (true, current);
            }, cancellationToken);
            throw;
        }
    }

    private static ModelPoolState WithoutRawSnapshots(ModelPoolState state)
    {
        state.Snapshots = state.Snapshots
            .Select(snapshot => snapshot.RawJson is null ? snapshot : snapshot with { RawJson = null })
            .ToList();
        return state;
    }

    public async Task<ModelPoolState> DisconnectProviderAsync(Guid tenantId, string provider,
        CancellationToken cancellationToken)
    {
        if (providerKeys is null)
            throw new InvalidOperationException("Provider key storage is not configured.");
        var state = await GetAsync(tenantId, cancellationToken);
        var connection = state.Providers.FirstOrDefault(item =>
            item.ProviderId.Equals(provider, StringComparison.OrdinalIgnoreCase)
            || item.Provider.Equals(provider, StringComparison.OrdinalIgnoreCase));
        if (connection is null) throw new InvalidOperationException("The provider is not connected.");
        if (state.Bindings.Any(binding => ProviderMatchesConnection(binding.Provider, connection)))
            throw new InvalidOperationException(
                "Remove employee model bindings before disconnecting this provider.");
        if (!string.IsNullOrWhiteSpace(connection.KeyRef))
            await providerKeys.DeleteAsync(tenantId, connection.KeyRef, cancellationToken);
        return WithoutRawSnapshots(await MutateAsync(tenantId, current =>
        {
            var target = current.Providers.FirstOrDefault(item => SameConnection(item, connection));
            if (target is null) return (false, current);
            current.Catalog.RemoveAll(entry => ProviderMatchesConnection(entry.Provider, connection)
                || entry.ProviderId.Equals(connection.ProviderId, StringComparison.OrdinalIgnoreCase));
            current.ManualPrices.RemoveAll(price => ProviderMatchesConnection(price.Provider, connection));
            current.TierAssignments.RemoveAll(assignment => ProviderMatchesConnection(assignment.Provider, connection));
            current.Providers.Remove(target);
            return (true, current);
        }, cancellationToken));
    }

    public async Task<ModelPoolState> RemoveProviderModelsAsync(Guid tenantId, string provider,
        CancellationToken cancellationToken)
    {
        var state = await GetAsync(tenantId, cancellationToken);
        if (state.Providers.Any(connection =>
                connection.ProviderId.Equals(provider, StringComparison.OrdinalIgnoreCase)
                || connection.Provider.Equals(provider, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Disconnect the provider instead of removing its models.");
        if (state.Bindings.Any(binding => binding.Provider.Equals(provider, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException(
                "Remove employee model bindings before removing this provider's models.");
        return WithoutRawSnapshots(await MutateAsync(tenantId, current =>
        {
            bool Matches(string candidateId, string candidateName) =>
                candidateId.Equals(provider, StringComparison.OrdinalIgnoreCase)
                || candidateName.Equals(provider, StringComparison.OrdinalIgnoreCase);
            var removed = current.Catalog.RemoveAll(entry => Matches(entry.ProviderId, entry.Provider));
            current.ManualPrices.RemoveAll(price => Matches(string.Empty, price.Provider));
            current.TierAssignments.RemoveAll(assignment => Matches(string.Empty, assignment.Provider));
            return removed > 0 ? (true, current) : (false, current);
        }, cancellationToken));
    }

    public Task<bool> UnbindEmployeeAsync(Guid tenantId, Guid employeeId, CancellationToken cancellationToken) =>
        MutateAsync(tenantId, state =>
        {
            var removed = state.Bindings.RemoveAll(binding => binding.EmployeeId == employeeId);
            if (removed == 0) throw new KeyNotFoundException("Employee binding not found.");
            return (true, true);
        }, cancellationToken);

    private static bool ProviderMatchesConnection(string provider, ModelProviderConnection connection) =>
        provider.Equals(connection.Provider, StringComparison.OrdinalIgnoreCase)
        || provider.Equals(connection.ProviderId, StringComparison.OrdinalIgnoreCase);

    private static bool SameConnection(ModelProviderConnection left, ModelProviderConnection right) =>
        left.ProviderId.Equals(right.ProviderId, StringComparison.OrdinalIgnoreCase)
        || left.Provider.Equals(right.Provider, StringComparison.OrdinalIgnoreCase);

    private static ModelProviderCatalogEntry? FindProvider(IEnumerable<ModelProviderCatalogEntry>? catalog,
        string provider) => catalog?.FirstOrDefault(item =>
        item.Id.Equals(provider.Trim(), StringComparison.OrdinalIgnoreCase)
        || item.Name.Equals(provider.Trim(), StringComparison.OrdinalIgnoreCase));

    private static void EnsureOnboardable(ModelProviderCatalogEntry? provider)
    {
        if (provider is null) return;
        if (!provider.SupportsOnboarding)
            throw new InvalidOperationException(provider.UnsupportedReason ?? "This provider is not supported.");
        if (provider.Protocol is not ("OpenAI" or "Anthropic"))
            throw new InvalidOperationException("This provider protocol is not supported.");
        if (string.IsNullOrWhiteSpace(provider.BaseUrl))
            throw new InvalidOperationException("The provider has no API base URL.");
    }

    private static bool IsProvider(ModelCatalogEntry entry, ModelProviderCatalogEntry provider) =>
        entry.ProviderId.Equals(provider.Id, StringComparison.OrdinalIgnoreCase)
        || entry.Provider.Equals(provider.Name, StringComparison.OrdinalIgnoreCase);

    private static bool IsConnection(ModelProviderConnection connection, ModelProviderCatalogEntry provider) =>
        connection.ProviderId.Equals(provider.Id, StringComparison.OrdinalIgnoreCase)
        || connection.Provider.Equals(provider.Id, StringComparison.OrdinalIgnoreCase)
        || connection.Provider.Equals(provider.Name, StringComparison.OrdinalIgnoreCase);

    private Task MarkCatalogFailureAsync(Guid tenantId, ModelCatalogSourceException exception,
        CancellationToken cancellationToken) => MutateAsync(tenantId, state =>
    {
        var latest = state.Snapshots.LastOrDefault();
        if (latest is null) return (false, true);
        state.Snapshots[^1] = latest with { Status = "Stale" };
        state.LastCatalogError = exception.Message;
        return (true, true);
    }, cancellationToken);

    public Task<ModelCatalogEntry> AddModelAsync(Guid tenantId, ModelCatalogEntry entry,
        CancellationToken cancellationToken) => MutateAsync(tenantId, state =>
    {
        if (string.IsNullOrWhiteSpace(entry.Provider) || string.IsNullOrWhiteSpace(entry.ModelId)
            || string.IsNullOrWhiteSpace(entry.Version) || entry.Protocol is not ("OpenAI" or "Anthropic" or "Local"))
            throw new InvalidOperationException("Model identity, version and supported protocol are required.");
        if (state.Catalog.Any(x => x.Provider == entry.Provider && x.ModelId == entry.ModelId))
            throw new InvalidOperationException("Model already exists.");
        entry.Source = "manual-catalog";
        if (string.IsNullOrWhiteSpace(entry.ProviderId))
            entry.ProviderId = entry.Provider.Trim().ToLowerInvariant();
        state.Catalog.Add(entry);
        return (true, entry);
    }, cancellationToken);

    public Task<ModelCatalogEntry> RotateModelAsync(Guid tenantId, string provider, string modelId,
        string version, string protocol, CancellationToken cancellationToken) => MutateAsync(tenantId, state =>
    {
        var entry = FindModel(state, provider, modelId);
        if (string.IsNullOrWhiteSpace(version) || protocol is not ("OpenAI" or "Anthropic" or "Local"))
            throw new InvalidOperationException("Rotation version and supported protocol are required.");
        entry.Version = version;
        entry.Protocol = protocol;
        foreach (var binding in state.Bindings.Where(x => x.Provider == provider && x.ModelId == modelId && x.Status == "Active"))
            binding.Status = "RestoreRequired";
        return (true, entry);
    }, cancellationToken);

    public Task DeleteModelAsync(Guid tenantId, string provider, string modelId,
        CancellationToken cancellationToken) => MutateAsync(tenantId, state =>
    {
        var entry = FindModel(state, provider, modelId);
        if (state.Bindings.Any(x => x.Provider == provider && x.ModelId == modelId))
            throw new InvalidOperationException("Cannot delete a model with employee bindings.");
        state.Catalog.Remove(entry);
        state.ManualPrices.RemoveAll(x => x.Provider == provider && x.ModelId == modelId);
        state.TierAssignments.RemoveAll(x => x.Provider == provider && x.ModelId == modelId);
        return (true, true);
    }, cancellationToken);

    public Task<ManualModelPrice> SetManualPriceAsync(Guid tenantId, ManualModelPrice price, CancellationToken cancellationToken) =>
        MutateAsync(tenantId, state =>
        {
            var existing = state.ManualPrices.FirstOrDefault(x => x.Provider == price.Provider && x.ModelId == price.ModelId);
            if (existing is not null) state.ManualPrices.Remove(existing);
            state.ManualPrices.Add(price);
            var entry = FindModel(state, price.Provider, price.ModelId);
            entry.InputPricePerMillion = price.InputPricePerMillion;
            entry.OutputPricePerMillion = price.OutputPricePerMillion;
            entry.Currency = price.Currency;
            entry.PriceState = "Priced";
            entry.Source = "manual-price";
            return (true, price);
        }, cancellationToken);

    public Task<ModelTierAssignment> AssignTierAsync(Guid tenantId, ModelTierAssignment assignment, CancellationToken cancellationToken) =>
        MutateAsync(tenantId, state =>
        {
            if (assignment.Tier is not ("cheap" or "mid" or "premium")) throw new InvalidOperationException("Invalid model tier.");
            var existing = state.TierAssignments.FirstOrDefault(x => x.Provider == assignment.Provider && x.ModelId == assignment.ModelId);
            if (existing is not null)
            {
                existing.Tier = assignment.Tier;
                existing.Version++;
                assignment.Version = existing.Version;
            }
            else state.TierAssignments.Add(assignment);
            FindModel(state, assignment.Provider, assignment.ModelId).Tier = assignment.Tier;
            return (true, assignment);
        }, cancellationToken);

    public Task<EmployeeModelBinding> BindEmployeeAsync(Guid tenantId, EmployeeModelBinding binding, CancellationToken cancellationToken) =>
        MutateAsync(tenantId, state =>
        {
            var model = FindModel(state, binding.Provider, binding.ModelId);
            if (model.Version != binding.Version || model.Protocol != binding.Protocol)
                throw new InvalidOperationException("Model version or protocol does not match the catalog.");
            if (binding.Protocol is not ("OpenAI" or "Anthropic" or "Local"))
                throw new InvalidOperationException("Unsupported model protocol.");
            state.Bindings.RemoveAll(x => x.EmployeeId == binding.EmployeeId);
            state.Bindings.Add(binding);
            return (true, binding);
        }, cancellationToken);

    public Task<EmployeeModelBinding> RestoreBindingAsync(Guid tenantId, Guid employeeId, EmployeeModelBinding checkpoint,
        CancellationToken cancellationToken) => MutateAsync(tenantId, state =>
    {
        var current = state.Bindings.SingleOrDefault(x => x.EmployeeId == employeeId)
            ?? throw new KeyNotFoundException("Employee binding not found.");
        if (current.Provider != checkpoint.Provider || current.ModelId != checkpoint.ModelId
            || current.Version != checkpoint.Version || current.ReasoningEffort != checkpoint.ReasoningEffort
            || current.Protocol != checkpoint.Protocol)
            throw new InvalidOperationException("Cross-model or cross-version restore is not allowed.");
        current.Status = "Active";
        return (true, current);
    }, cancellationToken);

    public Task<ModelUnavailableEvent?> ReportUnavailableAsync(Guid tenantId, Guid employeeId, string provider, string modelId,
        int consecutiveFailures, int unavailableMinutes, CancellationToken cancellationToken) => MutateAsync(tenantId, state =>
    {
        if (consecutiveFailures < 2 && unavailableMinutes < 5) return (false, (ModelUnavailableEvent?)null);
        var record = new ModelUnavailableEvent
        {
            EmployeeId = employeeId, Provider = provider, ModelId = modelId,
            ConsecutiveFailures = consecutiveFailures, UnavailableMinutes = unavailableMinutes,
            Escalation = consecutiveFailures >= 2 ? "Leader" : "Controller", DetectedAt = clock.GetUtcNow()
        };
        state.UnavailableEvents.Add(record);
        return (true, record);
    }, cancellationToken);

    public Task<ModelTestResult> TestModelAsync(Guid tenantId, string provider, string modelId, CancellationToken cancellationToken) =>
        MutateAsync(tenantId, state =>
        {
            var model = FindModel(state, provider, modelId);
            var supported = model.Protocol is "OpenAI" or "Anthropic" or "Local";
            return (false, new ModelTestResult(provider, modelId, model.Protocol, supported,
                supported ? "Local contract test passed." : "Unsupported protocol."));
        }, cancellationToken);

    private async Task<T> MutateAsync<T>(Guid tenantId, Func<ModelPoolState, Task<(bool Changed, T Result)>> mutation,
        CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            var key = tenantId.ToString();
            var state = await store.GetAsync(key, cancellationToken) ?? new ModelPoolState();
            var (changed, result) = await mutation(state);
            if (changed) await store.PutAsync(key, state, cancellationToken);
            return result;
        }
        finally { gate.Release(); }
    }

    private static void ApplySnapshot(ModelPoolState state, ModelCatalogSnapshot snapshot)
    {
        if (state.Snapshots.All(existing => existing.Id != snapshot.Snapshot.Id
                || existing.Source != snapshot.Snapshot.Source))
            state.Snapshots.Add(snapshot.Snapshot);
        if (snapshot.Providers is { Count: > 0 })
            state.ProviderCatalog = snapshot.Providers
                .OrderBy(provider => provider.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        var connected = state.Providers
            .Select(connection => string.IsNullOrWhiteSpace(connection.ProviderId)
                ? connection.Provider
                : connection.ProviderId)
            .Where(provider => !string.IsNullOrWhiteSpace(provider))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var importAll = snapshot.Snapshot.Source == LocalModelCatalogSource.SourceName
            || snapshot.Providers is not { Count: > 0 };
        var entries = snapshot.Entries
            .Where(entry => importAll || connected.Contains(entry.ProviderId) || connected.Contains(entry.Provider))
            .ToDictionary(entry => (entry.Provider, entry.ModelId), entry => entry);
        foreach (var existing in state.Catalog.Where(entry => !importAll
                     && entry.Source is not ("manual-catalog" or "manual-price")
                     && !connected.Contains(entry.ProviderId) && !connected.Contains(entry.Provider)))
            entries.TryAdd((existing.Provider, existing.ModelId), existing);
        foreach (var manual in state.Catalog.Where(entry =>
                     entry.Source is "manual-catalog" or "manual-price"))
            entries.TryAdd((manual.Provider, manual.ModelId), manual);
        state.Catalog = entries.Values
            .OrderBy(entry => entry.Provider, StringComparer.Ordinal)
            .ThenBy(entry => entry.ModelId, StringComparer.Ordinal)
            .ToList();
        foreach (var price in state.ManualPrices)
        {
            var entry = state.Catalog.FirstOrDefault(x => x.Provider == price.Provider && x.ModelId == price.ModelId);
            if (entry is null) continue;
            var filled = false;
            if (entry.InputPricePerMillion is null)
            {
                entry.InputPricePerMillion = price.InputPricePerMillion;
                filled = true;
            }
            if (entry.OutputPricePerMillion is null)
            {
                entry.OutputPricePerMillion = price.OutputPricePerMillion;
                filled = true;
            }
            if (string.IsNullOrWhiteSpace(entry.Currency))
            {
                entry.Currency = price.Currency;
                filled = true;
            }
            if (filled)
            {
                entry.PriceState = "Priced";
                entry.Source = "manual-price";
            }
        }
        foreach (var assignment in state.TierAssignments)
        {
            var entry = state.Catalog.FirstOrDefault(x => x.Provider == assignment.Provider && x.ModelId == assignment.ModelId);
            if (entry is not null) entry.Tier = assignment.Tier;
        }
    }

    private async Task<T> MutateAsync<T>(Guid tenantId, Func<ModelPoolState, (bool Changed, T Result)> mutation,
        CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            var key = tenantId.ToString();
            var state = await store.GetAsync(key, cancellationToken) ?? new ModelPoolState();
            var (changed, result) = mutation(state);
            if (changed) await store.PutAsync(key, state, cancellationToken);
            return result;
        }
        finally { gate.Release(); }
    }

    private static ModelCatalogEntry FindModel(ModelPoolState state, string provider, string modelId) =>
        state.Catalog.FirstOrDefault(x => x.Provider == provider && x.ModelId == modelId)
        ?? throw new KeyNotFoundException("Model not found in catalog.");
}
