using System.Runtime.InteropServices;

namespace DisplayControl.Interop;

internal static class LcdIoctlNative
{
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint FileShareReadWrite = 0x00000003;
    private const uint OpenExisting = 3;

    private const uint IoctlVideoQuerySupportedBrightness = 0x00230494;
    private const uint IoctlVideoQueryDisplayBrightness = 0x00230498;
    private const uint IoctlVideoSetDisplayBrightness = 0x0023049C;

    private const byte DisplayPolicyBoth = 0x03;
    private static readonly IntPtr InvalidHandleValue = new(-1);

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAY_BRIGHTNESS
    {
        public byte ucDisplayPolicy;
        public byte ucACBrightness;
        public byte ucDCBrightness;
    }

    public static int? TryGetBrightnessPercent()
    {
        IntPtr handle = CreateFileW(@"\\.\LCD", GenericRead | GenericWrite, FileShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle != InvalidHandleValue && handle != IntPtr.Zero)
        {
            try
            {
                if (DeviceIoControlQuery(handle, IoctlVideoQueryDisplayBrightness, IntPtr.Zero, 0, out var db, 3, out _, IntPtr.Zero))
                {
                    byte active = db.ucDisplayPolicy == 2 ? db.ucDCBrightness : db.ucACBrightness;
                    return Math.Clamp((int)active, 0, 100);
                }
            }
            finally
            {
                CloseHandle(handle);
            }
        }

        return TryGetBrightnessViaWmiFallback();
    }

    public static bool TrySetBrightnessPercent(int percent)
    {
        byte target = (byte)Math.Clamp(percent, 0, 100);
        IntPtr handle = CreateFileW(@"\\.\LCD", GenericRead | GenericWrite, FileShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle != InvalidHandleValue && handle != IntPtr.Zero)
        {
            try
            {
                target = SnapToSupportedLevel(handle, target);
                var db = new DISPLAY_BRIGHTNESS
                {
                    ucDisplayPolicy = DisplayPolicyBoth,
                    ucACBrightness = target,
                    ucDCBrightness = target
                };

                if (DeviceIoControlSet(handle, IoctlVideoSetDisplayBrightness, ref db, 3, IntPtr.Zero, 0, out _, IntPtr.Zero))
                {
                    return true;
                }
            }
            finally
            {
                CloseHandle(handle);
            }
        }

        return TrySetBrightnessViaWmiFallback(target);
    }

    private static byte SnapToSupportedLevel(IntPtr handle, byte desired)
    {
        var levels = new byte[256];
        if (!DeviceIoControlSupported(handle, IoctlVideoQuerySupportedBrightness, IntPtr.Zero, 0, levels, (uint)levels.Length, out uint bytesReturned, IntPtr.Zero)
            || bytesReturned == 0)
        {
            return desired;
        }

        byte best = levels[0];
        int bestDiff = Math.Abs(desired - best);
        for (int i = 1; i < bytesReturned; i++)
        {
            int diff = Math.Abs(desired - levels[i]);
            if (diff < bestDiff)
            {
                best = levels[i];
                bestDiff = diff;
            }
        }

        return best;
    }

    private static int? TryGetBrightnessViaWmiFallback()
    {
        try
        {
            var locatorType = Type.GetTypeFromProgID("WbemScripting.SWbemLocator");
            if (locatorType is null) return null;
            dynamic locator = Activator.CreateInstance(locatorType)!;
            dynamic services = locator.ConnectServer(".", @"root\wmi");
            dynamic items = services.ExecQuery("SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active=True");
            foreach (dynamic item in items)
            {
                return Math.Clamp((int)Convert.ToInt32(item.CurrentBrightness), 0, 100);
            }
        }
        catch
        {
        }

        return null;
    }

    private static bool TrySetBrightnessViaWmiFallback(byte target)
    {
        try
        {
            var locatorType = Type.GetTypeFromProgID("WbemScripting.SWbemLocator");
            if (locatorType is null) return false;
            dynamic locator = Activator.CreateInstance(locatorType)!;
            dynamic services = locator.ConnectServer(".", @"root\wmi");
            dynamic items = services.ExecQuery("SELECT * FROM WmiMonitorBrightnessMethods WHERE Active=True");
            foreach (dynamic item in items)
            {
                item.WmiSetBrightness(1, target);
                return true;
            }
        }
        catch
        {
        }

        return false;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", EntryPoint = "DeviceIoControl", SetLastError = true)]
    private static extern bool DeviceIoControlQuery(
        IntPtr hDevice,
        uint dwIoControlCode,
        IntPtr lpInBuffer,
        uint nInBufferSize,
        out DISPLAY_BRIGHTNESS lpOutBuffer,
        uint nOutBufferSize,
        out uint lpBytesReturned,
        IntPtr lpOverlapped);

    [DllImport("kernel32.dll", EntryPoint = "DeviceIoControl", SetLastError = true)]
    private static extern bool DeviceIoControlSet(
        IntPtr hDevice,
        uint dwIoControlCode,
        ref DISPLAY_BRIGHTNESS lpInBuffer,
        uint nInBufferSize,
        IntPtr lpOutBuffer,
        uint nOutBufferSize,
        out uint lpBytesReturned,
        IntPtr lpOverlapped);

    [DllImport("kernel32.dll", EntryPoint = "DeviceIoControl", SetLastError = true)]
    private static extern bool DeviceIoControlSupported(
        IntPtr hDevice,
        uint dwIoControlCode,
        IntPtr lpInBuffer,
        uint nInBufferSize,
        [Out] byte[] lpOutBuffer,
        uint nOutBufferSize,
        out uint lpBytesReturned,
        IntPtr lpOverlapped);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr hObject);
}
