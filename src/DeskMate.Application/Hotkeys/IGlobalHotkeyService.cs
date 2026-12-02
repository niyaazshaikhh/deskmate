using DeskMate.Domain;

namespace DeskMate.Application.Hotkeys;

/// <summary>
/// OS-independent abstraction for registering and receiving DeskMate's system-wide
/// session toggle shortcut across desktop environments.
/// </summary>
public interface IGlobalHotkeyService : IDisposable
{
    /// <summary>Raised when the registered system-wide session hotkey is triggered.</summary>
    event EventHandler? HotkeyPressed;

    /// <summary>Raised when an asynchronous or deferred hotkey registration fails.</summary>
    event EventHandler<string>? RegistrationFailed;

    /// <summary>Whether system-wide hotkey registration is supported on the current host.</summary>
    bool IsSupported { get; }

    /// <summary>The currently active system-wide shortcut, or <see langword="null"/> when inactive or suspended.</summary>
    SessionShortcut? RegisteredShortcut { get; }

    /// <summary>Most recent registration conflict or failure message, if any.</summary>
    string? LastRegistrationError { get; }

    /// <summary>
    /// Attempts to register <paramref name="shortcut"/> system-wide.
    /// Restores the previously active shortcut when registration fails (for example due to an OS conflict).
    /// </summary>
    bool TryRegister(SessionShortcut shortcut, out string? errorReason);

    /// <summary>Unregisters any active system-wide hotkey without altering saved settings.</summary>
    void Unregister();

    /// <summary>
    /// Temporarily suspends OS-wide hotkey interception (such as during in-app shortcut capture)
    /// and re-registers the configured shortcut when resumed.
    /// </summary>
    void SetSuspended(bool suspended);
}
