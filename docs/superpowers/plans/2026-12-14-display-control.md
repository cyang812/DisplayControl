# DisplayControl Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build a lightweight, zero-third-party-dependency Windows 11 system tray utility (`DisplayControl`) that unifies display topology switching (`Extend ↔ Internal` quick toggle + all 4 modes) and independent external/internal monitor brightness control with global hotkeys and persistent settings.

**Architecture:** Single-process `.NET 10` WPF desktop app (`PerMonitorV2` DPI-aware) backed by pure Win32 P/Invoke (`dxva2.dll` VCP `0x10` for external monitors, `\\.\LCD` IOCTL for the internal panel, `user32.dll` `QueryDisplayConfig`/`SetDisplayConfig` for topology, `Shell_NotifyIconW` + `Shell_NotifyIconGetRect` for tray and wheel gestures). All hardware I/O runs off the UI thread behind testable gateway interfaces, with a 50ms latest-value-wins coalescing writer and post-topology-switch exponential retry.

**Tech Stack:** C# 13, `.NET 10` (`net10.0-windows`, WPF, `System.Text.Json`, `Microsoft.Win32.Registry`), pure Win32 P/Invoke (`user32.dll`, `dxva2.dll`, `kernel32.dll`, `shell32.dll`, `dwmapi.dll`, `gdi32.dll`), xUnit (`tests/DisplayControl.Tests` only).

**Spec:** `docs/superpowers/specs/2026-12-14-display-control-design.md`

## Global Constraints

- Target framework: `net10.0-windows` (`<UseWPF>true</UseWPF>`, x64, Windows 11).
- Zero third-party dependencies in `src/DisplayControl/DisplayControl.csproj`: no `<PackageReference>` items and no calls to `ControlMyMonitor.exe`.
- Never gate external monitor brightness support on `GetCapabilitiesStringLength` or MCCS capability string parsing; probe DDC/CI VCP `0x10` (`GetVCPFeatureAndVCPFeatureReply`) directly.
- Never invoke DDC/CI (`dxva2.dll`) synchronously on the WPF UI thread; coalesce rapid brightness writes (~50ms throttle) and always release handles via `DestroyPhysicalMonitors`.
- Standard user privileges only (no UAC elevation); startup uses `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\DisplayControl`, config lives at `%LOCALAPPDATA%\DisplayControl\config.json`.
- All UI copy is Simplified Chinese; never commit directly to `main` or `master` (use feature branch `feat/display-control`).

## Review Focus

1. **DP/HDMI link wake delay or `max == 0` VCP reply after switching to Extend:** `GetVCPFeatureAndVCPFeatureReply` can transiently return `false` or `max = 0` for ~300–2000ms while the external monitor wakes; normalization must guard `max == 0` without divide-by-zero, and the coordinator must retry asynchronously (`300ms / 900ms / 1800ms`) until the external slider comes online. *(Tested in Task 2 & Task 3)*
2. **Rapid slider drag flooding the DDC/CI I2C bus:** Dragging 40% → 85% emits dozens of updates; intermediate values must be dropped so only the latest target is written to hardware, and a hardware write failure must not terminate the background writer loop. *(Tested in Task 3)*
3. **Missing, corrupt, or manually edited out-of-range `config.json`:** Invalid JSON or out-of-bounds numbers (e.g., brightness `150`, step `0`) must fall back/clamp to valid defaults (`0..100`, step in `{2, 5, 10}`) rather than crashing startup. *(Tested in Task 1)*
4. **Executable moved after enabling Run-at-Startup:** Registry startup state must compare the stored `HKCU\...\Run` command path against the current executable path (case-insensitive, quote-normalized) so moving `.exe` surfaces as disabled until re-enabled with the new path. *(Tested in Task 4)*
5. **Applying presets or scrolling tray wheel while in `仅内置屏幕` (external monitor inactive):** Presets must apply internal brightness while safely skipping inactive external monitors without throwing, and tray wheel adjustments must no-op when no external monitor is active and clamp strictly to `0..100`. *(Tested in Task 5)*

## File Map

- `DisplayControl.sln`, `.gitignore`
- `src/DisplayControl/DisplayControl.csproj`, `src/DisplayControl/app.manifest`
- `src/DisplayControl/Models/DisplayTopologyMode.cs` — `Internal=1`, `Clone=2`, `Extend=4`, `External=8`
- `src/DisplayControl/Models/MonitorTarget.cs` — immutable external/internal monitor snapshots
- `src/DisplayControl/Models/AppConfig.cs` — `AppConfig`, `BrightnessPreset`, `HotkeyBinding` + spec defaults
- `src/DisplayControl/Services/ConfigService.cs` — JSON load, validation/clamping, `.tmp` atomic save
- `src/DisplayControl/Services/BrightnessNormalizer.cs` — `0..Max` ↔ `0..100` conversion & clamping
- `src/DisplayControl/Interop/DisplayConfigNative.cs` — `QueryDisplayConfig`, `SetDisplayConfig`, EDID target names
- `src/DisplayControl/Services/IDisplayTopologyGateway.cs`, `src/DisplayControl/Services/DisplayTopologyService.cs`
- `src/DisplayControl/Interop/Dxva2Native.cs` — `EnumDisplayMonitors` + VCP `0x10` + `DestroyPhysicalMonitors`
- `src/DisplayControl/Interop/LcdIoctlNative.cs` — `\\.\LCD` IOCTL `0x230494 / 0x230498 / 0x23049C`
- `src/DisplayControl/Services/CoalescingBrightnessWriter.cs` — latest-value-wins async throttle worker
- `src/DisplayControl/Services/IBrightnessHardwareGateway.cs`, `src/DisplayControl/Services/Win32BrightnessGateway.cs`, `src/DisplayControl/Services/BrightnessCoordinator.cs`
- `src/DisplayControl/Services/IStartupRegistryGateway.cs`, `src/DisplayControl/Services/StartupService.cs`
- `src/DisplayControl/Interop/TrayAndHotkeyNative.cs` — `Shell_NotifyIconW`, `Shell_NotifyIconGetRect`, `WH_MOUSE_LL`, `RegisterHotKey`, `DwmSetWindowAttribute`
- `src/DisplayControl/Services/HotkeyParser.cs`, `src/DisplayControl/Services/HotkeyService.cs`
- `src/DisplayControl/Services/TrayIconService.cs`, `src/DisplayControl/Services/SingleInstanceGuard.cs`
- `src/DisplayControl/ViewModels/ObservableObject.cs`, `src/DisplayControl/ViewModels/RelayCommand.cs`, `src/DisplayControl/ViewModels/MainViewModel.cs`
- `src/DisplayControl/UI/WindowBackdropHelper.cs`, `src/DisplayControl/UI/HotkeyRecorderBox.cs`, `src/DisplayControl/UI/FlyoutWindow.xaml`, `src/DisplayControl/UI/FlyoutWindow.xaml.cs`
- `src/DisplayControl/App.xaml`, `src/DisplayControl/App.xaml.cs`
- `tests/DisplayControl.Tests/DisplayControl.Tests.csproj` + unit test suites per task

