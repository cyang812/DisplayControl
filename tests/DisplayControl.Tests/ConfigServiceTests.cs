using DisplayControl.Models;
using DisplayControl.Services;

namespace DisplayControl.Tests;

public class ConfigServiceTests
{
    [Fact]
    public void Load_WhenFileMissing_ReturnsSpecDefaults()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"dc-test-{Guid.NewGuid():N}");
        var path = Path.Combine(dir, "config.json");
        try
        {
            var cfg = new ConfigService(path).Load();

            Assert.Equal(5, cfg.StepPercent);
            Assert.Equal("Ctrl+Alt+E", cfg.ToggleExtendHotkey.DisplayText);
            Assert.Equal("Ctrl+Alt+P", cfg.TogglePrimaryHotkey.DisplayText);
            Assert.Equal("Ctrl+Alt+Up", cfg.ExternalUpHotkey.DisplayText);
            Assert.Equal("Ctrl+Alt+Down", cfg.ExternalDownHotkey.DisplayText);
            Assert.True(cfg.InternalUpHotkey.IsEmpty);
            Assert.True(cfg.InternalDownHotkey.IsEmpty);
            Assert.Equal(3, cfg.Presets.Count);
            Assert.Equal(("☀ 日间", 70, 85), (cfg.Presets[0].Name, cfg.Presets[0].ExternalBrightness, cfg.Presets[0].InternalBrightness));
            Assert.Equal(("💻 办公", 45, 75), (cfg.Presets[1].Name, cfg.Presets[1].ExternalBrightness, cfg.Presets[1].InternalBrightness));
            Assert.Equal(("🌙 夜间", 20, 35), (cfg.Presets[2].Name, cfg.Presets[2].ExternalBrightness, cfg.Presets[2].InternalBrightness));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Load_WhenJsonCorrupt_FallsBackToDefaultsWithoutThrowing()
    {
        var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"dc-test-{Guid.NewGuid():N}")).FullName;
        var path = Path.Combine(dir, "config.json");
        try
        {
            File.WriteAllText(path, "{not-valid-json");

            var cfg = new ConfigService(path).Load();
            Assert.Equal(5, cfg.StepPercent);
            Assert.Equal(3, cfg.Presets.Count);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void SaveAndLoad_ClampsOutOfRangeValuesAndPersistsAtomically()
    {
        var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"dc-test-{Guid.NewGuid():N}")).FullName;
        var path = Path.Combine(dir, "config.json");
        try
        {
            var svc = new ConfigService(path);
            var cfg = AppConfig.CreateDefault();
            cfg.StepPercent = 99;
            cfg.Presets[0].ExternalBrightness = 150;
            cfg.Presets[0].InternalBrightness = -10;

            svc.Save(cfg);
            var reloaded = svc.Load();

            Assert.Equal(5, reloaded.StepPercent);
            Assert.Equal(100, reloaded.Presets[0].ExternalBrightness);
            Assert.Equal(0, reloaded.Presets[0].InternalBrightness);
            Assert.False(File.Exists(path + ".tmp"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Load_LegacyV1JsonWithoutTogglePrimaryHotkey_PopulatesDefaultCtrlAltP_WhileClearedStaysEmpty()
    {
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
}
