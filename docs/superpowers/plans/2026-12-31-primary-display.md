# Primary Display Control Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add one-click primary display identification and switching (`外接显示器 ↔ 内置屏幕`) to `DisplayControl` across the flyout screen cards, tray context menu, and global hotkeys while preserving exact multi-monitor relative layout.

**Architecture:** Extend `IDisplayTopologyGateway` and `DisplayConfigNative` with Win32 `EnumDisplayDevicesW` / `EnumDisplaySettingsExW` / `ChangeDisplaySettingsExW` (`DM_POSITION` + `CDS_SET_PRIMARY | CDS_UPDATEREGISTRY | CDS_NORESET` + atomic commit), backed by a pure `PrimaryDisplayLayoutCalculator` that shifts all active desktop sources by `(-targetX, -targetY)`. Surface primary state and commands on `MainViewModel`, `ExternalSliderViewModel`, `FlyoutWindow`, `HotkeyService` (`Ctrl+Alt+P` default), and the tray context menu independently of DDC/CI availability.

**Tech Stack:** C# 13, `.NET 10` (`net10.0-windows`, x64, WPF), pure Win32 `user32.dll` P/Invoke, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-31-primary-display-design.md`

## Global Constraints

- Target framework: `net10.0-windows` (`<PlatformTarget>x64</PlatformTarget>`, `<UseWPF>true</UseWPF>`), zero `<PackageReference>` items in `src/DisplayControl/DisplayControl.csproj`.
- Switching primary display must only modify `DEVMODEW.dmPositionX` / `dmPositionY` (`dmFields = DM_POSITION = 0x00000020`) and `CDS_SET_PRIMARY`; never alter resolution, refresh rate, orientation, HDR, or color depth.
- Primary display badges (`★ 主屏`) and switch buttons (`设为主屏`) appear only when `CurrentMode == DisplayTopologyMode.Extend` and at least 2 desktop display sources are active.
- Primary display detection and switching must work even when an active external monitor does not respond to DDC/CI brightness queries.
- Standard user privileges only; all UI copy in Simplified Chinese; work on feature branch `feat/primary-display` (never commit directly to `main`).

## Review Focus

1. **Asymmetric / negative-coordinate multi-monitor layout (e.g., 4K external monitor at `(-497, -2160)` centered above `(0, 0)` Surface panel):** Setting `\\.\DISPLAY2` as primary must shift `\\.\DISPLAY2` to `(0, 0)` and `\\.\DISPLAY1` to `(+497, +2160)`, and switching back to `\\.\DISPLAY1` must restore `(0, 0)` and `(-497, -2160)` without losing horizontal/vertical alignment. *(Tested in Task 1)*
2. **Partial staging failure in `ChangeDisplaySettingsExW`:** If any staged `CDS_NORESET` call fails (`!= 0`), the atomic commit must not execute (staged registry changes must be discarded/aborted) and `MainViewModel` must reflect the actual OS primary screen rather than optimistically flipping badges. *(Tested in Task 1 & Task 3)*
3. **Pressing `Ctrl+Alt+P` (`TogglePrimaryDisplay`) or viewing cards outside `Extend` mode (`Internal`, `External`, `Clone`) or when target is already primary:** Must safely no-op without calling `ChangeDisplaySettingsExW`, and `ShowPrimaryControls` must be `false` outside `Extend` mode. *(Tested in Task 1 & Task 3)*
4. **v1 `config.json` upgrade vs user-cleared `TogglePrimaryHotkey`:** Loading an existing `config.json` lacking `"TogglePrimaryHotkey"` must populate the default `Ctrl+Alt+P`, while saving an explicitly cleared `TogglePrimaryHotkey` (`Backspace` -> `VirtualKey = 0`) must reload as `"未绑定"` instead of reverting to `Ctrl+Alt+P`. *(Tested in Task 2)*
5. **Active external monitor without DDC/CI support + flyout hide on primary migration:** In `Extend` mode with `ExternalMonitors` empty (non-DDC monitor) but 2 active GDI sources, `MainViewModel` must still expose the external screen's primary state/switch command on the placeholder card and tray menu, and switching primary from the flyout must raise `PrimaryDisplaySwitched` so `FlyoutWindow` hides cleanly as the taskbar migrates. *(Tested in Task 3)*

