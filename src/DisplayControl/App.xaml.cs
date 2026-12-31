using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using DisplayControl.Interop;
using DisplayControl.Models;
using DisplayControl.Services;
using DisplayControl.UI;
using DisplayControl.ViewModels;

namespace DisplayControl;

public partial class App : Application
{
    private SingleInstanceGuard? _singleInstance;
    private HwndSource? _messageSink;
    private BrightnessCoordinator? _brightnessCoordinator;
    private HotkeyService? _hotkeyService;
    private TrayIconService? _trayIconService;
    private MainViewModel? _mainViewModel;
    private FlyoutWindow? _flyoutWindow;
    private DispatcherTimer? _displayChangeDebounceTimer;

    protected override void OnStartup(StartupEventArgs e)
    {
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        base.OnStartup(e);

        _singleInstance = new SingleInstanceGuard();
        if (!_singleInstance.IsFirstInstance)
        {
            SingleInstanceGuard.SignalExistingInstance();
            _singleInstance.Dispose();
            _singleInstance = null;
            Shutdown(0);
            return;
        }

        var sinkParams = new HwndSourceParameters("DisplayControlMessageSink")
        {
            Width = 0,
            Height = 0,
            PositionX = 0,
            PositionY = 0,
            WindowStyle = 0
        };
        _messageSink = new HwndSource(sinkParams);
        _messageSink.AddHook(MessageSinkWndProc);

        var configService = new ConfigService(AppConfig.GetDefaultConfigPath());
        var topologyGateway = new DisplayConfigNative();
        var topologyService = new DisplayTopologyService(topologyGateway);
        var brightnessGateway = new Win32BrightnessGateway(topologyGateway);
        _brightnessCoordinator = new BrightnessCoordinator(brightnessGateway);

        var exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;
        var startupService = new StartupService(new Win32StartupRegistryGateway(), exePath);
        _hotkeyService = new HotkeyService(_messageSink);

        _mainViewModel = new MainViewModel(
            topologyService,
            _brightnessCoordinator,
            configService,
            startupService,
            _hotkeyService,
            exitAction: () => Shutdown(0));

        var initialMode = topologyService.GetCurrentMode();
        _trayIconService = new TrayIconService(
            _messageSink,
            topologyService.IsExtendSwitchOn(initialMode),
            "DisplayControl");

        _displayChangeDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _displayChangeDebounceTimer.Tick += async (_, _) =>
        {
            _displayChangeDebounceTimer.Stop();
            if (_mainViewModel is not null)
            {
                await _mainViewModel.RefreshFromSystemAsync();
            }
        };

        _mainViewModel.StateSummaryChanged += () =>
        {
            if (_trayIconService is not null && _mainViewModel is not null)
            {
                _trayIconService.UpdateState(_mainViewModel.IsExtendSwitchOn, _mainViewModel.BuildTrayTooltip());
            }
        };

        _hotkeyService.HotkeyPressed += OnHotkeyPressed;
        _trayIconService.LeftClicked += ToggleFlyout;
        _trayIconService.MiddleClicked += () => _mainViewModel.ExecuteToggleExtend();
        _trayIconService.WheelDeltaSteps += steps => _mainViewModel.AdjustExternalBySteps(steps);
        _trayIconService.RightClicked += ShowTrayContextMenu;

        _singleInstance.SecondInstanceSignaled += () => Dispatcher.BeginInvoke(ShowFlyout);

        _ = _mainViewModel.RefreshFromSystemAsync();
    }

    private void OnHotkeyPressed(HotkeyAction action)
    {
        if (_mainViewModel is null)
        {
            return;
        }

        switch (action)
        {
            case HotkeyAction.ToggleExtend:
                _mainViewModel.ExecuteToggleExtend();
                break;
            case HotkeyAction.TogglePrimaryDisplay:
                _mainViewModel.ExecuteCyclePrimary();
                break;
            case HotkeyAction.ExternalBrightnessUp:
                _mainViewModel.AdjustExternalBySteps(+1);
                break;
            case HotkeyAction.ExternalBrightnessDown:
                _mainViewModel.AdjustExternalBySteps(-1);
                break;
            case HotkeyAction.InternalBrightnessUp:
                _mainViewModel.AdjustInternalBySteps(+1);
                break;
            case HotkeyAction.InternalBrightnessDown:
                _mainViewModel.AdjustInternalBySteps(-1);
                break;
        }
    }

