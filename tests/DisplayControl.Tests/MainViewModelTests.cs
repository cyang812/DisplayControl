using System.IO;
using DisplayControl.Models;
using DisplayControl.Services;
using DisplayControl.ViewModels;

namespace DisplayControl.Tests;

public class MainViewModelTests
{
    [Fact]
    public async Task ApplyPreset_WhenInternalOnlyMode_SetsInternalAndSkipsInactiveExternalWithoutError()
    {
        await using var ctx = TestHarness.Create(mode: DisplayTopologyMode.Internal, internalBrightness: 90, externals: []);
        await ctx.Vm.RefreshFromSystemAsync();

        Assert.False(ctx.Vm.IsExtendSwitchOn);
        Assert.False(ctx.Vm.HasActiveExternalMonitor);
        Assert.Equal("当前未启用外接屏", ctx.Vm.ExternalStatusHint);
        Assert.Empty(ctx.Gateway.InternalWrites);
        Assert.Empty(ctx.Gateway.ExternalWrites);

        ctx.Vm.Presets[2].ApplyCommand.Execute(null); // 🌙 夜间: 外接 20 / 内置 35
        await ctx.Coordinator.FlushPendingWritesAsync();

        Assert.Equal(35, ctx.Vm.InternalBrightness);
        Assert.Equal([35], ctx.Gateway.InternalWrites);
        Assert.Empty(ctx.Gateway.ExternalWrites);

        ctx.Vm.AdjustExternalBySteps(+1);
        await ctx.Coordinator.FlushPendingWritesAsync();
        Assert.Empty(ctx.Gateway.ExternalWrites);
    }

    [Fact]
    public async Task SaveCurrentToPreset_CapturesBothSlidersAndPersistsToConfig()
    {
        var ext = new ExternalMonitorInfo("GSM7706", "LG HDR 4K", 100, 40);
        await using var ctx = TestHarness.Create(mode: DisplayTopologyMode.Extend, internalBrightness: 82, externals: [ext]);
        await ctx.Vm.RefreshFromSystemAsync();

        Assert.Equal("扩展到 LG HDR 4K", ctx.Vm.HeroTitle);
        Assert.True(ctx.Vm.IsExtendSwitchOn);
        Assert.Empty(ctx.Gateway.ExternalWrites);
        Assert.Empty(ctx.Gateway.InternalWrites);

        ctx.Vm.Presets[1].SaveCurrentToPresetCommand.Execute(null);

        var saved = ctx.ConfigService.Load();
        Assert.Equal(40, saved.Presets[1].ExternalBrightness);
        Assert.Equal(82, saved.Presets[1].InternalBrightness);
    }

    [Fact]
    public async Task AdjustExternalBySteps_ClampsBetweenZeroAndHundred()
    {
        var ext = new ExternalMonitorInfo("GSM7706", "LG HDR 4K", 100, 98);
        await using var ctx = TestHarness.Create(mode: DisplayTopologyMode.Extend, internalBrightness: 80, externals: [ext]);
        await ctx.Vm.RefreshFromSystemAsync();

        ctx.Vm.AdjustExternalBySteps(+1);
        await ctx.Coordinator.FlushPendingWritesAsync();

        Assert.Equal(100, ctx.Vm.ExternalMonitors[0].Brightness);
        Assert.Equal([("GSM7706", 100)], ctx.Gateway.ExternalWrites);
    }

    [Fact]
    public async Task ToggleExtendCommand_SwitchesModeAndKeepsKnownExternalMonitorName()
    {
        var ext = new ExternalMonitorInfo("GSM7706", "LG HDR 4K", 100, 40);
        await using var ctx = TestHarness.Create(mode: DisplayTopologyMode.Extend, internalBrightness: 80, externals: [ext]);
        await ctx.Vm.RefreshFromSystemAsync();

        ctx.Vm.ToggleExtendCommand.Execute(null);
        await ctx.Coordinator.FlushPendingWritesAsync();

        Assert.Equal(DisplayTopologyMode.Internal, ctx.TopologyGateway.Current);
        Assert.False(ctx.Vm.IsExtendSwitchOn);
        Assert.Equal("扩展到 LG HDR 4K", ctx.Vm.HeroTitle);
    }

