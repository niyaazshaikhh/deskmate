using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using DeskMate.Application.Providers;
using DeskMate.Application.Storage;
using DeskMate.Domain;

namespace DeskMate.Application.Catalog;

/// <summary>Status metadata for a loaded Tier 1 or Tier 2 external provider pack.</summary>
public sealed record ExternalModelPackInfo(
    string ProviderId,
    ProviderCatalogEntry CatalogEntry,
    string PackDirectory,
    bool IsUserInstalled,
    bool IsLocalDevPack,
    bool HasAdapterAssembly,
    bool IsVerifiedSigned,
    IReadOnlyList<string> RegisteredAdapterIds);

/// <summary>
/// Application port managing discovery, cryptographic verification, collectible loading,
/// and deterministic unloading of external provider packs.
/// </summary>
public interface IExternalModelPackHost : IProviderManifestLoader, IDisposable
{
    IReadOnlyList<ExternalModelPackInfo> LoadedPacks { get; }

    IReadOnlyList<ProviderCatalogEntry> DiscoverAndLoadAll();

    bool TryGetPack(string providerId, out ExternalModelPackInfo? pack);

    bool LoadPack(
        string packDirectory,
        bool isUserInstalled,
        bool isLocalDevPack,
        out ExternalModelPackInfo? pack,
        out string? failureReason);

    bool UnloadPack(string providerId);

    bool RemoveInstalledPack(string providerId);
}

/// <summary>
/// Loads Tier 1 declarative JSON manifests and cryptographically verified Tier 2 collectible
/// <see cref="AssemblyLoadContext"/> adapter packs without holding disk file locks.
/// </summary>
public sealed class ExternalModelPackLoader : IExternalModelPackHost
{
    public const int MaxAssemblyBytes = 8 * 1024 * 1024;
    public static readonly Version DefaultHostContractVersion = new(1, 0, 0);
    private const int MaxPacksPerRoot = 32;

    private readonly object _sync = new();
    private readonly IModelProtocolAdapterRegistry _adapterRegistry;
    private readonly IAdapterPackVerifier _verifier;
    private readonly ProviderManifestValidator _validator;
    private readonly string? _userProvidersDirectory;
    private readonly string? _debugLocalProvidersDirectory;
    private readonly Func<string, bool>? _isProviderInUse;
    private readonly Version _hostContractVersion;
    private readonly Dictionary<string, LoadedPackEntry> _loadedPacks = new(StringComparer.OrdinalIgnoreCase);
    private bool _disposed;

    public ExternalModelPackLoader(
        IModelProtocolAdapterRegistry adapterRegistry,
        IAdapterPackVerifier verifier,
        ProviderManifestValidator validator,
        string? userProvidersDirectory = null,
        string? debugLocalProvidersDirectory = null,
        Func<string, bool>? isProviderInUse = null,
        Version? hostContractVersion = null)
    {
        _adapterRegistry = adapterRegistry ?? throw new ArgumentNullException(nameof(adapterRegistry));
        _verifier = verifier ?? throw new ArgumentNullException(nameof(verifier));
        _validator = validator ?? throw new ArgumentNullException(nameof(validator));
        _userProvidersDirectory = string.IsNullOrWhiteSpace(userProvidersDirectory)
            ? null
            : Path.GetFullPath(userProvidersDirectory);
#if DEBUG
        _debugLocalProvidersDirectory = string.IsNullOrWhiteSpace(debugLocalProvidersDirectory)
            ? null
            : Path.GetFullPath(debugLocalProvidersDirectory);
#else
        _debugLocalProvidersDirectory = null;
#endif
        _isProviderInUse = isProviderInUse;
        _hostContractVersion = hostContractVersion ?? DefaultHostContractVersion;
    }

