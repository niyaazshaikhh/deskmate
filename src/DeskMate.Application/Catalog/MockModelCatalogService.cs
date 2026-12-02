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
    private readonly IProviderManifestLoader? _localManifestLoader;
    private readonly IExternalModelPackHost? _externalPackHost;
    private readonly Func<string, bool>? _isProviderInUse;
    private IReadOnlyList<ProviderCatalogEntry> _localProviders;
    private readonly HashSet<string> _updatingProviderIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _conflictingProviderIds = new(StringComparer.OrdinalIgnoreCase);
    private bool _isOfflineCache;
    private bool _simulateOfflineOnRefresh;

    public MockModelCatalogService(
        TimeSpan? simulatedDelay = null,
        IReadOnlyList<ProviderCatalogEntry>? builtInProviders = null,
        IReadOnlyList<ProviderCatalogEntry>? registryProviders = null,
        IProviderManifestLoader? localManifestLoader = null,
        IExternalModelPackHost? externalPackHost = null,
        Func<string, bool>? isProviderInUse = null)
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

        var builtInIds = _builtInProviders.Select(provider => provider.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (builtInIds.Count != _builtInProviders.Count)
        {
            throw new ArgumentException("Built-in provider IDs must be unique.", nameof(builtInProviders));
        }

        var registryIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var provider in _registryProviders)
        {
            if (builtInIds.Contains(provider.Id) || !registryIds.Add(provider.Id))
            {
                _conflictingProviderIds.Add(provider.Id);
            }
        }

        for (var index = 0; index < _registryProviders.Count; index++)
        {
            if (_conflictingProviderIds.Contains(_registryProviders[index].Id))
            {
                _registryProviders[index] = _registryProviders[index] with { InstallState = ProviderInstallState.Available };
            }
        }

        _externalPackHost = externalPackHost ?? localManifestLoader as IExternalModelPackHost;
        _localManifestLoader = localManifestLoader ?? externalPackHost;
        _isProviderInUse = isProviderInUse;
        _localProviders = LoadLocalProviders();
    }

    public IReadOnlyList<ProviderCatalogEntry> InstalledProviders
    {
        get
        {
            lock (_sync)
            {
                return EnumerateInstalledProvidersLocked().ToArray();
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
            return ProviderModelIdentity.Resolve(EnumerateInstalledProvidersLocked(), modelId);
        }
    }

    private IEnumerable<ProviderCatalogEntry> EnumerateInstalledProvidersLocked() =>
        _builtInProviders.Concat(_localProviders).Concat(_registryProviders.Where(provider =>
            provider.IsInstalled || _updatingProviderIds.Contains(provider.Id)));

    private IReadOnlyList<ProviderCatalogEntry> LoadLocalProviders()
    {
        if (_localManifestLoader is null)
        {
            return [];
        }

        return FilterNonConflictingLocalProviders(_localManifestLoader.LoadProviders());
    }

    private IReadOnlyList<ProviderCatalogEntry> FilterNonConflictingLocalProviders(IEnumerable<ProviderCatalogEntry> loaded)
    {
        var accepted = new List<ProviderCatalogEntry>();
        foreach (var provider in loaded)
        {
            var conflicts = _builtInProviders.Any(existing => StringComparer.OrdinalIgnoreCase.Equals(existing.Id, provider.Id)) ||
                            _registryProviders.Any(existing => StringComparer.OrdinalIgnoreCase.Equals(existing.Id, provider.Id));
            if (conflicts)
            {
                _externalPackHost?.UnloadPack(provider.Id);
                continue;
            }

            accepted.Add(provider);
        }

        return accepted.ToArray();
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
            _localProviders = LoadLocalProviders();
        }

        OnCatalogChanged();
    }

    public Task<CatalogInstallResult> InstallProviderAsync(string providerId, CancellationToken cancellationToken = default) =>
        TransitionToInstalledAsync(providerId, ProviderInstallState.Available, cancellationToken);

    public Task<CatalogInstallResult> UpdateProviderAsync(string providerId, CancellationToken cancellationToken = default) =>
        TransitionToInstalledAsync(providerId, ProviderInstallState.UpdateAvailable, cancellationToken);

    private async Task<CatalogInstallResult> TransitionToInstalledAsync(
        string providerId,
        ProviderInstallState requiredState,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return CatalogInstallResult.Unavailable;
        }

        cancellationToken.ThrowIfCancellationRequested();
        ProviderCatalogEntry previous;
        lock (_sync)
        {
            if (_conflictingProviderIds.Contains(providerId))
            {
                return CatalogInstallResult.IdentityConflict;
            }

            var index = FindRegistryIndexLocked(providerId);
            if (index < 0 || _registryProviders[index].InstallState != requiredState)
            {
                return CatalogInstallResult.Unavailable;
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
                return CatalogInstallResult.Unavailable;
            }

            _registryProviders[index] = _registryProviders[index] with
            {
                ManifestVersion = previous.AvailableVersion ?? previous.ManifestVersion,
                AvailableVersion = null,
                InstallState = ProviderInstallState.Installed
            };
        }

        OnCatalogChanged();
        return CatalogInstallResult.MockInstalled;
    }

    public Task<bool> RemoveProviderAsync(string providerId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(providerId) || _isProviderInUse?.Invoke(providerId) == true)
        {
            return Task.FromResult(false);
        }

        lock (_sync)
        {
            var index = FindRegistryIndexLocked(providerId);
            if (index >= 0 && _registryProviders[index].IsInstalled)
            {
                _registryProviders[index] = _registryProviders[index] with
                {
                    AvailableVersion = null,
                    InstallState = ProviderInstallState.Available
                };
            }
            else if (_externalPackHost is not null &&
                     _localProviders.Any(p =>
                         StringComparer.OrdinalIgnoreCase.Equals(p.Id, providerId) &&
                         p.Origin == ProviderOrigin.External) &&
                     _externalPackHost.RemoveInstalledPack(providerId))
            {
                _localProviders = FilterNonConflictingLocalProviders(
                    _externalPackHost.LoadedPacks.Select(pack => pack.CatalogEntry));
            }
            else
            {
                return Task.FromResult(false);
            }
        }

        OnCatalogChanged();
        return Task.FromResult(true);
    }

    private int FindRegistryIndexLocked(string providerId)
    {
        for (var i = 0; i < _registryProviders.Count; i++)
        {
            if (StringComparer.OrdinalIgnoreCase.Equals(_registryProviders[i].Id, providerId))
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