---

### Task 1: Coordinate Translation Calculator, Win32 `DEVMODE` Interop & `DisplayTopologyService`

**Files:**
- Create: `src/DisplayControl/Services/PrimaryDisplayLayoutCalculator.cs`
- Modify: `src/DisplayControl/Services/IDisplayTopologyGateway.cs`
- Modify: `src/DisplayControl/Interop/DisplayConfigNative.cs`
- Modify: `src/DisplayControl/Models/MonitorTarget.cs`
- Modify: `src/DisplayControl/Services/Win32BrightnessGateway.cs`
- Modify: `src/DisplayControl/Services/DisplayTopologyService.cs`
- Modify: `tests/DisplayControl.Tests/DisplayTopologyServiceTests.cs`
- Modify: `tests/DisplayControl.Tests/MainViewModelTests.cs`
- Modify: `tests/DisplayControl.Tests/ReviewFixesTests.cs`
- Test: `tests/DisplayControl.Tests/PrimaryDisplayServiceTests.cs`

**Interfaces:**
- Consumes: `DisplayTopologyMode`, `MonitorEndpointInfo`
- Produces:
  - `sealed record DesktopDisplaySource(string GdiDeviceName, int PositionX, int PositionY, bool IsPrimary)`
  - `sealed record TranslatedDisplayPosition(string GdiDeviceName, int NewPositionX, int NewPositionY, bool SetAsPrimary)`
  - `sealed record ActiveScreenTarget(string GdiDeviceName, string FriendlyName, bool IsInternal, bool IsPrimary)`
  - `static class PrimaryDisplayLayoutCalculator { IReadOnlyList<TranslatedDisplayPosition> ComputeTranslation(IReadOnlyList<DesktopDisplaySource> sources, string targetGdiDeviceName); }`
  - `IDisplayTopologyGateway`: adds `IReadOnlyList<DesktopDisplaySource> QueryDesktopDisplaySources()` and `bool TrySetPrimaryDisplay(string targetGdiDeviceName)`
  - `ExternalMonitorInfo`: adds trailing optional field `string GdiDeviceName = ""`
  - `DisplayTopologyService`: adds `IReadOnlyList<ActiveScreenTarget> GetActiveScreenTargets()`, `bool SetPrimaryScreen(string gdiDeviceName)`, `bool CyclePrimaryScreen()`

- [ ] **Step 1: Write failing tests in `tests/DisplayControl.Tests/PrimaryDisplayServiceTests.cs`**

```csharp
[Fact]
public void ComputeTranslation_WhenExternalAboveAtNegativeOffset_TranslatesAllScreensPreservingRelativeLayout()
{
    // Review Focus #1: Surface at (0,0), LG 4K centered above at (-497, -2160)
    DesktopDisplaySource[] sources =
    [
        new(@"\\.\DISPLAY1", 0, 0, IsPrimary: true),
        new(@"\\.\DISPLAY2", -497, -2160, IsPrimary: false)
    ];

    var toExternal = PrimaryDisplayLayoutCalculator.ComputeTranslation(sources, @"\\.\DISPLAY2");
    Assert.Equal(2, toExternal.Count);
    Assert.Equal(new TranslatedDisplayPosition(@"\\.\DISPLAY2", 0, 0, SetAsPrimary: true), toExternal[0]);
    Assert.Equal(new TranslatedDisplayPosition(@"\\.\DISPLAY1", 497, 2160, SetAsPrimary: false), toExternal[1]);

    // Round-trip back to \\.\DISPLAY1 restores exact original coordinates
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
    // Review Focus #3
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
public void CyclePrimaryScreen_OnlyActsInExtendModeAndCyclesBetweenInternalAndExternal()
{
    var fake = new FakePrimaryTopologyGateway
    {
        Current = DisplayTopologyMode.Internal,
        Sources =
        [
            new(@"\\.\DISPLAY1", 0, 0, IsPrimary: true),
            new(@"\\.\DISPLAY2", -497, -2160, IsPrimary: false)
        ]
    };
    var svc = new DisplayTopologyService(fake);

    // Non-Extend mode -> no-op
    Assert.False(svc.CyclePrimaryScreen());
    Assert.Empty(fake.SetPrimaryCalls);

    // Extend mode -> switches to \\.\DISPLAY2
    fake.Current = DisplayTopologyMode.Extend;
    Assert.True(svc.CyclePrimaryScreen());
    Assert.Equal([@"\\.\DISPLAY2"], fake.SetPrimaryCalls);
}
```

