namespace DisplayControl.Models;

public sealed record ExternalMonitorInfo(
    string Id,
    string FriendlyName,
    uint MaxRawBrightness,
    int CurrentPercent,
    string GdiDeviceName = "");