    public static string GetDefaultUserProvidersDirectory() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DeskMate",
            "providers");

    public IReadOnlyList<ExternalModelPackInfo> LoadedPacks
    {
        get
        {
            lock (_sync)
            {
                return _loadedPacks.Values.Select(entry => entry.Info).ToArray();
            }
        }
    }

    public IReadOnlyList<ProviderCatalogEntry> LoadProviders() => DiscoverAndLoadAll();

    public IReadOnlyList<ProviderCatalogEntry> DiscoverAndLoadAll()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return [];
            }

            var candidates = new List<DiscoveredPackCandidate>();
            if (_userProvidersDirectory is not null)
            {
                CollectRootCandidates(_userProvidersDirectory, isUserInstalled: true, isLocalDevPack: false, candidates);
            }

            if (_debugLocalProvidersDirectory is not null)
            {
                CollectRootCandidates(_debugLocalProvidersDirectory, isUserInstalled: false, isLocalDevPack: true, candidates);
            }

            var activeCandidateIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var candidate in candidates)
            {
                if (TryPeekValidManifest(candidate, out var manifest) && manifest is not null)
                {
                    activeCandidateIds.Add(manifest.Id);
                }
            }

            foreach (var existingId in _loadedPacks.Keys.ToArray())
            {
                if (!activeCandidateIds.Contains(existingId) && !IsProviderActive(existingId))
                {
                    UnloadEntryLocked(_loadedPacks[existingId]);
                    _loadedPacks.Remove(existingId);
                }
            }

            var seenProviderIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var candidate in candidates)
            {
                if (!TryPeekValidManifest(candidate, out var manifest) || manifest is null)
                {
                    continue;
                }

                if (!seenProviderIds.Add(manifest.Id))
                {
                    continue;
                }

                if (_loadedPacks.TryGetValue(manifest.Id, out var existing))
                {
                    if (IsProviderActive(manifest.Id) ||
                        (MatchesLoadedPack(existing, candidate, manifest) && IsLoadedPackStillPermitted(existing, manifest)))
                    {
                        continue;
                    }

                    UnloadEntryLocked(existing);
                    _loadedPacks.Remove(manifest.Id);
                }

                TryLoadCandidateLocked(candidate, manifest, out _, out _);
            }

            return _loadedPacks.Values.Select(entry => entry.Info.CatalogEntry).ToArray();
        }
    }

    public bool TryGetPack(string providerId, out ExternalModelPackInfo? pack)
    {
        if (string.IsNullOrWhiteSpace(providerId))
        {
            pack = null;
            return false;
        }

        lock (_sync)
        {
            if (_loadedPacks.TryGetValue(providerId.Trim(), out var entry))
            {
                pack = entry.Info;
                return true;
            }
        }

        pack = null;
        return false;
    }

    public bool LoadPack(
        string packDirectory,
        bool isUserInstalled,
        bool isLocalDevPack,
        out ExternalModelPackInfo? pack,
        out string? failureReason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packDirectory);
        var fullDir = Path.GetFullPath(packDirectory);

        lock (_sync)
        {
            if (_disposed)
            {
                pack = null;
                failureReason = "Pack host has been disposed.";
                return false;
            }

            if (!TryResolveDirectoryManifestPath(fullDir, out var manifestPath))
            {
                pack = null;
                failureReason = "Pack manifest file was not found.";
                return false;
            }

            var candidate = new DiscoveredPackCandidate(
                fullDir,
                manifestPath,
                isUserInstalled,
                isLocalDevPack,
                IsTopLevelFile: false);

            if (!TryPeekValidManifest(candidate, out var manifest) || manifest is null)
            {
                pack = null;
                failureReason = "Pack manifest failed schema or security validation.";
                return false;
            }

            if (IsProviderActive(manifest.Id))
            {
                pack = null;
                failureReason = "Cannot load or replace a provider pack while its session is active.";
                return false;
            }

            if (_loadedPacks.TryGetValue(manifest.Id, out var existing))
            {
                UnloadEntryLocked(existing);
                _loadedPacks.Remove(manifest.Id);
            }

            return TryLoadCandidateLocked(candidate, manifest, out pack, out failureReason);
        }
    }

    public bool UnloadPack(string providerId)
    {
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return false;
        }

        var normalizedId = providerId.Trim();
        lock (_sync)
        {
            if (_disposed || IsProviderActive(normalizedId) || !_loadedPacks.TryGetValue(normalizedId, out var entry))
            {
                return false;
            }

            UnloadEntryLocked(entry);
            _loadedPacks.Remove(normalizedId);
            return true;
        }
    }

    public bool RemoveInstalledPack(string providerId)
    {
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return false;
        }

        var normalizedId = providerId.Trim();
        LoadedPackEntry entry;
        lock (_sync)
        {
            if (_disposed || IsProviderActive(normalizedId) ||
                !_loadedPacks.TryGetValue(normalizedId, out entry!) ||
                !entry.Info.IsUserInstalled)
            {
                return false;
            }

            UnloadEntryLocked(entry);
            _loadedPacks.Remove(normalizedId);
        }

        try
        {
            if (entry.IsTopLevelFile)
            {
                LocalStoragePaths.EnsureRegularDirectories(Path.GetDirectoryName(entry.ManifestFilePath)!);
                LocalStoragePaths.EnsureRegularFileIfPresent(entry.ManifestFilePath);
                if (File.Exists(entry.ManifestFilePath))
                {
                    File.Delete(entry.ManifestFilePath);
                }
            }
            else
            {
                LocalStoragePaths.EnsureRegularDirectories(entry.Info.PackDirectory);
                if (Directory.Exists(entry.Info.PackDirectory))
                {
                    Directory.Delete(entry.Info.PackDirectory, recursive: true);
                }
            }

            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            foreach (var entry in _loadedPacks.Values)
            {
                UnloadEntryLocked(entry);
            }

            _loadedPacks.Clear();
        }
    }

    private bool IsProviderActive(string providerId) =>
        _isProviderInUse?.Invoke(providerId) == true;

    private void CollectRootCandidates(
        string rootDirectory,
        bool isUserInstalled,
        bool isLocalDevPack,
        List<DiscoveredPackCandidate> candidates)
    {
        try
        {
            LocalStoragePaths.EnsureRegularDirectories(rootDirectory);
            if (!Directory.Exists(rootDirectory))
            {
                return;
            }

            var subDirectories = Directory.EnumerateDirectories(rootDirectory, "*", SearchOption.TopDirectoryOnly)
                .Take(MaxPacksPerRoot + 1)
                .ToArray();
            if (subDirectories.Length <= MaxPacksPerRoot)
            {
                foreach (var dir in subDirectories)
                {
                    if (TryResolveDirectoryManifestPath(dir, out var manifestPath))
                    {
                        candidates.Add(new DiscoveredPackCandidate(
                            Path.GetFullPath(dir),
                            manifestPath,
                            isUserInstalled,
                            isLocalDevPack,
                            IsTopLevelFile: false));
                    }
                }
            }

            var topLevelManifests = Directory.EnumerateFiles(rootDirectory, "*.json", SearchOption.TopDirectoryOnly)
                .Take(MaxPacksPerRoot + 1)
                .ToArray();
            if (topLevelManifests.Length <= MaxPacksPerRoot)
            {
                foreach (var file in topLevelManifests)
                {
                    candidates.Add(new DiscoveredPackCandidate(
                        rootDirectory,
                        Path.GetFullPath(file),
                        isUserInstalled,
                        isLocalDevPack,
                        IsTopLevelFile: true));
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Ignore unreadable roots without aborting catalog discovery.
        }
    }

    private static bool TryResolveDirectoryManifestPath(string packDirectory, out string manifestPath)
    {
        manifestPath = string.Empty;
        try
        {
            LocalStoragePaths.EnsureRegularDirectories(packDirectory);
            if (!Directory.Exists(packDirectory))
            {
                return false;
            }

            var defaultManifest = Path.Combine(packDirectory, "manifest.json");
            if (File.Exists(defaultManifest))
            {
                manifestPath = Path.GetFullPath(defaultManifest);
                return true;
            }

            var folderName = Path.GetFileName(packDirectory);
            if (!string.IsNullOrWhiteSpace(folderName) && ProviderManifestValidator.IsSafeProviderId(folderName))
            {
                var namedManifest = Path.Combine(packDirectory, folderName + ".json");
                if (File.Exists(namedManifest))
                {
                    manifestPath = Path.GetFullPath(namedManifest);
                    return true;
                }
            }

            return false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private bool TryPeekValidManifest(DiscoveredPackCandidate candidate, out ProviderManifest? manifest)
    {
        manifest = null;
        var validation = LocalProviderManifestLoader.TryReadAndValidateManifestFile(
            candidate.PackDirectory,
            candidate.ManifestFilePath,
            _validator);
        if (validation?.Manifest is not { } parsed)
        {
            return false;
        }

        if (candidate.IsTopLevelFile)
        {
            if (parsed.AdapterPack is not null ||
                !string.Equals(
                    Path.GetFileName(candidate.ManifestFilePath),
                    ProviderManifestValidator.GetSafeManifestFileName(parsed.Id),
                    StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }
        else if (!string.Equals(Path.GetFileName(candidate.PackDirectory), parsed.Id, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        manifest = parsed;
        return true;
    }

    private bool IsLoadedPackStillPermitted(LoadedPackEntry existing, ProviderManifest manifest)
    {
        if (!existing.Info.IsUserInstalled ||
            !existing.Info.HasAdapterAssembly ||
            existing.Info.IsVerifiedSigned ||
            manifest.AdapterPack is not { } packDescriptor)
        {
            return true;
        }

        return _verifier.Verify(
            packDescriptor,
            ReadBoundedAssemblyOrEmpty(existing.Info.PackDirectory, packDescriptor.AssemblyFile),
            isLocalDevPack: false,
            isLocalUserFolderPack: true).Succeeded;
    }

    private static byte[] ReadBoundedAssemblyOrEmpty(string packDirectory, string assemblyFile)
    {
        try
        {
            var assemblyPath = Path.GetFullPath(Path.Combine(packDirectory, assemblyFile));
            LocalStoragePaths.EnsureRegularDirectories(packDirectory);
            LocalStoragePaths.EnsureRegularFileIfPresent(assemblyPath);
            using var stream = new FileStream(assemblyPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length is <= 0 or > MaxAssemblyBytes)
            {
                return [];
            }

            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            return bytes;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static bool MatchesLoadedPack(
        LoadedPackEntry existing,
        DiscoveredPackCandidate candidate,
        ProviderManifest manifest) =>
        StringComparer.OrdinalIgnoreCase.Equals(existing.Info.PackDirectory, candidate.PackDirectory) &&
        StringComparer.OrdinalIgnoreCase.Equals(existing.ManifestFilePath, candidate.ManifestFilePath) &&
        existing.Info.IsUserInstalled == candidate.IsUserInstalled &&
        StringComparer.Ordinal.Equals(existing.Info.CatalogEntry.ManifestVersion, manifest.ManifestVersion) &&
        Equals(existing.AdapterPackSha256, manifest.AdapterPack?.Sha256);

    private bool TryLoadCandidateLocked(
        DiscoveredPackCandidate candidate,
        ProviderManifest manifest,
        out ExternalModelPackInfo? packInfo,
        out string? failureReason)
    {
        packInfo = null;
        failureReason = null;

        if (IsProviderActive(manifest.Id))
        {
            failureReason = "Cannot load a pack while its provider session is active.";
            return false;
        }

        var origin = candidate.IsUserInstalled ? ProviderOrigin.External : ProviderOrigin.LocalTesting;
        if (manifest.AdapterPack is not { } packDescriptor)
        {
            if (!_adapterRegistry.TryResolve(manifest.ProtocolAdapter, out _))
            {
                failureReason = $"Protocol adapter '{manifest.ProtocolAdapter}' is not registered.";
                return false;
            }

            var entry = manifest.ToCatalogEntry(origin, ProviderInstallState.Installed);
            packInfo = new ExternalModelPackInfo(
                manifest.Id,
                entry,
                candidate.PackDirectory,
                candidate.IsUserInstalled,
                candidate.IsLocalDevPack,
                HasAdapterAssembly: false,
                IsVerifiedSigned: false,
                RegisteredAdapterIds: []);
            _loadedPacks[manifest.Id] = new LoadedPackEntry(
                packInfo,
                candidate.ManifestFilePath,
                candidate.IsTopLevelFile,
                AdapterPackSha256: null,
                LoadContext: null);
            return true;
        }

        if (!string.IsNullOrWhiteSpace(packDescriptor.MinContractVersion) &&
            ProviderManifestValidator.TryParseSemVer(packDescriptor.MinContractVersion, out var minContract) &&
            minContract > _hostContractVersion)
        {
            failureReason = $"Adapter pack requires host contract {packDescriptor.MinContractVersion} or newer.";
            return false;
        }

        byte[] assemblyBytes;
        try
        {
            var assemblyPath = Path.GetFullPath(Path.Combine(candidate.PackDirectory, packDescriptor.AssemblyFile));
            if (!StringComparer.OrdinalIgnoreCase.Equals(
                    Path.GetDirectoryName(assemblyPath),
                    candidate.PackDirectory))
            {
                failureReason = "Adapter assembly path must stay inside the pack directory.";
                return false;
            }

            LocalStoragePaths.EnsureRegularDirectories(candidate.PackDirectory);
            LocalStoragePaths.EnsureRegularFileIfPresent(assemblyPath);
            using var stream = new FileStream(assemblyPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            LocalStoragePaths.EnsureRegularFileIfPresent(assemblyPath);
            LocalStoragePaths.EnsureRegularDirectories(candidate.PackDirectory);
            if (stream.Length is <= 0 or > MaxAssemblyBytes)
            {
                failureReason = "Adapter assembly exceeds size limits or is empty.";
                return false;
            }

            assemblyBytes = new byte[stream.Length];
            stream.ReadExactly(assemblyBytes);
            if (stream.ReadByte() != -1)
            {
                failureReason = "Adapter assembly length changed during read.";
                return false;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            failureReason = "Adapter assembly could not be read safely.";
            return false;
        }

        var effectiveLocalDevPack = candidate.IsLocalDevPack && !candidate.IsUserInstalled;
        var verification = _verifier.Verify(
            packDescriptor,
            assemblyBytes,
            effectiveLocalDevPack,
            isLocalUserFolderPack: candidate.IsUserInstalled);
        if (!verification.Succeeded)
        {
            failureReason = verification.FailureReason ?? "Adapter assembly cryptographic verification failed.";
            return false;
        }

        if (!TryInstantiateAndRegisterAdapters(
                manifest,
                assemblyBytes,
                out var loadContext,
                out var registeredAdapterIds,
                out failureReason))
        {
            return false;
        }

        var isUnverifiedLocalPack = !verification.IsVerifiedSigned;
        var catalogEntry = manifest.ToCatalogEntry(
            origin,
            ProviderInstallState.Installed,
            isUnverifiedLocalPack: isUnverifiedLocalPack);
        packInfo = new ExternalModelPackInfo(
            manifest.Id,
            catalogEntry,
            candidate.PackDirectory,
            candidate.IsUserInstalled,
            candidate.IsLocalDevPack,
            HasAdapterAssembly: true,
            IsVerifiedSigned: verification.IsVerifiedSigned,
            RegisteredAdapterIds: registeredAdapterIds);
        _loadedPacks[manifest.Id] = new LoadedPackEntry(
            packInfo,
            candidate.ManifestFilePath,
            candidate.IsTopLevelFile,
            packDescriptor.Sha256,
            loadContext);
        return true;
    }

    private bool TryInstantiateAndRegisterAdapters(
        ProviderManifest manifest,
        byte[] assemblyBytes,
        out PluginAssemblyLoadContext? loadContext,
        out IReadOnlyList<string> registeredAdapterIds,
        out string? failureReason)
    {
        loadContext = null;
        registeredAdapterIds = [];
        failureReason = null;

        var alc = new PluginAssemblyLoadContext($"DeskMate.ExternalPack.{manifest.Id}");
        var registered = new List<string>();
        try
        {
            using var peStream = new MemoryStream(assemblyBytes, writable: false);
            var assembly = alc.LoadFromStream(peStream);
            var adapterContract = typeof(IModelProtocolAdapter);
            var discovered = new List<IModelProtocolAdapter>();

            foreach (var exportedType in assembly.GetExportedTypes())
            {
                if (!exportedType.IsClass || exportedType.IsAbstract || !adapterContract.IsAssignableFrom(exportedType))
                {
                    continue;
                }

                if (exportedType.GetConstructor(Type.EmptyTypes) is null)
                {
                    continue;
                }

                if (Activator.CreateInstance(exportedType) is IModelProtocolAdapter adapterInstance)
                {
                    discovered.Add(adapterInstance);
                }
            }

            if (discovered.Count == 0 ||
                !discovered.Any(adapter => StringComparer.OrdinalIgnoreCase.Equals(adapter.AdapterId, manifest.ProtocolAdapter)))
            {
                failureReason = $"Pack did not export protocol adapter '{manifest.ProtocolAdapter}'.";
                UnloadContext(alc);
                return false;
            }

            foreach (var adapter in discovered)
            {
                if (string.IsNullOrWhiteSpace(adapter.AdapterId) ||
                    _adapterRegistry.TryResolve(adapter.AdapterId, out _))
                {
                    failureReason = $"Protocol adapter '{adapter.AdapterId}' is invalid or already registered.";
                    UnloadContext(alc);
                    return false;
                }
            }

            foreach (var adapter in discovered)
            {
                _adapterRegistry.Register(adapter);
                registered.Add(adapter.AdapterId);
            }

            loadContext = alc;
            registeredAdapterIds = Array.AsReadOnly(registered.ToArray());
            return true;
        }
        catch (Exception error) when (error is BadImageFormatException or ReflectionTypeLoadException or
                                          TypeLoadException or MissingMethodException or TargetInvocationException or
                                          InvalidOperationException or ArgumentException)
        {
            foreach (var adapterId in registered)
            {
                _adapterRegistry.Unregister(adapterId);
            }

            UnloadContext(alc);
            failureReason = "Adapter pack assembly could not be loaded or instantiated.";
            return false;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void UnloadEntryLocked(LoadedPackEntry entry)
    {
        foreach (var adapterId in entry.Info.RegisteredAdapterIds)
        {
            _adapterRegistry.Unregister(adapterId);
        }

        if (entry.LoadContext is { } alc)
        {
            UnloadContext(alc);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void UnloadContext(PluginAssemblyLoadContext alc) => alc.Unload();

    private sealed record DiscoveredPackCandidate(
        string PackDirectory,
        string ManifestFilePath,
        bool IsUserInstalled,
        bool IsLocalDevPack,
        bool IsTopLevelFile);

    private sealed record LoadedPackEntry(
        ExternalModelPackInfo Info,
        string ManifestFilePath,
        bool IsTopLevelFile,
        DeskMate.Domain.Updates.Sha256Digest? AdapterPackSha256,
        PluginAssemblyLoadContext? LoadContext);

    private sealed class PluginAssemblyLoadContext : AssemblyLoadContext
    {
        private static readonly HashSet<string> SharedHostAssemblies = new(StringComparer.OrdinalIgnoreCase)
        {
            "DeskMate.Contracts",
            "DeskMate.Domain",
            "DeskMate.Application",
            "netstandard",
            "mscorlib"
        };

        public PluginAssemblyLoadContext(string name)
            : base(name: name, isCollectible: true)
        {
        }

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            var simpleName = assemblyName.Name;
            if (string.IsNullOrWhiteSpace(simpleName))
            {
                return null;
            }

            if (SharedHostAssemblies.Contains(simpleName) ||
                simpleName.StartsWith("System.", StringComparison.OrdinalIgnoreCase) ||
                simpleName.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return null;
        }
    }
}
