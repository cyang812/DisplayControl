using DisplayControl.Models;
using DisplayControl.Services;

namespace DisplayControl.Tests;

public class PrimaryDisplayServiceTests
{
    [Fact]
    public void ComputeTranslation_WhenExternalAboveAtNegativeOffset_TranslatesAllScreensPreservingRelativeLayout()
    {
        DesktopDisplaySource[] sources =
        [
            new(@"\\.\DISPLAY1", 0, 0, IsPrimary: true),
            new(@"\\.\DISPLAY2", -497, -2160, IsPrimary: false)
        ];

        var toExternal = PrimaryDisplayLayoutCalculator.ComputeTranslation(sources, @"\\.\DISPLAY2");
        Assert.Equal(2, toExternal.Count);
        Assert.Equal(new TranslatedDisplayPosition(@"\\.\DISPLAY2", 0, 0, SetAsPrimary: true), toExternal[0]);
        Assert.Equal(new TranslatedDisplayPosition(@"\\.\DISPLAY1", 497, 2160, SetAsPrimary: false), toExternal[1]);

        DesktopDisplaySource[] afterFirst =
        [
            new(@"\\.\DISPLAY2", 0, 0, IsPrimary: true),
            new(@"\\.\DISPLAY1", 497, 2160, IsPrimary: false)
        ];
        var backToInternal = PrimaryDisplayLayoutCalculator.ComputeTranslation(afterFirst, @"\\.\DISPLAY1");
        Assert.Equal(new TranslatedDisplayPosition(@"\\.\DISPLAY1", 0, 0, SetAsPrimary: true), backToInternal[0]);
        Assert.Equal(new TranslatedDisplayPosition(@"\\.\DISPLAY2", -497, -2160, SetAsPrimary: false), backToInternal[1]);
    }

    [Fact]
    public void ComputeTranslation_WhenAlreadyPrimaryOrSingleScreen_ReturnsEmptyNoOp()
    {
        DesktopDisplaySource[] twoScreens =
        [
            new(@"\\.\DISPLAY1", 0, 0, IsPrimary: true),
            new(@"\\.\DISPLAY2", 1920, 0, IsPrimary: false)
        ];
        Assert.Empty(PrimaryDisplayLayoutCalculator.ComputeTranslation(twoScreens, @"\\.\DISPLAY1"));

        DesktopDisplaySource[] singleScreen = [new(@"\\.\DISPLAY1", 0, 0, IsPrimary: true)];
        Assert.Empty(PrimaryDisplayLayoutCalculator.ComputeTranslation(singleScreen, @"\\.\DISPLAY1"));
    }

    [Fact]
    public void TryApplyTransaction_WhenSecondDisplayStageFails_SkipsCommitAndRestoresOriginalStaging()
    {
        DesktopDisplaySource[] sources =
        [
            new(@"\\.\DISPLAY1", 0, 0, IsPrimary: true),
            new(@"\\.\DISPLAY2", -497, -2160, IsPrimary: false)
        ];

        var stagedLog = new List<TranslatedDisplayPosition>();
        bool commitCalled = false;
        int callIndex = 0;

        bool ok = PrimaryDisplayLayoutCalculator.TryApplyTransaction(
            sources,
            @"\\.\DISPLAY2",
            stage: pos =>
            {
                stagedLog.Add(pos);
                callIndex++;
                return callIndex != 2; // fail on second staged monitor
            },
            commit: () =>
            {
                commitCalled = true;
                return true;
            });

        Assert.False(ok);
        Assert.False(commitCalled);
        // First 2 were attempted translation; next 2 re-staged original coordinates
        Assert.Equal(4, stagedLog.Count);
        Assert.Equal(new TranslatedDisplayPosition(@"\\.\DISPLAY1", 0, 0, SetAsPrimary: true), stagedLog[2]);
        Assert.Equal(new TranslatedDisplayPosition(@"\\.\DISPLAY2", -497, -2160, SetAsPrimary: false), stagedLog[3]);
    }

