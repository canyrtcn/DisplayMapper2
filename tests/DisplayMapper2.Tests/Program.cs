using System.Diagnostics;
using DisplayMapper2.Core.Engine;
using DisplayMapper2.Core.Models;
using DisplayMapper2.Core.Storage;

namespace DisplayMapper2.Tests;

internal static class Program
{
    private static int _passed;
    private static int _failed;

    private static int Main()
    {
        Console.WriteLine("=== DisplayMapper 2 Test & Benchmark Suite ===\n");

        Run("1. Live CCD + EDID Discovery (Read-Only Benchmark)", TestLiveCcdDiscovery);
        Run("2. NormalizeToPrimaryOrigin shifts coordinates cleanly", TestNormalizeToPrimary);
        Run("3. LayoutValidator detects overlaps and disconnected gaps", TestLayoutValidation);
        Run("4. ComputeSnapPlacement prevents 3-monitor collisions & aligns edges", TestSnapCollisionAndMagnet);
        Run("5. MonitorMatcher survives swapped DISPLAY1/DISPLAY2 via EDID", TestSwappedGdiNames);
        Run("6. MonitorMatcher distinguishes identical models by Serial Number", TestIdenticalModelsDifferentSerials);
        Run("7. Multi-profile AutoMatch selects exact connected hardware set", TestMultiProfileAutoMatch);
        Run("8. DoesCurrentMatchProfile handles Hz tolerance & orientation", TestProfileMatchCheck);
        Run("9. ProfileStore atomic save/load/delete & v1 legacy import", TestProfileStoreAndLegacyImport);
        Run("10. UpdateService semantic version comparison", TestUpdateVersionComparison);

        Console.WriteLine($"\n=== Summary: {_passed} passed, {_failed} failed ===");
        return _failed == 0 ? 0 : 1;
    }

