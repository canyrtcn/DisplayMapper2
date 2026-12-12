using System.Runtime.InteropServices;
using DisplayMapper2.Core.Models;
using DisplayMapper2.Core.Native;
using static DisplayMapper2.Core.Native.Win32DisplayApi;

namespace DisplayMapper2.Core.Engine;

public static class DisplayDiscovery
{
    public sealed record CcdSnapshot(
        DISPLAYCONFIG_PATH_INFO[] Paths,
        DISPLAYCONFIG_MODE_INFO[] Modes,
        List<MonitorInfo> Monitors);

    /// <summary>
    /// Queries active Windows monitors via native CCD API + direct EDID registry lookup (&lt; 1 ms, zero WMI).
    /// </summary>
    public static CcdSnapshot QueryActiveDisplays()
    {
        DISPLAYCONFIG_PATH_INFO[] paths;
        DISPLAYCONFIG_MODE_INFO[] modes;
        uint pathCount;
        uint modeCount;

        // Loop handles rare race where display count changes between GetBufferSizes and QueryDisplayConfig
        int attempts = 0;
        while (true)
        {
            int sizeStatus = GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out pathCount, out modeCount);
            if (sizeStatus != ERROR_SUCCESS)
                throw new InvalidOperationException($"GetDisplayConfigBufferSizes failed with Win32 error {sizeStatus}.");

            paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
            modes = new DISPLAYCONFIG_MODE_INFO[modeCount];

            int queryStatus = QueryDisplayConfig(
                QDC_ONLY_ACTIVE_PATHS,
                ref pathCount,
                paths,
                ref modeCount,
                modes,
                IntPtr.Zero);

            if (queryStatus == ERROR_SUCCESS)
                break;

            if (queryStatus == ERROR_INSUFFICIENT_BUFFER && ++attempts < 5)
                continue;

            throw new InvalidOperationException($"QueryDisplayConfig failed with Win32 error {queryStatus}.");
        }

        if (paths.Length != pathCount)
            Array.Resize(ref paths, (int)pathCount);
        if (modes.Length != modeCount)
            Array.Resize(ref modes, (int)modeCount);

        var monitors = new List<MonitorInfo>();
        var seenSources = new HashSet<(uint, int, uint)>();

