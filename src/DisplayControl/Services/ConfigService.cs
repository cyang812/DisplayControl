using System.IO;
using System.Text.Json;
using DisplayControl.Models;

namespace DisplayControl.Services;

public sealed class ConfigService(string configFilePath)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private static readonly int[] AllowedSteps = [2, 5, 10];

    public string ConfigFilePath => configFilePath;

    public AppConfig Load()
    {
        try
        {
            if (!File.Exists(configFilePath))
            {
                return AppConfig.CreateDefault();
            }

            var json = File.ReadAllText(configFilePath);
            var parsed = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
            return parsed is null ? AppConfig.CreateDefault() : Sanitize(parsed);
        }
        catch
        {
            return AppConfig.CreateDefault();
        }
    }

    public void Save(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var sanitized = Sanitize(config);

        var dir = Path.GetDirectoryName(configFilePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tmpPath = configFilePath + ".tmp";
        var json = JsonSerializer.Serialize(sanitized, JsonOptions);
        File.WriteAllText(tmpPath, json);
        File.Move(tmpPath, configFilePath, overwrite: true);
    }

    private static AppConfig Sanitize(AppConfig input)
    {
        var defaults = AppConfig.CreateDefault();
        var step = Array.IndexOf(AllowedSteps, input.StepPercent) >= 0 ? input.StepPercent : 5;

        var presets = new List<BrightnessPreset>(3);
        var srcPresets = input.Presets ?? [];
        for (int i = 0; i < 3; i++)
        {
            if (i < srcPresets.Count && srcPresets[i] is { } p)
            {
                presets.Add(new BrightnessPreset
                {
                    Name = string.IsNullOrWhiteSpace(p.Name) ? defaults.Presets[i].Name : p.Name.Trim(),
                    ExternalBrightness = Math.Clamp(p.ExternalBrightness, 0, 100),
                    InternalBrightness = Math.Clamp(p.InternalBrightness, 0, 100)
                });
            }
            else
            {
                presets.Add(defaults.Presets[i]);
            }
        }

        return new AppConfig
        {
            StepPercent = step,
            ToggleExtendHotkey = SanitizeHotkey(input.ToggleExtendHotkey, defaults.ToggleExtendHotkey),
            TogglePrimaryHotkey = SanitizeHotkey(input.TogglePrimaryHotkey, defaults.TogglePrimaryHotkey),
            ExternalUpHotkey = SanitizeHotkey(input.ExternalUpHotkey, defaults.ExternalUpHotkey),
            ExternalDownHotkey = SanitizeHotkey(input.ExternalDownHotkey, defaults.ExternalDownHotkey),
            InternalUpHotkey = SanitizeHotkey(input.InternalUpHotkey, defaults.InternalUpHotkey),
            InternalDownHotkey = SanitizeHotkey(input.InternalDownHotkey, defaults.InternalDownHotkey),
            Presets = presets
        };
    }

    private static HotkeyBinding SanitizeHotkey(HotkeyBinding? binding, HotkeyBinding fallback)
    {
        if (binding is null)
        {
            return fallback;
        }

        if (binding.VirtualKey == 0)
        {
            return HotkeyBinding.Empty();
        }

        return new HotkeyBinding
        {
            Modifiers = binding.Modifiers,
            VirtualKey = binding.VirtualKey,
            DisplayText = string.IsNullOrWhiteSpace(binding.DisplayText) ? "已绑定" : binding.DisplayText.Trim()
        };
    }
}
