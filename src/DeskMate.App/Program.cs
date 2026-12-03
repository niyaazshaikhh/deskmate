using Avalonia;
using System;
using DeskMate.App.Shell;

namespace DeskMate.App;

public sealed class Program
{
    public const string RenderModeEnvVar = "DESKMATE_RENDER_MODE";

    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args)
    {
        if (!SingleInstanceCoordinator.TryAcquireDefault(out var singleInstance))
        {
            return;
        }

        using (singleInstance)
        {
            App.ActiveSingleInstanceCoordinator = singleInstance;
            try
            {
                BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            }
            finally
            {
                App.ActiveSingleInstanceCoordinator = null;
            }
        }
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(CreateWin32PlatformOptions())
            .LogToTrace();

    /// <summary>
    /// Configures Win32 composition to keep rounded borderless transparency stable while avoiding
    /// flip-discard (<c>LowLatencyDxgiSwapChain</c>) stale-frame flickering, with an optional
    /// <c>DESKMATE_RENDER_MODE</c> override (<c>wgl</c> / <c>software</c>) for driver troubleshooting.
    /// </summary>
    public static Win32PlatformOptions CreateWin32PlatformOptions(string? renderModeOverride = null) =>
        new()
        {
            CompositionMode =
            [
                Win32CompositionMode.WinUIComposition,
                Win32CompositionMode.DirectComposition,
                Win32CompositionMode.RedirectionSurface
            ],
            RenderingMode = ResolveWin32RenderingModes(
                renderModeOverride ?? Environment.GetEnvironmentVariable(RenderModeEnvVar))
        };

    public static Win32RenderingMode[] ResolveWin32RenderingModes(string? overrideValue) =>
        overrideValue?.Trim().ToLowerInvariant() switch
        {
            "wgl" => [Win32RenderingMode.Wgl, Win32RenderingMode.AngleEgl, Win32RenderingMode.Software],
            "software" or "sw" => [Win32RenderingMode.Software],
            _ => [Win32RenderingMode.AngleEgl, Win32RenderingMode.Wgl, Win32RenderingMode.Software]
        };
}
