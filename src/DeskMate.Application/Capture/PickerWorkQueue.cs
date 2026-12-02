namespace DeskMate.Application.Capture;

/// <summary>Bounds picker work across dialogs and holds off new work during a capture handoff.</summary>
public sealed class PickerWorkQueue
{
    private readonly Lock _sync = new();
    private readonly SemaphoreSlim _slots = new(4, 4);
    private readonly HashSet<Task> _pending = [];
    private CancellationTokenSource? _generation;
    private bool _admissionClosed;

    public Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct)
    {
        lock (_sync)
        {
            if (_admissionClosed)
            {
                return Task.FromCanceled<T>(new CancellationToken(canceled: true));
            }

            var generation = _generation ??= new CancellationTokenSource();
            var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, generation.Token);
            var task = RunWithSlotAsync(operation, generation.Token, linked.Token);
            _pending.Add(task);
            return UntrackAsync(task, linked);
        }
    }

    public async Task<IDisposable?> DrainPendingWorkAsync(TimeSpan timeout)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(timeout, TimeSpan.Zero);

        Task pending;
        CancellationTokenSource? generation;
        lock (_sync)
        {
            if (_admissionClosed)
            {
                return null;
            }

            _admissionClosed = true;
            pending = Task.WhenAll(_pending);
            generation = _generation;
            _generation = null;
        }

        var lease = new AdmissionLease(this);
        try
        {
            await CancelAndObserveAsync(pending, generation).WaitAsync(timeout).ConfigureAwait(false);
            return lease;
        }
        catch (TimeoutException)
        {
            lease.Dispose();
            return null;
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    private async Task<T> RunWithSlotAsync<T>(
        Func<CancellationToken, Task<T>> operation, CancellationToken generation, CancellationToken ct)
    {
        await _slots.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            generation.ThrowIfCancellationRequested();
            ct.ThrowIfCancellationRequested();
            var result = await operation(ct).ConfigureAwait(false);
            generation.ThrowIfCancellationRequested();
            ct.ThrowIfCancellationRequested();
            return result;
        }
        finally
        {
            _slots.Release();
        }
    }

    private async Task<T> UntrackAsync<T>(Task<T> task, CancellationTokenSource linked)
    {
        try
        {
            return await task.ConfigureAwait(false);
        }
        finally
        {
            linked.Dispose();
            lock (_sync)
            {
                _pending.Remove(task);
                if (_pending.Count == 0)
                {
                    _generation?.Dispose();
                    _generation = null;
                }
            }
        }
    }

    private static async Task CancelAndObserveAsync(Task pending, CancellationTokenSource? generation)
    {
        using (generation)
        {
            try
            {
                await Task.WhenAll(pending, generation?.CancelAsync() ?? Task.CompletedTask).ConfigureAwait(false);
            }
            catch
            {
                // A completed failed or cancelled worker is also drained. Its caller handles the outcome.
            }
        }
    }

    private sealed class AdmissionLease(PickerWorkQueue queue) : IDisposable
    {
        private PickerWorkQueue? _queue = queue;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _queue, null) is { } owner)
            {
                lock (owner._sync)
                {
                    owner._admissionClosed = false;
                }
            }
        }
    }
}
