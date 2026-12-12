using System.Diagnostics;
using System.Runtime.InteropServices;
using DisplayMapper2.Core.Models;
using static DisplayMapper2.Core.Native.Win32DisplayApi;

namespace DisplayMapper2.Core.Engine;

public static class DisplayApplyEngine
{
    /// <summary>
    /// Applies the desired display layout atomically using Windows CCD SetDisplayConfig,
    /// with automatic validation and GDI ChangeDisplaySettingsExW fallback if needed.
    /// </summary>
    public static ApplyResult ApplyLayout(
        IReadOnlyList<MonitorInfo> desiredMonitors,
        bool applyResolutionAndRefresh = true)
    {
        var sw = Stopwatch.StartNew();

        var prepared = LayoutValidator.EnsureValidAdjacency(desiredMonitors);

        // Try atomic CCD SetDisplayConfig first
        var ccdResult = TryApplyWithCcd(prepared, applyResolutionAndRefresh, sw);
        if (ccdResult.Success)
            return ccdResult;

        // Fallback to GDI ChangeDisplaySettingsExW
        var gdiResult = TryApplyWithGdiFallback(prepared, applyResolutionAndRefresh, sw);
        if (gdiResult.Success)
            return gdiResult;

        return new ApplyResult(
            Success: false,
            EngineUsed: "CCD+GDI",
            Message: $"CCD failed ({ccdResult.Message}); GDI fallback failed ({gdiResult.Message})",
            ElapsedMilliseconds: sw.ElapsedMilliseconds);
    }

