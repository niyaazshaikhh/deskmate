using System.IO.Pipes;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace DeskMate.App.Shell;

/// <summary>
/// Enforces single-instance execution per Windows user via a named <see cref="Mutex"/> and
/// signals the existing primary instance to restore cleanly over a <see cref="PipeOptions.CurrentUserOnly"/>
/// named pipe.
/// </summary>
public sealed class SingleInstanceCoordinator : IDisposable
{
    public const string ActivateMessage = "ACTIVATE";
    private const int DefaultConnectTimeoutMs = 1000;
    private const int MaxSignalBytes = 64;

    private static readonly object ProcessLockSync = new();
    private static readonly HashSet<string> ActiveProcessMutexNames = new(StringComparer.OrdinalIgnoreCase);

    private readonly Mutex _mutex;
    private readonly string _mutexName;
    private readonly string _pipeName;
    private readonly object _sync = new();
    private CancellationTokenSource? _listenCts;
    private Task? _listenTask;
    private bool _disposed;

    private SingleInstanceCoordinator(Mutex mutex, string mutexName, string pipeName)
    {
        _mutex = mutex;
        _mutexName = mutexName;
        _pipeName = pipeName;
    }

    public static (string MutexName, string PipeName) GetDefaultNamesForCurrentUser()
    {
        var userIdentity = ResolveCurrentUserIdentifier();
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(userIdentity)))[..32];
        return ($@"Local\DeskMate.App.SingleInstance.{hash}", $"DeskMate.App.SingleInstance.{hash}");
    }

    public static bool TryAcquireDefault(out SingleInstanceCoordinator? coordinator)
    {
        var (mutexName, pipeName) = GetDefaultNamesForCurrentUser();
        return TryAcquireOrSignalPrimary(mutexName, pipeName, out coordinator);
    }

    public static bool TryAcquireOrSignalPrimary(
        string mutexName,
        string pipeName,
        out SingleInstanceCoordinator? coordinator,
        int connectTimeoutMs = DefaultConnectTimeoutMs)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mutexName);
        ArgumentException.ThrowIfNullOrWhiteSpace(pipeName);

        lock (ProcessLockSync)
        {
            if (ActiveProcessMutexNames.Contains(mutexName))
            {
                TrySignalPrimary(pipeName, connectTimeoutMs);
                coordinator = null;
                return false;
            }
        }

        var mutex = new Mutex(initiallyOwned: true, mutexName, out var createdNew);
        var ownsMutex = createdNew;
        if (!ownsMutex)
        {
            try
            {
                ownsMutex = mutex.WaitOne(0, exitContext: false);
            }
            catch (AbandonedMutexException)
            {
                ownsMutex = true;
            }
        }

        if (ownsMutex)
        {
            lock (ProcessLockSync)
            {
                if (!ActiveProcessMutexNames.Add(mutexName))
                {
                    try
                    {
                        mutex.ReleaseMutex();
                    }
                    catch (ApplicationException)
                    {
                        // Ignore cross-thread release differences.
                    }

                    mutex.Dispose();
                    TrySignalPrimary(pipeName, connectTimeoutMs);
                    coordinator = null;
                    return false;
                }
            }

            coordinator = new SingleInstanceCoordinator(mutex, mutexName, pipeName);
            return true;
        }

        mutex.Dispose();
        TrySignalPrimary(pipeName, connectTimeoutMs);
        coordinator = null;
        return false;
    }

    public static bool TrySignalPrimary(string pipeName, int connectTimeoutMs = DefaultConnectTimeoutMs)
    {
        try
        {
            using var client = new NamedPipeClientStream(
                ".",
                pipeName,
                PipeDirection.Out,
                PipeOptions.CurrentUserOnly);
            client.Connect(Math.Max(50, connectTimeoutMs));
            var payload = Encoding.UTF8.GetBytes(ActivateMessage + "\n");
            client.Write(payload, 0, payload.Length);
            client.Flush();
            return true;
        }
        catch (Exception error) when (error is IOException or TimeoutException or UnauthorizedAccessException or ObjectDisposedException)
        {
            return false;
        }
    }

    public void StartListening(Action onActivateRequested)
    {
        ArgumentNullException.ThrowIfNull(onActivateRequested);
        lock (_sync)
        {
            if (_disposed || _listenTask is not null)
            {
                return;
            }

            _listenCts = new CancellationTokenSource();
            var token = _listenCts.Token;
            _listenTask = Task.Run(() => ListenLoopAsync(onActivateRequested, token), token);
        }
    }

    private async Task ListenLoopAsync(Action onActivateRequested, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(
                    _pipeName,
                    PipeDirection.In,
                    maxNumberOfServerInstances: 1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

                await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
                using var readCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                readCts.CancelAfter(TimeSpan.FromMilliseconds(500));

                var buffer = new byte[MaxSignalBytes];
                var read = await server.ReadAsync(buffer, readCts.Token).ConfigureAwait(false);
                if (read > 0)
                {
                    var command = Encoding.UTF8.GetString(buffer, 0, read).Trim();
                    if (string.Equals(command, ActivateMessage, StringComparison.Ordinal))
                    {
                        onActivateRequested();
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ObjectDisposedException or OperationCanceledException)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                try
                {
                    await Task.Delay(50, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    private static string ResolveCurrentUserIdentifier()
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var identity = WindowsIdentity.GetCurrent();
                if (identity.User?.Value is { Length: > 0 } sid)
                {
                    return sid;
                }
            }
            catch
            {
                // Fall back cleanly to domain/user below.
            }
        }

        return $"{Environment.UserDomainName}\\{Environment.UserName}";
    }

    public void Dispose()
    {
        CancellationTokenSource? cts;
        Task? listenTask;
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            cts = _listenCts;
            listenTask = _listenTask;
            _listenCts = null;
            _listenTask = null;
        }

        if (cts is not null)
        {
            try
            {
                cts.Cancel();
            }
            catch
            {
                // Ignore cancellation race during teardown.
            }

            if (listenTask is not null)
            {
                try
                {
                    listenTask.Wait(TimeSpan.FromMilliseconds(500));
                }
                catch
                {
                    // Shutdown timeout is best-effort.
                }
            }

            cts.Dispose();
        }

        try
        {
            _mutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // Dispose may run on a thread different from the acquiring STAThread in tests.
        }
        finally
        {
            lock (ProcessLockSync)
            {
                ActiveProcessMutexNames.Remove(_mutexName);
            }

            _mutex.Dispose();
        }
    }
}
