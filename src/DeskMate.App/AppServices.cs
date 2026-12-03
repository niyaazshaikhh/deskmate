using Avalonia.Threading;
using DeskMate.App.Audio;
using DeskMate.App.Capture;
using DeskMate.App.Credentials;
using DeskMate.App.Storage;
using DeskMate.App.Updates;
using DeskMate.Application;
using DeskMate.Application.Audio;
using DeskMate.Application.Capture;
using DeskMate.Application.Catalog;
using DeskMate.Application.Credentials;
using DeskMate.Application.History;
using DeskMate.Application.Hotkeys;
using DeskMate.Application.Network;
using DeskMate.Application.Providers;
using DeskMate.Application.Session;
using DeskMate.Application.Updates;

namespace DeskMate.App;

/// <summary>
/// Single lightweight composition root owned by <see cref="App"/>.
/// Wires application ports, shared state, and deterministic teardown with zero DI container overhead.
/// </summary>
public sealed class AppServices : IDisposable
{
    private readonly IDisposable? _preferencesDisposable;
    private readonly VerifiedHttpDownloader? _ownedHttpDownloader;
    private readonly SessionWindowWatchdog _windowWatchdog;
    private readonly DispatcherTimer? _historyRetentionTimer;
    private readonly WindowsAudioDeviceWatcher? _audioDevices;
    private bool _disposed;
    private bool _captureDisposed;
    private bool _audioDisposed;
    private bool _packsDisposed;

    public IUserPreferencesStore PreferencesStore { get; }
    public IModelCatalogService ModelCatalogService { get; }
    public IExternalModelPackHost? ExternalModelPackHost { get; }
    public IUpdateCheckService UpdateCheckService { get; }
    public IAuthenticodeVerifier AuthenticodeVerifier { get; }
    public IGlobalHotkeyService GlobalHotkeyService { get; }
    public IWindowPickerService WindowPickerService { get; }
    public IScreenCaptureService ScreenCaptureService { get; }
    public IAudioPlaybackService AudioPlaybackService { get; }
    public IAudioCaptureService AudioCaptureService { get; }
    public bool UsesLiveCapture => ScreenCaptureService is WindowsScreenCaptureService;
    public ICaptureScopeGuard CaptureScopeGuard { get; }
    public IModelProtocolAdapterRegistry ProtocolAdapterRegistry { get; }
    public MockUiStateStore SharedState { get; }
    public MockSessionCoordinator SessionCoordinator { get; }

    internal event EventHandler? LockedWindowLost;

