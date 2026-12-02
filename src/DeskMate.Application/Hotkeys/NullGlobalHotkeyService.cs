using DeskMate.Domain;

namespace DeskMate.Application.Hotkeys;

/// <summary>
/// No-op <see cref="IGlobalHotkeyService"/> used on unsupported platforms and in headless tests.
/// </summary>
public sealed class NullGlobalHotkeyService : IGlobalHotkeyService
{
    public static NullGlobalHotkeyService Instance { get; } = new();

    private NullGlobalHotkeyService()
    {
    }

    public event EventHandler? HotkeyPressed
    {
        add { }
        remove { }
    }

    public event EventHandler<string>? RegistrationFailed
    {
        add { }
        remove { }
    }

    public bool IsSupported => false;

    public SessionShortcut? RegisteredShortcut => null;

    public string? LastRegistrationError => null;

    public bool TryRegister(SessionShortcut shortcut, out string? errorReason)
    {
        errorReason = null;
        return true;
    }

    public void Unregister()
    {
    }

    public void SetSuspended(bool suspended)
    {
    }

    public void Dispose()
    {
    }
}
