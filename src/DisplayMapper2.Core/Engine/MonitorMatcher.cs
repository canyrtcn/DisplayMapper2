using DisplayMapper2.Core.Models;

namespace DisplayMapper2.Core.Engine;

public static class MonitorMatcher
{
    /// <summary>
    /// Matches a live MonitorInfo against a list of saved ProfileMonitorEntry items using a strict
    /// tiered identity strategy:
    /// 1) Stable HardwareKey (EDID Manufacturer:Product:Serial or PnP InstanceId)
    /// 2) Exact CCD MonitorDevicePath
    /// 3) SerialNumber (if unique)
    /// 4) GDI DeviceName fallback (only if no hardware keys exist, e.g. legacy v1 profile)
    /// </summary>
    public static Dictionary<MonitorInfo, ProfileMonitorEntry> MatchMonitors(
        IReadOnlyList<MonitorInfo> currentMonitors,
        IReadOnlyList<ProfileMonitorEntry> savedEntries)
    {
        var result = new Dictionary<MonitorInfo, ProfileMonitorEntry>();
        var usedSaved = new HashSet<ProfileMonitorEntry>();
        var unmatchedCurrent = new List<MonitorInfo>(currentMonitors);

        // Pass 1: HardwareKey exact match
        MatchPass(unmatchedCurrent, savedEntries, usedSaved, result, (cur, sav) =>
            !string.IsNullOrWhiteSpace(cur.HardwareKey) &&
            !string.IsNullOrWhiteSpace(sav.HardwareKey) &&
            string.Equals(cur.HardwareKey, sav.HardwareKey, StringComparison.OrdinalIgnoreCase));

        // Pass 2: MonitorDevicePath exact match
        MatchPass(unmatchedCurrent, savedEntries, usedSaved, result, (cur, sav) =>
            !string.IsNullOrWhiteSpace(cur.MonitorDevicePath) &&
            !string.IsNullOrWhiteSpace(sav.MonitorDevicePath) &&
            string.Equals(cur.MonitorDevicePath, sav.MonitorDevicePath, StringComparison.OrdinalIgnoreCase));

        // Pass 3: SerialNumber exact match
        MatchPass(unmatchedCurrent, savedEntries, usedSaved, result, (cur, sav) =>
            !string.IsNullOrWhiteSpace(cur.SerialNumber) &&
            !string.IsNullOrWhiteSpace(sav.SerialNumber) &&
            string.Equals(cur.SerialNumber, sav.SerialNumber, StringComparison.OrdinalIgnoreCase));

        // Pass 4: GDI DeviceName fallback (for legacy profiles or monitors without EDID)
        MatchPass(unmatchedCurrent, savedEntries, usedSaved, result, (cur, sav) =>
            string.IsNullOrWhiteSpace(sav.HardwareKey) &&
            !string.IsNullOrWhiteSpace(cur.GdiDeviceName) &&
            !string.IsNullOrWhiteSpace(sav.GdiDeviceName) &&
            string.Equals(cur.GdiDeviceName, sav.GdiDeviceName, StringComparison.OrdinalIgnoreCase));

        return result;
    }

    private static void MatchPass(
        List<MonitorInfo> unmatchedCurrent,
        IReadOnlyList<ProfileMonitorEntry> savedEntries,
        HashSet<ProfileMonitorEntry> usedSaved,
        Dictionary<MonitorInfo, ProfileMonitorEntry> result,
        Func<MonitorInfo, ProfileMonitorEntry, bool> predicate)
    {
        for (int i = unmatchedCurrent.Count - 1; i >= 0; i--)
        {
            var cur = unmatchedCurrent[i];
            var match = savedEntries.FirstOrDefault(s => !usedSaved.Contains(s) && predicate(cur, s));
            if (match != null)
            {
                result[cur] = match;
                usedSaved.Add(match);
                unmatchedCurrent.RemoveAt(i);
            }
        }
    }

    /// <summary>
    /// Returns true if the connected monitors represent the exact same hardware set as the profile.
    /// </summary>
    public static bool IsExactHardwareSetMatch(
        IReadOnlyList<MonitorInfo> currentMonitors,
        DisplayProfile profile)
    {
        if (currentMonitors.Count == 0 || currentMonitors.Count != profile.Monitors.Count)
            return false;

        var matched = MatchMonitors(currentMonitors, profile.Monitors);
        return matched.Count == profile.Monitors.Count;
    }