    private void ToggleFlyout()
    {
        if (_flyoutWindow is { IsVisible: true })
        {
            _flyoutWindow.Hide();
            return;
        }

        if (_flyoutWindow is not null && (DateTime.UtcNow - _flyoutWindow.LastDeactivatedUtc).TotalMilliseconds < 220)
        {
            return;
        }

        ShowFlyout();
    }

    private void ShowFlyout()
    {
        if (_mainViewModel is null)
        {
            return;
        }

        _flyoutWindow ??= new FlyoutWindow(_mainViewModel);

        _ = _mainViewModel.RefreshFromSystemAsync();
        _flyoutWindow.ShowNearTray(_trayIconService?.TryGetIconRect());
    }

    private void ShowTrayContextMenu()
    {
        if (_mainViewModel is null || _messageSink is null)
        {
            return;
        }

        var menu = new ContextMenu
        {
            Background = new SolidColorBrush(Color.FromRgb(30, 33, 42)),
            Foreground = new SolidColorBrush(Color.FromRgb(243, 244, 246)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(4)
        };

        var openItem = new MenuItem { Header = "打开控制面板", FontWeight = FontWeights.SemiBold };
        openItem.Click += (_, _) => ShowFlyout();
        menu.Items.Add(openItem);
        menu.Items.Add(new Separator());

        AddModeMenuItem(menu, "仅内置屏幕", DisplayTopologyMode.Internal);
        AddModeMenuItem(menu, "扩展（推荐）", DisplayTopologyMode.Extend);
        AddModeMenuItem(menu, "仅外接屏幕", DisplayTopologyMode.External);
        AddModeMenuItem(menu, "复制", DisplayTopologyMode.Clone);
        menu.Items.Add(new Separator());

        if (_mainViewModel.ShowPrimaryControls)
        {
            foreach (var screen in _mainViewModel.ActiveScreens)
            {
                var gdi = screen.GdiDeviceName;
                var primaryItem = new MenuItem
                {
                    Header = $"主屏幕：{screen.FriendlyName}",
                    IsCheckable = true,
                    IsChecked = screen.IsPrimary
                };
                primaryItem.Click += (_, _) => _mainViewModel.ExecuteSetPrimary(gdi);
                menu.Items.Add(primaryItem);
            }

            menu.Items.Add(new Separator());
        }

        foreach (var preset in _mainViewModel.Presets)
        {
            var pItem = new MenuItem { Header = $"预设：{preset.Name}" };
            pItem.Click += (_, _) => preset.ApplyCommand.Execute(null);
            menu.Items.Add(pItem);
        }

        menu.Items.Add(new Separator());

        var startupItem = new MenuItem
        {
            Header = "开机自动启动",
            IsCheckable = true,
            IsChecked = _mainViewModel.RunAtStartup
        };
        startupItem.Click += (_, _) => _mainViewModel.RunAtStartup = startupItem.IsChecked;
        menu.Items.Add(startupItem);

        var exitItem = new MenuItem { Header = "退出 DisplayControl" };
        exitItem.Click += (_, _) => Shutdown(0);
        menu.Items.Add(exitItem);

        SetForegroundWindow(_messageSink.Handle);
        menu.IsOpen = true;
    }

    private void AddModeMenuItem(ContextMenu menu, string label, DisplayTopologyMode mode)
    {
        if (_mainViewModel is null)
        {
            return;
        }

        var item = new MenuItem
        {
            Header = label,
            IsCheckable = true,
            IsChecked = _mainViewModel.CurrentMode == mode
        };
        item.Click += (_, _) => _mainViewModel.ApplyMode(mode);
        menu.Items.Add(item);
    }

    private IntPtr MessageSinkWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == TrayAndHotkeyNative.WmDisplayChange)
        {
            _displayChangeDebounceTimer?.Stop();
            _displayChangeDebounceTimer?.Start();
        }

        return IntPtr.Zero;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _displayChangeDebounceTimer?.Stop();
        _trayIconService?.Dispose();
        _hotkeyService?.Dispose();

        if (_brightnessCoordinator is not null)
        {
            try
            {
                _brightnessCoordinator.FlushPendingWritesAsync().GetAwaiter().GetResult();
                _brightnessCoordinator.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
            catch
            {
            }
        }

        _messageSink?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}
