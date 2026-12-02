using DeskMate.Domain;

namespace DeskMate.Application.Catalog;

/// <summary>
/// Deterministic in-memory mock implementation of <see cref="IModelCatalogService"/> with zero network calls.
/// </summary>
public sealed class MockModelCatalogService : IModelCatalogService
{
    public static readonly TimeSpan DefaultSimulatedDelay = TimeSpan.FromMilliseconds(240);

    private readonly object _sync = new();
    private readonly TimeSpan _simulatedDelay;
    private readonly List<ProviderCatalogEntry> _builtInProviders;
    private readonly List<ProviderCatalogEntry> _registryProviders;
    private readonly HashSet<string> _updatingProviderIds = new(StringComparer.Ordinal);
    private bool _isOfflineCache;
    private bool _simulateOfflineOnRefresh;

    public MockModelCatalogService(
        TimeSpan? simulatedDelay = null,
        IReadOnlyList<ProviderCatalogEntry>? builtInProviders = null,
        IReadOnlyList<ProviderCatalogEntry>? registryProviders = null)
    {
        _simulatedDelay = simulatedDelay is { } delay && delay > TimeSpan.Zero
            ? delay
            : (simulatedDelay == TimeSpan.Zero ? TimeSpan.Zero : DefaultSimulatedDelay);

        _builtInProviders = (builtInProviders ?? MockModelCatalog.Providers)
            .Select(provider => provider with
            {
                Origin = ProviderOrigin.BuiltIn,
                InstallState = ProviderInstallState.BuiltIn
            })
            .ToList();

        _registryProviders = (registryProviders ?? MockModelCatalog.RegistryProviders)
            .Select(provider => provider with
            {
                Origin = ProviderOrigin.Registry
            })
            .ToList();
    }

    public IReadOnlyList<ProviderCatalogEntry> InstalledProviders
    {
        get
        {
            lock (_sync)
            {
                return _builtInProviders
                    .Concat(_registryProviders.Where(provider => provider.IsInstalled || _updatingProviderIds.Contains(provider.Id)))
                    .ToArray();
            }
        }
    }

    public IReadOnlyList<ProviderCatalogEntry> RemoteCatalogProviders
    {
        get
        {
            lock (_sync)
            {
                return _registryProviders.ToArray();
            }
        }
    }

    public bool IsOfflineCache
    {
        get
        {
            lock (_sync)
            {
                return _isOfflineCache;
            }
        }
    }

    public event EventHandler? CatalogChanged;

    public ModelCatalogEntry? FindInstalledModel(string modelId)
    {
        if (string.IsNullOrWhiteSpace(modelId))
        {
            return null;
        }

        lock (_sync)
        {
            foreach (var provider in _builtInProviders)
            {
                var found = provider.Models.FirstOrDefault(model => StringComparer.Ordinal.Equals(model.Id, modelId));
                if (found is not null)
                {
                    return found;
                }
            }

            foreach (var provider in _registryProviders)
            {
                if (!provider.IsInstalled && !_updatingProviderIds.Contains(provider.Id))
                {
                    continue;
                }

                var found = provider.Models.FirstOrDefault(model => StringComparer.Ordinal.Equals(model.Id, modelId));
                if (found is not null)
                {
                    return found;
                }
            }

            return null;
        }
    }

    public void SetOfflineCacheMode(bool isOffline)
    {
        var changed = false;
        lock (_sync)
        {
            _simulateOfflineOnRefresh = isOffline;
            if (_isOfflineCache != isOffline)
            {
                _isOfflineCache = isOffline;
                changed = true;
            }
        }

        if (changed)
        {
            OnCatalogChanged();
        }
    }

    public bool SimulateUpdateAvailable(string providerId, string nextVersion = "2.0.0")
    {
        if (string.IsNullOrWhiteSpace(providerId) || string.IsNullOrWhiteSpace(nextVersion))
        {
            return false;
        }

        lock (_sync)
        {
            var index = FindRegistryIndexLocked(providerId);
            if (index < 0 || _registryProviders[index].InstallState != ProviderInstallState.Installed)
            {
                return false;
            }

            _registryProviders[index] = _registryProviders[index] with
            {
                AvailableVersion = nextVersion.Trim(),
                InstallState = ProviderInstallState.UpdateAvailable
            };
        }

        OnCatalogChanged();
        return true;
    }

