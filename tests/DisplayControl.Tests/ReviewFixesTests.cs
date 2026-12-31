using System.IO;
using DisplayControl.Interop;
using DisplayControl.Models;
using DisplayControl.Services;
using DisplayControl.UI;
using DisplayControl.ViewModels;

namespace DisplayControl.Tests;

public class ReviewFixesTests
{
    // Finding #1: Flyout height growth (opening inline Settings / expanding 4-mode grid) must move Y upward above bottom taskbar
    [Fact]
    public void FlyoutAnchorState_WhenHeightExpandsForSettings_MovesTopUpwardKeepingBottomAboveTaskbar()
    {
        var monitor = new TrayAndHotkeyNative.RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1080 };
        var work = new TrayAndHotkeyNative.RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1032 };
        var icon = new TrayAndHotkeyNative.RECT { Left = 1800, Top = 1036, Right = 1832, Bottom = 1076 };

        var tracker = new FlyoutAnchorTracker();
        tracker.CaptureAnchor(icon);

        var mainPos = WindowBackdropHelper.ComputeFlyoutPhysicalPosition(364, 280, work, monitor, tracker.LastAnchorRect!.Value, 12);
        var settingsPos = WindowBackdropHelper.ComputeFlyoutPhysicalPosition(364, 480, work, monitor, tracker.LastAnchorRect!.Value, 12);

        Assert.Equal(1032 - 280 - 12, mainPos.Y);
        Assert.Equal(1032 - 480 - 12, settingsPos.Y);
        Assert.True(settingsPos.Y + 480 <= work.Bottom - 12);
    }

    // Finding #2: Superseded RefreshAsync(Extend) must not overwrite newer RefreshAsync(Internal) state
    [Fact]
    public async Task RefreshAsync_WhenExtendProbeIsSupersededByInternalRefresh_DiscardsStaleExtendSnapshot()
    {
        var probeEntered = new TaskCompletionSource();
        var releaseProbe = new TaskCompletionSource();

        var hw = new GatedBrightnessGateway(probeEntered, releaseProbe);
        await using var coord = new BrightnessCoordinator(hw, retryDelays: []);

        var staleExtendTask = coord.RefreshAsync(DisplayTopologyMode.Extend);
        await probeEntered.Task;

        // User immediately switches back to Internal while Extend DDC probe is still running
        await coord.RefreshAsync(DisplayTopologyMode.Internal);
        Assert.Empty(coord.Current.ExternalMonitors);

        // Now let the slow Extend probe finish returning an external monitor
        releaseProbe.SetResult();
        await staleExtendTask;

        Assert.Empty(coord.Current.ExternalMonitors);
        Assert.False(coord.Current.IsProbingExternal);
    }

    // Finding #3: Clone mode shares GDI \\.\DISPLAY1 across internal + external targets
    [Fact]
    public void MonitorEndpointResolver_WhenCloneModeSharesGdiSource_ResolvesExternalTargetInsteadOfSkipping()
    {
        var endpointsBySource = new Dictionary<string, IReadOnlyList<MonitorEndpointInfo>>(StringComparer.OrdinalIgnoreCase)
        {
            [@"\\.\DISPLAY1"] =
            [
                new MonitorEndpointInfo(@"\\.\DISPLAY1", "LG HDR 4K", IsInternal: false, @"\\?\DISPLAY#GSM7706"),
                new MonitorEndpointInfo(@"\\.\DISPLAY1", "内置屏幕", IsInternal: true, @"\\?\DISPLAY#LGD077A")
            ]
        };

        Assert.False(MonitorEndpointResolver.IsPurelyInternalSource(endpointsBySource, @"\\.\DISPLAY1"));
        var extEndpoint = MonitorEndpointResolver.ResolveExternalEndpoint(endpointsBySource, @"\\.\DISPLAY1", externalIndexOnSource: 0);
        Assert.NotNull(extEndpoint);
        Assert.Equal("LG HDR 4K", extEndpoint!.FriendlyName);
    }

    // Finding #4: Recording hotkey suspends active global hotkeys so pressing existing combo doesn't fire WM_HOTKEY
    [Fact]
    public void SetHotkeyRecordingActive_SuspendsAndResumesHotkeyService()
    {
        using var ctx = VmHarness.Create(DisplayTopologyMode.Extend, rejectTopologyChange: false);

        ctx.Vm.SetHotkeyRecordingActive(true);
        Assert.True(ctx.HotkeyService.IsSuspended);

        ctx.Vm.SetHotkeyRecordingActive(false);
        Assert.False(ctx.HotkeyService.IsSuspended);
    }

    // Finding #5: Failed SetDisplayConfig (e.g. unplugged external monitor) must reflect actual OS topology
    [Fact]
    public async Task ApplyMode_WhenSetDisplayConfigFailsWhileUnplugged_KeepsActualInternalModeAndInternalSliderEnabled()
    {
        using var ctx = VmHarness.Create(DisplayTopologyMode.Internal, rejectTopologyChange: true);
        await ctx.Vm.RefreshFromSystemAsync();

        ctx.Vm.ApplyMode(DisplayTopologyMode.External);
        await ctx.Coordinator.FlushPendingWritesAsync();

        Assert.Equal(DisplayTopologyMode.Internal, ctx.Vm.CurrentMode);
        Assert.False(ctx.Vm.IsExtendSwitchOn);
        Assert.True(ctx.Vm.IsInternalAvailable);
    }

    // Finding #6: Dragging slider coalesces tooltip-only tray updates while flushing icon state change immediately
    [Fact]
    public void TrayUpdateGate_ImmediateOnModeChange_ThrottlesTooltipOnlySpam()
    {
        var gate = new TrayUpdateGate(TimeSpan.FromMilliseconds(200));
        var t0 = new DateTime(2026, 12, 14, 0, 0, 0, DateTimeKind.Utc);

        // Initial state change -> immediate
        Assert.Equal(TrayUpdateDecision.ApplyNow, gate.Evaluate(isExtended: true, "tip-40%", t0));

        // 10ms later tooltip-only change during slider drag -> defer
        Assert.Equal(TrayUpdateDecision.DeferTooltip, gate.Evaluate(isExtended: true, "tip-41%", t0.AddMilliseconds(10)));

        // 20ms later topology mode changes -> apply immediately despite throttle window!
        Assert.Equal(TrayUpdateDecision.ApplyNow, gate.Evaluate(isExtended: false, "tip-internal", t0.AddMilliseconds(20)));
    }

    // Finding #7: Precision Touchpad micro-deltas (< 120) accumulate to full 120 notch before stepping
    [Fact]
    public void WheelDeltaAccumulator_PrecisionTouchpadMicroDeltas_StepsOncePer120AndResetsOnFlip()
    {
        var acc = new WheelDeltaAccumulator();
        var t0 = new DateTime(2026, 12, 14, 0, 0, 0, DateTimeKind.Utc);

        for (int i = 0; i < 7; i++)
        {
            Assert.Equal(0, acc.Accumulate(15, t0.AddMilliseconds(i * 10)));
        }

        Assert.Equal(1, acc.Accumulate(15, t0.AddMilliseconds(70)));

        // Partial +60 followed by -120 direction flip -> resets +60 remainder and emits -1
        Assert.Equal(0, acc.Accumulate(60, t0.AddMilliseconds(100)));
        Assert.Equal(-1, acc.Accumulate(-120, t0.AddMilliseconds(120)));
    }

    // Finding #8: Settings ExitCommand invokes shutdown action & TaskbarCreated triggers tray re-registration
    [Fact]
    public void ExitCommand_InvokesConfiguredExitAction_AndTaskbarCreatedMessageMatches()
    {
        bool exited = false;
        using var ctx = VmHarness.Create(DisplayTopologyMode.Extend, rejectTopologyChange: false, onExit: () => exited = true);

        ctx.Vm.ExitApplicationCommand.Execute(null);
        Assert.True(exited);
        Assert.True(TrayIconService.IsTaskbarCreatedMessage(msg: 0xC123, registeredTaskbarCreatedMsg: 0xC123));
        Assert.False(TrayIconService.IsTaskbarCreatedMessage(msg: 0xC123, registeredTaskbarCreatedMsg: 0));
    }

    // Finding #9: Re-applying preset when VM slider already shows preset value still writes to hardware (handles physical OSD drift)
    [Fact]
    public async Task ApplyPreset_WhenCachedSliderMatchesPreset_StillSendsHardwareWrite()
    {
        var ext = new ExternalMonitorInfo("GSM7706", "LG HDR 4K", 100, 20);
        using var ctx = VmHarness.Create(DisplayTopologyMode.Extend, rejectTopologyChange: false, internalPct: 35, externals: [ext]);
        await ctx.Vm.RefreshFromSystemAsync();

        ctx.Gateway.ExternalWrites.Clear();
        ctx.Gateway.InternalWrites.Clear();

        // Preset[2] is 🌙 夜间 (External 20%, Internal 35%) — exact match with cached VM values
        ctx.Vm.Presets[2].ApplyCommand.Execute(null);
        await ctx.Coordinator.FlushPendingWritesAsync();

        Assert.Equal([("GSM7706", 20)], ctx.Gateway.ExternalWrites);
        Assert.Equal([35], ctx.Gateway.InternalWrites);
    }

    private sealed class GatedBrightnessGateway(TaskCompletionSource entered, TaskCompletionSource release) : IBrightnessHardwareGateway
    {
        public IReadOnlyList<ExternalMonitorInfo> ProbeExternalMonitors()
        {
            entered.TrySetResult();
            release.Task.GetAwaiter().GetResult();
            return [new ExternalMonitorInfo("GSM7706", "LG HDR 4K", 100, 40)];
        }

        public void ReleaseExternalHandles() { }
        public bool SetExternalBrightnessPercent(string id, int percent) => true;
        public int? GetInternalBrightnessPercent() => 80;
        public bool SetInternalBrightnessPercent(int percent) => true;
        public void Dispose() { }
    }

    private sealed class VmHarness : IDisposable
    {
        private readonly string _dir;
        public FakeBrightnessGw Gateway { get; }
        public BrightnessCoordinator Coordinator { get; }
        public FakeHotkeySvc HotkeyService { get; }
        public MainViewModel Vm { get; }

        private VmHarness(string dir, FakeBrightnessGw gw, BrightnessCoordinator coord, FakeHotkeySvc hk, MainViewModel vm)
        {
            _dir = dir;
            Gateway = gw;
            Coordinator = coord;
            HotkeyService = hk;
            Vm = vm;
        }

        public static VmHarness Create(
            DisplayTopologyMode initialMode,
            bool rejectTopologyChange,
            int? internalPct = 80,
            IReadOnlyList<ExternalMonitorInfo>? externals = null,
            Action? onExit = null)
        {
            var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"dc-fix-{Guid.NewGuid():N}")).FullName;
            var cfgSvc = new ConfigService(Path.Combine(dir, "config.json"));
            var topoGw = new FakeTopoGw { Current = initialMode, RejectChanges = rejectTopologyChange };
            var topoSvc = new DisplayTopologyService(topoGw);
            var hwGw = new FakeBrightnessGw { InternalPercent = internalPct, Externals = externals ?? [] };
            var coord = new BrightnessCoordinator(hwGw, retryDelays: [], minWriteInterval: TimeSpan.FromMilliseconds(5));
            var startupSvc = new StartupService(new FakeStartupReg(), @"D:\DisplayControl.exe");
            var hkSvc = new FakeHotkeySvc();
            var vm = new MainViewModel(topoSvc, coord, cfgSvc, startupSvc, hkSvc, exitAction: onExit);
            return new VmHarness(dir, hwGw, coord, hkSvc, vm);
        }

        public void Dispose()
        {
            Coordinator.DisposeAsync().AsTask().GetAwaiter().GetResult();
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }
    }

    private sealed class FakeTopoGw : IDisplayTopologyGateway
    {
        public DisplayTopologyMode Current { get; set; }
        public bool RejectChanges { get; set; }
        public DisplayTopologyMode QueryCurrentTopology() => Current;
        public void ApplyTopology(DisplayTopologyMode mode)
        {
            if (!RejectChanges) Current = mode;
        }
        public IReadOnlyDictionary<string, IReadOnlyList<MonitorEndpointInfo>> QueryActiveMonitorEndpoints()
            => new Dictionary<string, IReadOnlyList<MonitorEndpointInfo>>();

        public IReadOnlyList<DesktopDisplaySource> QueryDesktopDisplaySources() => [];

        public bool TrySetPrimaryDisplay(string targetGdiDeviceName) => false;
    }

    private sealed class FakeBrightnessGw : IBrightnessHardwareGateway
    {
        public int? InternalPercent { get; set; }
        public IReadOnlyList<ExternalMonitorInfo> Externals { get; set; } = [];
        public List<(string Id, int Percent)> ExternalWrites { get; } = [];
        public List<int> InternalWrites { get; } = [];

        public IReadOnlyList<ExternalMonitorInfo> ProbeExternalMonitors() => Externals;
        public void ReleaseExternalHandles() { }
        public bool SetExternalBrightnessPercent(string id, int percent)
        {
            lock (ExternalWrites) ExternalWrites.Add((id, percent));
            return true;
        }
        public int? GetInternalBrightnessPercent() => InternalPercent;
        public bool SetInternalBrightnessPercent(int percent)
        {
            lock (InternalWrites) InternalWrites.Add(percent);
            return true;
        }
        public void Dispose() { }
    }

    private sealed class FakeStartupReg : IStartupRegistryGateway
    {
        public string? GetRunValue(string appName) => null;
        public void SetRunValue(string appName, string commandLine) { }
        public void DeleteRunValue(string appName) { }
    }

    private sealed class FakeHotkeySvc : IHotkeyService
    {
        public event Action<HotkeyAction>? HotkeyPressed { add { } remove { } }
        public IReadOnlySet<HotkeyAction> ConflictedActions { get; } = new HashSet<HotkeyAction>();
        public bool IsSuspended { get; private set; }
        public void ApplyBindings(AppConfig config) { }
        public void Suspend() => IsSuspended = true;
        public void Resume() => IsSuspended = false;
        public void Dispose() { }
    }
}
