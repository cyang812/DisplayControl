# DisplayControl

Windows 11 轻量级显示器快捷控制工具——在同一个系统托盘入口与全局快捷键中，统一搞定**外接屏扩展切换**、**主屏幕一键切换**与**外接 / 内置屏幕独立亮度调节**。

完全基于 Windows 原生系统 API（`dxva2.dll` DDC/CI VCP `0x10`、`\\.\LCD` IOCTL、`user32.dll` `SetDisplayConfig` / `ChangeDisplaySettingsExW`）构建，**零第三方库、零外部工具依赖**，单文件约 `260 KB`，托盘常驻内存约 `20 MB`，无需管理员权限即可运行。

| 主控制面板 | 偏好与快捷键设置 |
| :---: | :---: |
| ![主控制面板](./docs/images/flyout-main.png) | ![偏好与快捷键设置](./docs/images/flyout-settings.png) |

## 核心特性

- **外接屏稳定直控**：直接读写 DDC/CI VCP `0x10` 亮度寄存器，绕过易出错的 MCCS Capabilities 字符串解析（解决部分 LG / 4K 显示器在 Twinkle Tray 中无法识别的问题）。
- **双屏独立滑块**：外接显示器与笔记本内置屏幕分滑块独立调光；内置 `50ms` 最新值合并队列，快速拖拽顺滑不卡顿。
- **高频一键切屏 + 四模式支持**：顶部主开关一键切换最高频的「**扩展 ↔ 仅内置屏幕**」，同时可展开切换全部 4 种投影模式（仅内置 / 扩展 / 仅外接 / 复制）。
- **一键切换主屏幕（保持物理排布）**：扩展模式下直接在任意屏幕卡片标题行点击 `设为主屏`（或用右键菜单 / 快捷键轮换），自动平移多屏原点，不改变上下左右相对对齐、分辨率、刷新率或 HDR。
- **场景预设与开机自启**：内置日间、办公、夜间 3 组快捷预设（支持一键将当前双屏亮度存入预设），支持当前用户免 UAC 开机自启。

## 使用方法

启动 `DisplayControl.exe` 后程序常驻系统托盘（若图标收在任务栏 `^` 折叠区，可拖出常驻显示；再次运行 `DisplayControl.exe` 会自动唤醒已运行的面板）。

### 托盘操作

| 操作 | 功能 |
| --- | --- |
| **左键单击**托盘图标 | 打开 / 收起悬浮控制面板 |
| **中键单击**托盘图标 | 无需打开面板，直接切换「扩展 ↔ 仅内置屏幕」 |
| **滚轮悬停**托盘图标滚动 | 直接增减外接显示器亮度 |
| **右键单击**托盘图标 | 打开快捷菜单（切换投影模式、切换主屏幕、套用预设、开机自启、退出） |

### 默认全局快捷键

可在面板右下角 **⚙ 设置** 中点击录入修改，或按 `Backspace` / `Delete` 清空禁用：

- `Ctrl + Alt + E`：切换「扩展 ↔ 仅内置屏幕」
- `Ctrl + Alt + P`：切换主屏幕（扩展模式下在外接屏与内置屏之间轮换）
- `Ctrl + Alt + Up`：外接屏亮度 `+`
- `Ctrl + Alt + Down`：外接屏亮度 `-`
- 内置屏亮度 `+ / -`：默认未绑定（可按需自定义）

> 配置文件默认保存在 `%LOCALAPPDATA%\DisplayControl\config.json`。

## 编译与运行

环境要求：Windows 11 (x64) + [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)（运行依赖 `.NET 10 Desktop Runtime`）。

```powershell
# 生成轻量单文件可执行程序（输出至 publish\DisplayControl.exe）
dotnet publish src\DisplayControl\DisplayControl.csproj -c Release -r win-x64 --no-self-contained -p:PublishSingleFile=true -o publish

# 如需拷贝到未安装 .NET 10 运行时的电脑，可发布为自包含单文件：
dotnet publish src\DisplayControl\DisplayControl.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish

# 运行单元测试
dotnet test DisplayControl.sln
```