    private static void Run(string name, Action test)
    {
        try
        {
            test();
            _passed++;
            Console.WriteLine($"[PASS] {name}");
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine($"[FAIL] {name}: {ex.Message}");
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void TestLiveCcdDiscovery()
    {
        var sw = Stopwatch.StartNew();
        var monitors = DisplayDiscovery.GetActiveMonitors();
        sw.Stop();

        Assert(monitors.Count > 0, "Expected at least 1 active monitor from Windows CCD.");
        Assert(monitors.Count(m => m.IsPrimary) == 1, "Expected exactly 1 primary monitor.");

        Console.WriteLine($"       Discovered {monitors.Count} monitor(s) in {sw.ElapsedMilliseconds} ms:");
        foreach (var m in monitors)
        {
            Assert(!string.IsNullOrWhiteSpace(m.HardwareKey), $"Missing HardwareKey for {m.GdiDeviceName}");
            Assert(m.Width > 0 && m.Height > 0, $"Invalid dimensions for {m.GdiDeviceName}");
            Console.WriteLine($"       #{m.DisplayIndex} {m.FriendlyName} [{m.ShortGdiName}] {m.Width}x{m.Height}@{m.RefreshRateHz}Hz ({m.X},{m.Y}) Primary={m.IsPrimary} Key={m.HardwareKey}");
        }
    }

    private static void TestNormalizeToPrimary()
    {
        var list = new List<MonitorInfo>
        {
            MakeMon("EDID:AUS:242A:S1", @"\\.\DISPLAY1", 1920, 100, 1920, 1080, isPrimary: true),
            MakeMon("EDID:DEL:40E8:S2", @"\\.\DISPLAY2", 0, 100, 1920, 1080, isPrimary: false)
        };

        var norm = LayoutValidator.NormalizeToPrimaryOrigin(list);
        var p = norm.First(m => m.IsPrimary);
        var s = norm.First(m => !m.IsPrimary);

        Assert(p.X == 0 && p.Y == 0, $"Primary expected at (0,0), got ({p.X},{p.Y})");
        Assert(s.X == -1920 && s.Y == 0, $"Secondary expected at (-1920,0), got ({s.X},{s.Y})");
    }

    private static void TestLayoutValidation()
    {
        var valid = new List<MonitorInfo>
        {
            MakeMon("A", @"\\.\DISPLAY1", 0, 0, 1920, 1080, true),
            MakeMon("B", @"\\.\DISPLAY2", -1920, 0, 1920, 1080, false)
        };
        Assert(LayoutValidator.IsLayoutValid(valid), "Adjacent monitors should be valid.");

        var overlap = new List<MonitorInfo>
        {
            MakeMon("A", @"\\.\DISPLAY1", 0, 0, 1920, 1080, true),
            MakeMon("B", @"\\.\DISPLAY2", -1800, 0, 1920, 1080, false)
        };
        Assert(!LayoutValidator.IsLayoutValid(overlap), "Overlapping monitors must be invalid.");

        var gap = new List<MonitorInfo>
        {
            MakeMon("A", @"\\.\DISPLAY1", 0, 0, 1920, 1080, true),
            MakeMon("B", @"\\.\DISPLAY2", -2000, 0, 1920, 1080, false)
        };
        Assert(!LayoutValidator.IsLayoutValid(gap), "Disconnected monitors with a gap must be invalid.");

        var repaired = LayoutValidator.EnsureValidAdjacency(overlap);
        Assert(LayoutValidator.IsLayoutValid(repaired), "EnsureValidAdjacency should repair overlap.");
    }

    private static void TestSnapCollisionAndMagnet()
    {
        var monA = MakeMon("A", @"\\.\DISPLAY1", 0, 0, 1920, 1080, true);
        var monB = MakeMon("B", @"\\.\DISPLAY2", -1920, 0, 1920, 1080, false);
        var monC = MakeMon("C", @"\\.\DISPLAY3", 1920, 0, 1920, 1080, false);
        var all = new List<MonitorInfo> { monA, monB, monC };

        // Dragging C near B's right side (which is occupied by A) MUST NOT collide with A
        var snap = LayoutValidator.ComputeSnapPlacement(monC, -100, 30, all);
        Assert(!LayoutValidator.Overlaps(snap.X, snap.Y, monC.Width, monC.Height, monA.X, monA.Y, monA.Width, monA.Height),
            "Snap must never overlap monA.");
        Assert(!LayoutValidator.Overlaps(snap.X, snap.Y, monC.Width, monC.Height, monB.X, monB.Y, monB.Width, monB.Height),
            "Snap must never overlap monB.");

        // Dragging B slightly off top edge (y=45) near A's left edge should magnetically align to y=0
        var mag = LayoutValidator.ComputeSnapPlacement(monB, -1900, 45, new List<MonitorInfo> { monA, monB });
        Assert(mag.X == -1920 && mag.Y == 0, $"Expected magnetic align (-1920,0), got ({mag.X},{mag.Y})");
    }

    private static void TestSwappedGdiNames()
    {
        var saved = new DisplayProfile
        {
            Id = "desk",
            Name = "Desk",
            Monitors =
            [
                new ProfileMonitorEntry { HardwareKey = "EDID:AUS:242A:TESTSER0001", GdiDeviceName = @"\\.\DISPLAY1", X = 0, Y = 0, Width = 1920, Height = 1080, RefreshRateHz = 165, IsPrimary = true },
                new ProfileMonitorEntry { HardwareKey = "EDID:DEL:40E8:TESTSER0002", GdiDeviceName = @"\\.\DISPLAY2", X = -1920, Y = 0, Width = 1920, Height = 1080, RefreshRateHz = 60, IsPrimary = false }
            ]
        };

        // Simulate Windows swapping DISPLAY1 and DISPLAY2 after driver update!
        var liveSwapped = new List<MonitorInfo>
        {
            MakeMon("EDID:DEL:40E8:TESTSER0002", @"\\.\DISPLAY1", 0, 0, 1920, 1080, isPrimary: true, hz: 60),
            MakeMon("EDID:AUS:242A:TESTSER0001", @"\\.\DISPLAY2", 1920, 0, 1920, 1080, isPrimary: false, hz: 165)
        };

        Assert(MonitorMatcher.IsExactHardwareSetMatch(liveSwapped, saved), "Swapped GDI names should still match hardware set.");

        var applied = MonitorMatcher.ApplyProfileToMonitors(liveSwapped, saved);
        var asus = applied.First(m => m.HardwareKey.Contains("AUS"));
        var dell = applied.First(m => m.HardwareKey.Contains("DEL"));

        Assert(asus.IsPrimary && asus.X == 0 && asus.Y == 0, "ASUS must be restored as Primary at (0,0) despite becoming DISPLAY2.");
        Assert(!dell.IsPrimary && dell.X == -1920 && dell.Y == 0, "DELL must be restored to (-1920,0) despite becoming DISPLAY1.");
    }

    private static void TestIdenticalModelsDifferentSerials()
    {
        var saved = new List<ProfileMonitorEntry>
        {
            new() { HardwareKey = "EDID:DEL:40E8:SERIAL_LEFT", SerialNumber = "SERIAL_LEFT", X = -1920, Y = 0, IsPrimary = false },
            new() { HardwareKey = "EDID:DEL:40E8:SERIAL_RIGHT", SerialNumber = "SERIAL_RIGHT", X = 0, Y = 0, IsPrimary = true }
        };

        var live = new List<MonitorInfo>
        {
            MakeMon("EDID:DEL:40E8:SERIAL_RIGHT", @"\\.\DISPLAY1", 0, 0, 1920, 1080, true, serial: "SERIAL_RIGHT"),
            MakeMon("EDID:DEL:40E8:SERIAL_LEFT", @"\\.\DISPLAY2", 1920, 0, 1920, 1080, false, serial: "SERIAL_LEFT")
        };

        var matched = MonitorMatcher.MatchMonitors(live, saved);
        Assert(matched.Count == 2, "Both identical models must match uniquely.");
        Assert(matched[live[0]].SerialNumber == "SERIAL_RIGHT", "Right monitor matched wrong serial.");
        Assert(matched[live[1]].SerialNumber == "SERIAL_LEFT", "Left monitor matched wrong serial.");
    }

    private static void TestMultiProfileAutoMatch()
    {
        var deskProfile = new DisplayProfile
        {
            Id = "desk",
            Name = "Desk 2x",
            AutoMatch = true,
            Monitors =
            [
                new ProfileMonitorEntry { HardwareKey = "EDID:AUS:242A:S1", X = 0, Y = 0, Width = 1920, Height = 1080, IsPrimary = true },
                new ProfileMonitorEntry { HardwareKey = "EDID:DEL:40E8:S2", X = -1920, Y = 0, Width = 1920, Height = 1080, IsPrimary = false }
            ]
        };

        var singleProfile = new DisplayProfile
        {
            Id = "single",
            Name = "Single ASUS",
            AutoMatch = true,
            Monitors =
            [
                new ProfileMonitorEntry { HardwareKey = "EDID:AUS:242A:S1", X = 0, Y = 0, Width = 1920, Height = 1080, IsPrimary = true }
            ]
        };

        var liveSingle = new List<MonitorInfo>
        {
            MakeMon("EDID:AUS:242A:S1", @"\\.\DISPLAY1", 0, 0, 1920, 1080, true)
        };

        var picked = MonitorMatcher.FindMatchingProfile(liveSingle, [deskProfile, singleProfile], "desk", allowAutoMatch: true);
        Assert(picked?.Id == "single", $"Expected auto-match to select 'single', got '{picked?.Id}'.");

        var unknownTv = new List<MonitorInfo>
        {
            MakeMon("EDID:SAM:9999:TV1", @"\\.\DISPLAY1", 0, 0, 3840, 2160, true)
        };
        var none = MonitorMatcher.FindMatchingProfile(unknownTv, [deskProfile, singleProfile], "desk", allowAutoMatch: true);
        Assert(none == null, "Unknown hardware should return null (preventing infinite retry loop).");
    }

    private static void TestProfileMatchCheck()
    {
        var profile = new DisplayProfile
        {
            Id = "p1",
            Name = "P1",
            Monitors =
            [
                new ProfileMonitorEntry { HardwareKey = "K1", X = 0, Y = 0, Width = 1920, Height = 1080, RefreshRateHz = 165, Orientation = MonitorOrientation.Landscape, IsPrimary = true }
            ]
        };

        var live164 = new List<MonitorInfo> { MakeMon("K1", @"\\.\DISPLAY1", 0, 0, 1920, 1080, true, hz: 164) };
        Assert(MonitorMatcher.DoesCurrentMatchProfile(live164, profile, true), "±1 Hz tolerance should match.");

        var live60 = new List<MonitorInfo> { MakeMon("K1", @"\\.\DISPLAY1", 0, 0, 1920, 1080, true, hz: 60) };
        Assert(!MonitorMatcher.DoesCurrentMatchProfile(live60, profile, true), "60 Hz vs 165 Hz must not match.");
    }

    private static void TestProfileStoreAndLegacyImport()
    {
        string tmp = Path.Combine(Path.GetTempPath(), "dm2_test_" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ProfileStore(Path.Combine(tmp, "profiles"), Path.Combine(tmp, "settings.json"));
            var mons = new List<MonitorInfo>
            {
                MakeMon("EDID:AUS:242A:S1", @"\\.\DISPLAY1", 0, 0, 1920, 1080, true, hz: 165),
                MakeMon("EDID:DEL:40E8:S2", @"\\.\DISPLAY2", -1920, 0, 1920, 1080, false, hz: 60)
            };

            var saved = store.SaveProfile("My Desk", mons);
            var all = store.LoadAllProfiles();
            Assert(all.Count == 1 && all[0].Name == "My Desk" && all[0].Monitors.Count == 2, "Profile save/load failed.");

            // Test legacy v1 import
            string legacyFile = Path.Combine(tmp, "legacy_default.json");
            File.WriteAllText(legacyFile, """
                {
                  "version": 1,
                  "monitors": [
                    { "name": "\\\\.\\DISPLAY1", "x": 0, "y": 0, "width": 1920, "height": 1080, "primary": true },
                    { "name": "\\\\.\\DISPLAY2", "x": -1920, "y": 0, "width": 1920, "height": 1080, "primary": false }
                  ]
                }
                """);
            var imported = store.ImportLegacyV1Profile(legacyFile, mons, "Imported");
            Assert(imported != null && imported.Monitors.Count == 2, "Legacy v1 import failed.");
            Assert(imported!.Monitors[0].HardwareKey == "EDID:AUS:242A:S1", "Legacy import should enrich EDID HardwareKey.");

            Assert(store.DeleteProfile(saved.Id), "Profile delete failed.");
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }
    }

    private static void TestUpdateVersionComparison()
    {
        Assert(DisplayMapper2.Core.SystemServices.UpdateService.IsNewerVersion("v2.1", "2.0.2"), "v2.1 should be newer than 2.0.2");
        Assert(DisplayMapper2.Core.SystemServices.UpdateService.IsNewerVersion("v2.0.2", "2.0.1"), "v2.0.2 should be newer than 2.0.1");
        Assert(DisplayMapper2.Core.SystemServices.UpdateService.IsNewerVersion("2.0.3", "2.0.2"), "2.0.3 should be newer than 2.0.2");
        Assert(!DisplayMapper2.Core.SystemServices.UpdateService.IsNewerVersion("v2.0.2", "2.0.2"), "v2.0.2 should equal 2.0.2");
        Assert(!DisplayMapper2.Core.SystemServices.UpdateService.IsNewerVersion("v2.0.1", "2.0.2"), "v2.0.1 should not be newer than 2.0.2");
        Assert(!DisplayMapper2.Core.SystemServices.UpdateService.IsNewerVersion("1.9.0", "2.0.2"), "1.9.0 should not be newer than 2.0.2");
    }

    private static MonitorInfo MakeMon(
        string hwKey, string gdi, int x, int y, int w, int h, bool isPrimary, int hz = 60, string serial = "")
        => new()
        {
            HardwareKey = hwKey,
            GdiDeviceName = gdi,
            FriendlyName = hwKey,
            SerialNumber = serial,
            X = x,
            Y = y,
            Width = w,
            Height = h,
            RefreshRateHz = hz,
            IsPrimary = isPrimary
        };
}
