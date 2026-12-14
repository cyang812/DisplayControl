using System.Text;
using System.Windows.Input;
using DisplayControl.Models;

namespace DisplayControl.Services;

public static class HotkeyParser
{
    public static bool IsModifierOnlyKey(Key key) => key is
        Key.LeftCtrl or Key.RightCtrl or
        Key.LeftAlt or Key.RightAlt or
        Key.LeftShift or Key.RightShift or
        Key.LWin or Key.RWin or
        Key.System or Key.None;

    public static HotkeyBinding FromWpfKey(ModifierKeys modifiers, Key key)
    {
        if (modifiers == ModifierKeys.None && key is Key.Back or Key.Delete or Key.Escape)
        {
            return HotkeyBinding.Empty();
        }

        if (IsModifierOnlyKey(key))
        {
            return HotkeyBinding.Empty();
        }

        bool isFunctionKey = key is >= Key.F1 and <= Key.F24;
        if (modifiers == ModifierKeys.None && !isFunctionKey)
        {
            return HotkeyBinding.Empty();
        }

        uint winMods = 0;
        if (modifiers.HasFlag(ModifierKeys.Control)) winMods |= AppConfig.ModControl;
        if (modifiers.HasFlag(ModifierKeys.Alt)) winMods |= AppConfig.ModAlt;
        if (modifiers.HasFlag(ModifierKeys.Shift)) winMods |= AppConfig.ModShift;
        if (modifiers.HasFlag(ModifierKeys.Windows)) winMods |= AppConfig.ModWin;

        uint vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        if (vk == 0)
        {
            return HotkeyBinding.Empty();
        }

        return new HotkeyBinding
        {
            Modifiers = winMods,
            VirtualKey = vk,
            DisplayText = Format(winMods, vk)
        };
    }

    public static string Format(uint win32Modifiers, uint virtualKey)
    {
        if (virtualKey == 0)
        {
            return "未绑定";
        }

        var sb = new StringBuilder();
        if ((win32Modifiers & AppConfig.ModControl) != 0) sb.Append("Ctrl+");
        if ((win32Modifiers & AppConfig.ModAlt) != 0) sb.Append("Alt+");
        if ((win32Modifiers & AppConfig.ModShift) != 0) sb.Append("Shift+");
        if ((win32Modifiers & AppConfig.ModWin) != 0) sb.Append("Win+");

        var key = KeyInterop.KeyFromVirtualKey((int)virtualKey);
        var keyText = key switch
        {
            Key.Up => "Up",
            Key.Down => "Down",
            Key.Left => "Left",
            Key.Right => "Right",
            >= Key.D0 and <= Key.D9 => ((int)(key - Key.D0)).ToString(),
            _ => key.ToString()
        };

        sb.Append(keyText);
        return sb.ToString();
    }
}