- [ ] **Step 2: Run test to verify failure**

Run: `dotnet test tests\DisplayControl.Tests\DisplayControl.Tests.csproj --filter PrimaryDisplayServiceTests`
Expected: FAIL (`PrimaryDisplayLayoutCalculator` / `DesktopDisplaySource` not defined).

- [ ] **Step 3: Implement `PrimaryDisplayLayoutCalculator`, Win32 `DEVMODE` interop in `DisplayConfigNative`, and `DisplayTopologyService` methods**

- `PrimaryDisplayLayoutCalculator.ComputeTranslation`: returns `[]` if `sources.Count < 2`, target missing, or target already has `IsPrimary && PositionX == 0 && PositionY == 0`. Otherwise computes `(dx, dy) = (target.PositionX, target.PositionY)` and returns `TranslatedDisplayPosition` items ordered with `SetAsPrimary == true` first.
- `DisplayConfigNative`:
  - `QueryDesktopDisplaySources()`: enumerates `EnumDisplayDevicesW(null, i, ref dd, 0)` where `(dd.StateFlags & 0x01) != 0` (`DISPLAY_DEVICE_ATTACHED_TO_DESKTOP`), reads `(dmPositionX, dmPositionY)` via `EnumDisplaySettingsExW(dd.DeviceName, ENUM_CURRENT_SETTINGS = -1, ref dm, 0)`, and sets `IsPrimary = (dd.StateFlags & 0x04) != 0` (`DISPLAY_DEVICE_PRIMARY_DEVICE`).
  - `TrySetPrimaryDisplay(string targetGdiDeviceName)`: computes translation from `QueryDesktopDisplaySources()`. For each item, creates a clean `DEVMODEW` (`dmSize = (ushort)Marshal.SizeOf<DEVMODEW>()`, `dmFields = DM_POSITION (0x20)`, `dmPositionX = item.NewPositionX`, `dmPositionY = item.NewPositionY`) and calls `ChangeDisplaySettingsExW(item.GdiDeviceName, ref dm, IntPtr.Zero, CDS_UPDATEREGISTRY (0x01) | CDS_NORESET (0x10000000) | (item.SetAsPrimary ? CDS_SET_PRIMARY (0x10) : 0), IntPtr.Zero)`. If any staging call returns `!= 0`, calls `ChangeDisplaySettingsExW(null, IntPtr.Zero, IntPtr.Zero, CDS_RESET (0x40000000), IntPtr.Zero)` / re-stages original positions and returns `false`. Otherwise commits via `ChangeDisplaySettingsExW(null, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero) == 0`.
- `Win32BrightnessGateway`: pass `mi.szDevice` into `ExternalMonitorInfo(..., GdiDeviceName: mi.szDevice)`.
- `DisplayTopologyService`: implement `GetActiveScreenTargets()` (joining `QueryDesktopDisplaySources()` with `QueryActiveMonitorEndpoints()`), `SetPrimaryScreen(string gdiDeviceName)` (returns `false` unless `GetCurrentMode() == Extend`), and `CyclePrimaryScreen()`. Update existing test fakes (`DisplayTopologyServiceTests`, `MainViewModelTests`, `ReviewFixesTests`) with `QueryDesktopDisplaySources()` and `TrySetPrimaryDisplay(...)`.

- [ ] **Step 4: Run full test suite to verify pass**

Run: `dotnet test DisplayControl.sln`
Expected: PASS.

- [ ] **Step 5: Commit**

```powershell
git add src/DisplayControl tests/DisplayControl.Tests docs/superpowers/plans/2026-12-31-primary-display.md
git commit -m "feat: add primary display layout calculator and Win32 ChangeDisplaySettingsEx interop"
```

---