---

### Task 1: Project Scaffolding, Domain Models & Resilient Config Persistence

**Files:**
- Create: `.gitignore`
- Create: `DisplayControl.sln`
- Create: `src/DisplayControl/DisplayControl.csproj`
- Create: `src/DisplayControl/app.manifest`
- Create: `src/DisplayControl/Models/DisplayTopologyMode.cs`
- Create: `src/DisplayControl/Models/MonitorTarget.cs`
- Create: `src/DisplayControl/Models/AppConfig.cs`
- Create: `src/DisplayControl/Services/ConfigService.cs`
- Create: `tests/DisplayControl.Tests/DisplayControl.Tests.csproj`
- Test: `tests/DisplayControl.Tests/ConfigServiceTests.cs`

**Interfaces:**
- Consumes: `System.Text.Json`
- Produces:
  - `enum DisplayTopologyMode { Internal = 1, Clone = 2, Extend = 4, External = 8 }`
  - `sealed record ExternalMonitorInfo(string Id, string FriendlyName, uint MaxRawBrightness, int CurrentPercent)`
  - `sealed class BrightnessPreset { string Name; int ExternalBrightness; int InternalBrightness; }`
  - `sealed class HotkeyBinding { uint Modifiers; uint VirtualKey; string DisplayText; bool IsEmpty => VirtualKey == 0; }`
  - `sealed class AppConfig { int StepPercent; HotkeyBinding ToggleExtendHotkey; HotkeyBinding ExternalUpHotkey; HotkeyBinding ExternalDownHotkey; HotkeyBinding InternalUpHotkey; HotkeyBinding InternalDownHotkey; List<BrightnessPreset> Presets; static AppConfig CreateDefault(); }`
  - `sealed class ConfigService(string configFilePath) { AppConfig Load(); void Save(AppConfig config); }`

- [ ] **Step 1: Initialize Git on feature branch `feat/display-control` and scaffold solution**

Run `git init -b main` if `.git` is absent, then `git checkout -b feat/display-control`. Create `.gitignore` excluding `bin/`, `obj/`, `.vs/`, `.superpowers/`, `publish/`, and `controlmymonitor/`. Create `DisplayControl.sln`, `src/DisplayControl/DisplayControl.csproj` (`OutputType=WinExe`, `TargetFramework=net10.0-windows`, `UseWPF=true`, `Nullable=enable`, `ImplicitUsings=enable`, `ApplicationManifest=app.manifest`, **zero `<PackageReference>`**), `src/DisplayControl/app.manifest` (`dpiAwareness` = `PerMonitorV2`), and `tests/DisplayControl.Tests/DisplayControl.Tests.csproj` (xUnit referencing `DisplayControl.csproj`).

- [ ] **Step 2: Write failing tests in `tests/DisplayControl.Tests/ConfigServiceTests.cs`**

```csharp
[Fact]
public void Load_WhenFileMissing_ReturnsSpecDefaults()
{
    var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}", "config.json");
    var cfg = new ConfigService(path).Load();

    Assert.Equal(5, cfg.StepPercent);
    Assert.Equal("Ctrl+Alt+E", cfg.ToggleExtendHotkey.DisplayText);
    Assert.Equal("Ctrl+Alt+Up", cfg.ExternalUpHotkey.DisplayText);
    Assert.Equal("Ctrl+Alt+Down", cfg.ExternalDownHotkey.DisplayText);
    Assert.True(cfg.InternalUpHotkey.IsEmpty);
    Assert.Equal(3, cfg.Presets.Count);
    Assert.Equal(("☀ 日间", 70, 85), (cfg.Presets[0].Name, cfg.Presets[0].ExternalBrightness, cfg.Presets[0].InternalBrightness));
    Assert.Equal(("💻 办公", 45, 75), (cfg.Presets[1].Name, cfg.Presets[1].ExternalBrightness, cfg.Presets[1].InternalBrightness));
    Assert.Equal(("🌙 夜间", 20, 35), (cfg.Presets[2].Name, cfg.Presets[2].ExternalBrightness, cfg.Presets[2].InternalBrightness));
}

[Fact]
public void Load_WhenJsonCorrupt_FallsBackToDefaultsWithoutThrowing()
{
    var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}")).FullName;
    var path = Path.Combine(dir, "config.json");
    File.WriteAllText(path, "{not-valid-json");

    var cfg = new ConfigService(path).Load();
    Assert.Equal(5, cfg.StepPercent);
    Assert.Equal(3, cfg.Presets.Count);
}

[Fact]
public void SaveAndLoad_ClampsOutOfRangeValuesAndPersistsAtomically()
{
    var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}")).FullName;
    var path = Path.Combine(dir, "config.json");
    var svc = new ConfigService(path);
    var cfg = AppConfig.CreateDefault();
    cfg.StepPercent = 99; // invalid -> fallback to 5
    cfg.Presets[0].ExternalBrightness = 150;
    cfg.Presets[0].InternalBrightness = -10;

    svc.Save(cfg);
    var reloaded = svc.Load();

    Assert.Equal(5, reloaded.StepPercent);
    Assert.Equal(100, reloaded.Presets[0].ExternalBrightness);
    Assert.Equal(0, reloaded.Presets[0].InternalBrightness);
    Assert.False(File.Exists(path + ".tmp"));
}
```

