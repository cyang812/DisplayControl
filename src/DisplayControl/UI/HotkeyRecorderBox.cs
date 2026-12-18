using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DisplayControl.Models;
using DisplayControl.Services;

namespace DisplayControl.UI;

public sealed class HotkeyRecorderBox : TextBox
{
    public static readonly DependencyProperty HotkeyProperty = DependencyProperty.Register(
        nameof(Hotkey),
        typeof(HotkeyBinding),
        typeof(HotkeyRecorderBox),
        new FrameworkPropertyMetadata(HotkeyBinding.Empty(), OnHotkeyPropertyChanged));

    public static readonly DependencyProperty ActionTypeProperty = DependencyProperty.Register(
        nameof(ActionType),
        typeof(HotkeyAction),
        typeof(HotkeyRecorderBox),
        new PropertyMetadata(HotkeyAction.ToggleExtend));

    public event Action<HotkeyAction, HotkeyBinding>? HotkeyRecorded;
    public event Action<bool>? RecordingStateChanged;

    public HotkeyBinding? Hotkey
    {
        get => (HotkeyBinding?)GetValue(HotkeyProperty);
        set => SetValue(HotkeyProperty, value);
    }

    public HotkeyAction ActionType
    {
        get => (HotkeyAction)GetValue(ActionTypeProperty);
        set => SetValue(ActionTypeProperty, value);
    }

    public HotkeyRecorderBox()
    {
        IsReadOnly = true;
        IsReadOnlyCaretVisible = false;
        Cursor = Cursors.Hand;
        TextAlignment = TextAlignment.Center;
        Text = "未绑定";
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        RecordingStateChanged?.Invoke(true);
        Text = "按下组合键...";
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        RecordingStateChanged?.Invoke(false);
        RefreshDisplayText();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (HotkeyParser.IsModifierOnlyKey(key))
        {
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.None && key is Key.Tab)
        {
            e.Handled = false;
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.None && key is Key.Back or Key.Delete or Key.Escape)
        {
            var cleared = HotkeyBinding.Empty();
            Hotkey = cleared;
            RefreshDisplayText();
            HotkeyRecorded?.Invoke(ActionType, cleared);
            Keyboard.ClearFocus();
            return;
        }

        var recorded = HotkeyParser.FromWpfKey(Keyboard.Modifiers, key);
        if (recorded.IsEmpty)
        {
            RefreshDisplayText();
            return;
        }

        Hotkey = recorded;
        RefreshDisplayText();
        HotkeyRecorded?.Invoke(ActionType, recorded);
        Keyboard.ClearFocus();
    }

    private static void OnHotkeyPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is HotkeyRecorderBox box && !box.IsKeyboardFocused)
        {
            box.RefreshDisplayText();
        }
    }

    private void RefreshDisplayText()
    {
        Text = Hotkey is { IsEmpty: false } hk ? hk.DisplayText : "未绑定";
    }
}
