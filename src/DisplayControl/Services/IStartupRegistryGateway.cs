using Microsoft.Win32;

namespace DisplayControl.Services;

public interface IStartupRegistryGateway
{
    string? GetRunValue(string appName);
    void SetRunValue(string appName, string commandLine);
    void DeleteRunValue(string appName);
}

public sealed class Win32StartupRegistryGateway : IStartupRegistryGateway
{
    private const string RunSubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public string? GetRunValue(string appName)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunSubKey, writable: false);
        return key?.GetValue(appName) as string;
    }

    public void SetRunValue(string appName, string commandLine)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunSubKey, writable: true);
        key.SetValue(appName, commandLine, RegistryValueKind.String);
    }

    public void DeleteRunValue(string appName)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunSubKey, writable: true);
        key?.DeleteValue(appName, throwOnMissingValue: false);
    }
}
