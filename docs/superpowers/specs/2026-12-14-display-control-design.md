# DisplayControl 设计文档

- **日期**：2026-12-14
- **目标平台**：Windows 11 x64（开发与目标机器已安装 `.NET 10 Desktop Runtime`）
- **规模定位**：独立轻量桌面工具项目（单进程系统托盘应用）

---

## 1. 背景与初衷（Intent & Why）

在笔记本（Surface 内置屏）外接显示器（LG HDR 4K）的日常工作流中，存在两个高频但割裂的操作痛点：
1. **外接显示器亮度难以顺手调节**：Windows 原生快捷设置只能调内置屏亮度；常见的第三方工具如 Twinkle Tray 基于 Electron 内存占用高，且因依赖解析显示器 MCCS Capabilities 字符串与 WMI 匹配，在 LG HDR 4K 等显示器上会出现完全识别不到外接屏的问题；而使用 `ControlMyMonitor` 又缺乏直观统一的交互面板。
2. **是否扩展到外接屏需要来回翻系统设置**：切换“扩展桌面”与“仅内置屏幕”（或其他投影模式）需要进入 Windows 显示设置或 `Win+P` 菜单，无法与亮度控制在一个入口内快速完成。

**DisplayControl** 的目标是提供一个**轻量、毫秒级响应、零第三方工具与零第三方库依赖**的统一系统托盘入口与全局快捷键工具，在一个精致面板中同时搞定“多屏模式切换”和“内外屏独立亮度调节”。

---

## 2. 目标、非目标与反目标（Goals, Non-Goals, Anti-Goals）

### Goals（核心目标）
1. **零第三方依赖硬件直控**：100% 通过 Windows 原生系统 DLL 控制外接屏亮度、内置屏亮度和显示拓扑切换，不打包或调用 `ControlMyMonitor.exe`，不引入任何第三方 NuGet 包。
2. **100% 稳定识别外接屏**：绕过脆弱的 MCCS Capabilities 字符串解析，直接探测并读写 DDC/CI VCP `0x10` 亮度寄存器。
3. **内外屏独立双滑块调光**：外接显示器与内置屏幕各自拥有独立的百分比亮度滑块，互不干扰。
4. **高频一键切换 + 完整四模式支持**：默认主交互一键切换「扩展 ↔ 仅内置屏幕」，同时支持展开选择全部 4 种系统投影模式（仅内置 / 扩展 / 仅外接 / 复制）。
5. **多维快捷入口**：支持系统托盘美观悬浮面板、托盘图标滚轮/中键盲操、以及自定义全局快捷键。
6. **常用配置与开机自启**：支持免管理员权限的开机自启开关、预设档位、步进幅度与全局热键持久化配置。

### Non-Goals（非目标 / 本期不做）
- 不做色温（Night Light）、对比度、音量、输入源（VCP `0x60`）等扩展 OSD 全家桶管理，保持界面专注克制。
- 不做按时间/日出日落自动变光的后台定时任务调度（通过底栏一键场景预设替代）。
- 不做多语言国际化框架（界面统一采用清晰自然的简体中文）。

### Anti-Goals（反目标 / 即使功能可用也视为失败的情况）
- **后台臃肿**：严禁使用 Electron / WebView2 等多进程重型容器，常驻内存需保持在轻量原生桌面应用水准（~25–35 MB 量级）。
- **拖拽卡顿或阻塞 UI**：严禁在 UI 线程同步调用 DDC/CI 接口导致拖动滑块掉帧、鼠标卡滞或窗口假死。
- **过度依赖能力声明过滤设备**：严禁因为 `GetCapabilitiesStringLength` 失败或返回非标字符串而隐藏实际支持 VCP `0x10` 的外接显示器。
- **弹 UAC 管理员权限框**：日常启动、调光、切屏、设置开机自启均须在标准用户权限下静默完成。

---

## 3. 系统与硬件约束（Constraints & Verified Hardware Findings）

