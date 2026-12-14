namespace DisplayControl.Services;

public sealed class CoalescingBrightnessWriter : IAsyncDisposable
{
    private readonly Func<string, int, CancellationToken, ValueTask> _writeAction;
    private readonly TimeSpan _minInterval;
    private readonly object _lock = new();
    private readonly Dictionary<string, int> _pending = new(StringComparer.Ordinal);
    private readonly List<TaskCompletionSource> _flushWaiters = [];
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _workerTask;

    private TaskCompletionSource _wakeSignal = CreateWakeSource();
    private bool _inFlight;
    private bool _disposed;

    public CoalescingBrightnessWriter(
        Func<string, int, CancellationToken, ValueTask> writeAction,
        TimeSpan minInterval)
    {
        ArgumentNullException.ThrowIfNull(writeAction);
        _writeAction = writeAction;
        _minInterval = minInterval < TimeSpan.Zero ? TimeSpan.Zero : minInterval;
        _workerTask = Task.Run(WorkerLoopAsync);
    }

    public void Enqueue(string targetId, int percent)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetId);
        var clamped = BrightnessNormalizer.ClampPercent(percent);

        TaskCompletionSource toSignal;
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _pending[targetId] = clamped;
            toSignal = _wakeSignal;
        }

        toSignal.TrySetResult();
    }

    public Task FlushAsync(CancellationToken ct = default)
    {
        TaskCompletionSource waiter;
        lock (_lock)
        {
            if (_disposed || (_pending.Count == 0 && !_inFlight))
            {
                return Task.CompletedTask;
            }

            waiter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _flushWaiters.Add(waiter);
        }

        if (ct.CanBeCanceled)
        {
            ct.Register(() => waiter.TrySetCanceled(ct));
        }

        return waiter.Task;
    }

    private async Task WorkerLoopAsync()
    {
        var token = _cts.Token;
        while (!token.IsCancellationRequested)
        {
            Task waitTask;
            string? nextKey = null;
            int nextValue = 0;

            lock (_lock)
            {
                if (_pending.Count > 0)
                {
                    foreach (var kvp in _pending)
                    {
                        nextKey = kvp.Key;
                        nextValue = kvp.Value;
                        break;
                    }

                    _pending.Remove(nextKey!);
                    _inFlight = true;
                    waitTask = Task.CompletedTask;
                }
                else
                {
                    _inFlight = false;
                    NotifyFlushWaitersUnsafe();
                    if (_disposed)
                    {
                        return;
                    }

                    _wakeSignal = CreateWakeSource();
                    waitTask = _wakeSignal.Task;
                }
            }

            if (nextKey is null)
            {
                try
                {
                    await waitTask.WaitAsync(token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                continue;
            }

            try
            {
                await _writeAction(nextKey, nextValue, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                break;
            }
            catch
            {
                // Keep writer loop alive on transient DDC/CI or IOCTL errors.
            }

            if (_minInterval > TimeSpan.Zero && !token.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(_minInterval, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }

        lock (_lock)
        {
            _inFlight = false;
            NotifyFlushWaitersUnsafe();
        }
    }

    private void NotifyFlushWaitersUnsafe()
    {
        if (_flushWaiters.Count == 0)
        {
            return;
        }

        var snapshot = _flushWaiters.ToArray();
        _flushWaiters.Clear();
        foreach (var w in snapshot)
        {
            w.TrySetResult();
        }
    }

    private static TaskCompletionSource CreateWakeSource()
        => new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async ValueTask DisposeAsync()
    {
        TaskCompletionSource wake;
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            wake = _wakeSignal;
        }

        wake.TrySetResult();
        await _cts.CancelAsync().ConfigureAwait(false);
        try
        {
            await _workerTask.ConfigureAwait(false);
        }
        catch
        {
        }

        _cts.Dispose();
    }
}
