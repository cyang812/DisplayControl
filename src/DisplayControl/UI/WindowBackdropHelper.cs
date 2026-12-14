using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using DisplayControl.Interop;

namespace DisplayControl.UI;

public sealed class FlyoutAnchorTracker
{
    public TrayAndHotkeyNative.RECT? LastAnchorRect { get; private set; }

    public void CaptureAnchor(TrayAndHotkeyNative.RECT? trayIconRect)
    {
        if (trayIconRect is { } r && r.Right > r.Left && r.Bottom > r.Top)
        {
            LastAnchorRect = r;
            return;
        }

        TrayAndHotkeyNative.GetCursorPos(out var pt);
        LastAnchorRect = new TrayAndHotkeyNative.RECT
        {
            Left = pt.X - 8,
            Top = pt.Y - 8,
            Right = pt.X + 8,
            Bottom = pt.Y + 8
        };
    }
}

public static class WindowBackdropHelper
{
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const int MdtEffectiveDpi = 0;

    public static void ApplyWin11FlyoutChrome(Window window)
    {
        var hwnd = new WindowInteropHelper(window).EnsureHandle();
        int dark = 1;
        TrayAndHotkeyNative.DwmSetWindowAttribute(hwnd, TrayAndHotkeyNative.DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));

        int round = TrayAndHotkeyNative.DwmwcpRound;
        TrayAndHotkeyNative.DwmSetWindowAttribute(hwnd, TrayAndHotkeyNative.DwmwaWindowCornerPreference, ref round, sizeof(int));

        int backdrop = TrayAndHotkeyNative.DwmsbtTransientWindow;
        TrayAndHotkeyNative.DwmSetWindowAttribute(hwnd, TrayAndHotkeyNative.DwmwaSystemBackdropType, ref backdrop, sizeof(int));
    }

    public static void PositionNearTray(Window window, TrayAndHotkeyNative.RECT? trayIconRect)
    {
        var hwnd = new WindowInteropHelper(window).EnsureHandle();

        TrayAndHotkeyNative.POINT anchorPt;
        TrayAndHotkeyNative.RECT effectiveAnchor;
        if (trayIconRect is { } iconRect && iconRect.Right > iconRect.Left && iconRect.Bottom > iconRect.Top)
        {
            effectiveAnchor = iconRect;
            anchorPt = new TrayAndHotkeyNative.POINT
            {
                X = (iconRect.Left + iconRect.Right) / 2,
                Y = (iconRect.Top + iconRect.Bottom) / 2
            };
        }
        else
        {
            TrayAndHotkeyNative.GetCursorPos(out anchorPt);
            effectiveAnchor = new TrayAndHotkeyNative.RECT
            {
                Left = anchorPt.X - 8,
                Top = anchorPt.Y - 8,
                Right = anchorPt.X + 8,
                Bottom = anchorPt.Y + 8
            };
        }

        IntPtr hMonitor = TrayAndHotkeyNative.MonitorFromPoint(anchorPt, TrayAndHotkeyNative.MonitorDefaultToNearest);
        var mi = new Dxva2Native.MONITORINFOEX
        {
            cbSize = Marshal.SizeOf<Dxva2Native.MONITORINFOEX>()
        };

        double scaleX = 1.0;
        double scaleY = 1.0;
        if (hMonitor != IntPtr.Zero && GetDpiForMonitor(hMonitor, MdtEffectiveDpi, out uint dpiX, out uint dpiY) == 0 && dpiX > 0 && dpiY > 0)
        {
            scaleX = dpiX / 96.0;
            scaleY = dpiY / 96.0;
        }

        window.UpdateLayout();
        double dipWidth = window.ActualWidth > 1 ? window.ActualWidth : window.Width;
        double dipHeight = window.ActualHeight > 1 ? window.ActualHeight : 380;

        int widthPx = Math.Max(200, (int)Math.Round(dipWidth * scaleX));
        int heightPx = Math.Max(160, (int)Math.Round(dipHeight * scaleY));
        int marginPx = (int)Math.Round(12 * scaleX);

        if (hMonitor != IntPtr.Zero && Dxva2Native.GetMonitorInfo(hMonitor, ref mi))
        {
            var work = new TrayAndHotkeyNative.RECT
            {
                Left = mi.rcWork.Left,
                Top = mi.rcWork.Top,
                Right = mi.rcWork.Right,
                Bottom = mi.rcWork.Bottom
            };
            var mon = new TrayAndHotkeyNative.RECT
            {
                Left = mi.rcMonitor.Left,
                Top = mi.rcMonitor.Top,
                Right = mi.rcMonitor.Right,
                Bottom = mi.rcMonitor.Bottom
            };

            var target = ComputeFlyoutPhysicalPosition(widthPx, heightPx, work, mon, effectiveAnchor, marginPx);
            SetWindowPos(hwnd, IntPtr.Zero, target.X, target.Y, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
        }
    }

    public static TrayAndHotkeyNative.POINT ComputeFlyoutPhysicalPosition(
        int flyoutWidthPx,
        int flyoutHeightPx,
        TrayAndHotkeyNative.RECT workArea,
        TrayAndHotkeyNative.RECT monitorBounds,
        TrayAndHotkeyNative.RECT anchorRect,
        int marginPx)
    {
        int anchorCenterX = (anchorRect.Left + anchorRect.Right) / 2;
        int anchorCenterY = (anchorRect.Top + anchorRect.Bottom) / 2;

        bool taskbarTop = workArea.Top > monitorBounds.Top;
        bool taskbarLeft = workArea.Left > monitorBounds.Left;
        bool taskbarRight = workArea.Right < monitorBounds.Right;

        int x;
        int y;

        if (taskbarTop)
        {
            x = anchorCenterX - (flyoutWidthPx / 2);
            y = workArea.Top + marginPx;
        }
        else if (taskbarLeft)
        {
            x = workArea.Left + marginPx;
            y = anchorCenterY - (flyoutHeightPx / 2);
        }
        else if (taskbarRight)
        {
            x = workArea.Right - flyoutWidthPx - marginPx;
            y = anchorCenterY - (flyoutHeightPx / 2);
        }
        else
        {
            x = anchorCenterX - (flyoutWidthPx / 2);
            y = workArea.Bottom - flyoutHeightPx - marginPx;
        }

        int minX = workArea.Left + marginPx;
        int maxX = Math.Max(minX, workArea.Right - flyoutWidthPx - marginPx);
        int minY = workArea.Top + marginPx;
        int maxY = Math.Max(minY, workArea.Bottom - flyoutHeightPx - marginPx);

        return new TrayAndHotkeyNative.POINT
        {
            X = Math.Clamp(x, minX, maxX),
            Y = Math.Clamp(y, minY, maxY)
        };
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int X,
        int Y,
        int cx,
        int cy,
        uint uFlags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);
}