        for (int i = 0; i < paths.Length; i++)
        {
            ref readonly var path = ref paths[i];
            if ((path.flags & DISPLAYCONFIG_PATH_ACTIVE) == 0)
                continue;

            uint srcModeIdx = path.sourceInfo.modeInfoIdx;
            if (srcModeIdx == DISPLAYCONFIG_PATH_MODE_IDX_INVALID || srcModeIdx >= modes.Length)
                continue;

            ref readonly var srcModeInfo = ref modes[srcModeIdx];
            if (srcModeInfo.infoType != DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE)
                continue;

            // Avoid duplicates for cloned sources if any, keep primary active target
            var sourceKey = (path.sourceInfo.adapterId.LowPart, path.sourceInfo.adapterId.HighPart, path.sourceInfo.id);
            if (!seenSources.Add(sourceKey))
                continue;

            string gdiName = QuerySourceGdiName(path.sourceInfo.adapterId, path.sourceInfo.id);
            var targetDetails = QueryTargetDetails(path.targetInfo.adapterId, path.targetInfo.id);

            string instanceId = ExtractInstanceIdFromDevicePath(targetDetails.MonitorDevicePath);
            var (serial, edidName) = ReadEdidFromRegistry(instanceId);

            string friendly = !string.IsNullOrWhiteSpace(targetDetails.FriendlyName)
                ? targetDetails.FriendlyName
                : (!string.IsNullOrWhiteSpace(edidName) ? edidName : gdiName.Replace(@"\\.\", ""));

            string mfg = targetDetails.EdidIdsValid ? DecodeEdidManufacturer(targetDetails.EdidManufactureId) : string.Empty;
            string prod = targetDetails.EdidIdsValid ? targetDetails.EdidProductCodeId.ToString("X4") : string.Empty;

            string hwKey = BuildHardwareKey(mfg, prod, serial, instanceId, gdiName);

            var srcMode = srcModeInfo.sourceMode;
            int hz = path.targetInfo.refreshRate.ToRoundedHz();

            monitors.Add(new MonitorInfo
            {
                GdiDeviceName = gdiName,
                FriendlyName = friendly,
                ManufacturerCode = mfg,
                ProductCode = prod,
                SerialNumber = serial,
                MonitorDevicePath = targetDetails.MonitorDevicePath,
                InstanceId = instanceId,
                HardwareKey = hwKey,
                X = srcMode.position.x,
                Y = srcMode.position.y,
                Width = (int)srcMode.width,
                Height = (int)srcMode.height,
                RefreshRateHz = hz,
                RefreshRateNumerator = path.targetInfo.refreshRate.Numerator,
                RefreshRateDenominator = path.targetInfo.refreshRate.Denominator,
                Orientation = FromCcdRotation(path.targetInfo.rotation),
                IsPrimary = srcMode.position.x == 0 && srcMode.position.y == 0,
                AdapterLuidLow = path.targetInfo.adapterId.LowPart,
                AdapterLuidHigh = path.targetInfo.adapterId.HighPart,
                TargetId = path.targetInfo.id,
                SourceId = path.sourceInfo.id
            });
        }

        // Stable visual ordering: Primary first, then left-to-right, top-to-bottom
        monitors.Sort((a, b) =>
        {
            if (a.IsPrimary != b.IsPrimary) return a.IsPrimary ? -1 : 1;
            int cmpX = a.X.CompareTo(b.X);
            return cmpX != 0 ? cmpX : a.Y.CompareTo(b.Y);
        });

        for (int i = 0; i < monitors.Count; i++)
            monitors[i].DisplayIndex = i + 1;

        return new CcdSnapshot(paths, modes, monitors);
    }

    public static List<MonitorInfo> GetActiveMonitors() => QueryActiveDisplays().Monitors;

    /// <summary>
    /// Enumerates all supported (Width, Height, RefreshRateHz) modes for a given GDI device name.
    /// </summary>
    public static List<DisplayModeOption> GetSupportedModes(string gdiDeviceName)
    {
        var seen = new HashSet<(int W, int H, int Hz)>();
        var list = new List<DisplayModeOption>();

        if (string.IsNullOrWhiteSpace(gdiDeviceName))
            return list;

        int modeNum = 0;
        while (true)
        {
            var dm = new DEVMODEW { dmSize = (ushort)Marshal.SizeOf<DEVMODEW>() };
            if (!EnumDisplaySettingsExW(gdiDeviceName, modeNum++, ref dm, 0))
                break;

            if (dm.dmBitsPerPel < 32)
                continue;

            int w = (int)dm.dmPelsWidth;
            int h = (int)dm.dmPelsHeight;
            int hz = (int)dm.dmDisplayFrequency;

            if (w >= 800 && h >= 600 && hz > 0 && seen.Add((w, h, hz)))
            {
                list.Add(new DisplayModeOption(w, h, hz));
            }
        }

        list.Sort((a, b) =>
        {
            int area = (b.Width * b.Height).CompareTo(a.Width * a.Height);
            if (area != 0) return area;
            int w = b.Width.CompareTo(a.Width);
            if (w != 0) return w;
            return b.RefreshRateHz.CompareTo(a.RefreshRateHz);
        });

        return list;
    }

    public static string BuildHardwareKey(
        string manufacturerCode,
        string productCode,
        string serialNumber,
        string instanceId,
        string gdiDeviceName)
    {
        if (!string.IsNullOrWhiteSpace(manufacturerCode) &&
            !string.IsNullOrWhiteSpace(productCode) &&
            !string.IsNullOrWhiteSpace(serialNumber))
        {
            return $"EDID:{manufacturerCode.ToUpperInvariant()}:{productCode.ToUpperInvariant()}:{serialNumber.ToUpperInvariant()}";
        }

        if (!string.IsNullOrWhiteSpace(instanceId))
            return $"PNP:{instanceId.ToUpperInvariant()}";

        return $"GDI:{gdiDeviceName.ToUpperInvariant()}";
    }

    public static MonitorOrientation FromCcdRotation(uint rotation) => rotation switch
    {
        DISPLAYCONFIG_ROTATION_ROTATE90 => MonitorOrientation.Portrait,
        DISPLAYCONFIG_ROTATION_ROTATE180 => MonitorOrientation.LandscapeFlipped,
        DISPLAYCONFIG_ROTATION_ROTATE270 => MonitorOrientation.PortraitFlipped,
        _ => MonitorOrientation.Landscape
    };

    public static uint ToCcdRotation(MonitorOrientation orientation) => orientation switch
    {
        MonitorOrientation.Portrait => DISPLAYCONFIG_ROTATION_ROTATE90,
        MonitorOrientation.LandscapeFlipped => DISPLAYCONFIG_ROTATION_ROTATE180,
        MonitorOrientation.PortraitFlipped => DISPLAYCONFIG_ROTATION_ROTATE270,
        _ => DISPLAYCONFIG_ROTATION_IDENTITY
    };

    private static string QuerySourceGdiName(LUID adapterId, uint sourceId)
    {
        var req = new DISPLAYCONFIG_SOURCE_DEVICE_NAME
        {
            header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
            {
                type = DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME,
                size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DEVICE_NAME>(),
                adapterId = adapterId,
                id = sourceId
            }
        };

        int status = DisplayConfigGetDeviceInfo(ref req);
        return status == ERROR_SUCCESS ? req.GetViewGdiDeviceName() : string.Empty;
    }

    private sealed record TargetDetails(
        string FriendlyName,
        string MonitorDevicePath,
        ushort EdidManufactureId,
        ushort EdidProductCodeId,
        bool EdidIdsValid);

    private static TargetDetails QueryTargetDetails(LUID adapterId, uint targetId)
    {
        var req = new DISPLAYCONFIG_TARGET_DEVICE_NAME
        {
            header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
            {
                type = DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME,
                size = (uint)Marshal.SizeOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>(),
                adapterId = adapterId,
                id = targetId
            }
        };

        int status = DisplayConfigGetDeviceInfo(ref req);
        if (status != ERROR_SUCCESS)
            return new TargetDetails(string.Empty, string.Empty, 0, 0, false);

        return new TargetDetails(
            req.GetFriendlyName(),
            req.GetMonitorDevicePath(),
            req.edidManufactureId,
            req.edidProductCodeId,
            req.EdidIdsValid);
    }
}