经在目标机器（Surface 内置屏 `LGD077A` + 外接 `LG HDR 4K / GSM7706`，Windows 11 专业版 x64）实测验证：
1. **外接屏停用时的系统级限制（用户已确认合理）**：当显示模式处于“仅内置屏幕（`INTERNAL`）”或物理拔线时，Windows 会将外接屏从桌面活跃 `HMONITOR` 中卸载，此时无法通过 DDC/CI 读写外接屏亮度；仅当外接屏处于激活桌面路径（`EXTEND`、`EXTERNAL`、`CLONE`）时可读写。
2. **显示模式切换后的链路握手延迟**：调用 `SetDisplayConfig` 切换到扩展或仅外接模式后，DisplayPort/HDMI 唤醒与 DDC/CI I2C 通道就绪需要约 `300ms ~ 2000ms`，期间首次读取 VCP `0x10` 可能暂时失败，必须设计后台非阻塞重试机制。
3. **DDC/CI 总线速率限制**：单次 `SetVCPFeature` / `GetVCPFeatureAndVCPFeatureReply` 硬件耗时约 `30ms ~ 80ms`，连续高频轰炸会导致显示器固件丢包，必须采用“最新值合并（Coalescing）”异步队列。
4. **双高分屏异构 DPI**：内置 Surface 屏幕与外接 4K 显示器缩放比例可能不同，弹窗定位（紧贴任务栏托盘区）与字体渲染必须支持 `PerMonitorV2` DPI 感知。
5. **托盘滚轮的系统限制**：Windows `Shell_NotifyIconW` 回调消息不直接派发 `WM_MOUSEWHEEL`，需结合 `Shell_NotifyIconGetRect` 与极轻量的鼠标滚轮钩子实现“仅当光标悬停在本应用托盘图标矩形内时拦截滚轮调光”。

---

## 4. 备选方案对比与选型结论（Approaches）

| 维度 | 方案 1：C# (.NET 10 WPF) + 纯原生 Win32 P/Invoke（已选定） | 方案 2：纯原生 C++20（MSVC Win32 + Direct2D 自绘） | 方案 3：原生轻量宿主 + 系统内置 WebView2 |
|---|---|---|---|
| **UI 与交互落地** | 原生矢量渲染、`PerMonitorV2` 跨屏高 DPI 稳健，平滑抽屉展开、滑块拖拽与快捷键录制组件成熟 | 所有控件、命中测试、动画、焦点与快捷键录入均需手写 D2D 状态机，UI 工程量大 | HTML/CSS 还原度高，但首次冷启动或窗口唤醒易有闪烁 |
| **第三方依赖** | **零**（纯系统 `.NET 10 Desktop Runtime` + Win32 DLL） | **零**（纯系统 Win32 / D2D DLL） | **零第三方库**，但强耦合 Edge WebView2 运行时 |
| **体积与内存** | 单文件约 `~300 KB`（框架依赖），常驻内存 `~25–35 MB` | 单文件约 `~200 KB`，常驻内存 `~5–8 MB` | 宿主小，但 `msedgewebview2.exe` 子进程群常驻 `80–150 MB` |
| **可维护性** | 结构清晰，后续调整界面与扩展配置项成本极低 | 自绘布局改动繁琐 | 前后端通信桥接多一层复杂度 |

**选型结论**：用户选定 **方案 1（C# .NET 10 WPF + 纯原生 Win32 API）**，在保证零第三方依赖、秒开响应与低内存占用的前提下，兼顾最佳的双高分屏 UI 精致度与长期可维护性。

---

## 5. 已确定的产品与技术设计（Confirmed Design）

### 5.1 用户已明确拍板的设计项
1. **交互主入口**：系统托盘常驻图标 + 美观轻量的深色圆角悬浮面板 + 全局快捷键。
2. **弹窗布局（采用原型方案 A：主开关优先 + 折叠四模式）**：
   - **顶部主卡片**：左侧显示标题（如 `扩展到 LG HDR 4K`，未识别具体型号时回退为 `扩展到外接显示器`）与副标题状态说明，右侧为醒目的一键 Switch 开关（默认执行 `扩展 ↔ 仅内置屏幕` 切换）；附带 `▾ 全部 4 种模式` 折叠胶囊按钮，点击后在卡片下方平滑展开四宫格模式选择器（`仅内置` / `扩展` / `仅外接` / `复制`，高亮当前激活项）。
   - **中部双独立亮度卡片**：
     - 外接屏亮度行（显示物理显示器友好名称 + 实时百分比 + 平滑滑块 `0%–100%`；若存在多台支持 DDC/CI 的外接屏则动态渲染多行；当处于“仅内置屏幕”或未接外接屏时整行置灰并标注“当前未启用外接屏”）。
     - 内置屏亮度行（显示 `内置屏幕` + 实时百分比 + 平滑滑块 `0%–100%`；当处于“仅外接屏幕”模式或台式机无内置屏时置灰或隐藏）。
   - **底部快捷与设置栏**：左侧放置 3 个一键预设胶囊按钮，右侧放置 `⚙ 设置` 按钮（点击在弹窗内切换至设置子视图，不额外乱弹第二个独立大窗口）。
