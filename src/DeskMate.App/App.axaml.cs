using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using DeskMate.App.Motion;
using DeskMate.Application;

namespace DeskMate.App;

public partial class App : Avalonia.Application
{
    private IUserPreferencesStore? _preferencesStore;

    internal DesktopShellActionHandler? ShellActions { get; set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
#if DEBUG
        this.AttachDeveloperTools();
#endif
    }

    public override void OnFrameworkInitializationCompleted()
    {
        MotionPolicy.RegisterGlobalPopupMotion();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var preferencesStore = new JsonFileUserPreferencesStore();
            var sharedState = new MockUiStateStore(preferencesStore);
            _preferencesStore = preferencesStore;

            // Apply persisted Light/Dark/System theme BEFORE MainWindow is instantiated to avoid startup flash.
            RequestedThemeVariant = ThemeVariantPolicy.ToAvaloniaVariant(sharedState.Settings.Theme);

            var mainWindow = new MainWindow(sharedState);
            mainWindow.ShellActions.RegisterShutdownCleanup(() => preferencesStore.Flush());
            desktop.ShutdownRequested += OnDesktopShutdownRequested;
            desktop.Exit += OnDesktopExit;
            desktop.MainWindow = mainWindow;
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void OnDesktopShutdownRequested(object? sender, ShutdownRequestedEventArgs e) =>
        _preferencesStore?.Flush();

    private void OnDesktopExit(object? sender, ControlledApplicationLifetimeExitEventArgs e)
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownRequested -= OnDesktopShutdownRequested;
            desktop.Exit -= OnDesktopExit;
        }

        ShellActions = null;
        _preferencesStore?.Flush();
        if (_preferencesStore is IDisposable disposable)
        {
            disposable.Dispose();
        }

        _preferencesStore = null;
    }
}
