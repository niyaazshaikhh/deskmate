using DeskMate.Application;
using DeskMate.Application.Capture;
using DeskMate.Application.Catalog;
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

    public AppServices(
        IUserPreferencesStore? preferencesStore = null,
        IModelCatalogService? modelCatalogService = null,
        IUpdateCheckService? updateCheckService = null,
        IGlobalHotkeyService? globalHotkeyService = null,
        MockUiStateStore? sharedState = null,
        MockSessionCoordinator? sessionCoordinator = null,
        IWindowPickerService? windowPickerService = null,
        IModelProtocolAdapterRegistry? protocolAdapterRegistry = null,
        ICaptureScopeGuard? captureScopeGuard = null)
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
        SharedState = sharedState ?? new MockUiStateStore(PreferencesStore, ModelCatalogService);
        SessionCoordinator = sessionCoordinator ?? new MockSessionCoordinator(SharedState, CaptureScopeGuard);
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
            captureScopeGuard: captureScopeGuard);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        GlobalHotkeyService.Dispose();
        SharedState.Dispose();
        PreferencesStore.Flush();
        _preferencesDisposable?.Dispose();
    }

    private static IGlobalHotkeyService CreateDefaultGlobalHotkeyService() =>
        OperatingSystem.IsWindows()
            ? new Hotkeys.WindowsGlobalHotkeyService()
            : NullGlobalHotkeyService.Instance;

    private static IWindowPickerService CreateDefaultWindowPickerService(ICaptureScopeGuard captureScopeGuard) =>
        OperatingSystem.IsWindows()
            ? new Capture.WindowsWindowPickerService(captureScopeGuard)
            : new MockWindowPickerService(scopeGuard: captureScopeGuard);

    private static IModelProtocolAdapterRegistry CreateDefaultProtocolAdapterRegistry()
    {
        var registry = new ModelProtocolAdapterRegistry();
        registry.Register(new MockProtocolAdapter());
        return registry;
    }
}
