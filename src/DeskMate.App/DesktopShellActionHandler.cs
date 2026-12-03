using Avalonia.Input;
using DeskMate.Domain.Session;

namespace DeskMate.App;

/// <summary>Determines whether pointer input on the session overlay should initiate native drag movement.</summary>
public static class OverlayPointerPolicy
{
    public static bool ShouldBeginDrag(
        PointerUpdateKind updateKind,
        bool isLeftButtonPressed,
        bool isAlreadyDragging) =>
        !isAlreadyDragging &&
        updateKind == PointerUpdateKind.LeftButtonPressed &&
        isLeftButtonPressed;
}

/// <summary>Shared session-stop eligibility shared across Home, keyboard shortcut, overlay menu, and tray.</summary>
public static class ShellSessionPolicy
{
    public static bool CanStopSession(SessionState sessionState, bool isTemporaryPreview = false) =>
        !isTemporaryPreview &&
        sessionState is SessionState.Active or SessionState.Connecting or SessionState.Interrupted;
}

/// <summary>Abstraction over shell window, session, and lifetime operations used by <see cref="DesktopShellActionHandler"/>.</summary>
public interface IDesktopShellHost
{
    SessionState CurrentSessionState { get; }
    bool HasLiveSystemTray { get; }

    void ShowRestoreAndActivateMainWindow();
    void EnsureMainWindowVisibleIfNoTray();
    bool StopActiveOrConnectingSession();
    void FinalizeSessionForShutdown();
    void CloseAllWindowsAndShutdown();
    void ConfirmCloseOrShutdown() => CloseAllWindowsAndShutdown();
}

/// <summary>
/// Single reusable desktop shell action handler invoked by <see cref="MainWindow"/>,
/// <see cref="Views.HomeView"/>, <see cref="Views.Overlay.SessionOverlayWindow"/>, and future Phase 4 tray/hotkey integrations.
/// </summary>
public sealed class DesktopShellActionHandler
{
    private readonly IDesktopShellHost _host;
    private readonly object _cleanupLock = new();
    private readonly List<Action> _shutdownCleanupHooks = [];

    public DesktopShellActionHandler(IDesktopShellHost host)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
    }

    public event EventHandler? SessionStateChanged;

    public bool IsShuttingDown { get; private set; }

    public bool HasLiveSystemTray => _host.HasLiveSystemTray;

    public bool CanStopSession => ShellSessionPolicy.CanStopSession(_host.CurrentSessionState);

    public bool CanStopForOverlay(bool isTemporaryPreview) =>
        ShellSessionPolicy.CanStopSession(_host.CurrentSessionState, isTemporaryPreview);

    public void NotifySessionStateChanged() => SessionStateChanged?.Invoke(this, EventArgs.Empty);

    public void OpenMainWindow()
    {
        if (IsShuttingDown)
        {
            return;
        }

        _host.ShowRestoreAndActivateMainWindow();
    }

    public bool StopSession(bool isTemporaryPreview = false)
    {
        if (IsShuttingDown || !CanStopForOverlay(isTemporaryPreview))
        {
            return false;
        }

        return _host.StopActiveOrConnectingSession();
    }

    public void EnsureMainWindowVisibleIfNoTray()
    {
        if (!IsShuttingDown && !_host.HasLiveSystemTray)
        {
            _host.EnsureMainWindowVisibleIfNoTray();
        }
    }

    /// <summary>
    /// Registers a resource teardown callback (for Phase 4 capture, global hotkeys, and tray icon cleanup)
    /// executed once during <see cref="CloseApplicationCompletely"/> or final shell teardown.
    /// </summary>
    public void RegisterShutdownCleanup(Action cleanup)
    {
        ArgumentNullException.ThrowIfNull(cleanup);
        lock (_cleanupLock)
        {
            _shutdownCleanupHooks.Add(cleanup);
        }
    }

    /// <summary>Runs registered shutdown cleanup hooks at most once while isolating individual failures.</summary>
    public void RunRegisteredCleanupHooksOnce()
    {
        Action[] hooks;
        lock (_cleanupLock)
        {
            if (_shutdownCleanupHooks.Count == 0)
            {
                return;
            }

            hooks = _shutdownCleanupHooks.ToArray();
            _shutdownCleanupHooks.Clear();
        }

        foreach (var hook in hooks)
        {
            try
            {
                hook();
            }
            catch
            {
                // Keep shutdown teardown deterministic even if one subsystem throws during disposal.
            }
        }
    }

    public void RequestExitWithConfirmation()
    {
        if (IsShuttingDown)
        {
            return;
        }

        if (_host.CurrentSessionState is SessionState.Active or SessionState.Connecting)
        {
            _host.ConfirmCloseOrShutdown();
            return;
        }

        CloseApplicationCompletely();
    }

    /// <summary>
    /// Unconditionally stops active/connecting sessions, disposes registered resources,
    /// closes all open DeskMate windows, and shuts down the desktop application regardless of <c>HideToTray</c>.
    /// </summary>
    public void CloseApplicationCompletely()
    {
        if (IsShuttingDown)
        {
            return;
        }

        IsShuttingDown = true;

        try
        {
            _host.FinalizeSessionForShutdown();
        }
        finally
        {
            RunRegisteredCleanupHooksOnce();
            _host.CloseAllWindowsAndShutdown();
        }
    }
}