- [ ] **Step 3: Run tests to verify failure**

Run: `dotnet test tests\DisplayControl.Tests\DisplayControl.Tests.csproj --filter ConfigServiceTests`
Expected: FAIL (types `ConfigService` / `AppConfig` not yet defined).

- [ ] **Step 4: Implement models and `ConfigService`**

Implement `DisplayTopologyMode`, `MonitorTarget`, `AppConfig` (`MOD_ALT = 0x0001`, `MOD_CONTROL = 0x0002`, `VK_E = 0x45`, `VK_UP = 0x26`, `VK_DOWN = 0x28`), and `ConfigService` sanitizing `StepPercent` to `{2, 5, 10}` (else `5`), brightness to `0..100`, ensuring exactly 3 presets, and writing via `path + ".tmp"` + `File.Move(tmp, path, overwrite: true)`.

- [ ] **Step 5: Run tests and verify zero NuGet packages in main project**

Run: `dotnet test tests\DisplayControl.Tests\DisplayControl.Tests.csproj --filter ConfigServiceTests`
Expected: PASS (3 passed, 0 failed).

- [ ] **Step 6: Commit**

```powershell
git add .gitignore DisplayControl.sln src/DisplayControl tests/DisplayControl.Tests docs/superpowers
git commit -m "feat: scaffold DisplayControl solution, models, and resilient ConfigService"
```

---

### Task 2: Display Topology Service & Brightness Value Normalization

**Files:**
- Create: `src/DisplayControl/Services/BrightnessNormalizer.cs`
- Create: `src/DisplayControl/Interop/DisplayConfigNative.cs`
- Create: `src/DisplayControl/Services/IDisplayTopologyGateway.cs`
- Create: `src/DisplayControl/Services/DisplayTopologyService.cs`
- Test: `tests/DisplayControl.Tests/BrightnessNormalizerTests.cs`
- Test: `tests/DisplayControl.Tests/DisplayTopologyServiceTests.cs`

**Interfaces:**
- Consumes: `DisplayTopologyMode`
- Produces:
  - `static class BrightnessNormalizer { int ToPercent(uint rawValue, uint maxValue); uint ToRaw(int percent, uint maxValue); int ClampPercent(int percent); }`
  - `interface IDisplayTopologyGateway { DisplayTopologyMode QueryCurrentTopology(); void ApplyTopology(DisplayTopologyMode mode); IReadOnlyDictionary<string, MonitorEndpointInfo> QueryActiveMonitorEndpoints(); }`
  - `sealed record MonitorEndpointInfo(string GdiDeviceName, string FriendlyName, bool IsInternal)`
  - `sealed class DisplayTopologyService(IDisplayTopologyGateway gateway) { DisplayTopologyMode GetCurrentMode(); void SetMode(DisplayTopologyMode mode); DisplayTopologyMode ToggleExtendInternal(); bool IsExtendSwitchOn(DisplayTopologyMode mode); string GetHeroSubtitle(DisplayTopologyMode mode); }`

- [ ] **Step 1: Write failing tests for `BrightnessNormalizer` and `DisplayTopologyService`**

```csharp
// BrightnessNormalizerTests.cs
[Theory]
[InlineData(40u, 100u, 40)]
[InlineData(128u, 255u, 50)]
[InlineData(50u, 0u, 0)]      // Review Focus #1: max == 0 guard
[InlineData(150u, 100u, 100)] // raw > max clamp
public void ToPercent_HandlesScalingZeroMaxAndClamping(uint raw, uint max, int expected)
    => Assert.Equal(expected, BrightnessNormalizer.ToPercent(raw, max));

[Theory]
[InlineData(40, 100u, 40u)]
[InlineData(50, 200u, 100u)]
[InlineData(-5, 100u, 0u)]
[InlineData(120, 100u, 100u)]
[InlineData(60, 0u, 0u)]
public void ToRaw_ClampsAndScalesWithRounding(int percent, uint max, uint expected)
    => Assert.Equal(expected, BrightnessNormalizer.ToRaw(percent, max));

// DisplayTopologyServiceTests.cs
[Theory]
[InlineData(DisplayTopologyMode.Extend, DisplayTopologyMode.Internal, true)]
[InlineData(DisplayTopologyMode.Internal, DisplayTopologyMode.Extend, false)]
[InlineData(DisplayTopologyMode.External, DisplayTopologyMode.Extend, false)]
[InlineData(DisplayTopologyMode.Clone, DisplayTopologyMode.Extend, false)]
public void ToggleExtendInternal_FollowsSpecSwitchSemantics(
    DisplayTopologyMode initial, DisplayTopologyMode expectedTarget, bool expectedSwitchOn)
{
    var fake = new FakeTopologyGateway { Current = initial };
    var svc = new DisplayTopologyService(fake);

    Assert.Equal(expectedSwitchOn, svc.IsExtendSwitchOn(initial));
    var next = svc.ToggleExtendInternal();

    Assert.Equal(expectedTarget, next);
    Assert.Equal(expectedTarget, fake.Current);
}
```

