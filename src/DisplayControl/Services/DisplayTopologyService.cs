using DisplayControl.Models;

namespace DisplayControl.Services;

public sealed class DisplayTopologyService(IDisplayTopologyGateway gateway)
{
    public DisplayTopologyMode GetCurrentMode() => gateway.QueryCurrentTopology();

    public void SetMode(DisplayTopologyMode mode) => gateway.ApplyTopology(mode);

    public bool IsExtendSwitchOn(DisplayTopologyMode mode) => mode == DisplayTopologyMode.Extend;

    public DisplayTopologyMode ToggleExtendInternal()
    {
        var current = gateway.QueryCurrentTopology();
        var next = current == DisplayTopologyMode.Extend
            ? DisplayTopologyMode.Internal
            : DisplayTopologyMode.Extend;

        gateway.ApplyTopology(next);
        return gateway.QueryCurrentTopology();
    }

    public IReadOnlyList<ActiveScreenTarget> GetActiveScreenTargets()
    {
        var sources = gateway.QueryDesktopDisplaySources();
        if (sources.Count == 0)
        {
            return [];
        }

        var endpointsBySource = gateway.QueryActiveMonitorEndpoints();
        var result = new List<ActiveScreenTarget>(sources.Count);

        foreach (var src in sources)
        {
            bool isInternal = MonitorEndpointResolver.IsPurelyInternalSource(endpointsBySource, src.GdiDeviceName);
            string friendly;
            if (isInternal)
            {
                friendly = "内置屏幕";
            }
            else if (MonitorEndpointResolver.ResolveExternalEndpoint(endpointsBySource, src.GdiDeviceName, 0) is { } ext
                     && !string.IsNullOrWhiteSpace(ext.FriendlyName))
            {
                friendly = ext.FriendlyName;
            }
            else
            {
                friendly = "外接显示器";
            }

            result.Add(new ActiveScreenTarget(src.GdiDeviceName, friendly, isInternal, src.IsPrimary));
        }

        return result;
    }

    public bool SetPrimaryScreen(string gdiDeviceName)
    {
        if (string.IsNullOrWhiteSpace(gdiDeviceName) || gateway.QueryCurrentTopology() != DisplayTopologyMode.Extend)
        {
            return false;
        }

        return gateway.TrySetPrimaryDisplay(gdiDeviceName);
    }

    public bool CyclePrimaryScreen()
    {
        if (gateway.QueryCurrentTopology() != DisplayTopologyMode.Extend)
        {
            return false;
        }

        var targets = GetActiveScreenTargets();
        if (targets.Count < 2)
        {
            return false;
        }

        int currentIdx = -1;
        for (int i = 0; i < targets.Count; i++)
        {
            if (targets[i].IsPrimary)
            {
                currentIdx = i;
                break;
            }
        }

        int nextIdx = currentIdx >= 0 ? (currentIdx + 1) % targets.Count : 0;
        return gateway.TrySetPrimaryDisplay(targets[nextIdx].GdiDeviceName);
    }

    public string GetHeroSubtitle(DisplayTopologyMode mode) => mode switch
    {
        DisplayTopologyMode.Extend => "点击切回仅内置屏幕",
        DisplayTopologyMode.Internal => "当前：仅内置屏幕 · 点击切换为扩展",
        DisplayTopologyMode.External => "当前：仅外接屏幕 · 点击切换为扩展",
        DisplayTopologyMode.Clone => "当前：复制 · 点击切换为扩展",
        _ => "点击切换为扩展"
    };

    public static string GetModeDisplayName(DisplayTopologyMode mode) => mode switch
    {
        DisplayTopologyMode.Internal => "仅内置屏幕",
        DisplayTopologyMode.Extend => "扩展",
        DisplayTopologyMode.External => "仅外接屏幕",
        DisplayTopologyMode.Clone => "复制",
        _ => "扩展"
    };
}
