using DisplayControl.Models;

namespace DisplayControl.Services;

public interface IBrightnessHardwareGateway : IDisposable
{
    IReadOnlyList<ExternalMonitorInfo> ProbeExternalMonitors();
    void ReleaseExternalHandles();
    bool SetExternalBrightnessPercent(string id, int percent);
    int? GetInternalBrightnessPercent();
    bool SetInternalBrightnessPercent(int percent);
}
