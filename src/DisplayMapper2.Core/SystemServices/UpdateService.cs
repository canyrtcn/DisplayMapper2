using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using DisplayMapper2.Core.Models;

namespace DisplayMapper2.Core.SystemServices;

public enum UpdateCheckStatus
{
    UpToDate,
    UpdateAvailable,
    NoReleasesYet,
    Error
}

public sealed record UpdateCheckResult(
    UpdateCheckStatus Status,
    string CurrentVersion,
    string LatestVersion,
    string ReleaseName,
    string ReleaseNotes,
    string HtmlUrl,
    string? DownloadUrl,
    string? AssetName,
    long AssetSizeBytes,
    string Message);

public static class UpdateService
{
    public const string CurrentVersion = "2.0.1";
    public const string RepoOwner = "canyrtcn";
    public const string RepoName = "DisplayMapper2";
    public static string LatestReleaseApiUrl => $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest";
    public static string ReleasesPageUrl => $"https://github.com/{RepoOwner}/{RepoName}/releases";

    private static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("DisplayMapper2", CurrentVersion));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    public static async Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken ct = default)
    {
        try
        {
            using var response = await Http.GetAsync(LatestReleaseApiUrl, ct).ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new UpdateCheckResult(
                    UpdateCheckStatus.NoReleasesYet,
                    CurrentVersion,
                    CurrentVersion,
                    string.Empty,
                    string.Empty,
                    ReleasesPageUrl,
                    null,
                    null,
                    0,
                    $"You are on v{CurrentVersion}. No published GitHub releases yet.");
            }

            if (!response.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(
                    UpdateCheckStatus.Error,
                    CurrentVersion,
                    CurrentVersion,
                    string.Empty,
                    string.Empty,
                    ReleasesPageUrl,
                    null,
                    null,
                    0,
                    $"GitHub returned HTTP {(int)response.StatusCode}.");
            }

            string json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var release = JsonSerializer.Deserialize(json, DisplayMapperJsonContext.Default.GitHubReleaseDto);
            if (release == null || string.IsNullOrWhiteSpace(release.TagName))
            {
                return new UpdateCheckResult(
                    UpdateCheckStatus.NoReleasesYet,
                    CurrentVersion,
                    CurrentVersion,
                    string.Empty,
                    string.Empty,
                    ReleasesPageUrl,
                    null,
                    null,
                    0,
                    $"You are on v{CurrentVersion}.");
            }

            string latestClean = NormalizeVersionString(release.TagName);
            bool isNewer = IsNewerVersion(latestClean, CurrentVersion);

            var zipAsset = release.Assets
                .FirstOrDefault(a => a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
                                     a.Name.Contains("x64", StringComparison.OrdinalIgnoreCase))
                ?? release.Assets.FirstOrDefault(a => a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));

            if (!isNewer)
            {
                return new UpdateCheckResult(
                    UpdateCheckStatus.UpToDate,
                    CurrentVersion,
                    latestClean,
                    release.Name,
                    release.Body,
                    string.IsNullOrWhiteSpace(release.HtmlUrl) ? ReleasesPageUrl : release.HtmlUrl,
                    zipAsset?.BrowserDownloadUrl,
                    zipAsset?.Name,
                    zipAsset?.Size ?? 0,
                    $"DisplayMapper 2 is up to date (v{CurrentVersion}).");
            }

            return new UpdateCheckResult(
                UpdateCheckStatus.UpdateAvailable,
                CurrentVersion,
                latestClean,
                string.IsNullOrWhiteSpace(release.Name) ? $"DisplayMapper 2 v{latestClean}" : release.Name,
                release.Body ?? string.Empty,
                string.IsNullOrWhiteSpace(release.HtmlUrl) ? ReleasesPageUrl : release.HtmlUrl,
                zipAsset?.BrowserDownloadUrl,
                zipAsset?.Name,
                zipAsset?.Size ?? 0,
                $"Update available: v{CurrentVersion} → v{latestClean}");
        }
        catch (OperationCanceledException)
        {
            return new UpdateCheckResult(
                UpdateCheckStatus.Error, CurrentVersion, CurrentVersion, "", "", ReleasesPageUrl,
                null, null, 0, "Update check timed out.");
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(
                UpdateCheckStatus.Error, CurrentVersion, CurrentVersion, "", "", ReleasesPageUrl,
                null, null, 0, $"Update check failed: {ex.Message}");
        }
    }

    public static string NormalizeVersionString(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "0.0.0";
        string trimmed = raw.Trim();
        if (trimmed.StartsWith('v') || trimmed.StartsWith('V'))
            trimmed = trimmed[1..];
        int dash = trimmed.IndexOf('-');
        if (dash > 0) trimmed = trimmed[..dash];
        return trimmed;
    }

    public static bool IsNewerVersion(string candidate, string current)
    {
        if (TryParseNormalized(candidate, out var vCand) &&
            TryParseNormalized(current, out var vCur))
        {
            return vCand > vCur;
        }
        return false;
    }

    private static bool TryParseNormalized(string raw, out Version version)
    {
        string norm = NormalizeVersionString(raw);
        if (Version.TryParse(norm, out var parsed) && parsed != null)
        {
            int major = Math.Max(0, parsed.Major);
            int minor = Math.Max(0, parsed.Minor);
            int build = Math.Max(0, parsed.Build);
            int rev = Math.Max(0, parsed.Revision);
            version = new Version(major, minor, build, rev);
            return true;
        }
        version = new Version(0, 0, 0, 0);
        return false;
    }

    /// <summary>
    /// Downloads the release ZIP, extracts to a temporary staging folder, and spawns a detached PowerShell
    /// updater script that replaces binaries cleanly after the current app exits and restarts DisplayMapper 2.
    /// </summary>
    public static async Task DownloadAndLaunchUpdaterAsync(
        UpdateCheckResult update,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(update.DownloadUrl))
            throw new InvalidOperationException("No downloadable ZIP asset found on this GitHub release.");

        string workDir = Path.Combine(Path.GetTempPath(), $"DisplayMapper2_Update_{Guid.NewGuid():N}");
        string zipPath = Path.Combine(workDir, update.AssetName ?? "update.zip");
        string extractDir = Path.Combine(workDir, "extracted");
        Directory.CreateDirectory(extractDir);

        using (var resp = await Http.GetAsync(update.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
        {
            resp.EnsureSuccessStatusCode();
            long? total = resp.Content.Headers.ContentLength ?? (update.AssetSizeBytes > 0 ? update.AssetSizeBytes : null);

            await using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using var dst = File.Create(zipPath);

            var buffer = new byte[81920];
            long copied = 0;
            int read;
            while ((read = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                await dst.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                copied += read;
                if (total.HasValue && total.Value > 0)
                {
                    progress?.Report(Math.Clamp((double)copied / total.Value, 0.0, 1.0));
                }
            }
        }

        progress?.Report(1.0);
        ZipFile.ExtractToDirectory(zipPath, extractDir, overwriteFiles: true);

        // Locate directory containing DisplayMapper2.exe inside the archive (supports root or single nested folder)
        string? payloadDir = FindPayloadRoot(extractDir);
        if (string.IsNullOrEmpty(payloadDir))
            throw new InvalidOperationException("Downloaded archive does not contain DisplayMapper2.exe.");

        bool agentWasRunning = StartupManager.IsAgentRunning();
        if (agentWasRunning)
            StartupManager.StopAgent();

        string targetDir = AppContext.BaseDirectory.TrimEnd('\\', '/');
        string scriptPath = Path.Combine(workDir, "apply_update.ps1");
        int currentPid = Environment.ProcessId;

        string restartAgentFlag = agentWasRunning ? "$true" : "$false";
        string ps = $$"""
            $ErrorActionPreference = 'SilentlyContinue'
            $targetPid = {{currentPid}}
            for ($i = 0; $i -lt 40; $i++) {
                if (-not (Get-Process -Id $targetPid -ErrorAction SilentlyContinue)) { break }
                Start-Sleep -Milliseconds 250
            }
            Get-Process -Name 'DisplayMapper2.Agent' -ErrorAction SilentlyContinue | Stop-Process -Force
            Start-Sleep -Milliseconds 300
            Copy-Item -Path "{{payloadDir}}\*" -Destination "{{targetDir}}" -Recurse -Force
            if ({{restartAgentFlag}}) {
                $agentExe = Join-Path "{{targetDir}}" "DisplayMapper2.Agent.exe"
                if (Test-Path $agentExe) { Start-Process $agentExe -WorkingDirectory "{{targetDir}}" }
            }
            $guiExe = Join-Path "{{targetDir}}" "DisplayMapper2.exe"
            if (Test-Path $guiExe) { Start-Process $guiExe -WorkingDirectory "{{targetDir}}" }
            Start-Sleep -Seconds 2
            Remove-Item -Path "{{workDir}}" -Recurse -Force
            """;

        File.WriteAllText(scriptPath, ps, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        Process.Start(new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
            UseShellExecute = false,
            CreateNoWindow = true
        });
    }

    private static string? FindPayloadRoot(string extractDir)
    {
        if (File.Exists(Path.Combine(extractDir, "DisplayMapper2.exe")))
            return extractDir;

        foreach (string sub in Directory.EnumerateDirectories(extractDir))
        {
            if (File.Exists(Path.Combine(sub, "DisplayMapper2.exe")))
                return sub;
        }
        return null;
    }
}
