using System.Windows;
using System.Windows.Input;
using DisplayControl.Models;
using DisplayControl.Services;
using DisplayControl.ViewModels;

namespace DisplayControl.UI;

public partial class FlyoutWindow : Window
{
    public DateTime LastDeactivatedUtc { get; private set; }

    private MainViewModel? ViewModel => DataContext as MainViewModel;

    public FlyoutWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;

        SourceInitialized += (_, _) => WindowBackdropHelper.ApplyWin11FlyoutChrome(this);
        Deactivated += (_, _) =>
        {
            LastDeactivatedUtc = DateTime.UtcNow;
            if (IsVisible)
            {
                ViewModel?.CloseSettingsCommand.Execute(null);
                Hide();
            }
        };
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

    private void OnExternalCardMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ExternalSliderViewModel slider } && ViewModel is { } vm)
        {
            int steps = e.Delta > 0 ? 1 : -1;
            slider.Brightness = BrightnessNormalizer.ClampPercent(slider.Brightness + steps * vm.StepPercent);
            e.Handled = true;
        }
    }

    private void OnInternalCardMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (ViewModel is { IsInternalAvailable: true } vm)
        {
            int steps = e.Delta > 0 ? 1 : -1;
            vm.AdjustInternalBySteps(steps);
            e.Handled = true;
        }
    }
}
