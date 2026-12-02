using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using DeskMate.App.Motion;
using DeskMate.Application;

namespace DeskMate.App;

public partial class App : Avalonia.Application
{
    private AppServices? _services;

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
            mainWindow.ShellActions.RegisterShutdownCleanup(() => services.PreferencesStore.Flush());
            desktop.ShutdownRequested += OnDesktopShutdownRequested;
            desktop.Exit += OnDesktopExit;
            desktop.MainWindow = mainWindow;
        }

        base.OnFrameworkInitializationCompleted();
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

        ShellActions = null;
        _services?.Dispose();
        _services = null;
    }
}
