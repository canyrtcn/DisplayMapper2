using System.Text;
using System.Text.Json;
using DisplayMapper2.Core.Engine;
using DisplayMapper2.Core.Models;

namespace DisplayMapper2.Core.Storage;

public sealed class ProfileStore
{
    private readonly string _profilesDir;
    private readonly string _settingsPath;

    public ProfileStore()
        : this(AppPaths.ProfilesDir, AppPaths.SettingsPath)
    {
    }

    public ProfileStore(string profilesDir, string settingsPath)
    {
        _profilesDir = profilesDir;
        _settingsPath = settingsPath;
    }

    public string ProfilesDir => _profilesDir;
    public string SettingsPath => _settingsPath;

    public AppSettings LoadSettings()
    {
        try
        {
            if (!File.Exists(_settingsPath))
                return new AppSettings();

            string json = File.ReadAllText(_settingsPath, Encoding.UTF8);
            return JsonSerializer.Deserialize(json, DisplayMapperJsonContext.Default.AppSettings)
                   ?? new AppSettings();
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void SaveSettings(AppSettings settings)
    {
        EnsureDir(Path.GetDirectoryName(_settingsPath));
        string json = JsonSerializer.Serialize(settings, DisplayMapperJsonContext.Default.AppSettings);
        WriteFileAtomically(_settingsPath, json);
    }

    public List<DisplayProfile> LoadAllProfiles()
    {
        var profiles = new List<DisplayProfile>();
        if (!Directory.Exists(_profilesDir))
            return profiles;

        foreach (string file in Directory.EnumerateFiles(_profilesDir, "*.json"))
        {
            try
            {
                string json = File.ReadAllText(file, Encoding.UTF8);
                var profile = JsonSerializer.Deserialize(json, DisplayMapperJsonContext.Default.DisplayProfile);
                if (profile != null && profile.Monitors.Count > 0)
                {
                    if (string.IsNullOrWhiteSpace(profile.Id))
                        profile.Id = Path.GetFileNameWithoutExtension(file);
                    if (string.IsNullOrWhiteSpace(profile.Name))
                        profile.Name = profile.Id;
                    profiles.Add(profile);
                }
            }
            catch
            {
                // Skip corrupted files safely without crashing
            }
        }

        profiles.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return profiles;
    }

    public DisplayProfile? LoadProfile(string profileId)
    {
        string path = GetProfilePath(profileId);
        if (!File.Exists(path))
            return null;

        string json = File.ReadAllText(path, Encoding.UTF8);
        return JsonSerializer.Deserialize(json, DisplayMapperJsonContext.Default.DisplayProfile);
    }

    public DisplayProfile SaveProfile(
        string name,
        IReadOnlyList<MonitorInfo> monitors,
        bool autoMatch = true,
        string? existingId = null)
    {
        EnsureDir(_profilesDir);

        var normalized = LayoutValidator.EnsureValidAdjacency(monitors);
        string id = string.IsNullOrWhiteSpace(existingId) ? SanitizeId(name) : SanitizeId(existingId);

        var profile = new DisplayProfile
        {
            SchemaVersion = 2,
            Id = id,
            Name = string.IsNullOrWhiteSpace(name) ? "Default" : name.Trim(),
            AutoMatch = autoMatch,
            UpdatedAtUtc = DateTime.UtcNow,
            Monitors = normalized.Select(MonitorMatcher.ToProfileEntry).ToList()
        };

        string path = GetProfilePath(id);
        string json = JsonSerializer.Serialize(profile, DisplayMapperJsonContext.Default.DisplayProfile);
        WriteFileAtomically(path, json);

        return profile;
    }

    public bool DeleteProfile(string profileId)
    {
        string path = GetProfilePath(profileId);
        if (!File.Exists(path))
            return false;

        File.Delete(path);
        return true;
    }

    /// <summary>
    /// Reads DisplayMapper v1's default.json (strictly read-only) and converts it into a V2 DisplayProfile
    /// enriched with current hardware IDs where monitors match by GDI name.
    /// </summary>
    public DisplayProfile? ImportLegacyV1Profile(
        string legacyPath,
        IReadOnlyList<MonitorInfo> currentMonitors,
        string targetName = "Imported (v1)")
    {
        if (!File.Exists(legacyPath))
            return null;

        string json = File.ReadAllText(legacyPath, Encoding.UTF8);
        var legacy = JsonSerializer.Deserialize(json, DisplayMapperJsonContext.Default.LegacyV1Profile);
        if (legacy == null || legacy.Monitors.Count == 0)
            return null;

        var entries = new List<ProfileMonitorEntry>();
        foreach (var m in legacy.Monitors)
        {
            var live = currentMonitors.FirstOrDefault(c =>
                string.Equals(c.GdiDeviceName, m.Name, StringComparison.OrdinalIgnoreCase));

            entries.Add(new ProfileMonitorEntry
            {
                HardwareKey = live?.HardwareKey ?? string.Empty,
                MonitorDevicePath = live?.MonitorDevicePath ?? string.Empty,
                GdiDeviceName = m.Name,
                FriendlyName = live?.FriendlyName ?? m.Name.Replace(@"\\.\", ""),
                SerialNumber = live?.SerialNumber ?? string.Empty,
                X = m.X,
                Y = m.Y,
                Width = m.Width > 0 ? m.Width : (live?.Width ?? 0),
                Height = m.Height > 0 ? m.Height : (live?.Height ?? 0),
                RefreshRateHz = live?.RefreshRateHz ?? 0,
                Orientation = live?.Orientation ?? MonitorOrientation.Landscape,
                IsPrimary = m.Primary
            });
        }

        string id = SanitizeId(targetName);
        var profile = new DisplayProfile
        {
            SchemaVersion = 2,
            Id = id,
            Name = targetName,
            AutoMatch = true,
            UpdatedAtUtc = DateTime.UtcNow,
            Monitors = entries
        };

        EnsureDir(_profilesDir);
        string outJson = JsonSerializer.Serialize(profile, DisplayMapperJsonContext.Default.DisplayProfile);
        WriteFileAtomically(GetProfilePath(id), outJson);
        return profile;
    }

    public string GetProfilePath(string profileId) => Path.Combine(_profilesDir, SanitizeId(profileId) + ".json");

    public static string SanitizeId(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return "default";

        var sb = new StringBuilder(input.Length);
        foreach (char c in input.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c) || c == '-' || c == '_')
                sb.Append(c);
            else if (char.IsWhiteSpace(c))
                sb.Append('-');
        }

        string res = sb.ToString().Trim('-');
        return string.IsNullOrEmpty(res) ? "default" : res;
    }

    private static void EnsureDir(string? dir)
    {
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
    }

    private static void WriteFileAtomically(string path, string content)
    {
        string tmpPath = path + ".tmp." + Guid.NewGuid().ToString("N")[..8];
        File.WriteAllText(tmpPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(tmpPath, path, overwrite: true);
    }
}
