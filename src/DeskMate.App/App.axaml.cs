using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using DeskMate.App.Motion;
using DeskMate.App.Shell;
using DeskMate.Application;

namespace DeskMate.App;

public partial class App : Avalonia.Application
{
    private static SingleInstanceCoordinator? _activeSingleInstanceCoordinator;
    private AppServices? _services;
    private WindowsTrayIconHost? _trayIconHost;

    internal static SingleInstanceCoordinator? ActiveSingleInstanceCoordinator
    {
        get => _activeSingleInstanceCoordinator;
        set => _activeSingleInstanceCoordinator = value;
    }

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
            var services = new AppServices();
            _services = services;

            // Apply persisted Light/Dark/System theme BEFORE MainWindow is instantiated to avoid startup flash.
            RequestedThemeVariant = ThemeVariantPolicy.ToAvaloniaVariant(services.SharedState.Settings.Theme);

            var mainWindow = new MainWindow(services);
            _trayIconHost = new WindowsTrayIconHost(
                this,
                mainWindow.ShellActions,
                () => services.SessionCoordinator.State,
                mainWindow.StartSessionFromTray);
            mainWindow.IsTrayAvailable = _trayIconHost.IsTrayAvailable;

            mainWindow.ShellActions.RegisterShutdownCleanup(() => services.PreferencesStore.Flush());
            mainWindow.ShellActions.RegisterShutdownCleanup(DisposeTrayIconHost);
            if (ActiveSingleInstanceCoordinator is { } singleInstance)
            {
                singleInstance.StartListening(() =>
                    Dispatcher.UIThread.Post(() => mainWindow.ShellActions.OpenMainWindow()));
                mainWindow.ShellActions.RegisterShutdownCleanup(DisposeSingleInstanceCoordinator);
            }

            desktop.ShutdownRequested += OnDesktopShutdownRequested;
            desktop.Exit += OnDesktopExit;
            desktop.MainWindow = mainWindow;
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void DisposeTrayIconHost()
    {
        var trayHost = Interlocked.Exchange(ref _trayIconHost, null);
        trayHost?.Dispose();
    }

    private static void DisposeSingleInstanceCoordinator()
    {
        var singleInstance = Interlocked.Exchange(ref _activeSingleInstanceCoordinator, null);
        singleInstance?.Dispose();
    }

    private void OnDesktopShutdownRequested(object? sender, ShutdownRequestedEventArgs e) =>
        _services?.PreferencesStore.Flush();

    private void OnDesktopExit(object? sender, ControlledApplicationLifetimeExitEventArgs e)
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownRequested -= OnDesktopShutdownRequested;
            desktop.Exit -= OnDesktopExit;
        }

        DisposeTrayIconHost();
        DisposeSingleInstanceCoordinator();
        ShellActions = null;
        _services?.Dispose();
        _services = null;
    }
}