    [Fact]
    public void TryApplyTransaction_WhenCommitFails_RestoresOriginalStagedPositions()
    {
        DesktopDisplaySource[] sources =
        [
            new(@"\\.\DISPLAY1", 0, 0, IsPrimary: true),
            new(@"\\.\DISPLAY2", -497, -2160, IsPrimary: false)
        ];

        var stagedLog = new List<TranslatedDisplayPosition>();
        bool ok = PrimaryDisplayLayoutCalculator.TryApplyTransaction(
            sources,
            @"\\.\DISPLAY2",
            stage: pos =>
            {
                stagedLog.Add(pos);
                return true;
            },
            commit: () => false);

        Assert.False(ok);
        Assert.Equal(4, stagedLog.Count);
        Assert.Equal(new TranslatedDisplayPosition(@"\\.\DISPLAY1", 0, 0, SetAsPrimary: true), stagedLog[2]);
        Assert.Equal(new TranslatedDisplayPosition(@"\\.\DISPLAY2", -497, -2160, SetAsPrimary: false), stagedLog[3]);
    }

    [Theory]
    [InlineData(0x00000001u, true)]  // DISPLAY_DEVICE_ATTACHED_TO_DESKTOP
    [InlineData(0x00000005u, true)]  // ATTACHED_TO_DESKTOP | PRIMARY_DEVICE
    [InlineData(0x00000009u, false)] // ATTACHED_TO_DESKTOP | MIRRORING_DRIVER
    [InlineData(0x00000000u, false)] // Detached
    public void IsEligibleDesktopDisplayFlags_ExcludesMirrorDriversAndDetachedAdapters(uint stateFlags, bool expected)
    {
        Assert.Equal(expected, PrimaryDisplayLayoutCalculator.IsEligibleDesktopDisplayFlags(stateFlags));
    }

    [Fact]
    public void CyclePrimaryScreen_OnlyActsInExtendModeAndCyclesBetweenInternalAndExternal()
    {
        var fake = new FakePrimaryTopologyGateway
        {
            Current = DisplayTopologyMode.Internal,
            Sources =
            [
                new(@"\\.\DISPLAY1", 0, 0, IsPrimary: true),
                new(@"\\.\DISPLAY2", -497, -2160, IsPrimary: false)
            ],
            Endpoints = new Dictionary<string, IReadOnlyList<MonitorEndpointInfo>>(StringComparer.OrdinalIgnoreCase)
            {
                [@"\\.\DISPLAY1"] = [new(@"\\.\DISPLAY1", "内置屏幕", IsInternal: true)],
                [@"\\.\DISPLAY2"] = [new(@"\\.\DISPLAY2", "LG HDR 4K", IsInternal: false)]
            }
        };
        var svc = new DisplayTopologyService(fake);

        Assert.False(svc.CyclePrimaryScreen());
        Assert.Empty(fake.SetPrimaryCalls);

        fake.Current = DisplayTopologyMode.Extend;
        var targets = svc.GetActiveScreenTargets();
        Assert.Equal(2, targets.Count);
        Assert.Equal(("内置屏幕", true, true), (targets[0].FriendlyName, targets[0].IsInternal, targets[0].IsPrimary));
        Assert.Equal(("LG HDR 4K", false, false), (targets[1].FriendlyName, targets[1].IsInternal, targets[1].IsPrimary));

        Assert.True(svc.CyclePrimaryScreen());
        Assert.Equal([@"\\.\DISPLAY2"], fake.SetPrimaryCalls);
    }

    private sealed class FakePrimaryTopologyGateway : IDisplayTopologyGateway
    {
        public DisplayTopologyMode Current { get; set; }
        public IReadOnlyList<DesktopDisplaySource> Sources { get; set; } = [];
        public IReadOnlyDictionary<string, IReadOnlyList<MonitorEndpointInfo>> Endpoints { get; set; }
            = new Dictionary<string, IReadOnlyList<MonitorEndpointInfo>>();
        public List<string> SetPrimaryCalls { get; } = [];

        public DisplayTopologyMode QueryCurrentTopology() => Current;
        public void ApplyTopology(DisplayTopologyMode mode) => Current = mode;
        public IReadOnlyDictionary<string, IReadOnlyList<MonitorEndpointInfo>> QueryActiveMonitorEndpoints() => Endpoints;
        public IReadOnlyList<DesktopDisplaySource> QueryDesktopDisplaySources() => Sources;

        public bool TrySetPrimaryDisplay(string targetGdiDeviceName)
        {
            SetPrimaryCalls.Add(targetGdiDeviceName);
            return true;
        }
    }
}