### Task 2: `TogglePrimaryHotkey` Config Upgrade & `HotkeyService` Support

**Files:**
- Modify: `src/DisplayControl/Models/AppConfig.cs`
- Modify: `src/DisplayControl/Services/ConfigService.cs`
- Modify: `src/DisplayControl/Services/HotkeyService.cs`
- Test: `tests/DisplayControl.Tests/ConfigServiceTests.cs`

**Interfaces:**
- Consumes: `HotkeyBinding`
- Produces:
  - `AppConfig`: `const uint VkP = 0x50;`, `HotkeyBinding TogglePrimaryHotkey` defaulting to `Ctrl+Alt+P`
  - `HotkeyAction.TogglePrimaryDisplay = 6` bound in `HotkeyService.ApplyBindings`

- [ ] **Step 1: Write failing tests in `tests/DisplayControl.Tests/ConfigServiceTests.cs`**

```csharp
[Fact]
public void Load_LegacyV1JsonWithoutTogglePrimaryHotkey_PopulatesDefaultCtrlAltP_WhileClearedStaysEmpty()
{
    // Review Focus #4
    var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"dc-test-{Guid.NewGuid():N}")).FullName;
    var path = Path.Combine(dir, "config.json");
    try
    {
        File.WriteAllText(path, """{"StepPercent": 5}""");
        var svc = new ConfigService(path);

        var upgraded = svc.Load();
        Assert.False(upgraded.TogglePrimaryHotkey.IsEmpty);
        Assert.Equal("Ctrl+Alt+P", upgraded.TogglePrimaryHotkey.DisplayText);

        upgraded.TogglePrimaryHotkey = HotkeyBinding.Empty();
        svc.Save(upgraded);

        var reloaded = svc.Load();
        Assert.True(reloaded.TogglePrimaryHotkey.IsEmpty);
        Assert.Equal("未绑定", reloaded.TogglePrimaryHotkey.DisplayText);
    }
    finally
    {
        Directory.Delete(dir, recursive: true);
    }
}
```

- [ ] **Step 2: Run test to verify failure**

Run: `dotnet test tests\DisplayControl.Tests\DisplayControl.Tests.csproj --filter ConfigServiceTests`
Expected: FAIL (`TogglePrimaryHotkey` not defined).

- [ ] **Step 3: Implement `TogglePrimaryHotkey` in `AppConfig`, `ConfigService`, and `HotkeyService`**

Add `VkP = 0x50` and `TogglePrimaryHotkey` (`Modifiers = ModControl | ModAlt`, `VirtualKey = VkP`, `DisplayText = "Ctrl+Alt+P"`) to `AppConfig` and `AppConfig.CreateDefault()`, sanitize it in `ConfigService.Sanitize`, add `TogglePrimaryDisplay = 6` to `HotkeyAction`, and bind `TryBind(HotkeyAction.TogglePrimaryDisplay, config.TogglePrimaryHotkey)` in `HotkeyService.ApplyBindings`.

- [ ] **Step 4: Run full test suite to verify pass**

Run: `dotnet test DisplayControl.sln`
Expected: PASS.

- [ ] **Step 5: Commit**

```powershell
git add src/DisplayControl tests/DisplayControl.Tests
git commit -m "feat: add TogglePrimaryHotkey config persistence and HotkeyService binding"
```

---

### Task 3: `MainViewModel` Primary Display State, Non-DDC External Support & Switch Commands

**Files:**
- Modify: `src/DisplayControl/ViewModels/MainViewModel.cs`
- Test: `tests/DisplayControl.Tests/MainViewModelTests.cs`

