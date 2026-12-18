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
