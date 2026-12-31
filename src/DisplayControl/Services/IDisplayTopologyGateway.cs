using DisplayControl.Models;

namespace DisplayControl.Services;

public sealed record MonitorEndpointInfo(
    string GdiDeviceName,
    string FriendlyName,
    bool IsInternal,
    string DevicePath = "");

public interface IDisplayTopologyGateway
{
    DisplayTopologyMode QueryCurrentTopology();
    void ApplyTopology(DisplayTopologyMode mode);
    IReadOnlyDictionary<string, IReadOnlyList<MonitorEndpointInfo>> QueryActiveMonitorEndpoints();
    IReadOnlyList<DesktopDisplaySource> QueryDesktopDisplaySources();
    bool TrySetPrimaryDisplay(string targetGdiDeviceName);
}

public static class MonitorEndpointResolver
{
    public static bool IsPurelyInternalSource(
        IReadOnlyDictionary<string, IReadOnlyList<MonitorEndpointInfo>> endpointsBySource,
        string gdiDeviceName)
    {
        return endpointsBySource.TryGetValue(gdiDeviceName, out var list)
            && list.Count > 0
            && list.All(e => e.IsInternal);
    }

    public static MonitorEndpointInfo? ResolveExternalEndpoint(
        IReadOnlyDictionary<string, IReadOnlyList<MonitorEndpointInfo>> endpointsBySource,
        string gdiDeviceName,
        int externalIndexOnSource)
    {
        if (!endpointsBySource.TryGetValue(gdiDeviceName, out var list) || list.Count == 0)
        {
            return null;
        }

        var externals = list.Where(e => !e.IsInternal).ToList();
        if (externals.Count == 0)
        {
            return null;
        }

        return externalIndexOnSource < externals.Count
            ? externals[externalIndexOnSource]
            : externals[^1];
    }
}
