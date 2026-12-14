using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DisplayControl.Interop;

namespace DisplayControl.Services;

public sealed class TrayIconService : IDisposable
{
    private const uint TrayIconId = 1;

    private readonly HwndSource _hwndSource;
    private readonly TrayAndHotkeyNative.LowLevelMouseProc _mouseHookDelegate;

    private IntPtr _mouseHookHandle;
    private IntPtr _currentIconHandle;
    private bool _iconAdded;
    private bool _version4Active;
    private bool _disposed;

    public event Action? LeftClicked;
    public event Action? MiddleClicked;
    public event Action? RightClicked;
    public event Action<int>? WheelDeltaSteps;

    public TrayIconService(HwndSource hwndSource, bool initialExtended, string initialTooltip)
    {
        ArgumentNullException.ThrowIfNull(hwndSource);
        _hwndSource = hwndSource;
        _hwndSource.AddHook(WndProc);

        _currentIconHandle = CreateMonitorIcon(initialExtended);
        var nid = CreateNotifyData(
            TrayAndHotkeyNative.NifMessage | TrayAndHotkeyNative.NifIcon | TrayAndHotkeyNative.NifTip | TrayAndHotkeyNative.NifShowTip,
            _currentIconHandle,
            initialTooltip);

        _iconAdded = TrayAndHotkeyNative.Shell_NotifyIconW(TrayAndHotkeyNative.NimAdd, ref nid);
        if (_iconAdded)
        {
            nid.uTimeoutOrVersion = TrayAndHotkeyNative.NotifyIconVersion4;
            _version4Active = TrayAndHotkeyNative.Shell_NotifyIconW(TrayAndHotkeyNative.NimSetVersion, ref nid);
        }

        _mouseHookDelegate = MouseHookCallback;
        IntPtr hMod = TrayAndHotkeyNative.GetModuleHandleW(null);
        _mouseHookHandle = TrayAndHotkeyNative.SetWindowsHookExW(TrayAndHotkeyNative.WhMouseLl, _mouseHookDelegate, hMod, 0);
    }

    public void UpdateState(bool isExtended, string tooltip)
    {
        if (_disposed || !_iconAdded)
        {
            return;
        }

        IntPtr newIcon = CreateMonitorIcon(isExtended);
        var nid = CreateNotifyData(
            TrayAndHotkeyNative.NifIcon | TrayAndHotkeyNative.NifTip | TrayAndHotkeyNative.NifShowTip,
            newIcon,
            tooltip);

        TrayAndHotkeyNative.Shell_NotifyIconW(TrayAndHotkeyNative.NimModify, ref nid);

        if (_currentIconHandle != IntPtr.Zero)
        {
            TrayAndHotkeyNative.DestroyIcon(_currentIconHandle);
        }

        _currentIconHandle = newIcon;
    }

    public TrayAndHotkeyNative.RECT? TryGetIconRect()
    {
        if (_disposed || !_iconAdded)
        {
            return null;
        }

        var id = new TrayAndHotkeyNative.NOTIFYICONIDENTIFIER
        {
            cbSize = (uint)Marshal.SizeOf<TrayAndHotkeyNative.NOTIFYICONIDENTIFIER>(),
            hWnd = _hwndSource.Handle,
            uID = TrayIconId,
            guidItem = Guid.Empty
        };

        int hr = TrayAndHotkeyNative.Shell_NotifyIconGetRect(ref id, out var rect);
        return hr == 0 ? rect : null;
    }

    private TrayAndHotkeyNative.NOTIFYICONDATAW CreateNotifyData(uint flags, IntPtr hIcon, string tooltip)
    {
        var safeTip = tooltip.Length > 120 ? tooltip[..120] : tooltip;
        return new TrayAndHotkeyNative.NOTIFYICONDATAW
        {
            cbSize = (uint)Marshal.SizeOf<TrayAndHotkeyNative.NOTIFYICONDATAW>(),
            hWnd = _hwndSource.Handle,
            uID = TrayIconId,
            uFlags = flags,
            uCallbackMessage = TrayAndHotkeyNative.WmAppTrayCallback,
            hIcon = hIcon,
            szTip = safeTip,
            szInfo = string.Empty,
            szInfoTitle = string.Empty,
            guidItem = Guid.Empty
        };
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == TrayAndHotkeyNative.WmAppTrayCallback)
        {
            int eventCode = (ushort)(lParam.ToInt64() & 0xFFFF);
            if (_version4Active)
            {
                switch (eventCode)
                {
                    case TrayAndHotkeyNative.NinSelect:
                    case TrayAndHotkeyNative.NinKeySelect:
                        handled = true;
                        LeftClicked?.Invoke();
                        break;
                    case TrayAndHotkeyNative.WmMButtonUp:
                        handled = true;
                        MiddleClicked?.Invoke();
                        break;
                    case TrayAndHotkeyNative.WmContextMenu:
                        handled = true;
                        RightClicked?.Invoke();
                        break;
                }
            }
            else
            {
                switch (eventCode)
                {
                    case TrayAndHotkeyNative.WmLButtonUp:
                        handled = true;
                        LeftClicked?.Invoke();
                        break;
                    case TrayAndHotkeyNative.WmMButtonUp:
                        handled = true;
                        MiddleClicked?.Invoke();
                        break;
                    case TrayAndHotkeyNative.WmRButtonUp:
                        handled = true;
                        RightClicked?.Invoke();
                        break;
                }
            }
        }

