using DisplayControl.Models;
using DisplayControl.Services;

namespace DisplayControl.Tests;

public class BrightnessCoordinatorTests
{
    [Fact]
    public async Task RefreshAsync_WhenExtendJustActivated_RetriesUntilExternalMonitorAppears()
    {
        int attempts = 0;
        var hw = new FakeBrightnessGateway
        {
            InternalPercent = 93,
            OnProbeExternal = () => ++attempts < 3
                ? []
                : [new ExternalMonitorInfo("GSM7706", "LG HDR 4K", 100, 40)]
        };

        await using var coord = new BrightnessCoordinator(
            hw,
            retryDelays: [TimeSpan.FromMilliseconds(15), TimeSpan.FromMilliseconds(30), TimeSpan.FromMilliseconds(50)]);

        await coord.RefreshAsync(DisplayTopologyMode.Extend);

        Assert.Equal(3, attempts);
        Assert.False(coord.Current.IsProbingExternal);
        Assert.Single(coord.Current.ExternalMonitors);
        Assert.Equal("LG HDR 4K", coord.Current.ExternalMonitors[0].FriendlyName);
        Assert.Equal(40, coord.Current.ExternalMonitors[0].CurrentPercent);
        Assert.Equal(93, coord.Current.InternalPercent);
    }

    [Fact]
    public async Task RefreshAsync_WhenInternalOnlyMode_DoesNotProbeExternalAndClearsCachedHandles()
    {
        int externalProbeCalls = 0;
        var hw = new FakeBrightnessGateway
        {
            InternalPercent = 80,
            OnProbeExternal = () =>
            {
                externalProbeCalls++;
                return [new ExternalMonitorInfo("GSM7706", "LG HDR 4K", 100, 40)];
            }
        };

        await using var coord = new BrightnessCoordinator(hw);
        await coord.RefreshAsync(DisplayTopologyMode.Internal);

        Assert.Equal(0, externalProbeCalls);
        Assert.Equal(1, hw.ReleaseExternalCalls);
        Assert.Empty(coord.Current.ExternalMonitors);
        Assert.Equal(80, coord.Current.InternalPercent);
    }

    [Fact]
    public async Task SetExternalAndInternalBrightness_DispatchesIndependently()
    {
        var hw = new FakeBrightnessGateway
        {
            InternalPercent = 75,
            OnProbeExternal = () => [new ExternalMonitorInfo("GSM7706", "LG HDR 4K", 100, 40)]
        };

        await using var coord = new BrightnessCoordinator(hw, minWriteInterval: TimeSpan.FromMilliseconds(5));
        await coord.RefreshAsync(DisplayTopologyMode.Extend);

        coord.SetExternalBrightness("GSM7706", 65);
        coord.SetInternalBrightness(50);
        await coord.FlushPendingWritesAsync();

        Assert.Equal([("GSM7706", 65)], hw.ExternalWrites);
        Assert.Equal([50], hw.InternalWrites);
    }

    private sealed class FakeBrightnessGateway : IBrightnessHardwareGateway
    {
        public int? InternalPercent { get; set; }
        public Func<IReadOnlyList<ExternalMonitorInfo>> OnProbeExternal { get; set; } = () => [];
        public List<(string Id, int Percent)> ExternalWrites { get; } = [];
        public List<int> InternalWrites { get; } = [];
        public int ReleaseExternalCalls { get; private set; }

        public IReadOnlyList<ExternalMonitorInfo> ProbeExternalMonitors() => OnProbeExternal();

        public void ReleaseExternalHandles() => ReleaseExternalCalls++;

        public bool SetExternalBrightnessPercent(string id, int percent)
        {
            lock (ExternalWrites) ExternalWrites.Add((id, percent));
            return true;
        }

        public int? GetInternalBrightnessPercent() => InternalPercent;

        public bool SetInternalBrightnessPercent(int percent)
        {
            lock (InternalWrites) InternalWrites.Add(percent);
            InternalPercent = percent;
            return true;
        }

        public void Dispose()
        {
        }
    }
}
