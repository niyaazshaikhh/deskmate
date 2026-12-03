using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DeskMate.Application.Network;
using DeskMate.Application.Storage;
using DeskMate.Domain;
using DeskMate.Domain.Updates;

namespace DeskMate.Application.Catalog;

/// <summary>
/// Live <see cref="IModelCatalogService"/> backing DeskMate's modular remote model pack registry.
/// Fails closed when unconfigured (placeholder URLs), caches validated registry metadata atomically,
/// verifies all downloaded manifests and Tier 2 assemblies before staging/swapping, and hot-loads packs
/// into <see cref="IExternalModelPackHost"/> without holding disk file locks.
/// </summary>
public sealed class RemoteModelCatalogService : IModelCatalogService
{
    public static readonly TimeSpan DefaultRefreshInterval = TimeSpan.FromHours(24);
    private static readonly TimeSpan MaxRefreshJitter = TimeSpan.FromMinutes(30);
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private readonly object _sync = new();
    private readonly IExternalModelPackHost _externalPackHost;
    private readonly IAdapterPackVerifier _adapterPackVerifier;
    private readonly ProviderManifestValidator _manifestValidator;
    private readonly VerifiedHttpDownloader _downloader;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _refreshInterval;
    private readonly TimeSpan _deterministicJitter;
    private readonly Uri? _registryIndexUrl;
    private readonly Uri? _trustedOrigin;
    private readonly string _registryCacheFilePath;
    private readonly string _userProvidersDirectory;
    private readonly Func<string, bool>? _isProviderInUse;
    private readonly IReadOnlyList<ProviderCatalogEntry> _builtInProviders;
    private readonly Version _currentAppVersion;

    private IReadOnlyList<ProviderCatalogEntry> _localProviders = [];
    private List<RemoteRegistryEntryState> _registryEntries = [];
    private string? _cachedETag;
    private byte[]? _cachedRawIndexBytes;
    private DateTimeOffset? _lastCheckedUtc;
    private bool _isOfflineCache;
    private string? _registryStatusMessage;

    public RemoteModelCatalogService(
        IExternalModelPackHost externalPackHost,
        IAdapterPackVerifier adapterPackVerifier,
        ProviderManifestValidator manifestValidator,
        VerifiedHttpDownloader downloader,
        Uri? registryIndexUrl = null,
        string? registryCacheFilePath = null,
        string? userProvidersDirectory = null,
        Func<string, bool>? isProviderInUse = null,
        IReadOnlyList<ProviderCatalogEntry>? builtInProviders = null,
        string? currentAppVersion = null,
        TimeProvider? timeProvider = null,
        string? jitterSeed = null,
        TimeSpan? refreshInterval = null)
    {
        _externalPackHost = externalPackHost ?? throw new ArgumentNullException(nameof(externalPackHost));
        _adapterPackVerifier = adapterPackVerifier ?? throw new ArgumentNullException(nameof(adapterPackVerifier));
        _manifestValidator = manifestValidator ?? throw new ArgumentNullException(nameof(manifestValidator));
        _downloader = downloader ?? throw new ArgumentNullException(nameof(downloader));
        _timeProvider = timeProvider ?? TimeProvider.System;
        _refreshInterval = refreshInterval is { } interval && interval > TimeSpan.Zero ? interval : DefaultRefreshInterval;
        _registryCacheFilePath = string.IsNullOrWhiteSpace(registryCacheFilePath)
            ? GetDefaultRegistryCachePath()
            : Path.GetFullPath(registryCacheFilePath);
        _userProvidersDirectory = string.IsNullOrWhiteSpace(userProvidersDirectory)
            ? ExternalModelPackLoader.GetDefaultUserProvidersDirectory()
            : Path.GetFullPath(userProvidersDirectory);
        _deterministicJitter = ComputeDeterministicJitter(
            string.IsNullOrWhiteSpace(jitterSeed) ? $"{Environment.MachineName}|{_registryCacheFilePath}" : jitterSeed);
        _isProviderInUse = isProviderInUse;

        _builtInProviders = (builtInProviders ?? GetDefaultBuiltInProviders())
            .Select(provider => provider with
            {
                Origin = ProviderOrigin.BuiltIn,
                InstallState = ProviderInstallState.BuiltIn
            })
            .ToArray();

        if (!string.IsNullOrWhiteSpace(currentAppVersion) &&
            ProviderManifestValidator.TryParseSemVer(currentAppVersion, out var parsedAppVer))
        {
            _currentAppVersion = parsedAppVer;
        }
        else
        {
            var asmVer = typeof(RemoteModelCatalogService).Assembly.GetName().Version;
            _currentAppVersion = asmVer is null
                ? new Version(0, 1, 0)
                : new Version(asmVer.Major, asmVer.Minor, Math.Max(0, asmVer.Build));
        }

        if (VerifiedHttpDownloader.IsTrustedHttpsUrl(registryIndexUrl))
        {
            _registryIndexUrl = registryIndexUrl;
            _trustedOrigin = new Uri(registryIndexUrl!.GetLeftPart(UriPartial.Authority), UriKind.Absolute);
        }

        _localProviders = FilterNonConflictingLocalProviders(_externalPackHost.DiscoverAndLoadAll());
        TryLoadCachedIndexLocked();

        if (!IsRegistryConfigured)
        {
            _isOfflineCache = true;
            _registryStatusMessage = "Remote registry not configured — showing local packs.";
        }
    }

