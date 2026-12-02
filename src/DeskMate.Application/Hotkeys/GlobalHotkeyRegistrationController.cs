using DeskMate.Domain;

namespace DeskMate.Application.Hotkeys;

/// <summary>
/// Platform-agnostic state machine coordinating system-wide hotkey registration,
/// conflict rollback, temporary recording suspension, and clean disposal.
/// </summary>
public sealed class GlobalHotkeyRegistrationController : IGlobalHotkeyService
{
    public delegate bool RegisterBackendDelegate(SessionShortcut shortcut, out string? errorReason);

    private readonly Func<bool> _isReady;
    private readonly RegisterBackendDelegate _registerBackend;
    private readonly Action _unregisterBackend;
    private SessionShortcut? _desiredShortcut;
    private SessionShortcut? _registeredShortcut;
    private string? _lastRegistrationError;
    private bool _suspended;
    private bool _disposed;

    public GlobalHotkeyRegistrationController(
        bool isSupported,
        Func<bool> isReady,
        RegisterBackendDelegate registerBackend,
        Action unregisterBackend)
    {
        ArgumentNullException.ThrowIfNull(isReady);
        ArgumentNullException.ThrowIfNull(registerBackend);
        ArgumentNullException.ThrowIfNull(unregisterBackend);

        IsSupported = isSupported;
        _isReady = isReady;
        _registerBackend = registerBackend;
        _unregisterBackend = unregisterBackend;
    }

    public event EventHandler? HotkeyPressed;

    public event EventHandler<string>? RegistrationFailed;

    public bool IsSupported { get; }

    public SessionShortcut? RegisteredShortcut => _registeredShortcut;

    public string? LastRegistrationError => _lastRegistrationError;

    public bool IsSuspended => _suspended;

    /// <summary>
    /// Synchronizes backend registration when the underlying window handle becomes ready.
    /// </summary>
    public bool EnsureRegisteredWhenReady()
    {
        if (_disposed || !IsSupported || _suspended || !_isReady())
        {
            return true;
        }

        if (_desiredShortcut is not { } target)
        {
            return true;
        }

        if (_registeredShortcut is { } current && current == target)
        {
            return true;
        }

        return ApplyRegistration(target, restorePreviousOnFailure: false, raiseFailureEvent: true, out _);
    }

    public bool TryRegister(SessionShortcut shortcut, out string? errorReason)
    {
        if (_disposed)
        {
            errorReason = "Global hotkey service has been disposed.";
            return false;
        }

        if (!IsSupported)
        {
            _desiredShortcut = shortcut;
            _lastRegistrationError = null;
            errorReason = null;
            return true;
        }

        // Fast path: unchanged active shortcut with ready backend needs no re-registration.
        if (!_suspended &&
            _isReady() &&
            _registeredShortcut is { } current &&
            current == shortcut)
        {
            _desiredShortcut = shortcut;
            _lastRegistrationError = null;
            errorReason = null;
            return true;
        }

        if (!_isReady())
        {
            _desiredShortcut = shortcut;
            _lastRegistrationError = null;
            errorReason = null;
            return true;
        }

        if (_suspended)
        {
            // Probe candidate against the OS immediately so conflicts surface during recording,
            // then restore suspension until the user exits shortcut capture.
            if (!ApplyRegistration(shortcut, restorePreviousOnFailure: false, raiseFailureEvent: false, out errorReason))
            {
                return false;
            }

            UnregisterActiveOnly();
            _desiredShortcut = shortcut;
            _lastRegistrationError = null;
            errorReason = null;
            return true;
        }

        var succeeded = ApplyRegistration(shortcut, restorePreviousOnFailure: true, raiseFailureEvent: false, out errorReason);
        if (succeeded)
        {
            _desiredShortcut = shortcut;
        }

        return succeeded;
    }

    public void Unregister()
    {
        _desiredShortcut = null;
        _lastRegistrationError = null;
        UnregisterActiveOnly();
    }

    public void SetSuspended(bool suspended)
    {
        if (_disposed || _suspended == suspended)
        {
            return;
        }

        _suspended = suspended;
        if (suspended)
        {
            UnregisterActiveOnly();
            return;
        }

        if (IsSupported && _isReady() && _desiredShortcut is { } target)
        {
            ApplyRegistration(target, restorePreviousOnFailure: false, raiseFailureEvent: true, out _);
        }
    }

    /// <summary>Dispatches a trigger notification when an active hotkey fires.</summary>
    public bool NotifyHotkeyTriggered()
    {
        if (_disposed || _suspended || _registeredShortcut is null)
        {
            return false;
        }

        HotkeyPressed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _suspended = false;
        _desiredShortcut = null;
        _lastRegistrationError = null;
        UnregisterActiveOnly();
    }

    private bool ApplyRegistration(
        SessionShortcut target,
        bool restorePreviousOnFailure,
        bool raiseFailureEvent,
        out string? errorReason)
    {
        var previous = _registeredShortcut;
        UnregisterActiveOnly();

        if (_registerBackend(target, out errorReason))
        {
            _registeredShortcut = target;
            _lastRegistrationError = null;
            errorReason = null;
            return true;
        }

        errorReason = string.IsNullOrWhiteSpace(errorReason)
            ? $"{target} could not be registered system-wide."
            : errorReason;
        _lastRegistrationError = errorReason;

        if (restorePreviousOnFailure && previous is { } rollbackTarget && rollbackTarget != target)
        {
            if (_registerBackend(rollbackTarget, out _))
            {
                _registeredShortcut = rollbackTarget;
            }
        }

        if (raiseFailureEvent)
        {
            RegistrationFailed?.Invoke(this, errorReason);
        }

        return false;
    }

    private void UnregisterActiveOnly()
    {
        if (_registeredShortcut is null)
        {
            return;
        }

        _registeredShortcut = null;
        _unregisterBackend();
    }
}