**Interfaces:**
- Consumes: `DisplayTopologyService` (`GetActiveScreenTargets`, `SetPrimaryScreen`, `CyclePrimaryScreen`), `HotkeyAction.TogglePrimaryDisplay`, `AppConfig.TogglePrimaryHotkey`
- Produces:
  - `ExternalSliderViewModel`: `string GdiDeviceName`, `bool IsPrimary`, `bool ShowPrimaryBadge`, `bool ShowSetPrimaryButton`, `ICommand SetPrimaryCommand`
  - `MainViewModel`:
    - `event Action? PrimaryDisplaySwitched`
    - `IReadOnlyList<ActiveScreenTarget> ActiveScreens`
    - `bool ShowPrimaryControls` (`CurrentMode == Extend && ActiveScreens.Count >= 2`)
    - `bool IsInternalPrimary`, `bool ShowInternalPrimaryBadge`, `bool ShowSetInternalPrimaryButton`, `ICommand SetInternalPrimaryCommand`
    - Non-DDC active external placeholder support: `string ExternalPlaceholderTitle`, `bool ShowPlaceholderPrimaryBadge`, `bool ShowPlaceholderSetPrimaryButton`, `ICommand SetPlaceholderPrimaryCommand`
    - `HotkeyBinding TogglePrimaryHotkey`, `bool HasTogglePrimaryConflict`
    - `void ExecuteSetPrimary(string gdiDeviceName)`, `void ExecuteCyclePrimary()`

- [ ] **Step 1: Write failing tests in `tests/DisplayControl.Tests/MainViewModelTests.cs`**

```csharp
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
    // Review Focus #2 & #3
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

    // Switch to Extend, but simulate Win32 ChangeDisplaySettingsEx failure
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
    // Review Focus #5: External monitor active in Extend mode, but DDC returns []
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
```

- [ ] **Step 2: Run test to verify failure**

Run: `dotnet test tests\DisplayControl.Tests\DisplayControl.Tests.csproj --filter MainViewModelTests`
Expected: FAIL (missing primary properties/commands on `MainViewModel` and `ExternalSliderViewModel`).

- [ ] **Step 3: Implement primary display properties, non-DDC fallback, and commands in `MainViewModel`**

- Refresh `ActiveScreens` from `_topologyService.GetActiveScreenTargets()` inside `RefreshFromSystemAsync()`, `ExecuteToggleExtend()`, `ApplyMode()`, `ExecuteSetPrimary()`, and `ExecuteCyclePrimary()`.
- Match each `ExternalSliderViewModel` to its `ActiveScreenTarget` by `GdiDeviceName` (falling back to the single external `ActiveScreenTarget` if `GdiDeviceName` is empty) and update `IsPrimary` / `ShowPrimaryBadge` (`ShowPrimaryControls && IsPrimary`) / `ShowSetPrimaryButton` (`ShowPrimaryControls && !IsPrimary`).
- When `ShowExternalPlaceholder == true` and an external `ActiveScreenTarget` exists in `Extend` mode (`!_isProbingExternal`), expose its `FriendlyName` via `ExternalPlaceholderTitle`, set `ExternalStatusHint = "不支持软件调光"`, and drive `ShowPlaceholderPrimaryBadge` / `ShowPlaceholderSetPrimaryButton` / `SetPlaceholderPrimaryCommand`. (When no external `ActiveScreenTarget` exists, keep `ExternalPlaceholderTitle = "外接显示器"` and `ExternalStatusHint = "当前未启用外接屏"`.)
- `ExecuteSetPrimary(gdiDeviceName)`: calls `_topologyService.SetPrimaryScreen(gdiDeviceName)`, refreshes `ActiveScreens` from OS, updates all primary flags, and invokes `PrimaryDisplaySwitched` + `StateSummaryChanged` iff the switch succeeded.
- Wire `HotkeyAction.TogglePrimaryDisplay` in `UpdateHotkey(...)`, `TogglePrimaryHotkey`, and `HasTogglePrimaryConflict`.

- [ ] **Step 4: Run full test suite to verify pass**

Run: `dotnet test DisplayControl.sln`
Expected: PASS.

- [ ] **Step 5: Commit**

```powershell
git add src/DisplayControl tests/DisplayControl.Tests
git commit -m "feat: add primary display state, non-DDC fallback, and switch commands to MainViewModel"
```

---

### Task 4: `FlyoutWindow` Inline Primary Controls, Tray Menu, Hotkey UI, Screenshots & `README.md`

**Files:**
- Modify: `src/DisplayControl/UI/FlyoutWindow.xaml`
- Modify: `src/DisplayControl/UI/FlyoutWindow.xaml.cs`
- Modify: `src/DisplayControl/App.xaml.cs`
- Modify: `README.md`
- Modify: `docs/images/flyout-main.png`
- Modify: `docs/images/flyout-settings.png`

