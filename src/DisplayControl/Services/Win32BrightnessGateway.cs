using System.Runtime.InteropServices;
using DisplayControl.Interop;
using DisplayControl.Models;

namespace DisplayControl.Services;

public sealed class Win32BrightnessGateway(IDisplayTopologyGateway topologyGateway) : IBrightnessHardwareGateway
{
    private readonly object _gate = new();
    private readonly Dictionary<string, CachedExternalHandle> _handles = new(StringComparer.Ordinal);
    private bool _disposed;

    private sealed record CachedExternalHandle(Dxva2Native.PHYSICAL_MONITOR RawMonitor, uint MaxRawBrightness);

    public IReadOnlyList<ExternalMonitorInfo> ProbeExternalMonitors()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return [];
            }

            ReleaseExternalHandlesUnsafe();

            var endpoints = topologyGateway.QueryActiveMonitorEndpoints();
            var discovered = new List<ExternalMonitorInfo>();

            Dxva2Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr _, IntPtr _, IntPtr _) =>
            {
                var mi = new Dxva2Native.MONITORINFOEX
                {
                    cbSize = Marshal.SizeOf<Dxva2Native.MONITORINFOEX>()
                };

                if (!Dxva2Native.GetMonitorInfo(hMon, ref mi))
                {
                    return true;
                }

                if (MonitorEndpointResolver.IsPurelyInternalSource(endpoints, mi.szDevice))
                {
                    return true;
                }

                if (!Dxva2Native.GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out uint count) || count == 0)
                {
                    return true;
                }

                var physArray = new Dxva2Native.PHYSICAL_MONITOR[count];
                if (!Dxva2Native.GetPhysicalMonitorsFromHMONITOR(hMon, count, physArray))
                {
                    return true;
                }

                int externalIdxOnSource = 0;
                for (int i = 0; i < count; i++)
                {
                    var phys = physArray[i];
                    if (Dxva2Native.GetVCPFeatureAndVCPFeatureReply(
                            phys.hPhysicalMonitor,
                            Dxva2Native.VcpCodeLuminance,
                            IntPtr.Zero,
                            out uint curRaw,
                            out uint maxRaw)
                        && maxRaw > 0)
                    {
                        var endpoint = MonitorEndpointResolver.ResolveExternalEndpoint(endpoints, mi.szDevice, externalIdxOnSource++);
                        var idBase = !string.IsNullOrWhiteSpace(endpoint?.DevicePath)
                            ? endpoint.DevicePath
                            : mi.szDevice;
                        var id = $"{idBase}#{i}";

                        var friendly = !string.IsNullOrWhiteSpace(endpoint?.FriendlyName) && endpoint.FriendlyName != "外接显示器"
                            ? endpoint.FriendlyName
                            : (!string.IsNullOrWhiteSpace(phys.szPhysicalMonitorDescription)
                                && !phys.szPhysicalMonitorDescription.Equals("Generic PnP Monitor", StringComparison.OrdinalIgnoreCase)
                                ? phys.szPhysicalMonitorDescription.Trim()
                                : "外接显示器");

                        var pct = BrightnessNormalizer.ToPercent(curRaw, maxRaw);
                        _handles[id] = new CachedExternalHandle(phys, maxRaw);
                        discovered.Add(new ExternalMonitorInfo(id, friendly, maxRaw, pct, mi.szDevice));
                    }
                    else
                    {
                        Dxva2Native.DestroyPhysicalMonitors(1, [phys]);
                    }
                }

                return true;
            }, IntPtr.Zero);

            return discovered;
        }
    }

    public void ReleaseExternalHandles()
    {
        lock (_gate)
        {
            ReleaseExternalHandlesUnsafe();
        }
    }

    public bool SetExternalBrightnessPercent(string id, int percent)
    {
        lock (_gate)
        {
            if (_disposed || !_handles.TryGetValue(id, out var entry))
            {
                return false;
            }

            uint raw = BrightnessNormalizer.ToRaw(percent, entry.MaxRawBrightness);
            return Dxva2Native.SetVCPFeature(entry.RawMonitor.hPhysicalMonitor, Dxva2Native.VcpCodeLuminance, raw);
        }
    }

    public int? GetInternalBrightnessPercent() => LcdIoctlNative.TryGetBrightnessPercent();

    public bool SetInternalBrightnessPercent(int percent) => LcdIoctlNative.TrySetBrightnessPercent(percent);

    private void ReleaseExternalHandlesUnsafe()
    {
        foreach (var entry in _handles.Values)
        {
            try
            {
                Dxva2Native.DestroyPhysicalMonitors(1, [entry.RawMonitor]);
            }
            catch
            {
            }
        }

        _handles.Clear();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            ReleaseExternalHandlesUnsafe();
        }
    }
}
