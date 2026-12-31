using System.IO;
using System.Text.Json.Serialization;

namespace DisplayControl.Models;

public sealed class BrightnessPreset
{
    public string Name { get; set; } = string.Empty;
    public int ExternalBrightness { get; set; }
    public int InternalBrightness { get; set; }
}

public sealed class HotkeyBinding
{
    public uint Modifiers { get; set; }
    public uint VirtualKey { get; set; }
    public string DisplayText { get; set; } = "未绑定";

    [JsonIgnore]
    public bool IsEmpty => VirtualKey == 0;

    public static HotkeyBinding Empty() => new()
    {
        Modifiers = 0,
        VirtualKey = 0,
        DisplayText = "未绑定"
    };
}

public sealed class AppConfig
{
    public const uint ModAlt = 0x0001;
    public const uint ModControl = 0x0002;
    public const uint ModShift = 0x0004;
    public const uint ModWin = 0x0008;

    public const uint VkE = 0x45;
    public const uint VkP = 0x50;
    public const uint VkUp = 0x26;
    public const uint VkDown = 0x28;

    public int StepPercent { get; set; } = 5;

    public HotkeyBinding ToggleExtendHotkey { get; set; } = new()
    {
        Modifiers = ModControl | ModAlt,
        VirtualKey = VkE,
        DisplayText = "Ctrl+Alt+E"
    };

    public HotkeyBinding TogglePrimaryHotkey { get; set; } = new()
    {
        Modifiers = ModControl | ModAlt,
        VirtualKey = VkP,
        DisplayText = "Ctrl+Alt+P"
    };

    public HotkeyBinding ExternalUpHotkey { get; set; } = new()
    {
        Modifiers = ModControl | ModAlt,
        VirtualKey = VkUp,
        DisplayText = "Ctrl+Alt+Up"
    };

    public HotkeyBinding ExternalDownHotkey { get; set; } = new()
    {
        Modifiers = ModControl | ModAlt,
        VirtualKey = VkDown,
        DisplayText = "Ctrl+Alt+Down"
    };

    public HotkeyBinding InternalUpHotkey { get; set; } = HotkeyBinding.Empty();

    public HotkeyBinding InternalDownHotkey { get; set; } = HotkeyBinding.Empty();

    public List<BrightnessPreset> Presets { get; set; } = [];

    public static AppConfig CreateDefault() => new()
    {
        StepPercent = 5,
        ToggleExtendHotkey = new HotkeyBinding
        {
            Modifiers = ModControl | ModAlt,
            VirtualKey = VkE,
            DisplayText = "Ctrl+Alt+E"
        },
        TogglePrimaryHotkey = new HotkeyBinding
        {
            Modifiers = ModControl | ModAlt,
            VirtualKey = VkP,
            DisplayText = "Ctrl+Alt+P"
        },
        ExternalUpHotkey = new HotkeyBinding
        {
            Modifiers = ModControl | ModAlt,
            VirtualKey = VkUp,
            DisplayText = "Ctrl+Alt+Up"
        },
        ExternalDownHotkey = new HotkeyBinding
        {
            Modifiers = ModControl | ModAlt,
            VirtualKey = VkDown,
            DisplayText = "Ctrl+Alt+Down"
        },
        InternalUpHotkey = HotkeyBinding.Empty(),
        InternalDownHotkey = HotkeyBinding.Empty(),
        Presets =
        [
            new BrightnessPreset { Name = "☀ 日间", ExternalBrightness = 70, InternalBrightness = 85 },
            new BrightnessPreset { Name = "💻 办公", ExternalBrightness = 45, InternalBrightness = 75 },
            new BrightnessPreset { Name = "🌙 夜间", ExternalBrightness = 20, InternalBrightness = 35 }
        ]
    };

    public static string GetDefaultConfigPath()
    {
        var baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(baseDir, "DisplayControl", "config.json");
    }
}