- [ ] **Step 2: Run tests to verify failure**

Run: `dotnet test tests\DisplayControl.Tests\DisplayControl.Tests.csproj --filter "BrightnessNormalizerTests|DisplayTopologyServiceTests"`
Expected: FAIL (missing types).

- [ ] **Step 3: Implement `BrightnessNormalizer`, `DisplayConfigNative`, and `DisplayTopologyService`**

- `BrightnessNormalizer`: guard `maxValue == 0` returning `0`; round via `Math.Round` and clamp percent to `0..100`.
- `DisplayConfigNative` (implements `IDisplayTopologyGateway`):
  - `QueryCurrentTopology`: `GetDisplayConfigBufferSizes(QDC_DATABASE_CURRENT = 0x04)` + `QueryDisplayConfig` returning `DisplayTopologyMode`.
  - `ApplyTopology`: `SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero, SDC_APPLY (0x80) | flag)` where `Internal=0x01, Clone=0x02, Extend=0x04, External=0x08`.
  - `QueryActiveMonitorEndpoints`: `QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS = 0x02)` + `DisplayConfigGetDeviceInfo` (`GET_SOURCE_NAME = 1` for `\\.\DISPLAYx`, `GET_TARGET_NAME = 2` for EDID `monitorFriendlyDeviceName` and `outputTechnology` where `INTERNAL=0x80000000`, `DISPLAYPORT_EMBEDDED=11`, `UDI_EMBEDDED=13` mark `IsInternal = true`).
- `DisplayTopologyService`: `IsExtendSwitchOn` is `true` iff `mode == Extend`; `ToggleExtendInternal` switches `Extend -> Internal` and all other modes `-> Extend`; `GetHeroSubtitle` returns `"点击切回仅内置屏幕"` when `Extend`, and `"当前：{模式名} · 点击切换为扩展"` otherwise.

- [ ] **Step 4: Run tests to verify pass**

Run: `dotnet test tests\DisplayControl.Tests\DisplayControl.Tests.csproj --filter "BrightnessNormalizerTests|DisplayTopologyServiceTests"`
Expected: PASS.

- [ ] **Step 5: Commit**

```powershell
git add src/DisplayControl tests/DisplayControl.Tests
git commit -m "feat: add DisplayTopologyService, DisplayConfig P/Invoke, and BrightnessNormalizer"
```

---

### Task 3: Hardware Brightness Gateways, Coalescing Writer & Post-Switch Retry Coordinator

**Files:**
- Create: `src/DisplayControl/Services/CoalescingBrightnessWriter.cs`
- Create: `src/DisplayControl/Interop/Dxva2Native.cs`
- Create: `src/DisplayControl/Interop/LcdIoctlNative.cs`
- Create: `src/DisplayControl/Services/IBrightnessHardwareGateway.cs`
- Create: `src/DisplayControl/Services/Win32BrightnessGateway.cs`
- Create: `src/DisplayControl/Services/BrightnessCoordinator.cs`
- Test: `tests/DisplayControl.Tests/CoalescingBrightnessWriterTests.cs`
- Test: `tests/DisplayControl.Tests/BrightnessCoordinatorTests.cs`

**Interfaces:**
- Consumes: `BrightnessNormalizer`, `IDisplayTopologyGateway`, `ExternalMonitorInfo`, `DisplayTopologyMode`
- Produces:
  - `sealed class CoalescingBrightnessWriter : IAsyncDisposable { CoalescingBrightnessWriter(Func<string, int, CancellationToken, ValueTask> writeAction, TimeSpan minInterval); void Enqueue(string targetId, int percent); Task FlushAsync(CancellationToken ct = default); }`
  - `interface IBrightnessHardwareGateway : IDisposable { IReadOnlyList<ExternalMonitorInfo> ProbeExternalMonitors(); bool SetExternalBrightnessPercent(string id, int percent); int? GetInternalBrightnessPercent(); bool SetInternalBrightnessPercent(int percent); }`
  - `sealed record BrightnessSnapshot(int? InternalPercent, IReadOnlyList<ExternalMonitorInfo> ExternalMonitors, bool IsProbingExternal)`
  - `sealed class BrightnessCoordinator : IAsyncDisposable { event Action<BrightnessSnapshot>? StateChanged; BrightnessSnapshot Current { get; } Task RefreshAsync(DisplayTopologyMode mode, CancellationToken ct = default); void SetExternalBrightness(string monitorId, int percent); void SetInternalBrightness(int percent); Task FlushPendingWritesAsync(CancellationToken ct = default); }`

- [ ] **Step 1: Write failing tests for `CoalescingBrightnessWriter` and `BrightnessCoordinator`**

