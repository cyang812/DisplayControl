using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using DisplayControl.Interop;

namespace DisplayControl.Services;

public enum TrayUpdateDecision
{
    NoChange,
    ApplyNow,
    DeferTooltip
}

public sealed class TrayUpdateGate(TimeSpan minTooltipInterval)
{
    private bool _initialized;
    private bool _lastExtended;
    private string _lastTooltip = string.Empty;
    private DateTime _lastAppliedUtc = DateTime.MinValue;

    public TrayUpdateDecision Evaluate(bool isExtended, string tooltip, DateTime nowUtc)
    {
        if (_initialized && _lastExtended == isExtended && string.Equals(_lastTooltip, tooltip, StringComparison.Ordinal))
        {
            return TrayUpdateDecision.NoChange;
        }

        if (!_initialized || _lastExtended != isExtended || (nowUtc - _lastAppliedUtc) >= minTooltipInterval)
        {
            _initialized = true;
            _lastExtended = isExtended;
            _lastTooltip = tooltip;
            _lastAppliedUtc = nowUtc;
            return TrayUpdateDecision.ApplyNow;
        }

        _lastTooltip = tooltip;
        return TrayUpdateDecision.DeferTooltip;
    }

    public void RecordTooltipFlushed(DateTime nowUtc) => _lastAppliedUtc = nowUtc;
}

public sealed class WheelDeltaAccumulator
{
    private const int StandardNotchDelta = 120;
    private static readonly TimeSpan IdleResetThreshold = TimeSpan.FromMilliseconds(500);

    private int _remainder;
    private DateTime _lastEventUtc = DateTime.MinValue;

    public int Accumulate(int delta, DateTime nowUtc)
    {
        if (delta == 0)
        {
            return 0;
        }

        if ((nowUtc - _lastEventUtc) > IdleResetThreshold
            || (_remainder != 0 && (delta > 0) != (_remainder > 0)))
        {
            _remainder = 0;
        }

        _lastEventUtc = nowUtc;
        _remainder += delta;

        int steps = _remainder / StandardNotchDelta;
        _remainder %= StandardNotchDelta;
        return steps;
    }
}

public sealed class TrayIconService : IDisposable
{
    private const uint TrayIconId = 1;

    private readonly HwndSource _hwndSource;
    private readonly TrayAndHotkeyNative.LowLevelMouseProc _mouseHookDelegate;
    private readonly uint _taskbarCreatedMsg;
    private readonly WheelDeltaAccumulator _wheelAccumulator = new();
    private readonly TrayUpdateGate _updateGate = new(TimeSpan.FromMilliseconds(200));
    private readonly DispatcherTimer _tooltipFlushTimer;

    private IntPtr _mouseHookHandle;
    private IntPtr _iconExtended;
    private IntPtr _iconInternal;
    private bool _lastExtendedState;
    private string _lastTooltip = string.Empty;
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

        _taskbarCreatedMsg = TrayAndHotkeyNative.RegisterWindowMessageW("TaskbarCreated");
        _iconExtended = CreateMonitorIcon(isExtended: true);
        _iconInternal = CreateMonitorIcon(isExtended: false);
        _lastExtendedState = initialExtended;
        _lastTooltip = initialTooltip;

        _tooltipFlushTimer = new DispatcherTimer(
            TimeSpan.FromMilliseconds(200),
            DispatcherPriority.Background,
            (_, _) => FlushDeferredTooltip(),
            _hwndSource.Dispatcher);
        _tooltipFlushTimer.Stop();

        RegisterOrRestoreShellIcon();