        return IntPtr.Zero;
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && wParam.ToInt32() == TrayAndHotkeyNative.WmMouseWheel && !_disposed)
        {
            var hookStruct = Marshal.PtrToStructure<TrayAndHotkeyNative.MSLLHOOKSTRUCT>(lParam);
            if (TryGetIconRect() is { } rect && rect.Contains(hookStruct.pt))
            {
                short wheelDelta = (short)((hookStruct.mouseData >> 16) & 0xFFFF);
                int steps = wheelDelta / 120;
                if (steps == 0 && wheelDelta != 0)
                {
                    steps = wheelDelta > 0 ? 1 : -1;
                }

                if (steps != 0)
                {
                    _hwndSource.Dispatcher.BeginInvoke(() => WheelDeltaSteps?.Invoke(steps));
                    return new IntPtr(1);
                }
            }
        }

        return TrayAndHotkeyNative.CallNextHookEx(_mouseHookHandle, nCode, wParam, lParam);
    }

    private static IntPtr CreateMonitorIcon(bool isExtended)
    {
        const int size = 32;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var framePen = new Pen(new SolidColorBrush(Color.FromRgb(235, 240, 248)), 2.2);
            var screenFill = isExtended
                ? new SolidColorBrush(Color.FromArgb(95, 59, 130, 246))
                : new SolidColorBrush(Color.FromArgb(40, 156, 163, 175));

            dc.DrawRoundedRectangle(screenFill, framePen, new Rect(3, 5, 22, 16), 3, 3);
            dc.DrawLine(framePen, new Point(14, 21), new Point(14, 26));
            dc.DrawLine(framePen, new Point(9, 26), new Point(19, 26));

            var badgeBrush = isExtended
                ? new SolidColorBrush(Color.FromRgb(59, 130, 246))
                : new SolidColorBrush(Color.FromRgb(107, 114, 128));
            var badgeBorder = new Pen(new SolidColorBrush(Color.FromRgb(24, 26, 32)), 1.5);
            dc.DrawEllipse(badgeBrush, badgeBorder, new Point(25, 22), 5, 5);
        }

        var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);

        var pixels = new byte[size * size * 4];
        rtb.CopyPixels(pixels, size * 4, 0);

        var bmi = new TrayAndHotkeyNative.BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<TrayAndHotkeyNative.BITMAPINFOHEADER>(),
            biWidth = size,
            biHeight = -size,
            biPlanes = 1,
            biBitCount = 32,
            biCompression = 0
        };

        IntPtr hbmColor = TrayAndHotkeyNative.CreateDIBSection(IntPtr.Zero, ref bmi, 0, out IntPtr bits, IntPtr.Zero, 0);
        IntPtr hbmMask = TrayAndHotkeyNative.CreateBitmap(size, size, 1, 1, IntPtr.Zero);
        try
        {
            if (hbmColor != IntPtr.Zero && bits != IntPtr.Zero)
            {
                Marshal.Copy(pixels, 0, bits, pixels.Length);
            }

            var iconInfo = new TrayAndHotkeyNative.ICONINFO
            {
                fIcon = true,
                hbmColor = hbmColor,
                hbmMask = hbmMask
            };

            return TrayAndHotkeyNative.CreateIconIndirect(ref iconInfo);
        }
        finally
        {
            if (hbmColor != IntPtr.Zero) TrayAndHotkeyNative.DeleteObject(hbmColor);
            if (hbmMask != IntPtr.Zero) TrayAndHotkeyNative.DeleteObject(hbmMask);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_mouseHookHandle != IntPtr.Zero)
        {
            TrayAndHotkeyNative.UnhookWindowsHookEx(_mouseHookHandle);
            _mouseHookHandle = IntPtr.Zero;
        }

        _hwndSource.RemoveHook(WndProc);

        if (_iconAdded)
        {
            var nid = CreateNotifyData(0, IntPtr.Zero, string.Empty);
            TrayAndHotkeyNative.Shell_NotifyIconW(TrayAndHotkeyNative.NimDelete, ref nid);
            _iconAdded = false;
        }

        if (_currentIconHandle != IntPtr.Zero)
        {
            TrayAndHotkeyNative.DestroyIcon(_currentIconHandle);
            _currentIconHandle = IntPtr.Zero;
        }
    }
}
