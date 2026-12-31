using System.Runtime.InteropServices;
using DisplayControl.Models;
using DisplayControl.Services;

namespace DisplayControl.Interop;

public sealed class DisplayConfigNative : IDisplayTopologyGateway
{
    private const uint QdcOnlyActivePaths = 0x00000002;
    private const uint QdcDatabaseCurrent = 0x00000004;

    private const uint SdcTopologyInternal = 0x00000001;
    private const uint SdcTopologyClone = 0x00000002;
    private const uint SdcTopologyExtend = 0x00000004;
    private const uint SdcTopologyExternal = 0x00000008;
    private const uint SdcApply = 0x00000080;

    private const uint DisplayConfigDeviceInfoGetSourceName = 1;
    private const uint DisplayConfigDeviceInfoGetTargetName = 2;

    private const uint OutputTechInternal = 0x80000000;
    private const uint OutputTechLvds = 6;
    private const uint OutputTechDisplayPortEmbedded = 11;
    private const uint OutputTechUdiEmbedded = 13;

    private const uint DisplayDeviceAttachedToDesktop = 0x00000001;
    private const uint DisplayDevicePrimaryDevice = 0x00000004;
    private const int EnumCurrentSettings = -1;
    private const uint DmPosition = 0x00000020;
    private const uint CdsUpdateRegistry = 0x00000001;
    private const uint CdsSetPrimary = 0x00000010;
    private const uint CdsNoReset = 0x10000000;
    private const int DispChangeSuccessful = 0;

    public DisplayTopologyMode QueryCurrentTopology()
    {
        int err = GetDisplayConfigBufferSizes(QdcDatabaseCurrent, out uint numPaths, out uint numModes);
        if (err != 0 || numPaths == 0)
        {
            return DisplayTopologyMode.Internal;
        }

        var paths = new DISPLAYCONFIG_PATH_INFO[numPaths];
        var modes = new DISPLAYCONFIG_MODE_INFO[numModes];
        err = QueryDisplayConfig(QdcDatabaseCurrent, ref numPaths, paths, ref numModes, modes, out uint topologyId);
        if (err != 0)
        {
            return DisplayTopologyMode.Internal;
        }

        return topologyId switch
        {
            1 => DisplayTopologyMode.Internal,
            2 => DisplayTopologyMode.Clone,
            4 => DisplayTopologyMode.Extend,
            8 => DisplayTopologyMode.External,
            _ => DisplayTopologyMode.Extend
        };
    }