```csharp
// CoalescingBrightnessWriterTests.cs (Review Focus #2)
[Fact]
public async Task Enqueue_RapidBurst_WritesLatestValueAndSurvivesHardwareException()
{
    var written = new List<(string Id, int Val)>();
    var firstStarted = new TaskCompletionSource();
    var releaseFirst = new TaskCompletionSource();
    var callCount = 0;

    await using var writer = new CoalescingBrightnessWriter(async (id, val, ct) =>
    {
        var idx = Interlocked.Increment(ref callCount);
        if (idx == 1)
        {
            firstStarted.TrySetResult();
            await releaseFirst.Task;
            throw new IOException("Transient DDC I2C NAK");
        }
        lock (written) written.Add((id, val));
    }, TimeSpan.FromMilliseconds(10));

    writer.Enqueue("ext-0", 45);
    await firstStarted.Task;
    for (int v = 46; v <= 85; v++) writer.Enqueue("ext-0", v);
    releaseFirst.SetResult();

    await writer.FlushAsync();
    Assert.Single(written);
    Assert.Equal(("ext-0", 85), written[0]);
}

// BrightnessCoordinatorTests.cs (Review Focus #1)
[Fact]
public async Task RefreshAsync_WhenExtendJustActivated_RetriesUntilExternalMonitorAppears()
{
    int attempts = 0;
    var hw = new FakeBrightnessGateway
    {
        InternalPercent = 93,
        OnProbeExternal = () => ++attempts < 3
            ? Array.Empty<ExternalMonitorInfo>()
            : [new ExternalMonitorInfo("GSM7706", "LG HDR 4K", 100, 40)]
    };
    await using var coord = new BrightnessCoordinator(
        hw, retryDelays: [TimeSpan.FromMilliseconds(15), TimeSpan.FromMilliseconds(30), TimeSpan.FromMilliseconds(50)]);

    await coord.RefreshAsync(DisplayTopologyMode.Extend);

    Assert.Equal(3, attempts);
    Assert.Single(coord.Current.ExternalMonitors);
    Assert.Equal("LG HDR 4K", coord.Current.ExternalMonitors[0].FriendlyName);
    Assert.Equal(40, coord.Current.ExternalMonitors[0].CurrentPercent);
}
```

- [ ] **Step 2: Run tests to verify failure**

Run: `dotnet test tests\DisplayControl.Tests\DisplayControl.Tests.csproj --filter "CoalescingBrightnessWriterTests|BrightnessCoordinatorTests"`
Expected: FAIL.

- [ ] **Step 3: Implement `CoalescingBrightnessWriter`, `Dxva2Native`, `LcdIoctlNative`, `Win32BrightnessGateway`, and `BrightnessCoordinator`**

- `CoalescingBrightnessWriter`: maintain `Dictionary<string, int>` of latest pending values guarded by lock + `SemaphoreSlim` signal; background worker drains latest value per target, catches and logs/ignores transient exceptions so loop stays alive, waits `minInterval` (`50ms` in production).
- `Dxva2Native` + `Win32BrightnessGateway`:
  - Enumerate `EnumDisplayMonitors`, map `MONITORINFOEX.szDevice` against `IDisplayTopologyGateway.QueryActiveMonitorEndpoints()` to obtain friendly name (e.g., `"LG HDR 4K"`), skip internal endpoints, call `GetPhysicalMonitorsFromHMONITOR` + `GetVCPFeatureAndVCPFeatureReply(h, 0x10, ...)` directly (never call `GetCapabilitiesStringLength`). Cache open `PHYSICAL_MONITOR` handles keyed by monitor ID for fast `SetVCPFeature(h, 0x10, raw)` writes, and always call `DestroyPhysicalMonitors` before re-probing or disposing.
  - Internal panel: open `\\.\LCD` (`GENERIC_READ | GENERIC_WRITE`) and call `IOCTL_VIDEO_QUERY_DISPLAY_BRIGHTNESS (0x230498)` / `IOCTL_VIDEO_SET_DISPLAY_BRIGHTNESS (0x23049C)` (`ucDisplayPolicy = 0x03`, clamping to nearest supported byte from `IOCTL_VIDEO_QUERY_SUPPORTED_BRIGHTNESS = 0x230494` if returned); if `\\.\LCD` is unavailable, try zero-NuGet COM WMI (`Type.GetTypeFromProgID("WbemScripting.SWbemLocator")` on `root\wmi`) and return `null` cleanly if no internal panel exists.
- `BrightnessCoordinator`: default `retryDelays` = `[300ms, 900ms, 1800ms]`. When `mode == Internal`, skip external DDC probing (immediately clear cached external handles and report empty `ExternalMonitors`); when `mode != Internal` and `ProbeExternalMonitors()` is empty, set `IsProbingExternal = true`, notify `StateChanged`, and retry across `retryDelays` cancelling prior refresh if a newer `RefreshAsync` arrives.

- [ ] **Step 4: Run tests to verify pass**

Run: `dotnet test tests\DisplayControl.Tests\DisplayControl.Tests.csproj --filter "CoalescingBrightnessWriterTests|BrightnessCoordinatorTests"`
Expected: PASS.

- [ ] **Step 5: Commit**

```powershell
git add src/DisplayControl tests/DisplayControl.Tests
git commit -m "feat: implement native DDC/LCD brightness gateways, coalescing writer, and retry coordinator"
```

---

### Task 4: Startup Registry, Global Hotkeys, Tray Wheel Hook & Single-Instance Guard

**Files:**
- Create: `src/DisplayControl/Services/IStartupRegistryGateway.cs`
- Create: `src/DisplayControl/Services/StartupService.cs`
- Create: `src/DisplayControl/Interop/TrayAndHotkeyNative.cs`
- Create: `src/DisplayControl/Services/HotkeyParser.cs`
- Create: `src/DisplayControl/Services/HotkeyService.cs`
- Create: `src/DisplayControl/Services/TrayIconService.cs`
- Create: `src/DisplayControl/Services/SingleInstanceGuard.cs`
- Test: `tests/DisplayControl.Tests/StartupServiceTests.cs`
- Test: `tests/DisplayControl.Tests/HotkeyParserTests.cs`

