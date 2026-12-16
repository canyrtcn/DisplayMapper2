using System.Text.Json.Serialization;

namespace DisplayMapper2.Core.Models;

public enum MonitorOrientation
{
    Landscape = 0,          // 0 degrees   (DISPLAYCONFIG_ROTATION_IDENTITY = 1)
    Portrait = 90,          // 90 degrees  (DISPLAYCONFIG_ROTATION_ROTATE90 = 2)
    LandscapeFlipped = 180, // 180 degrees (DISPLAYCONFIG_ROTATION_ROTATE180 = 3)
    PortraitFlipped = 270   // 270 degrees (DISPLAYCONFIG_ROTATION_ROTATE270 = 4)
}

public sealed record DisplayModeOption(
    int Width,
    int Height,
    int RefreshRateHz)
{
    public string ResolutionLabel => $"{Width} × {Height}";
    public string FullLabel => $"{Width} × {Height} @ {RefreshRateHz} Hz";
}

public sealed class MonitorInfo
{
    /// <summary>GDI device name such as \\.\DISPLAY1</summary>
    public string GdiDeviceName { get; set; } = string.Empty;

    /// <summary>Clean short GDI label such as DISPLAY1</summary>
    public string ShortGdiName => GdiDeviceName.Replace(@"\\.\","");

    /// <summary>Human-readable monitor model (e.g., ASUS VG249Q1A)</summary>
    public string FriendlyName { get; set; } = string.Empty;

    /// <summary>3-letter PNP manufacturer ID from EDID (e.g., DEL, AUS)</summary>
    public string ManufacturerCode { get; set; } = string.Empty;

    /// <summary>4-hex-digit EDID product code (e.g., 40E8)</summary>
    public string ProductCode { get; set; } = string.Empty;

    /// <summary>Monitor serial number extracted from EDID if available</summary>
    public string SerialNumber { get; set; } = string.Empty;

    /// <summary>CCD monitor device interface path</summary>
    public string MonitorDevicePath { get; set; } = string.Empty;

    /// <summary>PnP instance id (e.g., DISPLAY\DEL40E8\5&amp;1234abcd&amp;0&amp;UID1001)</summary>
    public string InstanceId { get; set; } = string.Empty;

    /// <summary>Stable hardware identity key (EDID Manufacturer:Product:Serial or InstanceId)</summary>
    public string HardwareKey { get; set; } = string.Empty;

    /// <summary>1-based visual display index for UI &amp; Identify overlays</summary>
    public int DisplayIndex { get; set; }

    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public int RefreshRateHz { get; set; }
    public uint RefreshRateNumerator { get; set; }
    public uint RefreshRateDenominator { get; set; }
    public MonitorOrientation Orientation { get; set; } = MonitorOrientation.Landscape;
    public bool IsPrimary { get; set; }

    /// <summary>Adapter LUID LowPart + HighPart and TargetId for exact CCD binding</summary>
    public uint AdapterLuidLow { get; set; }
    public int AdapterLuidHigh { get; set; }
    public uint TargetId { get; set; }
    public uint SourceId { get; set; }

    public MonitorInfo Clone() => new()
    {
        GdiDeviceName = GdiDeviceName,
        FriendlyName = FriendlyName,
        ManufacturerCode = ManufacturerCode,
        ProductCode = ProductCode,
        SerialNumber = SerialNumber,
        MonitorDevicePath = MonitorDevicePath,
        InstanceId = InstanceId,
        HardwareKey = HardwareKey,
        DisplayIndex = DisplayIndex,
        X = X,
        Y = Y,
        Width = Width,
        Height = Height,
        RefreshRateHz = RefreshRateHz,
        RefreshRateNumerator = RefreshRateNumerator,
        RefreshRateDenominator = RefreshRateDenominator,
        Orientation = Orientation,
        IsPrimary = IsPrimary,
        AdapterLuidLow = AdapterLuidLow,
        AdapterLuidHigh = AdapterLuidHigh,
        TargetId = TargetId,
        SourceId = SourceId
    };
}

public sealed class ProfileMonitorEntry
{
    public string HardwareKey { get; set; } = string.Empty;
    public string MonitorDevicePath { get; set; } = string.Empty;
    public string GdiDeviceName { get; set; } = string.Empty;
    public string FriendlyName { get; set; } = string.Empty;
    public string SerialNumber { get; set; } = string.Empty;
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public int RefreshRateHz { get; set; }
    public MonitorOrientation Orientation { get; set; } = MonitorOrientation.Landscape;
    public bool IsPrimary { get; set; }
}

public sealed class DisplayProfile
{
    public int SchemaVersion { get; set; } = 2;
    public string Id { get; set; } = "default";
    public string Name { get; set; } = "Default";
    public bool AutoMatch { get; set; } = true;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    public List<ProfileMonitorEntry> Monitors { get; set; } = [];

    public override string ToString() => Name;
}

public sealed class AppSettings
{
    public int SchemaVersion { get; set; } = 2;
    public string ActiveProfileId { get; set; } = "default";
    public bool AutoMatchProfiles { get; set; } = true;
    public bool ApplyAtLogon { get; set; } = true;
    public bool ApplyOnUnlock { get; set; } = true;
    public bool ApplyOnWake { get; set; } = true;
    public bool ApplyOnDisplayChange { get; set; } = true;
    public bool ApplyResolutionAndRefresh { get; set; } = true;
    public string Theme { get; set; } = "System"; // System | Light | Dark
    public int MaxRetrySeconds { get; set; } = 12;
    public bool CheckUpdatesOnStartup { get; set; } = true;
    public bool ShowTrayIcon { get; set; } = false;
}

public sealed record ApplyResult(
    bool Success,
    string EngineUsed,
    string Message,
    long ElapsedMilliseconds);

/// <summary>Legacy DisplayMapper v1 profile format (read-only import support)</summary>
public sealed class LegacyV1Profile
{
    [JsonPropertyName("version")]
    public int Version { get; set; }

    [JsonPropertyName("monitors")]
    public List<LegacyV1Monitor> Monitors { get; set; } = [];
}

public sealed class LegacyV1Monitor
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("x")]
    public int X { get; set; }

    [JsonPropertyName("y")]
    public int Y { get; set; }

    [JsonPropertyName("width")]
    public int Width { get; set; }

    [JsonPropertyName("height")]
    public int Height { get; set; }

    [JsonPropertyName("primary")]
    public bool Primary { get; set; }
}

public sealed class GitHubAssetDto
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("browser_download_url")]
    public string BrowserDownloadUrl { get; set; } = string.Empty;

    [JsonPropertyName("size")]
    public long Size { get; set; }
}

public sealed class GitHubReleaseDto
{
    [JsonPropertyName("tag_name")]
    public string TagName { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("body")]
    public string Body { get; set; } = string.Empty;

    [JsonPropertyName("html_url")]
    public string HtmlUrl { get; set; } = string.Empty;

    [JsonPropertyName("published_at")]
    public DateTime? PublishedAt { get; set; }

    [JsonPropertyName("assets")]
    public List<GitHubAssetDto> Assets { get; set; } = [];
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(DisplayProfile))]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(LegacyV1Profile))]
[JsonSerializable(typeof(GitHubReleaseDto))]
public partial class DisplayMapperJsonContext : JsonSerializerContext
{
}