3. **配置与开机自启**：提供可视化设置视图，支持配置开机自启与常用参数持久化。

### 5.2 架构师补充的默认决策（Agent Calls，供审阅）
1. **托盘图标快捷手势** *（Agent Call）*：
   - **左键单击**：弹出/收起主悬浮面板（面板失去焦点自动收起）。
   - **中键单击**：无需打开面板，直接执行最高频的「扩展 ↔ 仅内置屏幕」切换。
   - **悬停滚轮**：当鼠标光标位于本程序托盘图标矩形内滚动滚轮时，按配置步进（默认 `5%`）直接增减外接屏亮度（仅在 `WM_MOUSEWHEEL` 事件触发时调用 `Shell_NotifyIconGetRect` 比对坐标，其余鼠标移动事件直接透传放行，确保系统鼠标零额外开销）。
   - **右键单击**：弹出精简深色上下文菜单（`打开面板`、四模式快捷切换、`开机自启`、`退出`）。
2. **主开关在非标准状态下的语义** *（Agent Call）*：
   - 当前为 `扩展（EXTEND）` 时，主开关处于 **开启（ON）** 状态，点击切回 `仅内置屏幕（INTERNAL）`。
   - 当前为 `仅内置（INTERNAL）`、`仅外接（EXTERNAL）` 或 `复制（CLONE）` 时，主开关处于 **关闭（OFF）** 状态（副标题提示当前实际模式，例如“当前：仅外接屏幕，点击切换为扩展”），点击主开关一律切至 `扩展（EXTEND）`。这样保证主开关永远语义明确、可预期。
