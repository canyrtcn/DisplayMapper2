using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace DisplayMapper2.Core.Native;

public static class Win32DisplayApi
{
    // QueryDisplayConfig flags
    public const uint QDC_ALL_PATHS = 0x00000001;
    public const uint QDC_ONLY_ACTIVE_PATHS = 0x00000002;
    public const uint QDC_DATABASE_CURRENT = 0x00000004;

    // SetDisplayConfig flags
    public const uint SDC_TOPOLOGY_INTERNAL = 0x00000001;
    public const uint SDC_TOPOLOGY_CLONE = 0x00000002;
    public const uint SDC_TOPOLOGY_EXTEND = 0x00000004;
    public const uint SDC_TOPOLOGY_EXTERNAL = 0x00000008;
    public const uint SDC_TOPOLOGY_SUPPLIED = 0x00000010;
    public const uint SDC_USE_SUPPLIED_DISPLAY_CONFIG = 0x00000020;
    public const uint SDC_VALIDATE = 0x00000040;
    public const uint SDC_APPLY = 0x00000080;
    public const uint SDC_NO_OPTIMIZATION = 0x00000100;
    public const uint SDC_SAVE_TO_DATABASE = 0x00000200;
    public const uint SDC_ALLOW_CHANGES = 0x00000400;
    public const uint SDC_PATH_PERSIST_IF_REQUIRED = 0x00000800;

    public const uint DISPLAYCONFIG_PATH_ACTIVE = 0x00000001;
    public const uint DISPLAYCONFIG_PATH_MODE_IDX_INVALID = 0xFFFFFFFF;

    public const uint DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE = 1;
    public const uint DISPLAYCONFIG_MODE_INFO_TYPE_TARGET = 2;
    public const uint DISPLAYCONFIG_MODE_INFO_TYPE_DESKTOP_IMAGE = 3;

    public const uint DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME = 1;
    public const uint DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME = 2;

    public const uint DISPLAYCONFIG_ROTATION_IDENTITY = 1;
    public const uint DISPLAYCONFIG_ROTATION_ROTATE90 = 2;
    public const uint DISPLAYCONFIG_ROTATION_ROTATE180 = 3;
    public const uint DISPLAYCONFIG_ROTATION_ROTATE270 = 4;

    public const int ERROR_SUCCESS = 0;
    public const int ERROR_INSUFFICIENT_BUFFER = 122;

    // GDI Fallback constants
    public const int ENUM_CURRENT_SETTINGS = -1;
    public const uint DM_POSITION = 0x00000020;
    public const uint DM_DISPLAYORIENTATION = 0x00000080;
    public const uint DM_PELSWIDTH = 0x00080000;
    public const uint DM_PELSHEIGHT = 0x00100000;
    public const uint DM_DISPLAYFREQUENCY = 0x00400000;

    public const uint CDS_UPDATEREGISTRY = 0x00000001;
    public const uint CDS_SET_PRIMARY = 0x00000010;
    public const uint CDS_NORESET = 0x10000000;

    public const int DISP_CHANGE_SUCCESSFUL = 0;
    public const int DISP_CHANGE_RESTART = 1;

