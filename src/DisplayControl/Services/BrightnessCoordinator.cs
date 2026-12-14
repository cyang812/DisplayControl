using DisplayControl.Models;

namespace DisplayControl.Services;

public sealed record BrightnessSnapshot(
    int? InternalPercent,
    IReadOnlyList<ExternalMonitorInfo> ExternalMonitors,
    bool IsProbingExternal);

public sealed class BrightnessCoordinator : IAsyncDisposable
{
    private const string InternalTargetKey = "__internal__";
    private static readonly TimeSpan[] DefaultRetryDelays =
    [
        TimeSpan.FromMilliseconds(300),
        TimeSpan.FromMilliseconds(900),
        TimeSpan.FromMilliseconds(1800)
    ];

    private readonly IBrightnessHardwareGateway _gateway;
    private readonly TimeSpan[] _retryDelays;
    private readonly CoalescingBrightnessWriter _writer;
    private readonly object _refreshLock = new();

    private CancellationTokenSource? _activeRefreshCts;
    private long _refreshGeneration;
    private bool _disposed;
    private volatile BrightnessSnapshot _current = new(null, [], false);

    public event Action<BrightnessSnapshot>? StateChanged;

    public BrightnessSnapshot Current => _current;

    public BrightnessCoordinator(
        IBrightnessHardwareGateway gateway,
        TimeSpan[]? retryDelays = null,
        TimeSpan? minWriteInterval = null)
    {
        ArgumentNullException.ThrowIfNull(gateway);
        _gateway = gateway;
        _retryDelays = retryDelays ?? DefaultRetryDelays;
        _writer = new CoalescingBrightnessWriter(WriteTargetAsync, minWriteInterval ?? TimeSpan.FromMilliseconds(50));
    }

    public async Task RefreshAsync(DisplayTopologyMode mode, CancellationToken ct = default)
    {
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        CancellationToken token;
        long generation;

        lock (_refreshLock)
        {
            if (_disposed)
            {
                return;
            }

            _activeRefreshCts?.Cancel();
            _activeRefreshCts = linkedCts;
            generation = ++_refreshGeneration;
            token = linkedCts.Token;
        }

        try
        {
            int? internalPct = await Task.Run(() =>
                mode == DisplayTopologyMode.External ? null : _gateway.GetInternalBrightnessPercent(), token)
                .ConfigureAwait(false);

            if (!IsGenerationCurrent(generation))
            {
                return;
            }

            if (mode == DisplayTopologyMode.Internal)
            {
                await Task.Run(_gateway.ReleaseExternalHandles, token).ConfigureAwait(false);
                PublishIfCurrent(generation, new BrightnessSnapshot(internalPct, [], false));
                return;
            }

            var externals = await Task.Run(_gateway.ProbeExternalMonitors, token).ConfigureAwait(false);
            if (!IsGenerationCurrent(generation))
            {
                if (externals.Count > 0)
                {
                    await Task.Run(_gateway.ReleaseExternalHandles, CancellationToken.None).ConfigureAwait(false);
                }

                return;
            }

            if (externals.Count > 0 || _retryDelays.Length == 0)
            {
                PublishIfCurrent(generation, new BrightnessSnapshot(internalPct, externals, false));
                return;
            }

            PublishIfCurrent(generation, new BrightnessSnapshot(internalPct, [], true));

            foreach (var delay in _retryDelays)
            {
                await Task.Delay(delay, token).ConfigureAwait(false);
                externals = await Task.Run(_gateway.ProbeExternalMonitors, token).ConfigureAwait(false);
                if (!IsGenerationCurrent(generation))
                {
                    if (externals.Count > 0)
                    {
                        await Task.Run(_gateway.ReleaseExternalHandles, CancellationToken.None).ConfigureAwait(false);
                    }

                    return;
                }

                if (externals.Count > 0)
                {
                    PublishIfCurrent(generation, new BrightnessSnapshot(internalPct, externals, false));
                    return;
                }
            }

            PublishIfCurrent(generation, new BrightnessSnapshot(internalPct, [], false));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Superseded by a newer RefreshAsync call.
        }
        finally
        {
            lock (_refreshLock)
            {
                if (ReferenceEquals(_activeRefreshCts, linkedCts))
                {
                    _activeRefreshCts = null;
                }
            }
        }
    }

    public void SetExternalBrightness(string monitorId, int percent)
    {
        if (string.IsNullOrWhiteSpace(monitorId))
        {
            return;
        }

        var clamped = BrightnessNormalizer.ClampPercent(percent);
        var snap = _current;
        var updatedList = snap.ExternalMonitors
            .Select(m => m.Id == monitorId ? m with { CurrentPercent = clamped } : m)
            .ToArray();
        _current = snap with { ExternalMonitors = updatedList };

        _writer.Enqueue(monitorId, clamped);
    }

    public void SetInternalBrightness(int percent)
    {
        var clamped = BrightnessNormalizer.ClampPercent(percent);
        _current = _current with { InternalPercent = clamped };
        _writer.Enqueue(InternalTargetKey, clamped);
    }

    public Task FlushPendingWritesAsync(CancellationToken ct = default) => _writer.FlushAsync(ct);

    private ValueTask WriteTargetAsync(string targetKey, int percent, CancellationToken ct)
    {
        if (targetKey == InternalTargetKey)
        {
            _gateway.SetInternalBrightnessPercent(percent);
        }
        else
        {
            _gateway.SetExternalBrightnessPercent(targetKey, percent);
        }

        return ValueTask.CompletedTask;
    }

    private bool IsGenerationCurrent(long generation)
    {
        lock (_refreshLock)
        {
            return !_disposed && generation == _refreshGeneration;
        }
    }

    private void PublishIfCurrent(long generation, BrightnessSnapshot snapshot)
    {
        lock (_refreshLock)
        {
            if (_disposed || generation != _refreshGeneration)
            {
                return;
            }

            _current = snapshot;
        }

        StateChanged?.Invoke(snapshot);
    }

    public async ValueTask DisposeAsync()
    {
        lock (_refreshLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _refreshGeneration++;
            _activeRefreshCts?.Cancel();
            _activeRefreshCts = null;
        }

        await _writer.DisposeAsync().ConfigureAwait(false);
        _gateway.Dispose();
    }
}
