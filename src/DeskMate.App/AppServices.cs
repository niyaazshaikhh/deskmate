using Avalonia.Threading;
using DeskMate.App.Credentials;
using DeskMate.App.Storage;
using DeskMate.Application;
using DeskMate.Application.Capture;
using DeskMate.Application.Catalog;
using DeskMate.Application.Credentials;
using DeskMate.Application.History;
using DeskMate.Application.Hotkeys;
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
    private readonly SessionWindowWatchdog _windowWatchdog;
    private readonly DispatcherTimer? _historyRetentionTimer;
    private bool _disposed;

    public IUserPreferencesStore PreferencesStore { get; }
    public IModelCatalogService ModelCatalogService { get; }
    public IUpdateCheckService UpdateCheckService { get; }
    public IGlobalHotkeyService GlobalHotkeyService { get; }
    public IWindowPickerService WindowPickerService { get; }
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
        IHistoryRepository? historyRepository = null)
    {
        ModelCatalogService = modelCatalogService ?? new MockModelCatalogService();
        PreferencesStore = preferencesStore ?? new JsonFileUserPreferencesStore(
            JsonFileUserPreferencesStore.GetDefaultFilePath(),
            JsonFileUserPreferencesStore.DefaultDebounceDelay,
            ModelCatalogService.FindInstalledModel);
        _preferencesDisposable = PreferencesStore as IDisposable;
        UpdateCheckService = updateCheckService ?? new MockUpdateCheckService();
        GlobalHotkeyService = globalHotkeyService ?? CreateDefaultGlobalHotkeyService();
        CaptureScopeGuard = captureScopeGuard ?? sessionCoordinator?.CaptureScopeGuard ?? new CaptureScopeGuard();
        WindowPickerService = windowPickerService ?? CreateDefaultWindowPickerService(CaptureScopeGuard);
        ProtocolAdapterRegistry = protocolAdapterRegistry ?? CreateDefaultProtocolAdapterRegistry();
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
            protocolAdapterRegistry: CreateDefaultProtocolAdapterRegistry(),
            captureScopeGuard: captureScopeGuard,
            credentialVault: new InMemoryCredentialVault(),
            historyRepository: sharedState is null ? new InMemoryHistoryRepository() : null);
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
        CaptureScopeGuard.ReleaseLock();
        GlobalHotkeyService.Dispose();
        SharedState.Dispose();
        PreferencesStore.Flush();
        _preferencesDisposable?.Dispose();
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

    private static IModelProtocolAdapterRegistry CreateDefaultProtocolAdapterRegistry()
    {
        var registry = new ModelProtocolAdapterRegistry();
        registry.Register(new MockProtocolAdapter());
        return registry;
    }
}