    public AppServices(
        IUserPreferencesStore? preferencesStore = null,
        IModelCatalogService? modelCatalogService = null,
        IUpdateCheckService? updateCheckService = null,
        IGlobalHotkeyService? globalHotkeyService = null,
        MockUiStateStore? sharedState = null,
        MockSessionCoordinator? sessionCoordinator = null,
        IWindowPickerService? windowPickerService = null,
        IModelProtocolAdapterRegistry? protocolAdapterRegistry = null,
        ICaptureScopeGuard? captureScopeGuard = null,
        ICredentialVault? credentialVault = null,
        IHistoryRepository? historyRepository = null,
        IScreenCaptureService? screenCaptureService = null,
        IAudioPlaybackService? audioPlaybackService = null,
        IAudioCaptureService? audioCaptureService = null,
        IExternalModelPackHost? externalModelPackHost = null,
        VerifiedHttpDownloader? httpDownloader = null,
        IAuthenticodeVerifier? authenticodeVerifier = null,
        IReadOnlyCollection<string>? trustedMaintainerPublicKeys = null,
        IReadOnlyCollection<string>? allowedInstallerThumbprints = null,
        Uri? registryIndexUrl = null,
        Uri? updateManifestUrl = null)
    {
        var useLiveNetworkServices = preferencesStore is not NullUserPreferencesStore;
        var includeMockAdapter = !useLiveNetworkServices || IsDebugBuild;
        ProtocolAdapterRegistry = protocolAdapterRegistry ?? CreateDefaultProtocolAdapterRegistry(includeMockAdapter);
        AuthenticodeVerifier = authenticodeVerifier ?? CreateDefaultAuthenticodeVerifier();
        if (useLiveNetworkServices && httpDownloader is null && (modelCatalogService is null || updateCheckService is null))
        {
            _ownedHttpDownloader = new VerifiedHttpDownloader();
            httpDownloader = _ownedHttpDownloader;
        }

        var settingsFilePath = JsonFileUserPreferencesStore.GetDefaultFilePath();
        var initialAllowUnsignedLocalPacks = preferencesStore switch
        {
            NullUserPreferencesStore => false,
            null => JsonFileUserPreferencesStore.TryReadAllowUnsignedLocalPacks(settingsFilePath),
            _ => preferencesStore.Load()?.Settings.AllowUnsignedLocalPacks == true
        };
        Func<bool> allowOptInUnsignedLocalUserPacks = () =>
            SharedState is not null
                ? SharedState.Settings.AllowUnsignedLocalPacks
                : initialAllowUnsignedLocalPacks;

        Func<string, bool> isProviderInUse = providerId => SessionCoordinator?.IsProviderInActiveSession(providerId) == true;
        if (modelCatalogService is null)
        {
            if (useLiveNetworkServices)
            {
                var packVerifier = CreatePackVerifier(
                trustedMaintainerPublicKeys ?? ReleaseTrustConfiguration.PinnedAdapterSigningPublicKeysPem,
                allowOptInUnsignedLocalUserPacks);
                var validator = new ProviderManifestValidator(ProtocolAdapterRegistry);
                ExternalModelPackHost = externalModelPackHost ?? CreateDefaultExternalPackHost(
                    ProtocolAdapterRegistry,
                    packVerifier,
                    validator,
                    isProviderInUse);
                ModelCatalogService = new RemoteModelCatalogService(
                    ExternalModelPackHost,
                    packVerifier,
                    validator,
                    httpDownloader!,
                    registryIndexUrl ?? ResolveRegistryIndexUrl(),
                    isProviderInUse: isProviderInUse,
                    builtInProviders: RemoteModelCatalogService.GetDefaultBuiltInProviders());
            }
            else
            {
                ExternalModelPackHost = externalModelPackHost ?? CreateDebugLocalOnlyPackHost(
                    ProtocolAdapterRegistry,
                    isProviderInUse);
                ModelCatalogService = new MockModelCatalogService(
                    externalPackHost: ExternalModelPackHost,
                    isProviderInUse: isProviderInUse);
            }
        }
        else
        {
            ExternalModelPackHost = externalModelPackHost;
            ModelCatalogService = modelCatalogService;
        }
        PreferencesStore = preferencesStore ?? new JsonFileUserPreferencesStore(
            settingsFilePath,
            JsonFileUserPreferencesStore.DefaultDebounceDelay,
            ModelCatalogService.FindInstalledModel);
        _preferencesDisposable = PreferencesStore as IDisposable;
        UpdateCheckService = updateCheckService ?? (useLiveNetworkServices
            ? new RemoteUpdateCheckService(
                httpDownloader!,
                updateManifestUrl ?? ResolveUpdateManifestUrl(),
                AuthenticodeVerifier,
                allowedInstallerThumbprints ?? ReleaseTrustConfiguration.PinnedInstallerPublisherThumbprints,
                trustedDownloadOrigin: updateManifestUrl is null ? ReleaseTrustConfiguration.ReleaseDownloadOriginUri : null)
            : new MockUpdateCheckService(TimeSpan.Zero));
        GlobalHotkeyService = globalHotkeyService ?? CreateDefaultGlobalHotkeyService();
        CaptureScopeGuard = captureScopeGuard ?? sessionCoordinator?.CaptureScopeGuard ?? new CaptureScopeGuard();
        WindowPickerService = windowPickerService ?? CreateDefaultWindowPickerService(CaptureScopeGuard);
        ScreenCaptureService = screenCaptureService ?? (OperatingSystem.IsWindows()
            ? new WindowsScreenCaptureService(CaptureScopeGuard, WindowPickerService.ValidateWindowIntegrity)
            : new MockScreenCaptureService(CaptureScopeGuard));
        if (UsesLiveCapture && OperatingSystem.IsWindows() && (audioPlaybackService is null || audioCaptureService is null))
        {
            _audioDevices = new WindowsAudioDeviceWatcher();
        }

        AudioPlaybackService = audioPlaybackService ?? (_audioDevices is { } playbackDevices
            ? new WindowsAudioPlaybackService(playbackDevices)
            : new MockAudioPlaybackService(isSupported: false));
        AudioCaptureService = audioCaptureService ?? (_audioDevices is { } captureDevices
            ? new WindowsAudioCaptureService(captureDevices)
            : new MockAudioCaptureService(isSupported: false));
        if (sharedState is null)
        {
            historyRepository ??= new SqliteHistoryRepository(
                Path.Combine(Path.GetDirectoryName(JsonFileUserPreferencesStore.GetDefaultFilePath())!, "history.db"));
            sharedState = new MockUiStateStore(
                PreferencesStore, ModelCatalogService, credentialVault ?? CreateDefaultCredentialVault(), historyRepository);
            if (historyRepository is SqliteHistoryRepository)
            {
                _historyRetentionTimer = new DispatcherTimer { Interval = TimeSpan.FromHours(1) };
                _historyRetentionTimer.Tick += OnHistoryRetentionTick;
                _historyRetentionTimer.Start();
            }
        }

        SharedState = sharedState;
        SessionCoordinator = sessionCoordinator ?? new MockSessionCoordinator(SharedState, CaptureScopeGuard);
        ScreenCaptureService.TargetClosed += OnCaptureTargetClosed;
        _windowWatchdog = new SessionWindowWatchdog(CaptureScopeGuard, WindowPickerService.ValidateWindowIntegrity,
            target => Dispatcher.UIThread.Post(() =>
            {
                if (!_disposed && SessionCoordinator.ReportLockedWindowLoss(target, DateTimeOffset.UtcNow))
                {
                    LockedWindowLost?.Invoke(this, EventArgs.Empty);
                }
            }));
    }