    public async Task RefreshCatalogAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_simulatedDelay > TimeSpan.Zero)
        {
            await Task.Delay(_simulatedDelay, cancellationToken).ConfigureAwait(false);
        }

        cancellationToken.ThrowIfCancellationRequested();
        lock (_sync)
        {
            _isOfflineCache = _simulateOfflineOnRefresh;
        }

        OnCatalogChanged();
    }

    public Task<bool> InstallProviderAsync(string providerId, CancellationToken cancellationToken = default) =>
        TransitionToInstalledAsync(providerId, ProviderInstallState.Available, cancellationToken);

    public Task<bool> UpdateProviderAsync(string providerId, CancellationToken cancellationToken = default) =>
        TransitionToInstalledAsync(providerId, ProviderInstallState.UpdateAvailable, cancellationToken);

    private async Task<bool> TransitionToInstalledAsync(
        string providerId,
        ProviderInstallState requiredState,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return false;
        }

        cancellationToken.ThrowIfCancellationRequested();
        ProviderCatalogEntry previous;
        lock (_sync)
        {
            var index = FindRegistryIndexLocked(providerId);
            if (index < 0 || _registryProviders[index].InstallState != requiredState)
            {
                return false;
            }

            previous = _registryProviders[index];
            _registryProviders[index] = previous with { InstallState = ProviderInstallState.Downloading };
            if (requiredState == ProviderInstallState.UpdateAvailable)
            {
                _updatingProviderIds.Add(providerId);
            }
        }

        OnCatalogChanged();

        try
        {
            if (_simulatedDelay > TimeSpan.Zero)
            {
                await Task.Delay(_simulatedDelay, cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException)
        {
            RestoreIfStillDownloading(providerId, previous);
            throw;
        }

        lock (_sync)
        {
            _updatingProviderIds.Remove(providerId);
            var index = FindRegistryIndexLocked(providerId);
            if (index < 0 || _registryProviders[index].InstallState != ProviderInstallState.Downloading)
            {
                return false;
            }

            _registryProviders[index] = _registryProviders[index] with
            {
                ManifestVersion = previous.AvailableVersion ?? previous.ManifestVersion,
                AvailableVersion = null,
                InstallState = ProviderInstallState.Installed
            };
        }

        OnCatalogChanged();
        return true;
    }

    public Task<bool> RemoveProviderAsync(string providerId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return Task.FromResult(false);
        }

        lock (_sync)
        {
            var index = FindRegistryIndexLocked(providerId);
            if (index < 0 || !_registryProviders[index].IsInstalled)
            {
                return Task.FromResult(false);
            }

            _registryProviders[index] = _registryProviders[index] with
            {
                AvailableVersion = null,
                InstallState = ProviderInstallState.Available
            };
        }

        OnCatalogChanged();
        return Task.FromResult(true);
    }

    private int FindRegistryIndexLocked(string providerId)
    {
        for (var i = 0; i < _registryProviders.Count; i++)
        {
            if (StringComparer.Ordinal.Equals(_registryProviders[i].Id, providerId))
            {
                return i;
            }
        }

        return -1;
    }

    private void RestoreIfStillDownloading(string providerId, ProviderCatalogEntry previous)
    {
        var restored = false;
        lock (_sync)
        {
            _updatingProviderIds.Remove(providerId);
            var index = FindRegistryIndexLocked(providerId);
            if (index >= 0 && _registryProviders[index].InstallState == ProviderInstallState.Downloading)
            {
                _registryProviders[index] = previous;
                restored = true;
            }
        }

        if (restored)
        {
            OnCatalogChanged();
        }
    }

    private void OnCatalogChanged() => CatalogChanged?.Invoke(this, EventArgs.Empty);
}
