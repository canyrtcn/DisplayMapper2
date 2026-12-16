using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;
using System.Text;
using DisplayMapper2.Core.Storage;
using Microsoft.Win32;

namespace DisplayMapper2.Core.SystemServices;

public sealed record StartupStatus(
    bool IsEnabled,
    string Method,      // "TaskScheduler" | "RegistryRun" | "Disabled"
    string TargetPath,
    bool IsTargetValid);

public static class StartupManager
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const uint WM_CLOSE = 0x0010;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowW(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    public static bool IsAgentRunning()
    {
        if (Mutex.TryOpenExisting(AppPaths.AgentMutexName, out var mutex))
        {
            mutex.Dispose();
            return true;
        }
        return false;
    }

    public static string? FindAgentExecutablePath()
    {
        string baseDir = AppContext.BaseDirectory;
        string direct = Path.Combine(baseDir, "DisplayMapper2.Agent.exe");
        if (File.Exists(direct))
            return direct;

        // Dev layout fallback: src/DisplayMapper2.App/bin/... -> src/DisplayMapper2.Agent/bin/...
        try
        {
            var dir = new DirectoryInfo(baseDir);
            for (int i = 0; i < 6 && dir != null; i++, dir = dir.Parent)
            {
                string candidate = Path.Combine(dir.FullName, "DisplayMapper2.Agent", "bin", "Release", "net10.0-windows", "DisplayMapper2.Agent.exe");
                if (File.Exists(candidate)) return candidate;

                candidate = Path.Combine(dir.FullName, "DisplayMapper2.Agent", "bin", "Debug", "net10.0-windows", "DisplayMapper2.Agent.exe");
                if (File.Exists(candidate)) return candidate;

                candidate = Path.Combine(dir.FullName, "DisplayMapper2.Agent", "bin", "Release", "net10.0-windows", "win-x64", "publish", "DisplayMapper2.Agent.exe");
                if (File.Exists(candidate)) return candidate;
            }
        }
        catch
        {
            // Ignore probing failures
        }

        return null;
    }

    public static string? FindGuiExecutablePath()
    {
        string baseDir = AppContext.BaseDirectory;
        string direct = Path.Combine(baseDir, "DisplayMapper2.exe");
        if (File.Exists(direct))
            return direct;

        try
        {
            var dir = new DirectoryInfo(baseDir);
            for (int i = 0; i < 6 && dir != null; i++, dir = dir.Parent)
            {
                string candidate = Path.Combine(dir.FullName, "DisplayMapper2.App", "bin", "Release", "net10.0-windows", "DisplayMapper2.exe");
                if (File.Exists(candidate)) return candidate;

                candidate = Path.Combine(dir.FullName, "DisplayMapper2.App", "bin", "Debug", "net10.0-windows", "DisplayMapper2.exe");
                if (File.Exists(candidate)) return candidate;
            }
        }
        catch
        {
            // Ignore
        }

        return null;
    }

    public static bool StartAgent(out string message)
    {
        if (IsAgentRunning())
        {
            message = "Agent is already running.";
            return true;
        }

        string? exe = FindAgentExecutablePath();
        if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
        {
            message = "DisplayMapper2.Agent.exe was not found next to the application.";
            return false;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = exe,
                WorkingDirectory = Path.GetDirectoryName(exe) ?? AppContext.BaseDirectory,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            message = "Agent started.";
            return true;
        }
        catch (Exception ex)
        {
            message = $"Failed to start agent: {ex.Message}";
            return false;
        }
    }

    public static bool StopAgent()
    {
        IntPtr hwnd = FindWindowW(AppPaths.AgentWindowClassName, AppPaths.AgentWindowTitle);
        if (hwnd == IntPtr.Zero)
            return false;

        return PostMessageW(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
    }

    public static void NotifyAgentReload()
    {
        IntPtr hwnd = FindWindowW(AppPaths.AgentWindowClassName, AppPaths.AgentWindowTitle);
        if (hwnd != IntPtr.Zero)
            PostMessageW(hwnd, AppPaths.WM_APP_RELOAD, IntPtr.Zero, IntPtr.Zero);
    }

    public static void NotifyAgentApplyNow()
    {
        IntPtr hwnd = FindWindowW(AppPaths.AgentWindowClassName, AppPaths.AgentWindowTitle);
        if (hwnd != IntPtr.Zero)
            PostMessageW(hwnd, AppPaths.WM_APP_APPLY_NOW, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>
    /// Registers an instant zero-delay Windows Task Scheduler LogonTrigger task (skips Explorer's ~10s Startup delay).
    /// Falls back to HKCU Run registry key only if Task Scheduler registration fails.
    /// </summary>
    public static (bool Success, string Method, string Message) EnableFastLogonStartup(string? agentExePath = null)
    {
        string? exe = agentExePath ?? FindAgentExecutablePath();
        if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
            return (false, "None", "DisplayMapper2.Agent.exe not found.");

        // First try zero-delay Task Scheduler LogonTrigger
        if (TryCreateScheduledLogonTask(exe, out string taskErr))
        {
            RemoveRunRegistryEntry();
            return (true, "TaskScheduler", "Enabled instant logon task (0s delay via Task Scheduler).");
        }

        // Fallback to HKCU\...\Run
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            key?.SetValue(AppPaths.RunRegistryValueName, $"\"{exe}\"");
            return (true, "RegistryRun", $"Enabled via Registry Run fallback (Task Scheduler error: {taskErr}).");
        }
        catch (Exception ex)
        {
            return (false, "None", $"Task Scheduler failed ({taskErr}) and Registry Run failed ({ex.Message}).");
        }
    }

    public static (bool Success, string Message) DisableStartup()
    {
        bool removedTask = TryDeleteScheduledTask();
        bool removedReg = RemoveRunRegistryEntry();

        if (removedTask || removedReg)
            return (true, "Startup registration removed.");

        return (true, "Startup was already disabled.");
    }

    public static StartupStatus GetStartupStatus()
    {
        if (TryQueryScheduledTaskTarget(out string taskTarget))
        {
            return new StartupStatus(
                IsEnabled: true,
                Method: "TaskScheduler",
                TargetPath: taskTarget,
                IsTargetValid: File.Exists(taskTarget));
        }

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            if (key?.GetValue(AppPaths.RunRegistryValueName) is string regVal && !string.IsNullOrWhiteSpace(regVal))
            {
                string cleaned = regVal.Trim().Trim('"');
                return new StartupStatus(
                    IsEnabled: true,
                    Method: "RegistryRun",
                    TargetPath: cleaned,
                    IsTargetValid: File.Exists(cleaned));
            }
        }
        catch
        {
            // Ignore
        }

        return new StartupStatus(false, "Disabled", string.Empty, false);
    }

    private static bool TryCreateScheduledLogonTask(string exePath, out string error)
    {
        error = string.Empty;
        string? tmpXml = null;
        try
        {
            string userId = WindowsIdentity.GetCurrent().Name;
            string workDir = Path.GetDirectoryName(exePath) ?? AppContext.BaseDirectory;

            string escapedUser = SecurityElement.Escape(userId) ?? userId;
            string escapedExe = SecurityElement.Escape(exePath) ?? exePath;
            string escapedWorkDir = SecurityElement.Escape(workDir) ?? workDir;

            string xml = $"""
                <?xml version="1.0" encoding="UTF-16"?>
                <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
                  <RegistrationInfo>
                    <Description>DisplayMapper2 Instant Logon Display Layout Agent</Description>
                  </RegistrationInfo>
                  <Triggers>
                    <LogonTrigger>
                      <Enabled>true</Enabled>
                      <UserId>{escapedUser}</UserId>
                      <Delay>PT0S</Delay>
                    </LogonTrigger>
                  </Triggers>
                  <Principals>
                    <Principal id="Author">
                      <UserId>{escapedUser}</UserId>
                      <LogonType>InteractiveToken</LogonType>
                      <RunLevel>LeastPrivilege</RunLevel>
                    </Principal>
                  </Principals>
                  <Settings>
                    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                    <AllowHardTerminate>true</AllowHardTerminate>
                    <StartWhenAvailable>true</StartWhenAvailable>
                    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
                    <AllowStartOnDemand>true</AllowStartOnDemand>
                    <Enabled>true</Enabled>
                    <Hidden>false</Hidden>
                    <RunOnlyIfIdle>false</RunOnlyIfIdle>
                    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                    <Priority>5</Priority>
                    <RestartOnFailure>
                      <Interval>PT1M</Interval>
                      <Count>3</Count>
                    </RestartOnFailure>
                  </Settings>
                  <Actions Context="Author">
                    <Exec>
                      <Command>{escapedExe}</Command>
                      <WorkingDirectory>{escapedWorkDir}</WorkingDirectory>
                    </Exec>
                  </Actions>
                </Task>
                """;

            tmpXml = Path.Combine(Path.GetTempPath(), $"dm2_task_{Guid.NewGuid():N}.xml");
            File.WriteAllText(tmpXml, xml, Encoding.Unicode);

            var (exitCode, stdout, stderr) = RunSchtasks($"/Create /TN \"{AppPaths.ScheduledTaskName}\" /XML \"{tmpXml}\" /F");
            if (exitCode == 0)
                return true;

            error = string.IsNullOrWhiteSpace(stderr) ? stdout.Trim() : stderr.Trim();
            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
        finally
        {
            if (tmpXml != null && File.Exists(tmpXml))
            {
                try { File.Delete(tmpXml); } catch { }
            }
        }
    }

    private static bool TryDeleteScheduledTask()
    {
        var (exitCode, _, _) = RunSchtasks($"/Delete /TN \"{AppPaths.ScheduledTaskName}\" /F");
        return exitCode == 0;
    }

    private static bool TryQueryScheduledTaskTarget(out string targetExe)
    {
        targetExe = string.Empty;
        var (exitCode, stdout, _) = RunSchtasks($"/Query /TN \"{AppPaths.ScheduledTaskName}\" /XML");
        if (exitCode != 0 || string.IsNullOrWhiteSpace(stdout))
            return false;

        const string openTag = "<Command>";
        const string closeTag = "</Command>";
        int start = stdout.IndexOf(openTag, StringComparison.OrdinalIgnoreCase);
        if (start >= 0)
        {
            start += openTag.Length;
            int end = stdout.IndexOf(closeTag, start, StringComparison.OrdinalIgnoreCase);
            if (end > start)
            {
                targetExe = stdout[start..end].Trim().Trim('"');
                return true;
            }
        }

        return true;
    }

    private static bool RemoveRunRegistryEntry()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key?.GetValue(AppPaths.RunRegistryValueName) != null)
            {
                key.DeleteValue(AppPaths.RunRegistryValueName, throwOnMissingValue: false);
                return true;
            }
        }
        catch
        {
            // Ignore
        }
        return false;
    }

    private static (int ExitCode, string StdOut, string StdErr) RunSchtasks(string arguments)
    {
        using var proc = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            }
        };

        proc.Start();
        string stdout = proc.StandardOutput.ReadToEnd();
        string stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit(5000);
        return (proc.ExitCode, stdout, stderr);
    }
}