**Interfaces:**
- Consumes: `HotkeyBinding`, `AppConfig`
- Produces:
  - `interface IStartupRegistryGateway { string? GetRunValue(string appName); void SetRunValue(string appName, string commandLine); void DeleteRunValue(string appName); }`
  - `sealed class StartupService(IStartupRegistryGateway registry, string currentExePath) { bool IsEnabled(); void SetEnabled(bool enabled); }`
  - `static class HotkeyParser { HotkeyBinding FromWpfKey(ModifierKeys modifiers, Key key); string Format(uint win32Modifiers, uint virtualKey); }`
  - `enum HotkeyAction { ToggleExtend = 1, ExternalBrightnessUp = 2, ExternalBrightnessDown = 3, InternalBrightnessUp = 4, InternalBrightnessDown = 5 }`
  - `interface IHotkeyService : IDisposable { event Action<HotkeyAction>? HotkeyPressed; IReadOnlySet<HotkeyAction> ConflictedActions { get; } void ApplyBindings(AppConfig config); }`
  - `sealed class TrayIconService : IDisposable { event Action? LeftClicked; event Action? MiddleClicked; event Action? RightClicked; event Action<int>? WheelDeltaSteps; void UpdateState(bool isExtended, string tooltip); RECT? TryGetIconRect(); }`
  - `sealed class SingleInstanceGuard : IDisposable { bool IsFirstInstance { get; } event Action? SecondInstanceSignaled; static void SignalExistingInstance(); }`

- [ ] **Step 1: Write failing tests for `StartupService` and `HotkeyParser`**

```csharp
// StartupServiceTests.cs (Review Focus #4)
[Fact]
public void IsEnabled_WhenExeMoved_ReturnsFalseUntilReEnabledWithCurrentPath()
{
    var reg = new FakeStartupRegistry();
    reg.SetRunValue("DisplayControl", "\"D:\\old\\DisplayControl.exe\"");
    var svc = new StartupService(reg, @"D:\tools\DisplayControl.exe");

    Assert.False(svc.IsEnabled());

    svc.SetEnabled(true);
    Assert.True(svc.IsEnabled());
    Assert.Equal("\"D:\\tools\\DisplayControl.exe\"", reg.GetRunValue("DisplayControl"));

    svc.SetEnabled(false);
    Assert.False(svc.IsEnabled());
    Assert.Null(reg.GetRunValue("DisplayControl"));
}

// HotkeyParserTests.cs
[Fact]
public void FromWpfKey_BackOrDeleteWithoutModifiers_ClearsBinding()
{
    var cleared = HotkeyParser.FromWpfKey(ModifierKeys.None, Key.Back);
    Assert.True(cleared.IsEmpty);
    Assert.Equal("未绑定", cleared.DisplayText);
}

[Fact]
public void FromWpfKey_CtrlAltE_ProducesWin32ModifiersAndDisplayText()
{
    var binding = HotkeyParser.FromWpfKey(ModifierKeys.Control | ModifierKeys.Alt, Key.E);
    Assert.False(binding.IsEmpty);
    Assert.Equal(0x0002u | 0x0001u, binding.Modifiers);
    Assert.Equal(0x45u, binding.VirtualKey);
    Assert.Equal("Ctrl+Alt+E", binding.DisplayText);
}
```

- [ ] **Step 2: Run tests to verify failure**

Run: `dotnet test tests\DisplayControl.Tests\DisplayControl.Tests.csproj --filter "StartupServiceTests|HotkeyParserTests"`
Expected: FAIL.

- [ ] **Step 3: Implement `StartupService`, `HotkeyParser`, `HotkeyService`, `TrayIconService`, and `SingleInstanceGuard`**

- `StartupService`: Win32 implementation uses `Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable)` with value `"DisplayControl"`. `IsEnabled()` trims surrounding quotes and compares full paths with `StringComparison.OrdinalIgnoreCase`.
- `HotkeyService`: binds `RegisterHotKey(hwnd, (int)action, modifiers | MOD_NOREPEAT (0x4000), vk)`; if registration returns `false` on a non-empty binding, records `action` in `ConflictedActions`.
- `TrayIconService`: registers icon via `Shell_NotifyIconW` (`NOTIFYICON_VERSION_4` or callback `WM_APP + 1`); installs `SetWindowsHookExW(WH_MOUSE_LL = 14)` that **immediately calls `CallNextHookEx` for every message except `WM_MOUSEWHEEL (0x020A)`**, and on `WM_MOUSEWHEEL` calls `Shell_NotifyIconGetRect` — if `PtInRect` matches, invokes `WheelDeltaSteps(delta / 120)`. Renders a crisp 32x32/64x64 monitor `HICON` using pure WPF `DrawingVisual` + `RenderTargetBitmap` + Win32 `CreateIconIndirect` (`user32.dll`/`gdi32.dll`, no `System.Drawing` NuGet) with an accent status dot when `isExtended == true` (calling `DestroyIcon` on prior `HICON`).
- `SingleInstanceGuard`: uses `Mutex(true, @"Local\DisplayControl_SingleInstance", out bool createdNew)` and `EventWaitHandle` `Local\DisplayControl_ShowFlyout` registered via `ThreadPool.RegisterWaitForSingleObject`.

- [ ] **Step 4: Run tests to verify pass**

Run: `dotnet test tests\DisplayControl.Tests\DisplayControl.Tests.csproj --filter "StartupServiceTests|HotkeyParserTests"`
Expected: PASS.

- [ ] **Step 5: Commit**

```powershell
git add src/DisplayControl tests/DisplayControl.Tests
git commit -m "feat: add StartupService, HotkeyService, TrayIconService wheel hook, and SingleInstanceGuard"
```

---

### Task 5: Layout A ViewModel (Switch Semantics, Independent Sliders, Presets & Settings)

**Files:**
- Create: `src/DisplayControl/ViewModels/ObservableObject.cs`
- Create: `src/DisplayControl/ViewModels/RelayCommand.cs`
- Create: `src/DisplayControl/ViewModels/MainViewModel.cs`
- Test: `tests/DisplayControl.Tests/MainViewModelTests.cs`