    [StructLayout(LayoutKind.Sequential)]
    public struct LUID
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINTL
    {
        public int x;
        public int y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECTL
    {
        public int left;
        public int top;
        public int right;
        public int bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DISPLAYCONFIG_RATIONAL
    {
        public uint Numerator;
        public uint Denominator;

        public int ToRoundedHz()
        {
            if (Denominator == 0) return 0;
            return (int)Math.Round((double)Numerator / Denominator);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DISPLAYCONFIG_2DREGION
    {
        public uint cx;
        public uint cy;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DISPLAYCONFIG_PATH_SOURCE_INFO
    {
        public LUID adapterId;
        public uint id;
        public uint modeInfoIdx;
        public uint statusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DISPLAYCONFIG_PATH_TARGET_INFO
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
    public struct DISPLAYCONFIG_PATH_INFO
    {
        public DISPLAYCONFIG_PATH_SOURCE_INFO sourceInfo;
        public DISPLAYCONFIG_PATH_TARGET_INFO targetInfo;
        public uint flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DISPLAYCONFIG_VIDEO_SIGNAL_INFO
    {
        public ulong pixelRate;
        public DISPLAYCONFIG_RATIONAL hSyncFreq;
        public DISPLAYCONFIG_RATIONAL vSyncFreq;
        public DISPLAYCONFIG_2DREGION activeSize;
        public DISPLAYCONFIG_2DREGION totalSize;
        public uint videoStandard;
        public uint scanLineOrdering;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DISPLAYCONFIG_TARGET_MODE
    {
        public DISPLAYCONFIG_VIDEO_SIGNAL_INFO targetVideoSignalInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DISPLAYCONFIG_SOURCE_MODE
    {
        public uint width;
        public uint height;
        public uint pixelFormat;
        public POINTL position;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DISPLAYCONFIG_DESKTOP_IMAGE_INFO
    {
        public POINTL PathSourceSize;
        public RECTL DesktopImageRegion;
        public RECTL DesktopImageClip;
    }

    [StructLayout(LayoutKind.Explicit, Size = 64)]
    public struct DISPLAYCONFIG_MODE_INFO
    {
        [FieldOffset(0)] public uint infoType;
        [FieldOffset(4)] public uint id;
        [FieldOffset(8)] public LUID adapterId;

        [FieldOffset(16)] public DISPLAYCONFIG_TARGET_MODE targetMode;
        [FieldOffset(16)] public DISPLAYCONFIG_SOURCE_MODE sourceMode;
        [FieldOffset(16)] public DISPLAYCONFIG_DESKTOP_IMAGE_INFO desktopImageInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DISPLAYCONFIG_DEVICE_INFO_HEADER
    {
        public uint type;
        public uint size;
        public LUID adapterId;
        public uint id;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public unsafe struct DISPLAYCONFIG_SOURCE_DEVICE_NAME
    {
        public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
        public fixed char viewGdiDeviceName[32];

        public string GetViewGdiDeviceName()
        {
            fixed (char* ptr = viewGdiDeviceName)
            {
                return new string(ptr);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public unsafe struct DISPLAYCONFIG_TARGET_DEVICE_NAME
    {
        public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
        public uint flags;
        public uint outputTechnology;
        public ushort edidManufactureId;
        public ushort edidProductCodeId;
        public uint connectorInstance;
        public fixed char monitorFriendlyDeviceName[64];
        public fixed char monitorDevicePath[128];

        public bool EdidIdsValid => (flags & 0x4) != 0;

        public string GetFriendlyName()
        {
            fixed (char* ptr = monitorFriendlyDeviceName)
            {
                return new string(ptr).Trim();
            }
        }

        public string GetMonitorDevicePath()
        {
            fixed (char* ptr = monitorDevicePath)
            {
                return new string(ptr).Trim();
            }
        }
    }

    // DEVMODEW for mode enumeration and GDI fallback
    [StructLayout(LayoutKind.Explicit, CharSet = CharSet.Unicode, Size = 220)]
    public unsafe struct DEVMODEW
    {
        [FieldOffset(0)] public fixed char dmDeviceName[32];
        [FieldOffset(64)] public ushort dmSpecVersion;
        [FieldOffset(66)] public ushort dmDriverVersion;
        [FieldOffset(68)] public ushort dmSize;
        [FieldOffset(70)] public ushort dmDriverExtra;
        [FieldOffset(72)] public uint dmFields;
        [FieldOffset(76)] public POINTL dmPosition;
        [FieldOffset(84)] public uint dmDisplayOrientation;
        [FieldOffset(88)] public uint dmDisplayFixedOutput;
        [FieldOffset(92)] public short dmColor;
        [FieldOffset(94)] public short dmDuplex;
        [FieldOffset(96)] public short dmYResolution;
        [FieldOffset(98)] public short dmTTOption;
        [FieldOffset(100)] public short dmCollate;
        [FieldOffset(102)] public fixed char dmFormName[32];
        [FieldOffset(166)] public ushort dmLogPixels;
        [FieldOffset(168)] public uint dmBitsPerPel;
        [FieldOffset(172)] public uint dmPelsWidth;
        [FieldOffset(176)] public uint dmPelsHeight;
        [FieldOffset(180)] public uint dmDisplayFlags;
        [FieldOffset(184)] public uint dmDisplayFrequency;
    }

    [DllImport("user32.dll")]
    public static extern int GetDisplayConfigBufferSizes(
        uint flags,
        out uint numPathArrayElements,
        out uint numModeInfoArrayElements);

    [DllImport("user32.dll")]
    public static extern int QueryDisplayConfig(
        uint flags,
        ref uint numPathArrayElements,
        [Out] DISPLAYCONFIG_PATH_INFO[] pathArray,
        ref uint numModeInfoArrayElements,
        [Out] DISPLAYCONFIG_MODE_INFO[] modeInfoArray,
        IntPtr currentTopologyId);

    [DllImport("user32.dll")]
    public static extern int SetDisplayConfig(
        uint numPathArrayElements,
        [In] DISPLAYCONFIG_PATH_INFO[]? pathArray,
        uint numModeInfoArrayElements,
        [In] DISPLAYCONFIG_MODE_INFO[]? modeInfoArray,
        uint flags);

    [DllImport("user32.dll")]
    public static extern int DisplayConfigGetDeviceInfo(
        ref DISPLAYCONFIG_SOURCE_DEVICE_NAME requestPacket);

    [DllImport("user32.dll")]
    public static extern int DisplayConfigGetDeviceInfo(
        ref DISPLAYCONFIG_TARGET_DEVICE_NAME requestPacket);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool EnumDisplaySettingsExW(
        string? lpszDeviceName,
        int iModeNum,
        ref DEVMODEW lpDevMode,
        uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int ChangeDisplaySettingsExW(
        string? lpszDeviceName,
        IntPtr lpDevMode,
        IntPtr hwnd,
        uint dwFlags,
        IntPtr lParam);

    /// <summary>
    /// Decodes a 16-bit big-endian/encoded EDID manufacturer ID into its 3-letter PNP code (e.g. DEL, AUS).
    /// </summary>
    public static string DecodeEdidManufacturer(ushort rawId)
    {
        if (rawId == 0) return string.Empty;
        // Windows DISPLAYCONFIG returns edidManufactureId in raw EDID byte order (little-endian ushort of big-endian bytes)
        ushort swapped = (ushort)(((rawId & 0xFF) << 8) | ((rawId >> 8) & 0xFF));
        char c1 = (char)(((swapped >> 10) & 0x1F) + 'A' - 1);
        char c2 = (char)(((swapped >> 5) & 0x1F) + 'A' - 1);
        char c3 = (char)((swapped & 0x1F) + 'A' - 1);
        if (c1 is >= 'A' and <= 'Z' && c2 is >= 'A' and <= 'Z' && c3 is >= 'A' and <= 'Z')
            return new string([c1, c2, c3]);
        return $"{rawId:X4}";
    }

    /// <summary>
    /// Extracts PnP instance path (e.g., DISPLAY\DEL40E8\5&amp;1234abcd&amp;0&amp;UID1001) from CCD monitorDevicePath.
    /// </summary>
    public static string ExtractInstanceIdFromDevicePath(string devicePath)
    {
        if (string.IsNullOrWhiteSpace(devicePath))
            return string.Empty;

        // Example: \\?\DISPLAY#DEL40E8#5&1234abcd&0&UID1001#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}
        string trimmed = devicePath;
        if (trimmed.StartsWith(@"\\?\", StringComparison.Ordinal))
            trimmed = trimmed[4..];

        int guidIdx = trimmed.IndexOf("#{", StringComparison.Ordinal);
        if (guidIdx > 0)
            trimmed = trimmed[..guidIdx];

        return trimmed.Replace('#', '\\').ToUpperInvariant();
    }

    /// <summary>
    /// Reads monitor serial number and EDID model name directly from HKLM registry (zero WMI/COM, &lt;0.1 ms).
    /// </summary>
    public static (string SerialNumber, string EdidName) ReadEdidFromRegistry(string instanceId)
    {
        if (string.IsNullOrWhiteSpace(instanceId))
            return (string.Empty, string.Empty);

        try
        {
            string regPath = $@"SYSTEM\CurrentControlSet\Enum\{instanceId}\Device Parameters";
            using var key = Registry.LocalMachine.OpenSubKey(regPath, writable: false);
            if (key?.GetValue("EDID") is not byte[] edid || edid.Length < 128)
                return (string.Empty, string.Empty);

            string serial = string.Empty;
            string name = string.Empty;

            // Four 18-byte descriptor blocks starting at offset 54
            for (int offset = 54; offset <= 108; offset += 18)
            {
                if (edid[offset] == 0x00 && edid[offset + 1] == 0x00 && edid[offset + 2] == 0x00)
                {
                    byte tag = edid[offset + 3];
                    if (tag == 0xFF) // Serial Number ASCII string
                    {
                        serial = ParseEdidDescriptorText(edid, offset + 5, 13);
                    }
                    else if (tag == 0xFC) // Monitor Name ASCII string
                    {
                        name = ParseEdidDescriptorText(edid, offset + 5, 13);
                    }
                }
            }

            // Fallback to 32-bit binary serial at bytes 12..15 if ASCII serial absent
            if (string.IsNullOrEmpty(serial))
            {
                uint binSerial = BitConverter.ToUInt32(edid, 12);
                if (binSerial != 0)
                    serial = binSerial.ToString("X8");
            }

            return (serial, name);
        }
        catch
        {
            return (string.Empty, string.Empty);
        }
    }

    private static string ParseEdidDescriptorText(byte[] edid, int start, int length)
    {
        var sb = new StringBuilder(length);
        for (int i = 0; i < length && start + i < edid.Length; i++)
        {
            byte b = edid[start + i];
            if (b == 0x0A || b == 0x00)
                break;
            if (b >= 0x20 && b <= 0x7E)
                sb.Append((char)b);
        }
        return sb.ToString().Trim();
    }
}