    public static string GetDefaultRegistryCachePath() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DeskMate",
            "registry-cache.json");

    public static IReadOnlyList<ProviderCatalogEntry> GetDefaultBuiltInProviders() =>
#if DEBUG
        MockModelCatalog.Providers;
#else
        Array.Empty<ProviderCatalogEntry>();
#endif

    public bool IsRegistryConfigured => _registryIndexUrl is not null && _trustedOrigin is not null;
    public TimeSpan RefreshInterval => _refreshInterval;
    public TimeSpan DeterministicRefreshJitter => _deterministicJitter;

    public DateTimeOffset? LastCheckedUtc
    {
        get
        {
            lock (_sync)
            {
                return _lastCheckedUtc;
            }
        }
    }

    public bool IsAutoRefreshDue
    {
        get
        {
            if (!IsRegistryConfigured)
            {
                return false;
            }

            lock (_sync)
            {
                return _lastCheckedUtc is not { } lastChecked ||
                       (_timeProvider.GetUtcNow() - lastChecked) >= (_refreshInterval + _deterministicJitter);
            }
        }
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
                return _registryEntries.Select(item => item.CatalogEntry).ToArray();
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

    public string? RegistryStatusMessage
    {
        get
        {
            lock (_sync)
            {
                return _registryStatusMessage;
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

    public Task RefreshLocalPacksAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var refreshedLocal = FilterNonConflictingLocalProviders(_externalPackHost.DiscoverAndLoadAll());
        lock (_sync)
        {
            _localProviders = refreshedLocal;
            RecomputeRegistryInstallStatesLocked();
        }

        OnCatalogChanged();
        return Task.CompletedTask;
    }

    public Task RefreshIfDueAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return IsAutoRefreshDue
            ? RefreshCatalogAsync(cancellationToken)
            : RefreshLocalPacksAsync(cancellationToken);
    }

    public async Task RefreshCatalogAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var refreshedLocal = FilterNonConflictingLocalProviders(_externalPackHost.DiscoverAndLoadAll());
        lock (_sync)
        {
            _localProviders = refreshedLocal;
            RecomputeRegistryInstallStatesLocked();
        }

        if (!IsRegistryConfigured)
        {
            lock (_sync)
            {
                if (_registryEntries.Count == 0)
                {
                    TryLoadCachedIndexLocked();
                }

                _isOfflineCache = true;
                _registryStatusMessage = "Remote registry not configured — showing local packs.";
            }

            OnCatalogChanged();
            return;
        }

        string? etag;
        lock (_sync)
        {
            etag = _cachedETag;
        }

        var download = await _downloader.DownloadJsonAsync(
            _registryIndexUrl!,
            _trustedOrigin!,
            VerifiedHttpDownloader.MaxRegistryOrUpdateJsonBytes,
            cancellationToken,
            etag).ConfigureAwait(false);

        if (download.Succeeded && download.NotModified)
        {
            var checkedAt = _timeProvider.GetUtcNow();
            byte[]? rawToSave;
            string? currentETag;
            lock (_sync)
            {
                _lastCheckedUtc = checkedAt;
                _isOfflineCache = false;
                _registryStatusMessage = null;
                rawToSave = _cachedRawIndexBytes;
                currentETag = download.ETag ?? _cachedETag;
                _cachedETag = currentETag;
                RecomputeRegistryInstallStatesLocked();
            }

            if (rawToSave is not null)
            {
                TrySaveCachedIndex(rawToSave, currentETag, checkedAt);
            }

            OnCatalogChanged();
            return;
        }

        if (download.Succeeded && download.Bytes is not null)
        {
            var parsed = RemoteRegistryIndexParser.ParseAndValidate(download.Bytes, _trustedOrigin);
            if (parsed.IsValid && parsed.Index is not null)
            {
                var checkedAt = _timeProvider.GetUtcNow();
                TrySaveCachedIndex(download.Bytes, download.ETag, checkedAt);
                lock (_sync)
                {
                    _cachedETag = download.ETag;
                    _cachedRawIndexBytes = download.Bytes;
                    _lastCheckedUtc = checkedAt;
                    _isOfflineCache = false;
                    _registryStatusMessage = null;
                    ApplyParsedIndexLocked(parsed.Index);
                }

                OnCatalogChanged();
                return;
            }

            lock (_sync)
            {
                _isOfflineCache = true;
                _registryStatusMessage = "Remote registry response was invalid — showing cached packs.";
                RecomputeRegistryInstallStatesLocked();
            }

            OnCatalogChanged();
            return;
        }

        lock (_sync)
        {
            if (_registryEntries.Count == 0)
            {
                TryLoadCachedIndexLocked();
            }

            _isOfflineCache = true;
            _registryStatusMessage = "Offline — showing cached providers";
            RecomputeRegistryInstallStatesLocked();
        }

        OnCatalogChanged();
    }

    public Task<CatalogInstallResult> InstallProviderAsync(string providerId, CancellationToken cancellationToken = default) =>
        InstallOrUpdateProviderAsync(providerId, isUpdate: false, cancellationToken);

    public Task<CatalogInstallResult> UpdateProviderAsync(string providerId, CancellationToken cancellationToken = default) =>
        InstallOrUpdateProviderAsync(providerId, isUpdate: true, cancellationToken);

    private async Task<CatalogInstallResult> InstallOrUpdateProviderAsync(
        string providerId,
        bool isUpdate,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return CatalogInstallResult.Unavailable;
        }

        var normalizedId = providerId.Trim();
        if (_isProviderInUse?.Invoke(normalizedId) == true)
        {
            return CatalogInstallResult.ActiveSessionInProgress();
        }

        if (!IsRegistryConfigured)
        {
            return CatalogInstallResult.Failed(
                CatalogInstallStatus.Unavailable,
                "Remote registry is not configured.");
        }

        RemoteRegistryProviderEntry entry;
        ProviderInstallState previousState;
        lock (_sync)
        {
            if (_builtInProviders.Any(p => StringComparer.OrdinalIgnoreCase.Equals(p.Id, normalizedId)))
            {
                return CatalogInstallResult.IdentityConflict;
            }

            var index = FindRegistryEntryIndexLocked(normalizedId);
            if (index < 0)
            {
                return CatalogInstallResult.Unavailable;
            }

            var current = _registryEntries[index];
            previousState = current.CatalogEntry.InstallState;
            if (isUpdate
                ? previousState != ProviderInstallState.UpdateAvailable
                : previousState != ProviderInstallState.Available)
            {
                return CatalogInstallResult.Unavailable;
            }

            entry = current.Metadata;
            if (ProviderManifestValidator.TryParseSemVer(entry.MinAppVersion, out var minVer) &&
                minVer > _currentAppVersion)
            {
                return CatalogInstallResult.Failed(
                    CatalogInstallStatus.Unavailable,
                    $"Provider requires DeskMate {entry.MinAppVersion} or newer.");
            }

            _registryEntries[index] = current with
            {
                CatalogEntry = current.CatalogEntry with { InstallState = ProviderInstallState.Downloading }
            };
        }

        OnCatalogChanged();

        string? stagingDir = null;
        string? backupDir = null;
        try
        {
            // 1. Download & SHA-256 verify manifest.json.
            var manifestDownload = await _downloader.DownloadVerifiedBytesAsync(
                entry.ManifestUrl,
                _trustedOrigin!,
                entry.ManifestSha256,
                VerifiedHttpDownloader.MaxManifestBytes,
                cancellationToken).ConfigureAwait(false);

            if (!manifestDownload.Succeeded || manifestDownload.Bytes is null || manifestDownload.Artifact is null)
            {
                RestoreState(normalizedId, previousState);
                return MapDownloadFailure(manifestDownload.Error, manifestDownload.ErrorMessage);
            }

            // 2. Parse & validate manifest schema and endpoints.
            var manifestSpan = manifestDownload.Bytes.AsSpan();
            if (manifestSpan.StartsWith(Encoding.UTF8.Preamble))
            {
                manifestSpan = manifestSpan[Encoding.UTF8.Preamble.Length..];
            }

            string manifestText;
            try
            {
                manifestText = StrictUtf8.GetString(manifestSpan);
            }
            catch (DecoderFallbackException)
            {
                RestoreState(normalizedId, previousState);
                return CatalogInstallResult.VerificationFailed;
            }

            var validation = _manifestValidator.ParseAndValidate(manifestText);
            if (!validation.IsValid || validation.Manifest is null ||
                !StringComparer.OrdinalIgnoreCase.Equals(validation.Manifest.Id, entry.ProviderId) ||
                !StringComparer.Ordinal.Equals(validation.Manifest.ManifestVersion, entry.Version))
            {
                RestoreState(normalizedId, previousState);
                return CatalogInstallResult.Failed(
                    CatalogInstallStatus.VerificationFailed,
                    "Verification failed — manifest did not match registry identity or schema.");
            }

            // 3. If Tier 2 adapterPack is declared, download & cryptographically verify the .dll bytes.
            byte[]? assemblyBytes = null;
            var verifiedArtifact = manifestDownload.Artifact;
            if (validation.Manifest.AdapterPack is { } packDescriptor)
            {
                if (entry.AdapterPackUrl is null ||
                    entry.AdapterPackSha256 is null ||
                    !Equals(packDescriptor.Sha256, entry.AdapterPackSha256))
                {
                    RestoreState(normalizedId, previousState);
                    return CatalogInstallResult.VerificationFailed;
                }

                if (!string.IsNullOrWhiteSpace(entry.AdapterPackSignature) &&
                    !string.IsNullOrWhiteSpace(packDescriptor.Signature) &&
                    !StringComparer.Ordinal.Equals(entry.AdapterPackSignature, packDescriptor.Signature))
                {
                    RestoreState(normalizedId, previousState);
                    return CatalogInstallResult.VerificationFailed;
                }

                var effectiveDescriptor = string.IsNullOrWhiteSpace(packDescriptor.Signature) &&
                                          !string.IsNullOrWhiteSpace(entry.AdapterPackSignature)
                    ? packDescriptor with { Signature = entry.AdapterPackSignature }
                    : packDescriptor;

                var dllDownload = await _downloader.DownloadVerifiedBytesAsync(
                    entry.AdapterPackUrl,
                    _trustedOrigin!,
                    effectiveDescriptor.Sha256,
                    VerifiedHttpDownloader.MaxAdapterAssemblyBytes,
                    cancellationToken).ConfigureAwait(false);

                if (!dllDownload.Succeeded || dllDownload.Bytes is null || dllDownload.Artifact is null)
                {
                    RestoreState(normalizedId, previousState);
                    return MapDownloadFailure(dllDownload.Error, dllDownload.ErrorMessage);
                }

                var sigVerification = _adapterPackVerifier.Verify(
                    effectiveDescriptor,
                    dllDownload.Bytes,
                    isLocalDevPack: false);
                if (!sigVerification.Succeeded)
                {
                    RestoreState(normalizedId, previousState);
                    return CatalogInstallResult.Failed(
                        CatalogInstallStatus.VerificationFailed,
                        sigVerification.FailureReason ?? "Adapter pack signature verification failed.");
                }

                assemblyBytes = dllDownload.Bytes;
                verifiedArtifact = dllDownload.Artifact;
            }

            // 4. Re-check active session before mutating disk or load contexts.
            if (_isProviderInUse?.Invoke(normalizedId) == true)
            {
                RestoreState(normalizedId, previousState);
                return CatalogInstallResult.ActiveSessionInProgress();
            }

            // 5. Stage verified bytes into unique temp directory under %LocalAppData%\DeskMate\providers\.
            LocalStoragePaths.EnsureRegularDirectories(_userProvidersDirectory);
            Directory.CreateDirectory(_userProvidersDirectory);
            LocalStoragePaths.EnsureRegularDirectories(_userProvidersDirectory);

            stagingDir = Path.Combine(_userProvidersDirectory, ".staging-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stagingDir);
            LocalStoragePaths.EnsureRegularDirectories(stagingDir);

            var stagedManifestPath = Path.Combine(stagingDir, "manifest.json");
            LocalStoragePaths.EnsureRegularFileIfPresent(stagedManifestPath);
            await File.WriteAllBytesAsync(stagedManifestPath, manifestDownload.Bytes, cancellationToken).ConfigureAwait(false);

            if (assemblyBytes is not null && validation.Manifest.AdapterPack is { } pack)
            {
                var stagedDllPath = Path.Combine(stagingDir, pack.AssemblyFile);
                LocalStoragePaths.EnsureRegularFileIfPresent(stagedDllPath);
                await File.WriteAllBytesAsync(stagedDllPath, assemblyBytes, cancellationToken).ConfigureAwait(false);
            }

            // 6. Unload old pack (if updating), swap atomically, and hot-load into collectible ALC.
            var targetDir = Path.Combine(_userProvidersDirectory, entry.ProviderId);
            LocalStoragePaths.EnsureRegularDirectories(targetDir);

            if (_isProviderInUse?.Invoke(normalizedId) == true)
            {
                RestoreState(normalizedId, previousState);
                return CatalogInstallResult.ActiveSessionInProgress();
            }

            _externalPackHost.UnloadPack(entry.ProviderId);

            if (Directory.Exists(targetDir))
            {
                backupDir = Path.Combine(_userProvidersDirectory, ".backup-" + Guid.NewGuid().ToString("N"));
                Directory.Move(targetDir, backupDir);
            }

            Directory.Move(stagingDir, targetDir);
            stagingDir = null;

            if (!_externalPackHost.LoadPack(
                    targetDir,
                    isUserInstalled: true,
                    isLocalDevPack: false,
                    out _,
                    out var loadFailure))
            {
                // Roll back cleanly if hot-load rejected the pack.
                TryDeleteDirectoryIfRegular(targetDir);
                if (backupDir is not null && Directory.Exists(backupDir))
                {
                    Directory.Move(backupDir, targetDir);
                    backupDir = null;
                    _externalPackHost.LoadPack(targetDir, isUserInstalled: true, isLocalDevPack: false, out _, out _);
                }

                RestoreState(normalizedId, previousState);
                return CatalogInstallResult.Failed(
                    CatalogInstallStatus.VerificationFailed,
                    loadFailure ?? "External model pack failed validation.");
            }

            if (backupDir is not null)
            {
                TryDeleteDirectoryIfRegular(backupDir);
                backupDir = null;
            }

            lock (_sync)
            {
                _localProviders = FilterNonConflictingLocalProviders(
                    _externalPackHost.LoadedPacks.Select(p => p.CatalogEntry));
                RecomputeRegistryInstallStatesLocked();
            }

            OnCatalogChanged();
            return CatalogInstallResult.FromVerifiedArtifact(verifiedArtifact);
        }
        catch (OperationCanceledException)
        {
            RestoreState(normalizedId, previousState);
            throw;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            RestoreState(normalizedId, previousState);
            return CatalogInstallResult.Failed(
                CatalogInstallStatus.Unavailable,
                "Could not write provider pack to local storage.");
        }
        finally
        {
            if (stagingDir is not null)
            {
                TryDeleteDirectoryIfRegular(stagingDir);
            }

            if (backupDir is not null && Directory.Exists(backupDir))
            {
                TryDeleteDirectoryIfRegular(backupDir);
            }
        }
    }

    public Task<bool> RemoveProviderAsync(string providerId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(providerId) || _isProviderInUse?.Invoke(providerId) == true)
        {
            return Task.FromResult(false);
        }

        var normalizedId = providerId.Trim();
        lock (_sync)
        {
            var isRemovableExternal = _localProviders.Any(p =>
                StringComparer.OrdinalIgnoreCase.Equals(p.Id, normalizedId) &&
                p.Origin == ProviderOrigin.External);
            if (!isRemovableExternal || !_externalPackHost.RemoveInstalledPack(normalizedId))
            {
                return Task.FromResult(false);
            }

            _localProviders = FilterNonConflictingLocalProviders(
                _externalPackHost.LoadedPacks.Select(pack => pack.CatalogEntry));
            RecomputeRegistryInstallStatesLocked();
        }

        OnCatalogChanged();
        return Task.FromResult(true);
    }

    private IEnumerable<ProviderCatalogEntry> EnumerateInstalledProvidersLocked() =>
        _builtInProviders.Concat(_localProviders);

    private IReadOnlyList<ProviderCatalogEntry> FilterNonConflictingLocalProviders(IEnumerable<ProviderCatalogEntry> loaded)
    {
        var accepted = new List<ProviderCatalogEntry>();
        foreach (var provider in loaded)
        {
            if (_builtInProviders.Any(existing => StringComparer.OrdinalIgnoreCase.Equals(existing.Id, provider.Id)))
            {
                _externalPackHost.UnloadPack(provider.Id);
                continue;
            }

            accepted.Add(provider);
        }

        return accepted.ToArray();
    }

    private void ApplyParsedIndexLocked(RemoteRegistryIndex index)
    {
        _registryEntries = index.Providers
            .Select(entry => new RemoteRegistryEntryState(
                entry,
                BuildRegistryCatalogEntryLocked(entry)))
            .ToList();
    }

    private void RecomputeRegistryInstallStatesLocked()
    {
        for (var i = 0; i < _registryEntries.Count; i++)
        {
            var item = _registryEntries[i];
            if (item.CatalogEntry.InstallState == ProviderInstallState.Downloading)
            {
                continue;
            }

            _registryEntries[i] = item with
            {
                CatalogEntry = BuildRegistryCatalogEntryLocked(item.Metadata)
            };
        }
    }

    private ProviderCatalogEntry BuildRegistryCatalogEntryLocked(RemoteRegistryProviderEntry entry)
    {
        var installed = _localProviders.FirstOrDefault(p =>
            StringComparer.OrdinalIgnoreCase.Equals(p.Id, entry.ProviderId));
        if (installed is null)
        {
            return entry.ToCatalogEntry(ProviderInstallState.Available);
        }

        var hasUpdate = ProviderManifestValidator.TryParseSemVer(entry.Version, out var remoteVer) &&
                        ProviderManifestValidator.TryParseSemVer(installed.ManifestVersion, out var localVer) &&
                        remoteVer > localVer;

        return entry.ToCatalogEntry(
            hasUpdate ? ProviderInstallState.UpdateAvailable : ProviderInstallState.Installed,
            installed.ManifestVersion);
    }

    private int FindRegistryEntryIndexLocked(string providerId)
    {
        for (var i = 0; i < _registryEntries.Count; i++)
        {
            if (StringComparer.OrdinalIgnoreCase.Equals(_registryEntries[i].Metadata.ProviderId, providerId))
            {
                return i;
            }
        }

        return -1;
    }

    private void RestoreState(string providerId, ProviderInstallState previousState)
    {
        var changed = false;
        lock (_sync)
        {
            var index = FindRegistryEntryIndexLocked(providerId);
            if (index >= 0 && _registryEntries[index].CatalogEntry.InstallState == ProviderInstallState.Downloading)
            {
                var item = _registryEntries[index];
                _registryEntries[index] = item with
                {
                    CatalogEntry = item.CatalogEntry with { InstallState = previousState }
                };
                changed = true;
            }
        }

        if (changed)
        {
            OnCatalogChanged();
        }
    }

    private void TryLoadCachedIndexLocked()
    {
        try
        {
            var directory = Path.GetDirectoryName(_registryCacheFilePath);
            if (string.IsNullOrWhiteSpace(directory) || !File.Exists(_registryCacheFilePath))
            {
                return;
            }

            LocalStoragePaths.EnsureRegularDirectories(directory);
            LocalStoragePaths.EnsureRegularFileIfPresent(_registryCacheFilePath);
            using var stream = File.OpenRead(_registryCacheFilePath);
            LocalStoragePaths.EnsureRegularFileIfPresent(_registryCacheFilePath);
            if (stream.Length is <= 0 or > RemoteRegistryIndexParser.MaxIndexBytes)
            {
                return;
            }

            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            if (stream.ReadByte() != -1)
            {
                return;
            }

            var span = bytes.AsSpan();
            if (span.StartsWith(Encoding.UTF8.Preamble))
            {
                span = span[Encoding.UTF8.Preamble.Length..];
            }

            var jsonText = StrictUtf8.GetString(span);
            var parsed = RemoteRegistryIndexParser.ParseAndValidate(jsonText, _trustedOrigin);
            if (!parsed.IsValid || parsed.Index is null)
            {
                return;
            }

            using var doc = JsonDocument.Parse(jsonText, new JsonDocumentOptions { MaxDepth = 16 });
            if (doc.RootElement.TryGetProperty("cachedETag", out var etagProp) &&
                etagProp.ValueKind == JsonValueKind.String)
            {
                _cachedETag = etagProp.GetString();
            }

            if (doc.RootElement.TryGetProperty("lastCheckedUtc", out var checkedProp) &&
                checkedProp.ValueKind == JsonValueKind.String &&
                DateTimeOffset.TryParse(
                    checkedProp.GetString(),
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out var parsedLastChecked))
            {
                _lastCheckedUtc = parsedLastChecked;
            }

            _cachedRawIndexBytes = bytes;
            ApplyParsedIndexLocked(parsed.Index);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or DecoderFallbackException or JsonException)
        {
            // Corrupted or unreadable cache must never block startup.
        }
    }

    private void TrySaveCachedIndex(byte[] rawIndexBytes, string? etag, DateTimeOffset checkedAtUtc)
    {
        try
        {
            var directory = Path.GetDirectoryName(_registryCacheFilePath);
            if (string.IsNullOrWhiteSpace(directory))
            {
                return;
            }

            LocalStoragePaths.EnsureRegularDirectories(directory);
            Directory.CreateDirectory(directory);
            LocalStoragePaths.EnsureRegularDirectories(directory);
            LocalStoragePaths.EnsureRegularFileIfPresent(_registryCacheFilePath);

            var payloadToWrite = rawIndexBytes;
            var span = rawIndexBytes.AsSpan();
            if (span.StartsWith(Encoding.UTF8.Preamble))
            {
                span = span[Encoding.UTF8.Preamble.Length..];
            }

            if (JsonNode.Parse(StrictUtf8.GetString(span)) is JsonObject obj)
            {
                if (!string.IsNullOrWhiteSpace(etag))
                {
                    obj["cachedETag"] = etag;
                }

                obj["lastCheckedUtc"] = checkedAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
                payloadToWrite = StrictUtf8.GetBytes(obj.ToJsonString());
            }

            if (payloadToWrite.Length > RemoteRegistryIndexParser.MaxIndexBytes)
            {
                payloadToWrite = rawIndexBytes;
            }

            var tempPath = Path.Combine(directory, $"registry-cache.{Guid.NewGuid():N}.tmp");
            LocalStoragePaths.EnsureRegularFileIfPresent(tempPath);
            File.WriteAllBytes(tempPath, payloadToWrite);
            LocalStoragePaths.EnsureRegularFileIfPresent(_registryCacheFilePath);
            File.Move(tempPath, _registryCacheFilePath, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            // Cache write failures are non-fatal.
        }
    }

    private static TimeSpan ComputeDeterministicJitter(string seed)
    {
        var digest = SHA256.HashData(StrictUtf8.GetBytes(seed));
        var bucket = BitConverter.ToUInt32(digest, 0);
        var maxSeconds = (long)MaxRefreshJitter.TotalSeconds;
        return TimeSpan.FromSeconds(bucket % (uint)(maxSeconds + 1));
    }

    private static CatalogInstallResult MapDownloadFailure(VerifiedDownloadError error, string? message) =>
        error switch
        {
            VerifiedDownloadError.Sha256Mismatch or VerifiedDownloadError.CrossOriginOrRedirect or VerifiedDownloadError.UntrustedUrl =>
                CatalogInstallResult.Failed(
                    CatalogInstallStatus.VerificationFailed,
                    message ?? "Verification failed — package did not match expected checksum."),
            VerifiedDownloadError.NetworkError or VerifiedDownloadError.Timeout or VerifiedDownloadError.HttpError =>
                CatalogInstallResult.Failed(
                    CatalogInstallStatus.NetworkError,
                    message ?? "Could not download provider package."),
            _ => CatalogInstallResult.Failed(
                CatalogInstallStatus.Unavailable,
                message ?? "Provider package could not be downloaded.")
        };

    private static void TryDeleteDirectoryIfRegular(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                LocalStoragePaths.EnsureRegularDirectories(path);
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Best-effort cleanup of temp/staging directories.
        }
    }

    private void OnCatalogChanged() => CatalogChanged?.Invoke(this, EventArgs.Empty);

    private sealed record RemoteRegistryEntryState(
        RemoteRegistryProviderEntry Metadata,
        ProviderCatalogEntry CatalogEntry);
}