**Interfaces:**
- Consumes: `DisplayTopologyService`, `BrightnessCoordinator`, `ConfigService`, `StartupService`, `IHotkeyService`, `AppConfig`
- Produces:
  - `sealed class ExternalSliderViewModel : ObservableObject { string Id; string Name; int Brightness { get; set; } }`
  - `sealed class PresetItemViewModel : ObservableObject { int Index; string Name { get; set; } int ExternalBrightness { get; set; } int InternalBrightness { get; set; } ICommand ApplyCommand; ICommand SaveCurrentToPresetCommand; }`
  - `sealed class MainViewModel : ObservableObject` with bindable properties:
    - `string HeroTitle`, `string HeroSubtitle`, `bool IsExtendSwitchOn`, `bool IsMoreModesExpanded`, `DisplayTopologyMode CurrentMode`, `bool IsSettingsOpen`
    - `ObservableCollection<ExternalSliderViewModel> ExternalMonitors`, `bool HasActiveExternalMonitor`, `string ExternalStatusHint`
    - `int InternalBrightness { get; set; }`, `bool IsInternalAvailable`
    - `ObservableCollection<PresetItemViewModel> Presets`, `int StepPercent { get; set; }`, `bool RunAtStartup { get; set; }`
    - Hotkey display & conflict properties + `void UpdateHotkey(HotkeyAction action, HotkeyBinding binding)`
    - `Task RefreshFromSystemAsync()`, `void AdjustExternalBySteps(int steps)`, `void AdjustInternalBySteps(int steps)`

- [ ] **Step 1: Write failing tests in `tests/DisplayControl.Tests/MainViewModelTests.cs`**

```csharp
[Fact]
public async Task ApplyPreset_WhenInternalOnlyMode_SetsInternalAndSkipsInactiveExternalWithoutError()
{
    // Review Focus #5
    var ctx = TestHarness.Create(mode: DisplayTopologyMode.Internal, internalBrightness: 90, externals: []);
    await ctx.Vm.RefreshFromSystemAsync();

    Assert.False(ctx.Vm.IsExtendSwitchOn);
    Assert.False(ctx.Vm.HasActiveExternalMonitor);
    Assert.Equal("当前未启用外接屏", ctx.Vm.ExternalStatusHint);

    ctx.Vm.Presets[2].ApplyCommand.Execute(null); // 🌙 夜间: 外接 20 / 内置 35
    await ctx.Coordinator.FlushPendingWritesAsync();

    Assert.Equal(35, ctx.Vm.InternalBrightness);
    Assert.Empty(ctx.Gateway.ExternalWrites);

    // Tray wheel while inactive must safely no-op
    ctx.Vm.AdjustExternalBySteps(+1);
    Assert.Empty(ctx.Gateway.ExternalWrites);
}

[Fact]
public async Task SaveCurrentToPreset_CapturesBothSlidersAndPersistsToConfig()
{
    var ext = new ExternalMonitorInfo("GSM7706", "LG HDR 4K", 100, 40);
    var ctx = TestHarness.Create(mode: DisplayTopologyMode.Extend, internalBrightness: 82, externals: [ext]);
    await ctx.Vm.RefreshFromSystemAsync();

    Assert.Equal("扩展到 LG HDR 4K", ctx.Vm.HeroTitle);
    Assert.True(ctx.Vm.IsExtendSwitchOn);

    ctx.Vm.Presets[1].SaveCurrentToPresetCommand.Execute(null);

    var saved = ctx.ConfigService.Load();
    Assert.Equal(40, saved.Presets[1].ExternalBrightness);
    Assert.Equal(82, saved.Presets[1].InternalBrightness);
}

[Fact]
public async Task AdjustExternalBySteps_ClampsBetweenZeroAndHundred()
{
    var ext = new ExternalMonitorInfo("GSM7706", "LG HDR 4K", 100, 98);
    var ctx = TestHarness.Create(mode: DisplayTopologyMode.Extend, internalBrightness: 80, externals: [ext]);
    await ctx.Vm.RefreshFromSystemAsync();

    ctx.Vm.AdjustExternalBySteps(+1); // +5% -> clamped to 100%
    Assert.Equal(100, ctx.Vm.ExternalMonitors[0].Brightness);
}
```

- [ ] **Step 2: Run tests to verify failure**

Run: `dotnet test tests\DisplayControl.Tests\DisplayControl.Tests.csproj --filter MainViewModelTests`
Expected: FAIL.

- [ ] **Step 3: Implement `ObservableObject`, `RelayCommand`, and `MainViewModel`**

- Suppress hardware loopback writes when `RefreshFromSystemAsync()` or `BrightnessCoordinator.StateChanged` updates slider backing fields (`_suppressHardwareWrite` flag).
- `HeroTitle` = `"扩展到 " + ExternalMonitors[0].Name` when at least one external monitor is known (remembering the last seen external monitor friendly name across mode switches in session), else `"扩展到外接显示器"`.
- `ExternalStatusHint` = `"正在连接外接显示器..."` when `IsProbingExternal`, else `"当前未启用外接屏"` when `!HasActiveExternalMonitor`.
- Expose `FlushPendingWritesAsync()` on `BrightnessCoordinator` so tests and shutdown can await queued writes cleanly.

- [ ] **Step 4: Run tests to verify pass**