    public void ApplyTopology(DisplayTopologyMode mode)
    {
        uint topologyFlag = mode switch
        {
            DisplayTopologyMode.Internal => SdcTopologyInternal,
            DisplayTopologyMode.Clone => SdcTopologyClone,
            DisplayTopologyMode.Extend => SdcTopologyExtend,
            DisplayTopologyMode.External => SdcTopologyExternal,
            _ => SdcTopologyExtend
        };

        SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero, SdcApply | topologyFlag);
    }

    public IReadOnlyDictionary<string, IReadOnlyList<MonitorEndpointInfo>> QueryActiveMonitorEndpoints()
    {
        var result = new Dictionary<string, List<MonitorEndpointInfo>>(StringComparer.OrdinalIgnoreCase);
        int err = GetDisplayConfigBufferSizes(QdcOnlyActivePaths, out uint numPaths, out uint numModes);
        if (err != 0 || numPaths == 0)
        {
            return new Dictionary<string, IReadOnlyList<MonitorEndpointInfo>>(StringComparer.OrdinalIgnoreCase);
        }

        var paths = new DISPLAYCONFIG_PATH_INFO[numPaths];
        var modes = new DISPLAYCONFIG_MODE_INFO[numModes];
        err = QueryDisplayConfig(QdcOnlyActivePaths, ref numPaths, paths, ref numModes, modes, IntPtr.Zero);
        if (err != 0)
        {
            return new Dictionary<string, IReadOnlyList<MonitorEndpointInfo>>(StringComparer.OrdinalIgnoreCase);
        }

        for (int i = 0; i < numPaths; i++)
        {
            var path = paths[i];
            var srcName = new DISPLAYCONFIG_SOURCE_DEVICE_NAME
            {
                header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
                {
                    type = DisplayConfigDeviceInfoGetSourceName,
                    size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DEVICE_NAME>(),
                    adapterId = path.sourceInfo.adapterId,
                    id = path.sourceInfo.id
                }
            };

            if (DisplayConfigGetDeviceInfo(ref srcName) != 0 || string.IsNullOrWhiteSpace(srcName.viewGdiDeviceName))
            {
                continue;
            }

            var targetName = new DISPLAYCONFIG_TARGET_DEVICE_NAME
            {
                header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
                {
                    type = DisplayConfigDeviceInfoGetTargetName,
                    size = (uint)Marshal.SizeOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>(),
                    adapterId = path.targetInfo.adapterId,
                    id = path.targetInfo.id
                }
            };

            string friendly = "外接显示器";
            string devicePath = string.Empty;
            uint tech = path.targetInfo.outputTechnology;

            if (DisplayConfigGetDeviceInfo(ref targetName) == 0)
            {
                tech = targetName.outputTechnology;
                if (!string.IsNullOrWhiteSpace(targetName.monitorFriendlyDeviceName))
                {
                    friendly = targetName.monitorFriendlyDeviceName.Trim();
                }

                if (!string.IsNullOrWhiteSpace(targetName.monitorDevicePath))
                {
                    devicePath = targetName.monitorDevicePath.Trim();
                }
            }

            bool isInternal = tech is OutputTechInternal or OutputTechLvds or OutputTechDisplayPortEmbedded or OutputTechUdiEmbedded;
            if (isInternal && friendly == "外接显示器")
            {
                friendly = "内置屏幕";
            }

            if (!result.TryGetValue(srcName.viewGdiDeviceName, out var list))
            {
                list = [];
                result[srcName.viewGdiDeviceName] = list;
            }

            list.Add(new MonitorEndpointInfo(
                srcName.viewGdiDeviceName,
                friendly,
                isInternal,
                devicePath));
        }

        return result.ToDictionary(kvp => kvp.Key, kvp => (IReadOnlyList<MonitorEndpointInfo>)kvp.Value, StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyList<DesktopDisplaySource> QueryDesktopDisplaySources()
    {
        TryQueryDesktopDisplaySources(out var list);
        return list;
    }

    private static bool TryQueryDesktopDisplaySources(out List<DesktopDisplaySource> list)
    {
        list = [];
        bool allReadable = true;
        var dd = new DISPLAY_DEVICEW { cb = Marshal.SizeOf<DISPLAY_DEVICEW>() };

        for (uint i = 0; EnumDisplayDevicesW(null, i, ref dd, 0); i++)
        {
            if (PrimaryDisplayLayoutCalculator.IsEligibleDesktopDisplayFlags(dd.StateFlags)
                && !string.IsNullOrWhiteSpace(dd.DeviceName))
            {
                var dm = new DEVMODEW { dmSize = (ushort)Marshal.SizeOf<DEVMODEW>() };
                if (EnumDisplaySettingsExW(dd.DeviceName, EnumCurrentSettings, ref dm, 0))
                {
                    bool isPrimary = (dd.StateFlags & DisplayDevicePrimaryDevice) != 0;
                    list.Add(new DesktopDisplaySource(dd.DeviceName.Trim(), dm.dmPositionX, dm.dmPositionY, isPrimary));
                }
                else
                {
                    allReadable = false;
                }
            }

            dd = new DISPLAY_DEVICEW { cb = Marshal.SizeOf<DISPLAY_DEVICEW>() };
        }

        return allReadable;
    }

    public bool TrySetPrimaryDisplay(string targetGdiDeviceName)
    {
        if (!TryQueryDesktopDisplaySources(out var sources))
        {
            return false;
        }

        return PrimaryDisplayLayoutCalculator.TryApplyTransaction(
            sources,
            targetGdiDeviceName,
            stage: item =>
            {
                var dm = new DEVMODEW
                {
                    dmSize = (ushort)Marshal.SizeOf<DEVMODEW>(),
                    dmFields = DmPosition,
                    dmPositionX = item.NewPositionX,
                    dmPositionY = item.NewPositionY
                };

                uint flags = CdsUpdateRegistry | CdsNoReset | (item.SetAsPrimary ? CdsSetPrimary : 0u);
                return ChangeDisplaySettingsExW(item.GdiDeviceName, ref dm, IntPtr.Zero, flags, IntPtr.Zero) == DispChangeSuccessful;
            },
            commit: () => ChangeDisplaySettingsExCommit(null, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero) == DispChangeSuccessful);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LUID
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAYCONFIG_RATIONAL
    {
        public uint Numerator;
        public uint Denominator;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAYCONFIG_PATH_SOURCE_INFO
    {
        public LUID adapterId;
        public uint id;
        public uint modeInfoIdx;
        public uint statusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAYCONFIG_PATH_TARGET_INFO
    {
        public LUID adapterId;
        public uint id;
        public uint modeInfoIdx;
        public uint outputTechnology;
        public uint rotation;
        public uint scaling;
        public DISPLAYCONFIG_RATIONAL refreshRate;
        public uint scanLineOrdering;
        public int targetAvailable;
        public uint statusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAYCONFIG_PATH_INFO
    {
        public DISPLAYCONFIG_PATH_SOURCE_INFO sourceInfo;
        public DISPLAYCONFIG_PATH_TARGET_INFO targetInfo;
        public uint flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAYCONFIG_MODE_INFO
    {
        public uint infoType;
        public uint id;
        public LUID adapterId;
        private ulong _m0, _m1, _m2, _m3, _m4, _m5;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAYCONFIG_DEVICE_INFO_HEADER
    {
        public uint type;
        public uint size;
        public LUID adapterId;
        public uint id;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAYCONFIG_SOURCE_DEVICE_NAME
    {
        public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string viewGdiDeviceName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAYCONFIG_TARGET_DEVICE_NAME
    {
        public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
        public uint flags;
        public uint outputTechnology;
        public ushort edidManufactureId;
        public ushort edidProductCodeId;
        public uint connectorInstance;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string monitorFriendlyDeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string monitorDevicePath;
    }

    [DllImport("user32.dll")]
    private static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPathArrayElements, out uint numModeInfoArrayElements);

    [DllImport("user32.dll")]
    private static extern int QueryDisplayConfig(
        uint flags,
        ref uint numPathArrayElements,
        [Out] DISPLAYCONFIG_PATH_INFO[] pathArray,
        ref uint numModeInfoArrayElements,
        [Out] DISPLAYCONFIG_MODE_INFO[] modeInfoArray,
        out uint currentTopologyId);

    [DllImport("user32.dll")]
    private static extern int QueryDisplayConfig(
        uint flags,
        ref uint numPathArrayElements,
        [Out] DISPLAYCONFIG_PATH_INFO[] pathArray,
        ref uint numModeInfoArrayElements,
        [Out] DISPLAYCONFIG_MODE_INFO[] modeInfoArray,
        IntPtr currentTopologyId);

    [DllImport("user32.dll")]
    private static extern int SetDisplayConfig(
        uint numPathArrayElements,
        IntPtr pathArray,
        uint numModeInfoArrayElements,
        IntPtr modeInfoArray,
        uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_SOURCE_DEVICE_NAME requestPacket);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_TARGET_DEVICE_NAME requestPacket);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAY_DEVICEW
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceString;
        public uint StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceKey;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVMODEW
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmDeviceName;
        public ushort dmSpecVersion;
        public ushort dmDriverVersion;
        public ushort dmSize;
        public ushort dmDriverExtra;
        public uint dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public uint dmDisplayOrientation;
        public uint dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmFormName;
        public ushort dmLogPixels;
        public uint dmBitsPerPel;
        public uint dmPelsWidth;
        public uint dmPelsHeight;
        public uint dmDisplayFlags;
        public uint dmDisplayFrequency;
        public uint dmICMMethod;
        public uint dmICMIntent;
        public uint dmMediaType;
        public uint dmDitherType;
        public uint dmReserved1;
        public uint dmReserved2;
        public uint dmPanningWidth;
        public uint dmPanningHeight;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevicesW(string? lpDevice, uint iDevNum, ref DISPLAY_DEVICEW lpDisplayDevice, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettingsExW(string lpszDeviceName, int iModeNum, ref DEVMODEW lpDevMode, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettingsExW(string lpszDeviceName, ref DEVMODEW lpDevMode, IntPtr hwnd, uint dwflags, IntPtr lParam);

    [DllImport("user32.dll", EntryPoint = "ChangeDisplaySettingsExW", CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettingsExCommit(string? lpszDeviceName, IntPtr lpDevMode, IntPtr hwnd, uint dwflags, IntPtr lParam);
}
