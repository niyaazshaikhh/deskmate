using DeskMate.Application;
using DeskMate.Application.Catalog;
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
    public MockUiStateStore SharedState { get; }
    public MockSessionCoordinator SessionCoordinator { get; }

    public AppServices(
        IUserPreferencesStore? preferencesStore = null,
        IModelCatalogService? modelCatalogService = null,
        IUpdateCheckService? updateCheckService = null,
        MockUiStateStore? sharedState = null,
        MockSessionCoordinator? sessionCoordinator = null)
    {
        ModelCatalogService = modelCatalogService ?? new MockModelCatalogService();
        PreferencesStore = preferencesStore ?? new JsonFileUserPreferencesStore(
            JsonFileUserPreferencesStore.GetDefaultFilePath(),
            JsonFileUserPreferencesStore.DefaultDebounceDelay,
            ModelCatalogService.FindInstalledModel);
        _preferencesDisposable = PreferencesStore as IDisposable;
        UpdateCheckService = updateCheckService ?? new MockUpdateCheckService();
        SharedState = sharedState ?? new MockUiStateStore(PreferencesStore, ModelCatalogService);
        SessionCoordinator = sessionCoordinator ?? new MockSessionCoordinator(SharedState);
    }

    /// <summary>
    /// Creates an isolated in-memory <see cref="AppServices"/> instance for headless tests and
    /// parameterless window construction.
    /// </summary>
    public static AppServices CreateInMemory() =>
        new(
            NullUserPreferencesStore.Instance,
            new MockModelCatalogService(TimeSpan.Zero),
            new MockUpdateCheckService(TimeSpan.Zero));

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        SharedState.Dispose();
        PreferencesStore.Flush();
        _preferencesDisposable?.Dispose();
    }
}