Run: `dotnet test tests\DisplayControl.Tests\DisplayControl.Tests.csproj --filter MainViewModelTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```powershell
git add src/DisplayControl tests/DisplayControl.Tests
git commit -m "feat: implement MainViewModel with Layout A state, presets, and settings bindings"
```

---

### Task 6: Windows 11 WPF Flyout UI (Layout A), App Lifecycle & Live Hardware Verification

**Files:**
- Create: `src/DisplayControl/UI/WindowBackdropHelper.cs`
- Create: `src/DisplayControl/UI/HotkeyRecorderBox.cs`
- Create: `src/DisplayControl/UI/FlyoutWindow.xaml`
- Create: `src/DisplayControl/UI/FlyoutWindow.xaml.cs`
- Create: `src/DisplayControl/App.xaml`
- Create: `src/DisplayControl/App.xaml.cs`

**Interfaces:**
- Consumes: `MainViewModel`, `DisplayTopologyService`, `BrightnessCoordinator`, `ConfigService`, `StartupService`, `HotkeyService`, `TrayIconService`, `SingleInstanceGuard`
- Produces: Complete runnable `DisplayControl.exe` single-file tray application.

- [ ] **Step 1: Implement `WindowBackdropHelper` and `HotkeyRecorderBox`**

- `WindowBackdropHelper`:
  - `ApplyWin11FlyoutChrome(Window window)`: sets `DWMWA_USE_IMMERSIVE_DARK_MODE (20) = 1`, `DWMWA_WINDOW_CORNER_PREFERENCE (33) = DWMWCP_ROUND (2)`, `DWMWA_SYSTEMBACKDROP_TYPE (38) = DWMSBT_TRANSIENTWINDOW (3)` (Acrylic) with dark fallback brush `#1E2028`.
  - `PositionNearTray(Window window, RECT? trayIconRect)`: uses `MonitorFromPoint` + `GetMonitorInfo` (`rcWork`) and `VisualTreeHelper.GetDpi(window)` to convert physical pixels to WPF DIPs, anchoring the `360px`-wide flyout `12px` inside the taskbar edge above/beside the tray icon without clipping off-screen on mixed-DPI setups.
- `HotkeyRecorderBox` (subclasses `TextBox`, `IsReadOnly = true`): on `PreviewKeyDown`, ignores standalone modifier presses (`LeftCtrl`, `LeftAlt`, etc.), clears binding on `Back`/`Delete` with no modifiers, and otherwise emits `HotkeyBinding` via `HotkeyParser.FromWpfKey`.

- [ ] **Step 2: Build `FlyoutWindow.xaml` and `FlyoutWindow.xaml.cs` implementing Layout A**

- Borderless non-resizable tool window (`Width="360"`, `SizeToContent="Height"`, `ShowInTaskbar="False"`, `Topmost="True"`), hides on `Deactivated` and `Escape`.
- **Main View (Layout A)**:
  - Hero toggle card: `HeroTitle`, `HeroSubtitle`, custom pill toggle switch bound to `ToggleExtendCommand` / `IsExtendSwitchOn`, and `▾ 全部 4 种模式` pill toggling `IsMoreModesExpanded`.
  - Collapsible 4-mode grid (`仅内置`, `扩展`, `仅外接`, `复制`) highlighting `CurrentMode`.
  - External monitor slider card(s) (`ItemsControl` over `ExternalMonitors` with custom smooth Win11 slider `0..100` + numeric `%`; disabled placeholder card showing `ExternalStatusHint` when `HasActiveExternalMonitor == false`).
  - Internal monitor slider card (`内置屏幕`, `0..100` + numeric `%`, disabled when `!IsInternalAvailable`).
  - Footer bar: 3 preset pills (`☀ 日间`, `💻 办公`, `🌙 夜间`) + `⚙ 设置` button switching to inline Settings subview.
- **Inline Settings View**:
  - Back header (`← 返回面板`), `开机自动启动` switch, step segmented buttons (`2% / 5% / 10%`), 5 `HotkeyRecorderBox` rows with inline red conflict badge when `ConflictedActions` contains the action, and 3 preset rows with editable name + `"保存当前亮度"` button.

- [ ] **Step 3: Wire `App.xaml` and `App.xaml.cs` lifecycle, `WM_DISPLAYCHANGE`, and dark tray context menu**

- `ShutdownMode="OnExplicitShutdown"`.
- Acquire `SingleInstanceGuard`; if `!IsFirstInstance`, call `SingleInstanceGuard.SignalExistingInstance()` and exit `0`.
- Create hidden `HwndSource` handling `WM_DISPLAYCHANGE (0x007E)` (debounced 250ms -> `MainViewModel.RefreshFromSystemAsync()` + `TrayIconService.UpdateState`) and hosting `HotkeyService`.
- Wire `TrayIconService`:
  - `LeftClicked` -> toggle `FlyoutWindow` (`RefreshFromSystemAsync()` + `PositionNearTray` + `Activate()`).
  - `MiddleClicked` -> `DisplayTopologyService.ToggleExtendInternal()` + refresh.
  - `WheelDeltaSteps` -> `MainViewModel.AdjustExternalBySteps(steps)`.
  - `RightClicked` -> open dark-styled WPF `ContextMenu` (`打开控制面板`, separator, 4 topology modes with checkmark, 3 presets, separator, `开机自动启动`, `退出`).
- Dispose `TrayIconService`, `HotkeyService`, `BrightnessCoordinator`, and `SingleInstanceGuard` cleanly on `Exit`.

- [ ] **Step 4: Run full unit test suite and publish single-file executable**

Run:
```powershell
dotnet test DisplayControl.sln
dotnet publish src\DisplayControl\DisplayControl.csproj -c Release -r win-x64 --no-self-contained -p:PublishSingleFile=true -o publish
```
Expected: All unit tests PASS (`0 failed`), `publish\DisplayControl.exe` generated cleanly with zero warnings/errors.

- [ ] **Step 5: Run non-destructive live smoke check on current machine**

Launch `publish\DisplayControl.exe` in background, verify process stays alive with `< 60 MB` working set, trigger second-instance wakeup (`publish\DisplayControl.exe` exits `0` signaling first instance to show flyout), confirm `%LOCALAPPDATA%\DisplayControl` / clean state without altering user's active brightness or startup registry, then stop the test instance cleanly by PID.

- [ ] **Step 6: Commit**

```powershell
git add src/DisplayControl
git commit -m "feat: add Win11 Layout A flyout UI, tray context menu, and app lifecycle"
```
