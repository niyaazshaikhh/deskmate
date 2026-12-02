using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Threading;
using DeskMate.Application.Hotkeys;
using DeskMate.Domain;

namespace DeskMate.App.Hotkeys;

/// <summary>
/// Windows desktop implementation of <see cref="IGlobalHotkeyService"/> backed by Win32
/// <c>RegisterHotKey</c>/<c>UnregisterHotKey</c> and an Avalonia <see cref="Win32Properties"/> WndProc hook
/// so the configured <c>Ctrl + Alt + &lt;key&gt;</c> shortcut triggers while open, minimized, hidden to tray,
/// or when another application is focused.
/// </summary>
public sealed class WindowsGlobalHotkeyService : IGlobalHotkeyService
{
    private const int HotkeyId = 0x444D;
    private const uint WmHotkey = 0x0312;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModNoRepeat = 0x4000;
    private const int ErrorHotkeyAlreadyRegistered = 1409;

    private readonly GlobalHotkeyRegistrationController _controller;
    private readonly Win32Properties.CustomWndProcHookCallback _wndProcHook;
    private readonly Action _dispatchTriggered;
    private Window? _attachedWindow;
    private IntPtr _hwnd;
    private bool _hookInstalled;
    private bool _disposed;

    public WindowsGlobalHotkeyService()
    {
        _wndProcHook = OnWndProc;
        _controller = new GlobalHotkeyRegistrationController(
            isSupported: OperatingSystem.IsWindows(),
            isReady: () => OperatingSystem.IsWindows() && _hwnd != IntPtr.Zero,
            registerBackend: RegisterWin32Hotkey,
            unregisterBackend: UnregisterWin32Hotkey);
        _dispatchTriggered = NotifyControllerTriggered;
        _controller.HotkeyPressed += OnControllerHotkeyPressed;
        _controller.RegistrationFailed += OnControllerRegistrationFailed;
    }

    private void NotifyControllerTriggered() => _controller.NotifyHotkeyTriggered();

    public event EventHandler? HotkeyPressed;

    public event EventHandler<string>? RegistrationFailed;

    public bool IsSupported => _controller.IsSupported;

    public SessionShortcut? RegisteredShortcut => _controller.RegisteredShortcut;

    public string? LastRegistrationError => _controller.LastRegistrationError;

    /// <summary>
    /// Attaches the Win32 WndProc hook to <paramref name="window"/> so <c>WM_HOTKEY</c>
    /// messages continue arriving when <paramref name="window"/> is minimized or hidden to the system tray.
    /// </summary>
    public void AttachWindow(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (_disposed || !OperatingSystem.IsWindows())
        {
            return;
        }

        if (ReferenceEquals(_attachedWindow, window))
        {
            RefreshHandleAndRegister();
            return;
        }

        DetachWindow();
        _attachedWindow = window;
        window.Opened += OnAttachedWindowOpened;
        window.Closed += OnAttachedWindowClosed;

        if (!_hookInstalled)
        {
            Win32Properties.AddWndProcHookCallback(window, _wndProcHook);
            _hookInstalled = true;
        }

        RefreshHandleAndRegister();
    }

    public bool TryRegister(SessionShortcut shortcut, out string? errorReason) =>
        _controller.TryRegister(shortcut, out errorReason);

    public void Unregister() => _controller.Unregister();

    public void SetSuspended(bool suspended) => _controller.SetSuspended(suspended);

    /// <summary>
    /// Maps a validated <see cref="SessionShortcut.Key"/> (<c>A–Z</c> or <c>0–9</c>) to its Win32 virtual-key code.
    /// </summary>
    public static bool TryGetWin32VirtualKey(char key, out uint virtualKey)
    {
        var normalized = char.ToUpperInvariant(key);
        if (normalized is (>= 'A' and <= 'Z') or (>= '0' and <= '9'))
        {
            virtualKey = normalized;
            return true;
        }

        virtualKey = 0;
        return false;
    }

    public static string FormatWin32RegistrationError(SessionShortcut shortcut, int win32ErrorCode) =>
        win32ErrorCode == ErrorHotkeyAlreadyRegistered
            ? $"{shortcut} is already in use by another app or Windows shortcut. Choose a different shortcut."
            : $"Unable to register {shortcut} system-wide (Windows error {win32ErrorCode}). Choose a different shortcut.";

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _controller.Dispose();
        DetachWindow();
        _controller.HotkeyPressed -= OnControllerHotkeyPressed;
        _controller.RegistrationFailed -= OnControllerRegistrationFailed;
    }

    private void OnAttachedWindowOpened(object? sender, EventArgs e) =>
        RefreshHandleAndRegister();

    private void OnAttachedWindowClosed(object? sender, EventArgs e)
    {
        _controller.Unregister();
        DetachWindow();
    }

    private void RefreshHandleAndRegister()
    {
        if (_disposed || _attachedWindow is null)
        {
            return;
        }

        var handle = _attachedWindow.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        _hwnd = handle;
        _controller.EnsureRegisteredWhenReady();
    }

    private void DetachWindow()
    {
        if (_attachedWindow is null)
        {
            _hwnd = IntPtr.Zero;
            return;
        }

        _attachedWindow.Opened -= OnAttachedWindowOpened;
        _attachedWindow.Closed -= OnAttachedWindowClosed;
        if (_hookInstalled)
        {
            Win32Properties.RemoveWndProcHookCallback(_attachedWindow, _wndProcHook);
            _hookInstalled = false;
        }

        _attachedWindow = null;
        _hwnd = IntPtr.Zero;
    }

    private bool RegisterWin32Hotkey(SessionShortcut shortcut, out string? errorReason)
    {
        if (_hwnd == IntPtr.Zero)
        {
            errorReason = "Main window handle is not initialized.";
            return false;
        }

        if (!TryGetWin32VirtualKey(shortcut.Key, out var virtualKey))
        {
            errorReason = $"{shortcut} is not a supported global hotkey.";
            return false;
        }

        if (RegisterHotKey(_hwnd, HotkeyId, ModControl | ModAlt | ModNoRepeat, virtualKey))
        {
            errorReason = null;
            return true;
        }

        var lastError = Marshal.GetLastWin32Error();
        errorReason = FormatWin32RegistrationError(shortcut, lastError);
        return false;
    }

    private void UnregisterWin32Hotkey()
    {
        if (_hwnd == IntPtr.Zero)
        {
            return;
        }

        _ = UnregisterHotKey(_hwnd, HotkeyId);
    }

    private IntPtr OnWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_disposed || msg != WmHotkey || wParam != new IntPtr(HotkeyId))
        {
            return IntPtr.Zero;
        }

        handled = true;
        Dispatcher.UIThread.Post(_dispatchTriggered);
        return IntPtr.Zero;
    }

    private void OnControllerHotkeyPressed(object? sender, EventArgs e) =>
        HotkeyPressed?.Invoke(this, EventArgs.Empty);

    private void OnControllerRegistrationFailed(object? sender, string message) =>
        RegistrationFailed?.Invoke(this, message);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