    [Fact]
    public void UpdateHotkey_PersistsToConfigAndSurfacesConflictState()
    {
        using var ctxSync = TestHarness.Create(mode: DisplayTopologyMode.Extend, internalBrightness: 80, externals: []);
        ctxSync.HotkeyService.SimulatedConflicts.Add(HotkeyAction.ToggleExtend);

        var newBinding = new HotkeyBinding { Modifiers = AppConfig.ModControl, VirtualKey = 0x54, DisplayText = "Ctrl+T" };
        ctxSync.Vm.UpdateHotkey(HotkeyAction.ToggleExtend, newBinding);

        Assert.Equal("Ctrl+T", ctxSync.ConfigService.Load().ToggleExtendHotkey.DisplayText);
        Assert.True(ctxSync.Vm.HasToggleExtendConflict);
    }

    [Fact]
    public async Task PrimaryDisplayControls_InExtendMode_ReflectStateSwitchPrimaryAndRaiseEvent()
    {
        var ext = new ExternalMonitorInfo("GSM7706#0", "LG HDR 4K", 100, 50, @"\\.\DISPLAY2");
        ActiveScreenTarget[] screens =
        [
            new(@"\\.\DISPLAY1", "内置屏幕", IsInternal: true, IsPrimary: true),
            new(@"\\.\DISPLAY2", "LG HDR 4K", IsInternal: false, IsPrimary: false)
        ];
        await using var ctx = TestHarness.Create(DisplayTopologyMode.Extend, 80, [ext], screens);
        bool switchedRaised = false;
        ctx.Vm.PrimaryDisplaySwitched += () => switchedRaised = true;

        await ctx.Vm.RefreshFromSystemAsync();

        Assert.True(ctx.Vm.ShowPrimaryControls);
        Assert.True(ctx.Vm.ShowInternalPrimaryBadge);
        Assert.False(ctx.Vm.ShowSetInternalPrimaryButton);
        Assert.False(ctx.Vm.ExternalMonitors[0].ShowPrimaryBadge);
        Assert.True(ctx.Vm.ExternalMonitors[0].ShowSetPrimaryButton);

        ctx.Vm.ExternalMonitors[0].SetPrimaryCommand.Execute(null);

        Assert.True(switchedRaised);
        Assert.True(ctx.Vm.ExternalMonitors[0].IsPrimary);
        Assert.False(ctx.Vm.IsInternalPrimary);
        Assert.True(ctx.Vm.ShowSetInternalPrimaryButton);
    }

    [Fact]
    public async Task PrimaryDisplayControls_OutsideExtendOrWhenSetPrimaryFails_HidesControlsAndPreservesActualState()
    {
        var ext = new ExternalMonitorInfo("GSM7706#0", "LG HDR 4K", 100, 50, @"\\.\DISPLAY2");
        ActiveScreenTarget[] screens =
        [
            new(@"\\.\DISPLAY1", "内置屏幕", IsInternal: true, IsPrimary: true),
            new(@"\\.\DISPLAY2", "LG HDR 4K", IsInternal: false, IsPrimary: false)
        ];
        await using var ctx = TestHarness.Create(DisplayTopologyMode.Clone, 80, [ext], screens);
        await ctx.Vm.RefreshFromSystemAsync();

        Assert.False(ctx.Vm.ShowPrimaryControls);
        Assert.False(ctx.Vm.ExternalMonitors[0].ShowPrimaryBadge);
        Assert.False(ctx.Vm.ExternalMonitors[0].ShowSetPrimaryButton);

        ctx.TopologyGateway.RejectPrimaryChange = true;
        ctx.Vm.ApplyMode(DisplayTopologyMode.Extend);
        await ctx.Vm.RefreshFromSystemAsync();

        bool switchedRaised = false;
        ctx.Vm.PrimaryDisplaySwitched += () => switchedRaised = true;
        ctx.Vm.ExternalMonitors[0].SetPrimaryCommand.Execute(null);

        Assert.False(switchedRaised);
        Assert.True(ctx.Vm.IsInternalPrimary);
        Assert.False(ctx.Vm.ExternalMonitors[0].IsPrimary);
    }

