using DisplayControl.Interop;
using DisplayControl.UI;

namespace DisplayControl.Tests;

public class WindowPositioningTests
{
    [Fact]
    public void ComputeFlyoutPhysicalPosition_BottomTaskbarNearRightEdge_ClampsInsideWorkAreaWithMargin()
    {
        var monitorBounds = new TrayAndHotkeyNative.RECT { Left = 0, Top = 0, Right = 3840, Bottom = 2160 };
        var workArea = new TrayAndHotkeyNative.RECT { Left = 0, Top = 0, Right = 3840, Bottom = 2088 };
        var iconRect = new TrayAndHotkeyNative.RECT { Left = 3720, Top = 2096, Right = 3760, Bottom = 2152 };

        var pos = WindowBackdropHelper.ComputeFlyoutPhysicalPosition(
            flyoutWidthPx: 540,
            flyoutHeightPx: 620,
            workArea: workArea,
            monitorBounds: monitorBounds,
            anchorRect: iconRect,
            marginPx: 18);

        Assert.Equal(3840 - 540 - 18, pos.X);
        Assert.Equal(2088 - 620 - 18, pos.Y);
    }

    [Fact]
    public void ComputeFlyoutPhysicalPosition_TopTaskbar_PlacesBelowTopWorkAreaEdge()
    {
        var monitorBounds = new TrayAndHotkeyNative.RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1080 };
        var workArea = new TrayAndHotkeyNative.RECT { Left = 0, Top = 48, Right = 1920, Bottom = 1080 };
        var iconRect = new TrayAndHotkeyNative.RECT { Left = 1750, Top = 4, Right = 1790, Bottom = 44 };

        var pos = WindowBackdropHelper.ComputeFlyoutPhysicalPosition(
            flyoutWidthPx: 360,
            flyoutHeightPx: 400,
            workArea: workArea,
            monitorBounds: monitorBounds,
            anchorRect: iconRect,
            marginPx: 12);

        Assert.Equal(1920 - 360 - 12, pos.X);
        Assert.Equal(48 + 12, pos.Y);
    }

    [Fact]
    public void ComputeFlyoutPhysicalPosition_NegativeCoordinateSecondaryMonitor_StaysOnTargetMonitor()
    {
        var monitorBounds = new TrayAndHotkeyNative.RECT { Left = -3840, Top = 0, Right = 0, Bottom = 2160 };
        var workArea = new TrayAndHotkeyNative.RECT { Left = -3840, Top = 0, Right = 0, Bottom = 2088 };
        var iconRect = new TrayAndHotkeyNative.RECT { Left = -200, Top = 2100, Right = -160, Bottom = 2148 };

        var pos = WindowBackdropHelper.ComputeFlyoutPhysicalPosition(
            flyoutWidthPx: 540,
            flyoutHeightPx: 600,
            workArea: workArea,
            monitorBounds: monitorBounds,
            anchorRect: iconRect,
            marginPx: 16);

        Assert.Equal(0 - 540 - 16, pos.X);
        Assert.Equal(2088 - 600 - 16, pos.Y);
    }
}
