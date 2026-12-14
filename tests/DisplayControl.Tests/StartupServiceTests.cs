using DisplayControl.Services;

namespace DisplayControl.Tests;

public class StartupServiceTests
{
    [Fact]
    public void IsEnabled_WhenExeMoved_ReturnsFalseUntilReEnabledWithCurrentPath()
    {
        var reg = new FakeStartupRegistry();
        reg.SetRunValue("DisplayControl", "\"D:\\old\\DisplayControl.exe\"");
        var svc = new StartupService(reg, @"D:\tools\DisplayControl.exe");

        Assert.False(svc.IsEnabled());

        svc.SetEnabled(true);
        Assert.True(svc.IsEnabled());
        Assert.Equal("\"D:\\tools\\DisplayControl.exe\"", reg.GetRunValue("DisplayControl"));

        svc.SetEnabled(false);
        Assert.False(svc.IsEnabled());
        Assert.Null(reg.GetRunValue("DisplayControl"));
    }

    [Fact]
    public void IsEnabled_MatchesCaseInsensitivelyWithOrWithoutQuotes()
    {
        var reg = new FakeStartupRegistry();
        reg.SetRunValue("DisplayControl", @"d:\Tools\displaycontrol.exe");
        var svc = new StartupService(reg, @"D:\tools\DisplayControl.exe");

        Assert.True(svc.IsEnabled());
    }

    private sealed class FakeStartupRegistry : IStartupRegistryGateway
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);

        public string? GetRunValue(string appName)
            => _values.TryGetValue(appName, out var v) ? v : null;

        public void SetRunValue(string appName, string commandLine)
            => _values[appName] = commandLine;

        public void DeleteRunValue(string appName)
            => _values.Remove(appName);
    }
}