    [Fact]
    public async Task PrimaryDisplayControls_WhenExternalMonitorLacksDdc_ExposesPrimaryControlsOnPlaceholderCard()
    {
        ActiveScreenTarget[] screens =
        [
            new(@"\\.\DISPLAY1", "内置屏幕", IsInternal: true, IsPrimary: true),
            new(@"\\.\DISPLAY2", "Portable USB-C Display", IsInternal: false, IsPrimary: false)
        ];
        await using var ctx = TestHarness.Create(DisplayTopologyMode.Extend, 80, externals: [], screens);
        await ctx.Vm.RefreshFromSystemAsync();

        Assert.True(ctx.Vm.ShowExternalPlaceholder);
        Assert.Equal("Portable USB-C Display", ctx.Vm.ExternalPlaceholderTitle);
        Assert.Equal("不支持软件调光", ctx.Vm.ExternalStatusHint);
        Assert.True(ctx.Vm.ShowPlaceholderSetPrimaryButton);

        ctx.Vm.SetPlaceholderPrimaryCommand.Execute(null);
        Assert.True(ctx.Vm.ShowPlaceholderPrimaryBadge);
    }

    private sealed class TestHarness : IAsyncDisposable, IDisposable
    {
        private readonly string _tempDir;

        public FakeTopologyGateway TopologyGateway { get; }
        public FakeBrightnessGateway Gateway { get; }
        public BrightnessCoordinator Coordinator { get; }
        public ConfigService ConfigService { get; }
        public StartupService StartupService { get; }
        public FakeHotkeyService HotkeyService { get; }
        public MainViewModel Vm { get; }

        private TestHarness(
            string tempDir,
            FakeTopologyGateway topologyGateway,
            FakeBrightnessGateway gateway,
            BrightnessCoordinator coordinator,
            ConfigService configService,
            StartupService startupService,
            FakeHotkeyService hotkeyService,
            MainViewModel vm)
        {
            _tempDir = tempDir;
            TopologyGateway = topologyGateway;
            Gateway = gateway;
            Coordinator = coordinator;
            ConfigService = configService;
            StartupService = startupService;
            HotkeyService = hotkeyService;
            Vm = vm;
        }

        public static TestHarness Create(
            DisplayTopologyMode mode,
            int? internalBrightness,
            IReadOnlyList<ExternalMonitorInfo> externals,
            IReadOnlyList<ActiveScreenTarget>? screens = null)
        {
            var tempDir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"dc-vm-{Guid.NewGuid():N}")).FullName;
            var cfgSvc = new ConfigService(Path.Combine(tempDir, "config.json"));
            var topoGw = FakeTopologyGateway.FromScreens(mode, screens ?? []);
            var topoSvc = new DisplayTopologyService(topoGw);
            var hwGw = new FakeBrightnessGateway
            {
                InternalPercent = internalBrightness,
                Externals = externals
            };
            var coord = new BrightnessCoordinator(hwGw, retryDelays: [], minWriteInterval: TimeSpan.FromMilliseconds(5));
            var startupSvc = new StartupService(new FakeRegistry(), @"D:\DisplayControl.exe");
            var hotkeySvc = new FakeHotkeyService();

