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
    IReadOnlyDictionary<string, MonitorEndpointInfo> QueryActiveMonitorEndpoints();
}
