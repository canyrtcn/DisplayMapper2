using System.Diagnostics;
using DisplayMapper2.Core.Engine;
using DisplayMapper2.Core.Models;
using DisplayMapper2.Core.Storage;

namespace DisplayMapper2.Agent;

internal sealed class AgentEngine
{
    private static readonly int[] BackoffDelaysMs = [100, 200, 350, 500, 800, 1200, 1500];

    private readonly ProfileStore _store;
    private readonly AppLogger _logger;
    private readonly object _workerLock = new();
    private CancellationTokenSource? _activeCts;
    private long _suppressDisplayChangeUntilTicks;

    public bool IsPaused { get; set; }
    public AppSettings Settings { get; private set; }
    public string LastStatus { get; private set; } = "Idle";

    public AgentEngine(ProfileStore store, AppLogger logger)
    {
        _store = store;
        _logger = logger;
        Settings = _store.LoadSettings();
    }

    public void ReloadSettings()
    {
        Settings = _store.LoadSettings();
        _logger.Info($"Settings reloaded (ActiveProfile={Settings.ActiveProfileId}, AutoMatch={Settings.AutoMatchProfiles}).");
    }

    public bool ShouldIgnoreDisplayChange()
    {
        long until = Interlocked.Read(ref _suppressDisplayChangeUntilTicks);
        return Environment.TickCount64 < until;
    }

    public void TriggerApply(string reason, string? specificProfileId = null, bool force = false)
    {
        if (IsPaused && !force)
        {
            _logger.Info($"Ignored trigger '{reason}' because watcher is paused.");
            return;
        }

        CancellationToken token;
        lock (_workerLock)
        {
            _activeCts?.Cancel();
            _activeCts?.Dispose();
            _activeCts = new CancellationTokenSource();
            token = _activeCts.Token;
        }

        _ = Task.Run(() => RunApplyCycle(reason, specificProfileId, token), token);
    }

    public bool RunApplyCycleSync(string reason, string? specificProfileId = null)
    {
        return RunApplyCycle(reason, specificProfileId, CancellationToken.None);
    }

    public void CancelPending()
    {
        lock (_workerLock)
        {
            _activeCts?.Cancel();
            _activeCts?.Dispose();
            _activeCts = null;
        }
    }

    private bool RunApplyCycle(string reason, string? specificProfileId, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var settings = _store.LoadSettings();
        Settings = settings;

        int maxMs = Math.Clamp(settings.MaxRetrySeconds, 2, 30) * 1000;
        var profiles = _store.LoadAllProfiles();

        if (profiles.Count == 0)
        {
            LastStatus = "No saved profiles";
            _logger.Info($"Trigger '{reason}': no saved profiles in '{_store.ProfilesDir}'.");
            return false;
        }

        int attempt = 0;
        while (!ct.IsCancellationRequested)
        {
            attempt++;
            try
            {
                var current = DisplayDiscovery.GetActiveMonitors();
                if (current.Count == 0)
                {
                    if (sw.ElapsedMilliseconds >= maxMs)
                        break;
                    WaitBackoff(attempt, ct);
                    continue;
                }

                DisplayProfile? targetProfile = null;
                if (!string.IsNullOrWhiteSpace(specificProfileId))
                {
                    targetProfile = profiles.FirstOrDefault(p =>
                        string.Equals(p.Id, specificProfileId, StringComparison.OrdinalIgnoreCase));
                }
                else
                {
                    targetProfile = MonitorMatcher.FindMatchingProfile(
                        current,
                        profiles,
                        settings.ActiveProfileId,
                        settings.AutoMatchProfiles);
                }

                if (targetProfile == null)
                {
                    // During logon/wake, a 2nd DisplayPort monitor may take 1-4s to wake up.
                    // Wait briefly, but stop cleanly once retry budget expires — NEVER loop forever!
                    int noMatchBudgetMs = reason is "Logon" or "Wake" or "DisplayOn" ? Math.Min(maxMs, 6000) : 1500;
                    if (sw.ElapsedMilliseconds >= noMatchBudgetMs)
                    {
                        LastStatus = $"No matching profile ({current.Count} display(s))";
                        _logger.Info($"Trigger '{reason}': connected hardware ({string.Join(", ", current.Select(m => m.FriendlyName))}) does not match any saved profile. Stopping cleanly after {sw.ElapsedMilliseconds} ms.");
                        return false;
                    }

                    WaitBackoff(attempt, ct);
                    continue;
                }

                // Already matches? Done immediately!
                if (MonitorMatcher.DoesCurrentMatchProfile(current, targetProfile, settings.ApplyResolutionAndRefresh))
                {
                    LastStatus = $"Matched '{targetProfile.Name}' ({sw.ElapsedMilliseconds} ms)";
                    _logger.Info($"Trigger '{reason}': layout already matches '{targetProfile.Name}' (attempt {attempt}, {sw.ElapsedMilliseconds} ms).");
                    return true;
                }

                // Apply layout atomically via CCD
                var desired = MonitorMatcher.ApplyProfileToMonitors(current, targetProfile, settings.ApplyResolutionAndRefresh);

                // Suppress WM_DISPLAYCHANGE self-trigger for 3.5 seconds
                Interlocked.Exchange(ref _suppressDisplayChangeUntilTicks, Environment.TickCount64 + 3500);

                var res = DisplayApplyEngine.ApplyLayout(desired, settings.ApplyResolutionAndRefresh);
                if (res.Success)
                {
                    // Verify post-apply state
                    var after = DisplayDiscovery.GetActiveMonitors();
                    if (MonitorMatcher.DoesCurrentMatchProfile(after, targetProfile, settings.ApplyResolutionAndRefresh))
                    {
                        LastStatus = $"Applied '{targetProfile.Name}' in {sw.ElapsedMilliseconds} ms";
                        _logger.Info($"Trigger '{reason}': applied '{targetProfile.Name}' via {res.EngineUsed} in {res.ElapsedMilliseconds} ms (total {sw.ElapsedMilliseconds} ms, attempt {attempt}).");
                        return true;
                    }

                    _logger.Warn($"Trigger '{reason}': {res.EngineUsed} returned OK but layout not yet settled (attempt {attempt}).");
                }
                else
                {
                    _logger.Warn($"Trigger '{reason}': apply attempt {attempt} failed: {res.Message}");
                }
            }
            catch (Exception ex)
            {
                _logger.Error($"Trigger '{reason}': exception on attempt {attempt}", ex);
            }

            if (sw.ElapsedMilliseconds >= maxMs)
                break;

            WaitBackoff(attempt, ct);
        }

        if (!ct.IsCancellationRequested)
        {
            LastStatus = $"Timed out ({reason})";
            _logger.Warn($"Trigger '{reason}': stopped after retry limit ({sw.ElapsedMilliseconds} ms, {attempt} attempts).");
        }
        return false;
    }

    private static void WaitBackoff(int attempt, CancellationToken ct)
    {
        int delay = BackoffDelaysMs[Math.Min(attempt - 1, BackoffDelaysMs.Length - 1)];
        try
        {
            Task.Delay(delay, ct).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            // Cancelled cleanly
        }
    }
}