3. **常用配置项的具体范围与默认值** *（Agent Call）*：
   - **开机自启**：默认关闭；开启时写入 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\DisplayControl`（带引号的当前 `.exe` 绝对路径），关闭时删除该键值。
   - **全局快捷键**（通过 `RegisterHotKey` 注册，支持在设置页按键录制或清空禁用，若热键被其他软件占用则在设置页内联提示冲突）：
     - 切换「扩展 ↔ 仅内置」：默认 `Ctrl + Alt + E`
     - 外接屏亮度 `+` / `-`：默认 `Ctrl + Alt + Up` / `Ctrl + Alt + Down`
     - 内置屏亮度 `+` / `-`：默认留空未绑定（系统自带键盘亮度键通常已够用，用户可按需录制绑定）
   - **调节步进值**：可选 `2%` / `5%` / `10%`（默认 `5%`），作用于托盘滚轮与全局快捷键。
   - **3 组快捷亮度预设**：默认提供 `☀ 日间`（外接 `70%` / 内置 `85%`）、`💻 办公`（外接 `45%` / 内置 `75%`）、`🌙 夜间`（外接 `20%` / 内置 `35%`）；设置页提供**“将当前双屏亮度保存至此预设”**按钮与名称修改，点击预设时仅对当前处于启用状态的屏幕下发目标亮度，不强行改变当前投影模式。
   - **配置文件路径**：`%LOCALAPPDATA%\DisplayControl\config.json`（使用内置 `System.Text.Json`，通过临时文件原子替换写入防止损坏）。
4. **单实例运行机制** *（Agent Call）*：
   - 使用命名互斥锁 `Local\DisplayControl_SingleInstance` 保证后台只有一个实例；若用户再次双击 `.exe` 启动，则唤醒已有实例并自动展开右下角托盘面板。

---

## 6. 核心模块与原生 API 边界（Architecture & Native Interop）

项目位于 `D:\repos\DisplayControl\src\DisplayControl`，编译目标为 `net10.0-windows`，`<UseWPF>true</UseWPF>`，零外部 `<PackageReference>`：

1. **`Interop/`（纯 Win32 P/Invoke 封装层）**
   - `Dxva2Native`：`EnumDisplayMonitors`、`GetNumberOfPhysicalMonitorsFromHMONITOR`、`GetPhysicalMonitorsFromHMONITOR`、`GetVCPFeatureAndVCPFeatureReply`（VCP `0x10`）、`SetVCPFeature`、`DestroyPhysicalMonitors`。
   - `DisplayConfigNative`：`GetDisplayConfigBufferSizes`、`QueryDisplayConfig`（`QDC_DATABASE_CURRENT` 读当前拓扑；`QDC_ONLY_ACTIVE_PATHS` 配合 `DisplayConfigGetDeviceInfo` 读取 EDID 友好名称如 `LG HDR 4K` 及输出技术类型以区分内置/外接）、`SetDisplayConfig`（`SDC_APPLY | SDC_TOPOLOGY_*`）。
   - `LcdIoctlNative`：`CreateFileW(@"\\.\LCD")` + `DeviceIoControl`（`IOCTL_VIDEO_QUERY_SUPPORTED_BRIGHTNESS`、`IOCTL_VIDEO_QUERY_DISPLAY_BRIGHTNESS`、`IOCTL_VIDEO_SET_DISPLAY_BRIGHTNESS`）；若句柄不可用，提供轻量 `ManagementObjectSearcher` / COM WMI 回退或优雅隐藏内置屏滑块。
   - `TrayAndWindowNative`：`Shell_NotifyIconW`、`Shell_NotifyIconGetRect`、`SetWindowsHookExW(WH_MOUSE_LL)`、`RegisterHotKey` / `UnregisterHotKey`、`DwmSetWindowAttribute`（圆角与深色背景属性）。
2. **`Services/`（核心状态与硬件调度层）**
   - `DisplayTopologyService`：读取与切换 4 种模式，封装 `ToggleExtendInternal()`，监听 `WM_DISPLAYCHANGE` 事件触发状态刷新。
   - `BrightnessService`：维护物理显示器句柄生命周期（确保每次重枚举前 `DestroyPhysicalMonitors` 释放旧句柄）；将 VCP `0..Max` 线性映射为 `0..100`；内置基于 `Channel` / 信号量的单工作线程最新值合并（Coalescing）写入器（节流间隔约 `50ms`），以及模式切换后的指数退避重连（`300ms / 900ms / 1800ms`）。
   - `ConfigService` & `StartupService`：JSON 配置读写与 `HKCU\...\Run` 自启状态同步（每次打开设置页时实时核对注册表实际路径，防止移动 `.exe` 后路径失效）。
   - `HotkeyService`：管理隐藏消息窗口 `HwndSource` 上的 `WM_HOTKEY` 回调与热键重绑。
3. **`UI/`（WPF 视图与 ViewModel 层）**
   - 无边框圆角深色面板 `FlyoutWindow`（每次打开时读取最新拓扑与异步刷新实际亮度，支持任务栏四边方位自适应定位与 `PerMonitorV2` 坐标换算）、主控制视图与内嵌设置视图。
   - 代码自绘高分屏矢量托盘图标（无需外部 `.ico` 资源文件损坏风险，可根据当前“已扩展 / 仅内置”动态渲染图标高亮状态点）。

---

## 7. 留给实现者自行决定的细节（Left to the Builder）

- 具体的 WPF 样式色值微调、圆角像素值、折叠展开动画时长（建议 `150ms–200ms` 缓动）。
- 内部类/接口的精确命名、MVVM 辅助基类（`INotifyPropertyChanged` / `ICommand`）的具体写法。
- 托盘图标的几何矢量造型细节与热键冲突提示文案措辞。
- 针对纯逻辑层（如亮度 `0..Max` 归一化、最新值合并节流队列、配置序列化、拓扑状态机映射）的单元测试组织结构（建议建立 `tests/DisplayControl.Tests` xUnit/MSTest 测试工程验证非硬件纯逻辑，同时对硬件层做实机冒烟验证）。
