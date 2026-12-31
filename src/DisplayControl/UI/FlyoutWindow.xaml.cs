using System.Windows;
using System.Windows.Input;
using DisplayControl.Interop;
using DisplayControl.Models;
using DisplayControl.Services;
using DisplayControl.ViewModels;

namespace DisplayControl.UI;

public partial class FlyoutWindow : Window
{
    private readonly FlyoutAnchorTracker _anchorTracker = new();
    private readonly WheelDeltaAccumulator _externalWheelAccumulator = new();
    private readonly WheelDeltaAccumulator _internalWheelAccumulator = new();

    public DateTime LastDeactivatedUtc { get; private set; }

    private MainViewModel? ViewModel => DataContext as MainViewModel;

    public FlyoutWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;

        viewModel.PrimaryDisplaySwitched += () =>
        {
            if (IsVisible)
            {
                LastDeactivatedUtc = DateTime.UtcNow;
                Hide();
            }
        };

        SourceInitialized += (_, _) => WindowBackdropHelper.ApplyWin11FlyoutChrome(this);
        SizeChanged += (_, e) =>
        {
            if (IsVisible && (e.HeightChanged || e.WidthChanged))
            {
                WindowBackdropHelper.PositionNearTray(this, _anchorTracker.LastAnchorRect);
            }
        };
        Deactivated += (_, _) =>
        {
            LastDeactivatedUtc = DateTime.UtcNow;
            ViewModel?.SetHotkeyRecordingActive(false);
            if (IsVisible)
            {
                ViewModel?.CloseSettingsCommand.Execute(null);
                Hide();
            }
        };
    }

    public void ShowNearTray(TrayAndHotkeyNative.RECT? trayIconRect)
    {
        _anchorTracker.CaptureAnchor(trayIconRect);
        if (!IsVisible)
        {
            Show();
        }

        WindowBackdropHelper.PositionNearTray(this, _anchorTracker.LastAnchorRect);
        Activate();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && Keyboard.FocusedElement is not HotkeyRecorderBox)
        {
            e.Handled = true;
            if (ViewModel is { IsSettingsOpen: true } vm)
            {
                vm.IsSettingsOpen = false;
            }
            else
            {
                Hide();
            }

            return;
        }

        base.OnPreviewKeyDown(e);
    }

    private void OnHotkeyRecorded(HotkeyAction action, HotkeyBinding binding)
    {
        ViewModel?.UpdateHotkey(action, binding);
    }

    private void OnHotkeyRecordingStateChanged(bool active)
    {
        ViewModel?.SetHotkeyRecordingActive(active);
    }

    private void OnExternalCardMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ExternalSliderViewModel slider } && ViewModel is { } vm)
        {
            int steps = _externalWheelAccumulator.Accumulate(e.Delta, DateTime.UtcNow);
            if (steps != 0)
            {
                slider.Brightness = BrightnessNormalizer.ClampPercent(slider.Brightness + steps * vm.StepPercent);
            }

            e.Handled = true;
        }
    }

    private void OnInternalCardMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (ViewModel is { IsInternalAvailable: true } vm)
        {
            int steps = _internalWheelAccumulator.Accumulate(e.Delta, DateTime.UtcNow);
            if (steps != 0)
            {
                vm.AdjustInternalBySteps(steps);
            }

            e.Handled = true;
        }
    }
}
