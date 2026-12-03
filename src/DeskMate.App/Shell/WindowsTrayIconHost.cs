using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Threading;
using DeskMate.Domain.Session;

namespace DeskMate.App.Shell;

/// <summary>Immutable presentation snapshot derived cleanly from the current session state.</summary>
public readonly record struct TrayMenuPresentation(
    string TooltipText,
    string SessionActionLabel,
    bool CanInvokeSessionAction,
    bool StopInsteadOfStart)
{
    public static TrayMenuPresentation FromSessionState(SessionState state)
    {
        if (ShellSessionPolicy.CanStopSession(state))
        {
            return new TrayMenuPresentation(
                TooltipText: "DeskMate · Session active",
                SessionActionLabel: "Stop Session",
                CanInvokeSessionAction: true,
                StopInsteadOfStart: true);
        }

        if (state == SessionState.Stopping)
        {
            return new TrayMenuPresentation(
                TooltipText: "DeskMate · Stopping session",
                SessionActionLabel: "Stopping session…",
                CanInvokeSessionAction: false,
                StopInsteadOfStart: false);
        }

        return new TrayMenuPresentation(
            TooltipText: "DeskMate",
            SessionActionLabel: "Start Session",
            CanInvokeSessionAction: true,
            StopInsteadOfStart: false);
    }
}

/// <summary>
/// Owns Avalonia's built-in <see cref="TrayIcon"/> and <see cref="NativeMenu"/> on Windows desktops,
/// routing all user commands cleanly through <see cref="DesktopShellActionHandler"/> and failing closed
/// to <see cref="IsTrayAvailable"/> == <see langword="false"/> in headless or unsupported environments.
/// </summary>
public sealed class WindowsTrayIconHost : IDisposable
{
    private readonly Avalonia.Application _application;
    private readonly DesktopShellActionHandler _shellActions;
    private readonly Func<SessionState> _getSessionState;
    private readonly Action _startSessionFromTray;
    private TrayIcon? _trayIcon;
    private NativeMenuItem? _openItem;
    private NativeMenuItem? _sessionItem;
    private NativeMenuItem? _closeItem;
    private bool _stopInsteadOfStart;
    private bool _disposed;

    public WindowsTrayIconHost(
        Avalonia.Application application,
        DesktopShellActionHandler shellActions,
        Func<SessionState> getSessionState,
        Action startSessionFromTray,
        bool? allowSystemTrayOverride = null)
    {
        _application = application ?? throw new ArgumentNullException(nameof(application));
        _shellActions = shellActions ?? throw new ArgumentNullException(nameof(shellActions));
        _getSessionState = getSessionState ?? throw new ArgumentNullException(nameof(getSessionState));
        _startSessionFromTray = startSessionFromTray ?? throw new ArgumentNullException(nameof(startSessionFromTray));

        if (!(allowSystemTrayOverride ?? CanInitializeNativeTray(application)))
        {
            return;
        }

        InitializeTrayIcon();
    }

    /// <summary>Gets whether an active OS notification-area tray icon is available for Hide-to-tray restoration.</summary>
    public bool IsTrayAvailable { get; private set; }

    internal static bool CanInitializeNativeTray(Avalonia.Application application) =>
        OperatingSystem.IsWindows() &&
        application.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime &&
        application.PlatformSettings?.GetType().FullName?.Contains("Headless", StringComparison.OrdinalIgnoreCase) != true;

    private void InitializeTrayIcon()
    {
        try
        {
            var icon = LoadTrayWindowIcon();
            if (icon is null)
            {
                return;
            }

            _openItem = new NativeMenuItem("Open DeskMate");
            _openItem.Click += OnOpenClick;

            _sessionItem = new NativeMenuItem("Start Session");
            _sessionItem.Click += OnSessionActionClick;

            _closeItem = new NativeMenuItem("Close DeskMate");
            _closeItem.Click += OnCloseClick;

            var menu = new NativeMenu();
            menu.Items.Add(_openItem);
            menu.Items.Add(_sessionItem);
            menu.Items.Add(new NativeMenuItemSeparator());
            menu.Items.Add(_closeItem);

            _trayIcon = new TrayIcon
            {
                Icon = icon,
                ToolTipText = "DeskMate",
                Menu = menu,
                IsVisible = true
            };
            _trayIcon.Clicked += OnTrayIconClicked;

            TrayIcon.SetIcons(_application, [_trayIcon]);
            _shellActions.SessionStateChanged += OnSessionStateChanged;
            ApplySessionState(_getSessionState());
            IsTrayAvailable = _trayIcon.IsVisible;
        }
        catch
        {
            DisposeTrayIconResources();
            IsTrayAvailable = false;
        }
    }

    private static WindowIcon? LoadTrayWindowIcon()
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri("avares://DeskMate.App/Assets/Brand/DeskMateTaskbarIcon.ico"));
            return new WindowIcon(stream);
        }
        catch
        {
            return DeskMateWindowIcon.GetSharedIcon();
        }
    }

    private void OnTrayIconClicked(object? sender, EventArgs e) => _shellActions.OpenMainWindow();

    private void OnOpenClick(object? sender, EventArgs e) => _shellActions.OpenMainWindow();

    private void OnSessionActionClick(object? sender, EventArgs e)
    {
        if (_disposed || _shellActions.IsShuttingDown)
        {
            return;
        }

        if (_stopInsteadOfStart)
        {
            _shellActions.StopSession();
        }
        else
        {
            _startSessionFromTray();
        }
    }

    private void OnCloseClick(object? sender, EventArgs e)
    {
        if (_disposed || _shellActions.IsShuttingDown)
        {
            return;
        }

        _shellActions.RequestExitWithConfirmation();
    }

    private void OnSessionStateChanged(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            ApplySessionState(_getSessionState());
        }
        else
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (!_disposed)
                {
                    ApplySessionState(_getSessionState());
                }
            });
        }
    }

    private void ApplySessionState(SessionState state)
    {
        if (_disposed || _trayIcon is null || _sessionItem is null)
        {
            return;
        }

        var presentation = TrayMenuPresentation.FromSessionState(state);
        _stopInsteadOfStart = presentation.StopInsteadOfStart;
        _trayIcon.ToolTipText = presentation.TooltipText;
        _sessionItem.Header = presentation.SessionActionLabel;
        _sessionItem.IsEnabled = presentation.CanInvokeSessionAction;
    }

    private void DisposeTrayIconResources()
    {
        _shellActions.SessionStateChanged -= OnSessionStateChanged;

        if (_openItem is not null)
        {
            _openItem.Click -= OnOpenClick;
            _openItem = null;
        }

        if (_sessionItem is not null)
        {
            _sessionItem.Click -= OnSessionActionClick;
            _sessionItem = null;
        }

        if (_closeItem is not null)
        {
            _closeItem.Click -= OnCloseClick;
            _closeItem = null;
        }

        if (_trayIcon is not null)
        {
            var icon = _trayIcon;
            _trayIcon = null;
            icon.Clicked -= OnTrayIconClicked;
            try
            {
                icon.IsVisible = false;
                TrayIcon.SetIcons(_application, []);
            }
            catch
            {
                // Ignore teardown errors if the desktop lifetime is already exiting.
            }

            icon.Dispose();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        IsTrayAvailable = false;
        DisposeTrayIconResources();
    }
}