    private static ApplyResult TryApplyWithCcd(
        IReadOnlyList<MonitorInfo> prepared,
        bool applyResolutionAndRefresh,
        Stopwatch sw)
    {
        try
        {
            var snapshot = DisplayDiscovery.QueryActiveDisplays();
            var paths = snapshot.Paths;
            var modes = snapshot.Modes;

            // Map desired monitors to live monitors via tiered matching
            var matchMap = MonitorMatcher.MatchMonitors(
                snapshot.Monitors,
                prepared.Select(MonitorMatcher.ToProfileEntry).ToList());

            if (matchMap.Count == 0)
                return new ApplyResult(false, "CCD", "No active CCD monitors matched desired layout.", sw.ElapsedMilliseconds);

            bool anyModeDetailChanged = false;

            for (int i = 0; i < paths.Length; i++)
            {
                ref var path = ref paths[i];
                if ((path.flags & DISPLAYCONFIG_PATH_ACTIVE) == 0)
                    continue;

                uint luidLow = path.targetInfo.adapterId.LowPart;
                int luidHigh = path.targetInfo.adapterId.HighPart;
                uint targetId = path.targetInfo.id;

                var liveMon = snapshot.Monitors.FirstOrDefault(m =>
                    m.AdapterLuidLow == luidLow &&
                    m.AdapterLuidHigh == luidHigh &&
                    m.TargetId == targetId);

                if (liveMon == null || !matchMap.TryGetValue(liveMon, out var target))
                    continue;

                uint srcIdx = path.sourceInfo.modeInfoIdx;
                if (srcIdx == DISPLAYCONFIG_PATH_MODE_IDX_INVALID || srcIdx >= modes.Length)
                    continue;

                ref var srcMode = ref modes[srcIdx].sourceMode;

                // Primary monitor is at (0,0) — CCD automatically promotes the (0,0) source to Primary!
                srcMode.position.x = target.X;
                srcMode.position.y = target.Y;

                if (applyResolutionAndRefresh)
                {
                    uint desiredRot = DisplayDiscovery.ToCcdRotation(target.Orientation);
                    bool rotChanged = path.targetInfo.rotation != desiredRot;
                    bool resChanged = target.Width > 0 && target.Height > 0 &&
                                      ((int)srcMode.width != target.Width || (int)srcMode.height != target.Height);
                    bool hzChanged = target.RefreshRateHz > 0 &&
                                     Math.Abs(path.targetInfo.refreshRate.ToRoundedHz() - target.RefreshRateHz) > 1;

                    if (rotChanged)
                    {
                        path.targetInfo.rotation = desiredRot;
                        anyModeDetailChanged = true;
                    }

                    if (resChanged)
                    {
                        srcMode.width = (uint)target.Width;
                        srcMode.height = (uint)target.Height;
                        anyModeDetailChanged = true;
                    }

                    if (hzChanged)
                    {
                        path.targetInfo.refreshRate = new DISPLAYCONFIG_RATIONAL
                        {
                            Numerator = (uint)target.RefreshRateHz,
                            Denominator = 1
                        };
                        anyModeDetailChanged = true;
                    }

                    // When changing resolution or refresh rate, clear target mode index so driver selects
                    // the exact valid timing signal for the new mode.
                    if (resChanged || hzChanged)
                    {
                        path.targetInfo.modeInfoIdx = DISPLAYCONFIG_PATH_MODE_IDX_INVALID;
                    }
                }
            }

            uint flags = SDC_APPLY | SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC_SAVE_TO_DATABASE;
            if (anyModeDetailChanged)
                flags |= SDC_ALLOW_CHANGES;

            int status = SetDisplayConfig(
                (uint)paths.Length,
                paths,
                (uint)modes.Length,
                modes,
                flags);

            // If strict flags failed, retry with SDC_ALLOW_CHANGES
            if (status != ERROR_SUCCESS && (flags & SDC_ALLOW_CHANGES) == 0)
            {
                status = SetDisplayConfig(
                    (uint)paths.Length,
                    paths,
                    (uint)modes.Length,
                    modes,
                    flags | SDC_ALLOW_CHANGES);
            }

            if (status == ERROR_SUCCESS)
            {
                return new ApplyResult(true, "CCD", "Applied atomically via SetDisplayConfig.", sw.ElapsedMilliseconds);
            }

            return new ApplyResult(false, "CCD", $"SetDisplayConfig returned Win32 error {status}.", sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            return new ApplyResult(false, "CCD", ex.Message, sw.ElapsedMilliseconds);
        }
    }

    private static ApplyResult TryApplyWithGdiFallback(
        IReadOnlyList<MonitorInfo> prepared,
        bool applyResolutionAndRefresh,
        Stopwatch sw)
    {
        try
        {
            var primary = prepared.First(m => m.IsPrimary);
            var secondaries = prepared.Where(m => !m.IsPrimary).ToList();

            var errors = new List<string>();

            // Stage all changes with CDS_NORESET, then commit atomically
            int r = StageGdiMonitor(primary, isPrimary: true, applyResolutionAndRefresh);
            if (!IsGdiOk(r))
                errors.Add($"primary {primary.GdiDeviceName}: code {r}");

            foreach (var sec in secondaries)
            {
                r = StageGdiMonitor(sec, isPrimary: false, applyResolutionAndRefresh);
                if (!IsGdiOk(r))
                    errors.Add($"secondary {sec.GdiDeviceName}: code {r}");
            }

            if (errors.Count == 0)
            {
                int commit = ChangeDisplaySettingsExW(null, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero);
                if (IsGdiOk(commit))
                    return new ApplyResult(true, "GDI", "Applied via ChangeDisplaySettingsExW fallback.", sw.ElapsedMilliseconds);

                errors.Add($"commit: code {commit}");
            }

            return new ApplyResult(false, "GDI", string.Join("; ", errors), sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            return new ApplyResult(false, "GDI", ex.Message, sw.ElapsedMilliseconds);
        }
    }

    private static int StageGdiMonitor(MonitorInfo m, bool isPrimary, bool applyResolutionAndRefresh)
    {
        var dm = new DEVMODEW { dmSize = (ushort)Marshal.SizeOf<DEVMODEW>() };
        if (!EnumDisplaySettingsExW(m.GdiDeviceName, ENUM_CURRENT_SETTINGS, ref dm, 0))
            return -1;

        dm.dmPosition.x = m.X;
        dm.dmPosition.y = m.Y;
        dm.dmFields = DM_POSITION;

        if (applyResolutionAndRefresh)
        {
            if (m.Width > 0 && m.Height > 0)
            {
                dm.dmPelsWidth = (uint)m.Width;
                dm.dmPelsHeight = (uint)m.Height;
                dm.dmFields |= DM_PELSWIDTH | DM_PELSHEIGHT;
            }
            if (m.RefreshRateHz > 0)
            {
                dm.dmDisplayFrequency = (uint)m.RefreshRateHz;
                dm.dmFields |= DM_DISPLAYFREQUENCY;
            }
            dm.dmDisplayOrientation = m.Orientation switch
            {
                MonitorOrientation.Portrait => 1,
                MonitorOrientation.LandscapeFlipped => 2,
                MonitorOrientation.PortraitFlipped => 3,
                _ => 0
            };
            dm.dmFields |= DM_DISPLAYORIENTATION;
        }

        uint flags = CDS_UPDATEREGISTRY | CDS_NORESET;
        if (isPrimary)
            flags |= CDS_SET_PRIMARY;

        IntPtr ptr = Marshal.AllocHGlobal(Marshal.SizeOf<DEVMODEW>());
        try
        {
            Marshal.StructureToPtr(dm, ptr, false);
            return ChangeDisplaySettingsExW(m.GdiDeviceName, ptr, IntPtr.Zero, flags, IntPtr.Zero);
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    private static bool IsGdiOk(int code) => code is DISP_CHANGE_SUCCESSFUL or DISP_CHANGE_RESTART;
}