    /// <summary>
    /// Creates an isolated in-memory <see cref="AppServices"/> instance for headless tests and
    /// parameterless window construction.
    /// </summary>
    public static AppServices CreateInMemory(MockUiStateStore? sharedState = null)
    {
        var captureScopeGuard = new CaptureScopeGuard();
        return new(
            NullUserPreferencesStore.Instance,
            sharedState?.CatalogService ?? new MockModelCatalogService(TimeSpan.Zero),
            new MockUpdateCheckService(TimeSpan.Zero),
            NullGlobalHotkeyService.Instance,
            sharedState,
            windowPickerService: new MockWindowPickerService(scopeGuard: captureScopeGuard),
            protocolAdapterRegistry: CreateDefaultProtocolAdapterRegistry(includeMockAdapter: true),
            captureScopeGuard: captureScopeGuard,
            credentialVault: new InMemoryCredentialVault(),
            historyRepository: sharedState is null ? new InMemoryHistoryRepository() : null,
            screenCaptureService: new MockScreenCaptureService(captureScopeGuard),
            audioPlaybackService: new MockAudioPlaybackService(),
            audioCaptureService: new MockAudioCaptureService());
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_historyRetentionTimer is not null)
        {
            _historyRetentionTimer.Stop();
            _historyRetentionTimer.Tick -= OnHistoryRetentionTick;
        }