**Interfaces:**
- Consumes: `MainViewModel` primary properties/commands/event, `HotkeyAction.TogglePrimaryDisplay`
- Produces: Updated `DisplayControl.exe` single-file release build, refreshed `2x` HiDPI UI screenshots, and updated `README.md`.

- [ ] **Step 1: Add inline `★ 主屏` badge / `设为主屏` button and settings hotkey row to `FlyoutWindow`**

- In `FlyoutWindow.xaml`:
  - Define a compact `PrimaryBadgeStyle` (`CornerRadius="4"`, `Background="#2E3B82F6"`, `BorderBrush="#6660A5FA"`, `Padding="6,1"`, `Text="★ 主屏"`, `Foreground="#93C5FD"`, `FontSize="10.5"`) and a compact `SetPrimaryButtonStyle` based on `PillButtonStyle` (`Padding="6,1"`, `FontSize="10.5"`, `Content="设为主屏"`).
  - Add the badge + button to the header `DockPanel` of:
    1. Active external monitor cards (`ShowPrimaryBadge` / `ShowSetPrimaryButton` / `SetPrimaryCommand`),
    2. Placeholder external card (`ShowPlaceholderPrimaryBadge` / `ShowPlaceholderSetPrimaryButton` / `SetPlaceholderPrimaryCommand`, binding title text to `ExternalPlaceholderTitle`),
    3. Internal monitor card (`ShowInternalPrimaryBadge` / `ShowSetInternalPrimaryButton` / `SetInternalPrimaryCommand`).
  - In the Settings view Global Hotkeys card, add the `切换主屏幕` row bound to `HotkeyAction.TogglePrimaryDisplay`, `TogglePrimaryHotkey`, and `HasTogglePrimaryConflict`.
- In `FlyoutWindow.xaml.cs`: subscribe to `viewModel.PrimaryDisplaySwitched` so if `IsVisible`, the flyout hides cleanly (`Hide()`) as Windows migrates the system tray to the newly selected primary display.

- [ ] **Step 2: Wire `HotkeyAction.TogglePrimaryDisplay` and tray context menu items in `App.xaml.cs`**

- In `App.OnHotkeyPressed`: handle `HotkeyAction.TogglePrimaryDisplay` -> `_mainViewModel.ExecuteCyclePrimary()`.
- In `App.ShowTrayContextMenu`: when `_mainViewModel.ShowPrimaryControls` is `true`, insert a section of checkable `MenuItem`s (`主屏幕：{screen.FriendlyName}`, `IsChecked = screen.IsPrimary`) calling `_mainViewModel.ExecuteSetPrimary(screen.GdiDeviceName)` followed by a `Separator`.

- [ ] **Step 3: Regenerate `docs/images/flyout-main.png` & `docs/images/flyout-settings.png` and update `README.md`**

- Re-render `docs/images/flyout-main.png` (showing `★ 主屏` and `设为主屏` pills in `Extend` mode) and `docs/images/flyout-settings.png` (showing `切换主屏幕` = `Ctrl+Alt+P`), inspect both images visually, and update `README.md` feature list, tray menu description, and default hotkey list.

- [ ] **Step 4: Run full unit test suite, publish single-file `DisplayControl.exe`, and run live read-only hardware check**

Run:
```powershell
dotnet test DisplayControl.sln
dotnet publish src\DisplayControl\DisplayControl.csproj -c Release -r win-x64 --no-self-contained -p:PublishSingleFile=true -o publish
```
Verify read-only `DisplayTopologyService.GetActiveScreenTargets()` on the current machine accurately reports `\\.\DISPLAY1` (`内置屏幕`, `IsPrimary=True`) and `\\.\DISPLAY2` (`LG HDR 4K`, `IsPrimary=False`) without altering the user's current primary screen, and verify `publish\DisplayControl.exe` launches cleanly.

- [ ] **Step 5: Commit**

```powershell
git add src/DisplayControl README.md docs/images
git commit -m "feat: add primary display UI pills, tray menu items, hotkey row, and updated docs"
```
