namespace DisplayMapper2.Core.Storage;

public static class AppPaths
{
    public const string AgentMutexName = @"Local\DisplayMapper2_Agent_SingleInstance";
    public const string AgentWindowClassName = "DisplayMapper2AgentWindowClass";
    public const string AgentWindowTitle = "DisplayMapper2AgentWindow";
    public const string ScheduledTaskName = "DisplayMapper2 Agent";
    public const string RunRegistryValueName = "DisplayMapper2Agent";

    public const uint WM_APP_RELOAD = 0x8000 + 1;
    public const uint WM_APP_APPLY_NOW = 0x8000 + 2;

    public static string BaseDir
    {
        get
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(local))
                local = AppContext.BaseDirectory;
            return Path.Combine(local, "DisplayMapper2");
        }
    }

    public static string ProfilesDir => Path.Combine(BaseDir, "profiles");
    public static string LogsDir => Path.Combine(BaseDir, "logs");
    public static string SettingsPath => Path.Combine(BaseDir, "settings.json");
    public static string AgentLogPath => Path.Combine(LogsDir, "agent.log");
    public static string AppLogPath => Path.Combine(LogsDir, "app.log");

    /// <summary>Read-only path to legacy DisplayMapper v1 profile for optional import.</summary>
    public static string LegacyV1DefaultProfilePath
    {
        get
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(local, "DisplayMapper", "profiles", "default.json");
        }
    }

    public static void EnsureDirectories()
    {
        Directory.CreateDirectory(BaseDir);
        Directory.CreateDirectory(ProfilesDir);
        Directory.CreateDirectory(LogsDir);
    }
}
