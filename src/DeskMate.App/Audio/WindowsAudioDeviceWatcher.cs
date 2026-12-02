using DeskMate.Application.Audio;
using NAudio.CoreAudioApi;

namespace DeskMate.App.Audio;

internal sealed class WindowsAudioDeviceWatcher : IDisposable
{
    internal const int DeviceInvalidated = unchecked((int)0x88890004);
    private readonly object _gate = new();
    private readonly AudioEndpointChangeDebouncer _changes;
    private MMDeviceEnumerator? _enumerator;
    private MMDeviceNotificationClient? _notifications;
    private bool _disposed;

    internal WindowsAudioDeviceWatcher() => _changes = new(() => Changed?.Invoke(this, EventArgs.Empty));

    internal event EventHandler? Changed;

    internal void EnsureStarted()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        lock (_gate)
        {
            if (_disposed || _notifications is not null)
            {
                return;
            }

            try
            {
                _enumerator = new MMDeviceEnumerator();
                // This public wrapper owns IMMNotificationClient registration in NAudio 3.3.
                var notifications = _enumerator.CreateNotificationClient(useSynchronizationContext: false);
                notifications.DefaultDeviceChanged += OnEndpointChanged;
                notifications.DeviceStateChanged += OnEndpointChanged;
                notifications.DeviceAdded += OnEndpointChanged;
                notifications.DeviceRemoved += OnEndpointChanged;
                _notifications = notifications;
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                _enumerator?.Dispose();
                _enumerator = null;
            }
        }
    }

    private void OnEndpointChanged(object? sender, EventArgs e) => RefreshSoon();

    internal void RefreshSoon() => _changes.Notify();

    internal static MMDevice? ResolveDefault(DataFlow flow, bool voiceCallMode)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        using var devices = new MMDeviceEnumerator();
        foreach (var role in AudioEndpointRolePolicy.GetPriority(voiceCallMode))
        {
            var windowsRole = role switch
            {
                AudioEndpointRole.Multimedia => Role.Multimedia,
                AudioEndpointRole.Communications => Role.Communications,
                _ => Role.Console
            };
            if (devices.TryGetDefaultAudioEndpoint(flow, windowsRole, out var device))
            {
                return device;
            }
        }

        return null;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _changes.Dispose();
            if (_notifications is { } notifications)
            {
                notifications.DefaultDeviceChanged -= OnEndpointChanged;
                notifications.DeviceStateChanged -= OnEndpointChanged;
                notifications.DeviceAdded -= OnEndpointChanged;
                notifications.DeviceRemoved -= OnEndpointChanged;
                notifications.Dispose();
                _notifications = null;
            }

            _enumerator?.Dispose();
            _enumerator = null;
        }
    }
}