            var vm = new MainViewModel(topoSvc, coord, cfgSvc, startupSvc, hotkeySvc);
            return new TestHarness(tempDir, topoGw, hwGw, coord, cfgSvc, startupSvc, hotkeySvc, vm);
        }

        public async ValueTask DisposeAsync()
        {
            await Coordinator.DisposeAsync();
            CleanupDir();
        }

        public void Dispose()
        {
            Coordinator.DisposeAsync().AsTask().GetAwaiter().GetResult();
            CleanupDir();
        }

        private void CleanupDir()
        {
            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, recursive: true); } catch { }
            }
        }
    }

    private sealed class FakeTopologyGateway : IDisplayTopologyGateway
    {
        public DisplayTopologyMode Current { get; set; }
        public bool RejectPrimaryChange { get; set; }
        public List<DesktopDisplaySource> Sources { get; } = [];
        public Dictionary<string, IReadOnlyList<MonitorEndpointInfo>> Endpoints { get; } = new(StringComparer.OrdinalIgnoreCase);

        public static FakeTopologyGateway FromScreens(DisplayTopologyMode mode, IReadOnlyList<ActiveScreenTarget> screens)
        {
            var gw = new FakeTopologyGateway { Current = mode };
            int idx = 0;
            foreach (var s in screens)
            {
                int posX = s.IsPrimary ? 0 : (++idx * 1920);
                gw.Sources.Add(new DesktopDisplaySource(s.GdiDeviceName, posX, 0, s.IsPrimary));
                gw.Endpoints[s.GdiDeviceName] = [new MonitorEndpointInfo(s.GdiDeviceName, s.FriendlyName, s.IsInternal)];
            }

            return gw;
        }

        public DisplayTopologyMode QueryCurrentTopology() => Current;
        public void ApplyTopology(DisplayTopologyMode mode) => Current = mode;
        public IReadOnlyDictionary<string, IReadOnlyList<MonitorEndpointInfo>> QueryActiveMonitorEndpoints() => Endpoints;
        public IReadOnlyList<DesktopDisplaySource> QueryDesktopDisplaySources() => Sources;

        public bool TrySetPrimaryDisplay(string targetGdiDeviceName)
        {
            if (RejectPrimaryChange)
            {
                return false;
            }

            var target = Sources.FirstOrDefault(s => string.Equals(s.GdiDeviceName, targetGdiDeviceName, StringComparison.OrdinalIgnoreCase));
            if (target is null || target.IsPrimary)
            {
                return false;
            }

            for (int i = 0; i < Sources.Count; i++)
            {
                bool isNewPrimary = string.Equals(Sources[i].GdiDeviceName, targetGdiDeviceName, StringComparison.OrdinalIgnoreCase);
                Sources[i] = Sources[i] with
                {
                    PositionX = isNewPrimary ? 0 : 1920,
                    PositionY = 0,
                    IsPrimary = isNewPrimary
                };
            }

            return true;
        }
    }

    private sealed class FakeBrightnessGateway : IBrightnessHardwareGateway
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
            InternalPercent = percent;
            return true;
        }
        public void Dispose() { }
    }

    private sealed class FakeRegistry : IStartupRegistryGateway
    {
        private readonly Dictionary<string, string> _map = new(StringComparer.OrdinalIgnoreCase);
        public string? GetRunValue(string appName) => _map.TryGetValue(appName, out var v) ? v : null;
        public void SetRunValue(string appName, string commandLine) => _map[appName] = commandLine;
        public void DeleteRunValue(string appName) => _map.Remove(appName);
    }

    private sealed class FakeHotkeyService : IHotkeyService
    {
        public event Action<HotkeyAction>? HotkeyPressed { add { } remove { } }
        public HashSet<HotkeyAction> SimulatedConflicts { get; } = [];
        public IReadOnlySet<HotkeyAction> ConflictedActions => SimulatedConflicts;
        public void ApplyBindings(AppConfig config) { }
        public void Suspend() { }
        public void Resume() { }
        public void Dispose() { }
    }
}