        _windowWatchdog.Dispose();
        DisposeAudio();
        DisposeScreenCapture();
        DisposeExternalModelPacks();
        CaptureScopeGuard.ReleaseLock();
        GlobalHotkeyService.Dispose();
        SharedState.Dispose();
        PreferencesStore.Flush();
        _preferencesDisposable?.Dispose();
        _ownedHttpDownloader?.Dispose();
    }

    internal void DisposeAudio()
    {
        if (_audioDisposed)
        {
            return;
        }

        _audioDisposed = true;
        try
        {
            AudioCaptureService.Dispose();
        }
        finally
        {
            try
            {
                AudioPlaybackService.Dispose();
            }
            finally
            {
                _audioDevices?.Dispose();
            }
        }
    }

    internal void DisposeScreenCapture()
    {
        if (_captureDisposed)
        {
            return;
        }

        _captureDisposed = true;
        ScreenCaptureService.TargetClosed -= OnCaptureTargetClosed;
        try
        {
            // The WinRT adapter drains on a free-threaded pool and never needs the UI dispatcher here.
            ScreenCaptureService.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
        catch (Exception error)
        {
            System.Diagnostics.Debug.WriteLine($"DeskMate capture shutdown failed: HRESULT 0x{error.HResult:X8}.");
        }
    }

    internal void DisposeExternalModelPacks()
    {
        if (_packsDisposed)
        {
            return;
        }

        _packsDisposed = true;
        ExternalModelPackHost?.Dispose();
    }

    private void OnCaptureTargetClosed(object? sender, EventArgs e)
    {
        var attempt = SessionCoordinator.ConnectionAttempt;
        Dispatcher.UIThread.Post(() =>
        {
            if (!_captureDisposed && SessionCoordinator.ReportCaptureLoss(attempt, DateTimeOffset.UtcNow))
            {
                LockedWindowLost?.Invoke(this, EventArgs.Empty);
            }
        });
    }

    private void OnHistoryRetentionTick(object? sender, EventArgs e) =>
        SharedState.PruneHistory(DateTimeOffset.UtcNow);

    private static IGlobalHotkeyService CreateDefaultGlobalHotkeyService() =>
        OperatingSystem.IsWindows()
            ? new Hotkeys.WindowsGlobalHotkeyService()
            : NullGlobalHotkeyService.Instance;

    private static IWindowPickerService CreateDefaultWindowPickerService(ICaptureScopeGuard captureScopeGuard) =>
        OperatingSystem.IsWindows()
            ? new Capture.WindowsWindowPickerService(captureScopeGuard)
            : new MockWindowPickerService(scopeGuard: captureScopeGuard);

    private static ICredentialVault CreateDefaultCredentialVault() =>
        OperatingSystem.IsWindows() ? new WindowsCredentialVault() : new InMemoryCredentialVault();

    private const bool IsDebugBuild =
#if DEBUG
        true;
#else
        false;
#endif

    private static IModelProtocolAdapterRegistry CreateDefaultProtocolAdapterRegistry(bool includeMockAdapter = true)
    {
        var registry = new ModelProtocolAdapterRegistry();
        if (includeMockAdapter)
        {
            registry.Register(new MockProtocolAdapter());
        }

        return registry;
    }

    private static IAuthenticodeVerifier CreateDefaultAuthenticodeVerifier() =>
        OperatingSystem.IsWindows()
            ? new WindowsAuthenticodeVerifier()
            : UnsupportedAuthenticodeVerifier.Instance;

    private static IAdapterPackVerifier CreatePackVerifier(
        IReadOnlyCollection<string>? trustedMaintainerPublicKeys,
        Func<bool> allowOptInUnsignedLocalUserPacks)
    {
#if DEBUG
        return new EcdsaAdapterPackVerifier(
            trustedMaintainerPublicKeys,
            allowUnsignedLocalDevPacks: true,
            allowOptInUnsignedLocalUserPacks: allowOptInUnsignedLocalUserPacks);
#else
        return new EcdsaAdapterPackVerifier(
            trustedMaintainerPublicKeys,
            allowUnsignedLocalDevPacks: false,
            allowOptInUnsignedLocalUserPacks: allowOptInUnsignedLocalUserPacks);
#endif
    }

    private static Uri ResolveRegistryIndexUrl()
    {
#if DEBUG
        if (TryGetDebugOverrideUri("DESKMATE_DEBUG_REGISTRY_URL", out var debugUri))
        {
            return debugUri!;
        }
#endif
        return ReleaseTrustConfiguration.RegistryIndexUri;
    }

    private static Uri ResolveUpdateManifestUrl()
    {
#if DEBUG
        if (TryGetDebugOverrideUri("DESKMATE_DEBUG_UPDATE_URL", out var debugUri))
        {
            return debugUri!;
        }
#endif
        return ReleaseTrustConfiguration.UpdateManifestUri;
    }

#if DEBUG
    private static bool TryGetDebugOverrideUri(string envVarName, out Uri? uri)
    {
        uri = null;
        var raw = Environment.GetEnvironmentVariable(envVarName);
        if (!string.IsNullOrWhiteSpace(raw) &&
            Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var parsed) &&
            VerifiedHttpDownloader.IsTrustedHttpsUrl(parsed))
        {
            uri = parsed;
            return true;
        }

        return false;
    }
#endif

    private static IExternalModelPackHost CreateDefaultExternalPackHost(
        IModelProtocolAdapterRegistry registry,
        IAdapterPackVerifier verifier,
        ProviderManifestValidator validator,
        Func<string, bool> isProviderInUse)
    {
#if DEBUG
        var debugProvidersDir = Path.Combine(AppContext.BaseDirectory, "providers");
#else
        string? debugProvidersDir = null;
#endif
        return new ExternalModelPackLoader(
            registry,
            verifier,
            validator,
            userProvidersDirectory: ExternalModelPackLoader.GetDefaultUserProvidersDirectory(),
            debugLocalProvidersDirectory: debugProvidersDir,
            isProviderInUse: isProviderInUse);
    }

    private static IExternalModelPackHost? CreateDebugLocalOnlyPackHost(
        IModelProtocolAdapterRegistry registry,
        Func<string, bool> isProviderInUse)
    {
#if DEBUG
        return new ExternalModelPackLoader(
            registry,
            new EcdsaAdapterPackVerifier(allowUnsignedLocalDevPacks: true),
            new ProviderManifestValidator(registry),
            userProvidersDirectory: null,
            debugLocalProvidersDirectory: Path.Combine(AppContext.BaseDirectory, "providers"),
            isProviderInUse: isProviderInUse);
#else
        return null;
#endif
    }
}
