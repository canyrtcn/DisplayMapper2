using System.Diagnostics;
using DisplayMapper2.Core.Storage;

namespace DisplayMapper2.Agent;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var bootSw = Stopwatch.StartNew();
        AppPaths.EnsureDirectories();

        var logger = new AppLogger(AppPaths.AgentLogPath);
        var store = new ProfileStore();

        bool applyOnce = args.Any(a => string.Equals(a, "--apply-once", StringComparison.OrdinalIgnoreCase));
        bool forceNoTray = args.Any(a => string.Equals(a, "--no-tray", StringComparison.OrdinalIgnoreCase));
        bool forceTray = args.Any(a => string.Equals(a, "--tray", StringComparison.OrdinalIgnoreCase));
        bool importV1 = args.Any(a => string.Equals(a, "--import-v1", StringComparison.OrdinalIgnoreCase));

        if (importV1)
        {
            var current = DisplayMapper2.Core.Engine.DisplayDiscovery.GetActiveMonitors();
            var imported = store.ImportLegacyV1Profile(AppPaths.LegacyV1DefaultProfilePath, current, "Default");
            if (imported != null)
            {
                var settings = store.LoadSettings();
                settings.ActiveProfileId = imported.Id;
                store.SaveSettings(settings);
                logger.Info($"Imported legacy v1 profile losslessly into '{imported.Id}' ({imported.Monitors.Count} monitors).");
                return 0;
            }
            logger.Warn("No legacy v1 profile found to import.");
            return 1;
        }

        if (applyOnce)
        {
            var engine = new AgentEngine(store, logger);
            bool ok = engine.RunApplyCycleSync("CLI-ApplyOnce");
            logger.Info($"--apply-once finished in {bootSw.ElapsedMilliseconds} ms (success={ok}).");
            return ok ? 0 : 1;
        }

        using var mutex = new Mutex(initiallyOwned: true, AppPaths.AgentMutexName, out bool createdNew);
        if (!createdNew)
        {
            // Another instance is already running — exit silently
            return 0;
        }

        logger.Info($"DisplayMapper2.Agent started (startup overhead {bootSw.ElapsedMilliseconds} ms, PID {Environment.ProcessId}).");

        try
        {
            var engine = new AgentEngine(store, logger);
            bool enableTray = forceTray || (!forceNoTray && engine.Settings.ShowTrayIcon);
            var window = new TrayWindow(engine, store, logger, enableTray: enableTray, forceNoTray: forceNoTray, forceTray: forceTray);
            window.RunMessageLoop();
            GC.KeepAlive(mutex);
            return 0;
        }
        catch (Exception ex)
        {
            logger.Error("Fatal agent exception", ex);
            return 1;
        }
    }
}
