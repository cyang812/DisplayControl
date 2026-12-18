using System.IO;

namespace DisplayControl.Services;

public sealed class StartupService(IStartupRegistryGateway registry, string currentExePath)
{
    public const string AppRegistryName = "DisplayControl";

    public bool IsEnabled()
    {
        var raw = registry.GetRunValue(AppRegistryName);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var normalizedStored = NormalizeExePath(raw);
        var normalizedCurrent = NormalizeExePath(currentExePath);
        return !string.IsNullOrEmpty(normalizedStored)
            && string.Equals(normalizedStored, normalizedCurrent, StringComparison.OrdinalIgnoreCase);
    }

    public void SetEnabled(bool enabled)
    {
        if (enabled)
        {
            var clean = currentExePath.Trim().Trim('"');
            registry.SetRunValue(AppRegistryName, $"\"{clean}\"");
        }
        else
        {
            registry.DeleteRunValue(AppRegistryName);
        }
    }

    private static string NormalizeExePath(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.StartsWith('"'))
        {
            int endQuote = trimmed.IndexOf('"', 1);
            if (endQuote > 1)
            {
                trimmed = trimmed[1..endQuote];
            }
            else
            {
                trimmed = trimmed.Trim('"');
            }
        }

        try
        {
            return Path.GetFullPath(trimmed);
        }
        catch
        {
            return trimmed;
        }
    }
}