        _mouseHookDelegate = MouseHookCallback;
        IntPtr hMod = TrayAndHotkeyNative.GetModuleHandleW(null);
        _mouseHookHandle = TrayAndHotkeyNative.SetWindowsHookExW(TrayAndHotkeyNative.WhMouseLl, _mouseHookDelegate, hMod, 0);
    }

    public static bool IsTaskbarCreatedMessage(int msg, uint registeredTaskbarCreatedMsg)
        => registeredTaskbarCreatedMsg != 0 && (uint)msg == registeredTaskbarCreatedMsg;

    private void RegisterOrRestoreShellIcon()
    {
        var nid = CreateNotifyData(
            TrayAndHotkeyNative.NifMessage | TrayAndHotkeyNative.NifIcon | TrayAndHotkeyNative.NifTip | TrayAndHotkeyNative.NifShowTip,
            _lastExtendedState ? _iconExtended : _iconInternal,
            _lastTooltip);

        _iconAdded = TrayAndHotkeyNative.Shell_NotifyIconW(TrayAndHotkeyNative.NimAdd, ref nid);
        if (_iconAdded)
        {
            nid.uTimeoutOrVersion = TrayAndHotkeyNative.NotifyIconVersion4;
            _version4Active = TrayAndHotkeyNative.Shell_NotifyIconW(TrayAndHotkeyNative.NimSetVersion, ref nid);
        }
    }

    public void UpdateState(bool isExtended, string tooltip)
    {
        if (_disposed)
        {
            return;
        }

        if (!_iconAdded)
        {
            _lastExtendedState = isExtended;
            _lastTooltip = tooltip;
            RegisterOrRestoreShellIcon();
            return;
        }

        var decision = _updateGate.Evaluate(isExtended, tooltip, DateTime.UtcNow);
        if (decision == TrayUpdateDecision.NoChange)
        {
            return;
        }

        uint flags = TrayAndHotkeyNative.NifTip | TrayAndHotkeyNative.NifShowTip;
        if (_lastExtendedState != isExtended)
        {
            flags |= TrayAndHotkeyNative.NifIcon;
            _lastExtendedState = isExtended;
        }

        _lastTooltip = tooltip;

        if (decision == TrayUpdateDecision.ApplyNow)
        {
            _tooltipFlushTimer.Stop();
            var nid = CreateNotifyData(flags, _lastExtendedState ? _iconExtended : _iconInternal, _lastTooltip);
            TrayAndHotkeyNative.Shell_NotifyIconW(TrayAndHotkeyNative.NimModify, ref nid);
        }
        else
        {
            if (!_tooltipFlushTimer.IsEnabled)
            {
                _tooltipFlushTimer.Start();
            }
        }
    }

    private void FlushDeferredTooltip()
    {
        _tooltipFlushTimer.Stop();
        if (_disposed || !_iconAdded)
        {
            return;
        }

        _updateGate.RecordTooltipFlushed(DateTime.UtcNow);
        var nid = CreateNotifyData(
            TrayAndHotkeyNative.NifTip | TrayAndHotkeyNative.NifShowTip,
            _lastExtendedState ? _iconExtended : _iconInternal,
            _lastTooltip);
        TrayAndHotkeyNative.Shell_NotifyIconW(TrayAndHotkeyNative.NimModify, ref nid);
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
        if (IsTaskbarCreatedMessage(msg, _taskbarCreatedMsg))
        {
            _iconAdded = false;
            RegisterOrRestoreShellIcon();
            return IntPtr.Zero;
        }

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
                int steps = _wheelAccumulator.Accumulate(wheelDelta, DateTime.UtcNow);
                if (steps != 0)
                {
                    _hwndSource.Dispatcher.BeginInvoke(() => WheelDeltaSteps?.Invoke(steps));
                }

                return new IntPtr(1);
            }
        }

        return TrayAndHotkeyNative.CallNextHookEx(_mouseHookHandle, nCode, wParam, lParam);
    }

    private static IntPtr CreateMonitorIcon(bool isExtended)
    {
        const int size = 32;
        var pixels = new byte[size * size * 4];

        void SetPixel(int x, int y, byte r, byte g, byte b, byte a = 255)
        {
            if ((uint)x >= size || (uint)y >= size) return;
            int idx = (y * size + x) * 4;
            pixels[idx + 0] = (byte)(b * a / 255);
            pixels[idx + 1] = (byte)(g * a / 255);
            pixels[idx + 2] = (byte)(r * a / 255);
            pixels[idx + 3] = a;
        }

        // Screen interior fill (x: 4..23, y: 6..19)
        for (int y = 6; y <= 19; y++)
        {
            for (int x = 4; x <= 23; x++)
            {
                if (isExtended)
                    SetPixel(x, y, 59, 130, 246, 95);
                else
                    SetPixel(x, y, 156, 163, 175, 45);
            }
        }

        // Screen border (x: 3..24, y: 5..20, 2px thick)
        for (int x = 3; x <= 24; x++)
        {
            SetPixel(x, 5, 235, 240, 248);
            SetPixel(x, 6, 235, 240, 248);
            SetPixel(x, 19, 235, 240, 248);
            SetPixel(x, 20, 235, 240, 248);
        }
        for (int y = 5; y <= 20; y++)
        {
            SetPixel(3, y, 235, 240, 248);
            SetPixel(4, y, 235, 240, 248);
            SetPixel(23, y, 235, 240, 248);
            SetPixel(24, y, 235, 240, 248);
        }

        // Monitor stand neck & base
        for (int y = 21; y <= 25; y++)
        {
            SetPixel(13, y, 235, 240, 248);
            SetPixel(14, y, 235, 240, 248);
        }
        for (int x = 8; x <= 19; x++)
        {
            SetPixel(x, 25, 235, 240, 248);
            SetPixel(x, 26, 235, 240, 248);
        }

        // Status badge circle centered at (25, 22), radius 5.2
        for (int y = 16; y <= 28; y++)
        {
            for (int x = 19; x <= 31; x++)
            {
                double dist = Math.Sqrt((x - 25.0) * (x - 25.0) + (y - 22.0) * (y - 22.0));
                if (dist <= 4.3)
                {
                    if (isExtended)
                        SetPixel(x, y, 59, 130, 246);
                    else
                        SetPixel(x, y, 107, 114, 128);
                }
                else if (dist <= 5.6)
                {
                    SetPixel(x, y, 24, 26, 32);
                }
            }
        }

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
        _tooltipFlushTimer.Stop();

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

        if (_iconExtended != IntPtr.Zero)
        {
            TrayAndHotkeyNative.DestroyIcon(_iconExtended);
            _iconExtended = IntPtr.Zero;
        }

        if (_iconInternal != IntPtr.Zero)
        {
            TrayAndHotkeyNative.DestroyIcon(_iconInternal);
            _iconInternal = IntPtr.Zero;
        }
    }
}
