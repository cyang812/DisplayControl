using DisplayControl.Models;
using DisplayControl.Services;

namespace DisplayControl.Tests;

public class DisplayTopologyServiceTests
{
    [Theory]
    [InlineData(DisplayTopologyMode.Extend, DisplayTopologyMode.Internal, true, "点击切回仅内置屏幕")]
    [InlineData(DisplayTopologyMode.Internal, DisplayTopologyMode.Extend, false, "当前：仅内置屏幕 · 点击切换为扩展")]
    [InlineData(DisplayTopologyMode.External, DisplayTopologyMode.Extend, false, "当前：仅外接屏幕 · 点击切换为扩展")]
    [InlineData(DisplayTopologyMode.Clone, DisplayTopologyMode.Extend, false, "当前：复制 · 点击切换为扩展")]
    public void ToggleExtendInternal_FollowsSpecSwitchSemantics(
        DisplayTopologyMode initial,
        DisplayTopologyMode expectedTarget,
        bool expectedSwitchOn,
        string expectedSubtitle)
    {
        var fake = new FakeTopologyGateway { Current = initial };
        var svc = new DisplayTopologyService(fake);

        Assert.Equal(expectedSwitchOn, svc.IsExtendSwitchOn(initial));
        Assert.Equal(expectedSubtitle, svc.GetHeroSubtitle(initial));

        var next = svc.ToggleExtendInternal();

        Assert.Equal(expectedTarget, next);
        Assert.Equal(expectedTarget, fake.Current);
    }

    private sealed class FakeTopologyGateway : IDisplayTopologyGateway
    {
        public DisplayTopologyMode Current { get; set; } = DisplayTopologyMode.Extend;

        public DisplayTopologyMode QueryCurrentTopology() => Current;

        public void ApplyTopology(DisplayTopologyMode mode) => Current = mode;

        public IReadOnlyDictionary<string, IReadOnlyList<MonitorEndpointInfo>> QueryActiveMonitorEndpoints()
            => new Dictionary<string, IReadOnlyList<MonitorEndpointInfo>>();

        public IReadOnlyList<DesktopDisplaySource> QueryDesktopDisplaySources() => [];

        public bool TrySetPrimaryDisplay(string targetGdiDeviceName) => false;
    }
}