    /// <summary>
    /// Picks the best profile for the currently connected monitors.
    /// Prefers the active profile if its hardware set matches, otherwise any AutoMatch profile
    /// whose hardware set matches 100%.
    /// </summary>
    public static DisplayProfile? FindMatchingProfile(
        IReadOnlyList<MonitorInfo> currentMonitors,
        IReadOnlyList<DisplayProfile> allProfiles,
        string? activeProfileId,
        bool allowAutoMatch)
    {
        if (currentMonitors.Count == 0 || allProfiles.Count == 0)
            return null;

        var active = allProfiles.FirstOrDefault(p =>
            string.Equals(p.Id, activeProfileId, StringComparison.OrdinalIgnoreCase));

        if (active != null && IsExactHardwareSetMatch(currentMonitors, active))
            return active;

        if (!allowAutoMatch)
            return null;

        return allProfiles
            .Where(p => p.AutoMatch)
            .OrderByDescending(p => p.UpdatedAtUtc)
            .FirstOrDefault(p => IsExactHardwareSetMatch(currentMonitors, p));
    }

    /// <summary>
    /// Produces an updated monitor list with coordinates, primary, and optionally resolution/refresh/orientation
    /// applied from the matched profile.
    /// </summary>
    public static List<MonitorInfo> ApplyProfileToMonitors(
        IReadOnlyList<MonitorInfo> currentMonitors,
        DisplayProfile profile,
        bool applyResolutionAndRefresh = true)
    {
        var matches = MatchMonitors(currentMonitors, profile.Monitors);
        var updated = new List<MonitorInfo>(currentMonitors.Count);

        foreach (var cur in currentMonitors)
        {
            var copy = cur.Clone();
            if (matches.TryGetValue(cur, out var saved))
            {
                copy.X = saved.X;
                copy.Y = saved.Y;
                copy.IsPrimary = saved.IsPrimary;

                if (applyResolutionAndRefresh)
                {
                    if (saved.Width > 0 && saved.Height > 0)
                    {
                        copy.Width = saved.Width;
                        copy.Height = saved.Height;
                    }
                    if (saved.RefreshRateHz > 0)
                    {
                        copy.RefreshRateHz = saved.RefreshRateHz;
                    }
                    copy.Orientation = saved.Orientation;
                }
            }
            updated.Add(copy);
        }

        return LayoutValidator.EnsureValidAdjacency(updated);
    }

    /// <summary>
    /// Checks whether the live monitor arrangement already matches the given profile.
    /// </summary>
    public static bool DoesCurrentMatchProfile(
        IReadOnlyList<MonitorInfo> currentMonitors,
        DisplayProfile profile,
        bool checkResolutionAndRefresh = true)
    {
        if (!IsExactHardwareSetMatch(currentMonitors, profile))
            return false;

        var desired = ApplyProfileToMonitors(currentMonitors, profile, checkResolutionAndRefresh);
        var matches = MatchMonitors(currentMonitors, desired.Select(ToProfileEntry).ToList());

        if (matches.Count != currentMonitors.Count)
            return false;

        foreach (var (cur, target) in matches)
        {
            if (cur.X != target.X || cur.Y != target.Y || cur.IsPrimary != target.IsPrimary)
                return false;

            if (checkResolutionAndRefresh)
            {
                if (target.Width > 0 && cur.Width != target.Width) return false;
                if (target.Height > 0 && cur.Height != target.Height) return false;
                if (cur.Orientation != target.Orientation) return false;
                // Allow ±1 Hz tolerance (e.g. 59.94 vs 60 Hz, 164.95 vs 165 Hz)
                if (target.RefreshRateHz > 0 && Math.Abs(cur.RefreshRateHz - target.RefreshRateHz) > 1)
                    return false;
            }
        }

        return true;
    }

    public static ProfileMonitorEntry ToProfileEntry(MonitorInfo m) => new()
    {
        HardwareKey = m.HardwareKey,
        MonitorDevicePath = m.MonitorDevicePath,
        GdiDeviceName = m.GdiDeviceName,
        FriendlyName = m.FriendlyName,
        SerialNumber = m.SerialNumber,
        X = m.X,
        Y = m.Y,
        Width = m.Width,
        Height = m.Height,
        RefreshRateHz = m.RefreshRateHz,
        Orientation = m.Orientation,
        IsPrimary = m.IsPrimary
    };
}
