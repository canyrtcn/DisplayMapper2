using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using DisplayMapper2.App.Themes;
using DisplayMapper2.App.Windows;
using DisplayMapper2.Core.Engine;
using DisplayMapper2.Core.Models;
using DisplayMapper2.Core.Storage;
using DisplayMapper2.Core.SystemServices;

namespace DisplayMapper2.App;

public partial class MainWindow : Window
{
    private const int WM_DISPLAYCHANGE = 0x007E;

    private readonly ProfileStore _store = new();
    private readonly AppLogger _logger = new(AppPaths.AppLogPath);
    private readonly DispatcherTimer _agentPollTimer;
    private readonly Dictionary<string, List<DisplayModeOption>> _modesCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly bool _demoMode;
    private readonly int _demoCount;

    private AppSettings _settings = new();
    private List<DisplayProfile> _profiles = [];
    private List<DisplayModeOption> _selectedSupportedModes = [];
    private UpdateCheckResult? _latestUpdateResult;
    private bool _suppressUiEvents;
    private bool _hasUnappliedEdits;
    private long _ignoreDisplayChangeUntil;

    private static readonly (string Label, MonitorOrientation Value)[] OrientationOptions =
    [
        ("Landscape (0°)", MonitorOrientation.Landscape),
        ("Portrait (90°)", MonitorOrientation.Portrait),
        ("Landscape Flipped (180°)", MonitorOrientation.LandscapeFlipped),
        ("Portrait Flipped (270°)", MonitorOrientation.PortraitFlipped)
    ];

    public MainWindow(bool demoMode = false, int demoCount = 2)
    {
        InitializeComponent();
        _demoMode = demoMode;
        _demoCount = demoCount;

        OrientationCombo.ItemsSource = OrientationOptions.Select(o => o.Label).ToList();

        LayoutCanvas.SelectionChanged += (_, m) => UpdateSelectedMonitorInspector(m);
        LayoutCanvas.MonitorPositionChanged += (_, m) => UpdatePositionLabelOnly(m);
        LayoutCanvas.LayoutEdited += (_, _) => SetDirty(true);

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;

        // Ultra-lightweight 2s timer: ONLY checks Named Mutex (<0.02 ms), NEVER spawns schtasks.exe!
        _agentPollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _agentPollTimer.Tick += (_, _) => UpdateAgentRunningIndicator();
        if (!_demoMode)
            _agentPollTimer.Start();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        ThemeManager.ApplyWindowChrome(this);
        if (!_demoMode && PresentationSource.FromVisual(this) is HwndSource source)
        {
            source.AddHook(WndProcHook);
        }
    }

    private IntPtr WndProcHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_DISPLAYCHANGE && Environment.TickCount64 >= _ignoreDisplayChangeUntil)
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (!_hasUnappliedEdits)
                {
                    RefreshFromWindows("Display configuration updated by Windows.");
                }
                else
                {
                    SetStatus("Windows display change detected (click Refresh to discard local edits).");
                }
            });
        }
        return IntPtr.Zero;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_demoMode)
        {
            PopulateAnonymizedDemoState();
            UpdateThemeButtonLabel();
            return;
        }

        LoadSettingsIntoUi();
        RefreshFromWindows("Loaded live displays via Windows CCD.");
        ReloadProfilesList();
        UpdateAgentRunningIndicator();
        _ = RefreshStartupStatusAsync();
        UpdateThemeButtonLabel();

        if (_settings.CheckUpdatesOnStartup)
        {
            _ = CheckUpdatesQuietlyAsync();
        }
    }

    private void PopulateAnonymizedDemoState()
    {
        List<MonitorInfo> demoMonitors;
        if (_demoCount == 4)
        {
            demoMonitors =
            [
                new()
                {
                    DisplayIndex = 1, GdiDeviceName = @"\\.\DISPLAY1", FriendlyName = "LG UltraGear 27GP950",
                    HardwareKey = "EDID:LGD:950A:DEMO0001", X = 0, Y = 0, Width = 2560, Height = 1440,
                    RefreshRateHz = 165, Orientation = MonitorOrientation.Landscape, IsPrimary = true
                },
                new()
                {
                    DisplayIndex = 2, GdiDeviceName = @"\\.\DISPLAY2", FriendlyName = "DELL U2723QE (Vertical)",
                    HardwareKey = "EDID:DEL:2723:DEMO0002", X = -1080, Y = -240, Width = 1080, Height = 1920,
                    RefreshRateHz = 60, Orientation = MonitorOrientation.Portrait, IsPrimary = false
                },
                new()
                {
                    DisplayIndex = 3, GdiDeviceName = @"\\.\DISPLAY3", FriendlyName = "ASUS ProArt PA278QV",
                    HardwareKey = "EDID:AUS:278Q:DEMO0003", X = 2560, Y = 180, Width = 1920, Height = 1080,
                    RefreshRateHz = 144, Orientation = MonitorOrientation.Landscape, IsPrimary = false
                },
                new()
                {
                    DisplayIndex = 4, GdiDeviceName = @"\\.\DISPLAY4", FriendlyName = "BenQ PD2705U (Top)",
                    HardwareKey = "EDID:BNQ:2705:DEMO0004", X = 320, Y = -1080, Width = 1920, Height = 1080,
                    RefreshRateHz = 60, Orientation = MonitorOrientation.Landscape, IsPrimary = false
                }
            ];
            _modesCache[@"\\.\DISPLAY1"] = [new(2560, 1440, 165), new(2560, 1440, 144), new(1920, 1080, 165)];
            _modesCache[@"\\.\DISPLAY2"] = [new(1920, 1080, 60)];
            _modesCache[@"\\.\DISPLAY3"] = [new(1920, 1080, 144), new(1920, 1080, 60)];
            _modesCache[@"\\.\DISPLAY4"] = [new(1920, 1080, 60)];
        }
        else
        {
            demoMonitors =
            [
                new()
                {
                    DisplayIndex = 1, GdiDeviceName = @"\\.\DISPLAY1", FriendlyName = "ASUS ProArt PA278QV",
                    ManufacturerCode = "AUS", ProductCode = "278Q", SerialNumber = "DEMO0001",
                    HardwareKey = "EDID:AUS:278Q:DEMO0001", X = 0, Y = 0, Width = 2560, Height = 1440,
                    RefreshRateHz = 165, Orientation = MonitorOrientation.Landscape, IsPrimary = true
                },
                new()
                {
                    DisplayIndex = 2, GdiDeviceName = @"\\.\DISPLAY2", FriendlyName = "DELL UltraSharp U2723QE",
                    ManufacturerCode = "DEL", ProductCode = "2723", SerialNumber = "DEMO0002",
                    HardwareKey = "EDID:DEL:2723:DEMO0002", X = -1920, Y = 180, Width = 1920, Height = 1080,
                    RefreshRateHz = 60, Orientation = MonitorOrientation.Landscape, IsPrimary = false
                }
            ];
            _modesCache[@"\\.\DISPLAY1"] = [new(2560, 1440, 165), new(2560, 1440, 144), new(2560, 1440, 60), new(1920, 1080, 165)];
            _modesCache[@"\\.\DISPLAY2"] = [new(1920, 1080, 60), new(1920, 1080, 75)];
        }

        LayoutCanvas.SetMonitors(demoMonitors, preserveSelection: false);
        MonitorSummaryText.Text = $"{demoMonitors.Count} active displays";

        string profName = _demoCount == 4 ? "Studio 4-Monitor" : "Desk Dual-Monitor";
        var demoProfile = new DisplayProfile
        {
            Id = _demoCount == 4 ? "studio-quad" : "desk-dual",
            Name = profName,
            AutoMatch = true,
            Monitors = demoMonitors.Select(MonitorMatcher.ToProfileEntry).ToList()
        };

        _suppressUiEvents = true;
        _profiles = [demoProfile];
        ProfileCombo.ItemsSource = _profiles;
        ProfileCombo.SelectedItem = demoProfile;
        AutoMatchCheckBox.IsChecked = true;
        TriggerLogonCheck.IsChecked = true;
        TriggerUnlockCheck.IsChecked = true;
        TriggerWakeCheck.IsChecked = true;
        TriggerDisplayChangeCheck.IsChecked = true;
        ImportV1Button.Visibility = Visibility.Collapsed;
        _suppressUiEvents = false;

        UpdateProfileMatchIndicator();

        AgentStatusDot.Fill = new SolidColorBrush(Color.FromRgb(16, 185, 129));
        AgentStatusText.Text = "Running";
        StartAgentButton.IsEnabled = false;
        StopAgentButton.IsEnabled = true;
        StartupStatusText.Text = "Startup: Instant Logon Task (0s delay)";
        EnableStartupButton.IsEnabled = false;
        DisableStartupButton.IsEnabled = true;
        SetStatus($"Applied '{profName}' atomically via Windows CCD in 11 ms.");
    }

    private void LoadSettingsIntoUi()
    {
        _suppressUiEvents = true;
        try
        {
            _settings = _store.LoadSettings();
            AutoMatchCheckBox.IsChecked = _settings.AutoMatchProfiles;
            TriggerLogonCheck.IsChecked = _settings.ApplyAtLogon;
            TriggerUnlockCheck.IsChecked = _settings.ApplyOnUnlock;
            TriggerWakeCheck.IsChecked = _settings.ApplyOnWake;
            TriggerDisplayChangeCheck.IsChecked = _settings.ApplyOnDisplayChange;
            ShowTrayIconCheck.IsChecked = _settings.ShowTrayIcon;
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void RefreshFromWindows(string statusMessage)
    {
        try
        {
            _modesCache.Clear();
            var monitors = DisplayDiscovery.GetActiveMonitors();
            LayoutCanvas.SetMonitors(monitors, preserveSelection: true);
            SetDirty(false);
            MonitorSummaryText.Text = $"{monitors.Count} active display(s)";
            UpdateProfileMatchIndicator();
            SetStatus(statusMessage);
        }
        catch (Exception ex)
        {
            _logger.Error("RefreshFromWindows failed", ex);
            SetStatus($"Failed to query displays: {ex.Message}");
        }
    }

    private void UpdatePositionLabelOnly(MonitorInfo m)
    {
        if (LayoutCanvas.SelectedMonitor != null &&
            string.Equals(LayoutCanvas.SelectedMonitor.HardwareKey, m.HardwareKey, StringComparison.OrdinalIgnoreCase))
        {
            SelectedDeviceTag.Text = $"{m.ShortGdiName} • ({m.X}, {m.Y})";
        }
    }

    private void UpdateQuickAlignButtons(MonitorInfo? m)
    {
        bool canAlign = m != null && !m.IsPrimary && LayoutCanvas.Monitors.Count > 1;
        AlignTopBtn.IsEnabled = canAlign;
        AlignCenterBtn.IsEnabled = canAlign;
        AlignBottomBtn.IsEnabled = canAlign;
        FlipSideBtn.IsEnabled = canAlign;
    }

    private void UpdateSelectedMonitorInspector(MonitorInfo? m)
    {
        _suppressUiEvents = true;
        try
        {
            UpdateQuickAlignButtons(m);

            if (m == null)
            {
                SelectedNameText.Text = "No monitor selected";
                SelectedDeviceTag.Text = string.Empty;
                SelectedHardwareText.Text = "Click a monitor card to inspect or configure.";
                ResolutionCombo.ItemsSource = null;
                RefreshCombo.ItemsSource = null;
                ResolutionCombo.IsEnabled = false;
                RefreshCombo.IsEnabled = false;
                OrientationCombo.IsEnabled = false;
                SetPrimaryButton.IsEnabled = false;
                return;
            }

            SelectedNameText.Text = $"#{m.DisplayIndex}  {m.FriendlyName}";
            SelectedDeviceTag.Text = $"{m.ShortGdiName} • ({m.X}, {m.Y})";
            SelectedHardwareText.Text = m.HardwareKey;
            SelectedHardwareText.ToolTip = $"Hardware Key: {m.HardwareKey}\nPath: {m.InstanceId}";

            SetPrimaryButton.IsEnabled = !m.IsPrimary;

            // Use cached supported modes so clicking between monitors is 0 ms instant
            if (!_modesCache.TryGetValue(m.GdiDeviceName, out var cachedModes))
            {
                cachedModes = DisplayDiscovery.GetSupportedModes(m.GdiDeviceName);
                _modesCache[m.GdiDeviceName] = cachedModes;
            }
            _selectedSupportedModes = cachedModes;

            bool isPortrait = m.Orientation is MonitorOrientation.Portrait or MonitorOrientation.PortraitFlipped;

            var uniqueResolutions = _selectedSupportedModes
                .Select(o => (W: o.Width, H: o.Height))
                .Distinct()
                .ToList();

            int curNativeW = isPortrait ? m.Height : m.Width;
            int curNativeH = isPortrait ? m.Width : m.Height;
            if (curNativeW > 0 && curNativeH > 0 && !uniqueResolutions.Any(r => r.W == curNativeW && r.H == curNativeH))
            {
                uniqueResolutions.Insert(0, (curNativeW, curNativeH));
            }

            var resLabels = uniqueResolutions.Select(r => $"{r.W} × {r.H}").ToList();
            ResolutionCombo.ItemsSource = resLabels;
            ResolutionCombo.IsEnabled = resLabels.Count > 0;
            string currentResLabel = $"{curNativeW} × {curNativeH}";
            ResolutionCombo.SelectedItem = resLabels.FirstOrDefault(r => r == currentResLabel) ?? resLabels.FirstOrDefault();

            PopulateRefreshRatesForResolution(curNativeW, curNativeH, m.RefreshRateHz);

            OrientationCombo.IsEnabled = true;
            int rotIdx = Array.FindIndex(OrientationOptions, o => o.Value == m.Orientation);
            OrientationCombo.SelectedIndex = rotIdx >= 0 ? rotIdx : 0;
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void PopulateRefreshRatesForResolution(int width, int height, int currentHz)
    {
        var rates = _selectedSupportedModes
            .Where(o => o.Width == width && o.Height == height)
            .Select(o => o.RefreshRateHz)
            .Distinct()
            .OrderByDescending(hz => hz)
            .ToList();

        if (currentHz > 0 && !rates.Contains(currentHz))
            rates.Add(currentHz);

        var labels = rates.Select(r => $"{r} Hz").ToList();
        RefreshCombo.ItemsSource = labels;
        RefreshCombo.IsEnabled = labels.Count > 0;

        string targetLabel = $"{currentHz} Hz";
        RefreshCombo.SelectedItem = labels.FirstOrDefault(l => l == targetLabel) ?? labels.FirstOrDefault();
    }

    private void OnResolutionSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || LayoutCanvas.SelectedMonitor == null || ResolutionCombo.SelectedItem is not string label)
            return;

        if (!TryParseResolution(label, out int w, out int h))
            return;

        var m = LayoutCanvas.SelectedMonitor;
        bool isPortrait = m.Orientation is MonitorOrientation.Portrait or MonitorOrientation.PortraitFlipped;
        m.Width = isPortrait ? h : w;
        m.Height = isPortrait ? w : h;

        _suppressUiEvents = true;
        PopulateRefreshRatesForResolution(w, h, m.RefreshRateHz);
        if (RefreshCombo.SelectedItem is string hzStr && int.TryParse(hzStr.Replace(" Hz", ""), out int newHz))
            m.RefreshRateHz = newHz;
        _suppressUiEvents = false;

        LayoutCanvas.NotifyMonitorPropertyEdited();
    }

    private void OnRefreshSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || LayoutCanvas.SelectedMonitor == null || RefreshCombo.SelectedItem is not string label)
            return;

        if (int.TryParse(label.Replace(" Hz", ""), out int hz))
        {
            LayoutCanvas.SelectedMonitor.RefreshRateHz = hz;
            LayoutCanvas.NotifyMonitorPropertyEdited();
        }
    }

    private void OnOrientationSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || LayoutCanvas.SelectedMonitor == null || OrientationCombo.SelectedIndex < 0)
            return;

        var m = LayoutCanvas.SelectedMonitor;
        var newOrientation = OrientationOptions[OrientationCombo.SelectedIndex].Value;
        bool wasPortrait = m.Orientation is MonitorOrientation.Portrait or MonitorOrientation.PortraitFlipped;
        bool nowPortrait = newOrientation is MonitorOrientation.Portrait or MonitorOrientation.PortraitFlipped;

        if (wasPortrait != nowPortrait)
        {
            (m.Width, m.Height) = (m.Height, m.Width);
        }

        m.Orientation = newOrientation;
        LayoutCanvas.NotifyMonitorPropertyEdited();
    }

    private void OnAlignTopClick(object sender, RoutedEventArgs e)
    {
        if (LayoutCanvas.QuickAlignSelected("top"))
            SetStatus("Aligned top edges with Primary.");
    }

    private void OnAlignCenterClick(object sender, RoutedEventArgs e)
    {
        if (LayoutCanvas.QuickAlignSelected("center"))
            SetStatus("Centered vertically against Primary.");
    }

    private void OnAlignBottomClick(object sender, RoutedEventArgs e)
    {
        if (LayoutCanvas.QuickAlignSelected("bottom"))
            SetStatus("Aligned bottom edges with Primary.");
    }

    private void OnFlipSideClick(object sender, RoutedEventArgs e)
    {
        if (LayoutCanvas.SwapSelectedSide())
            SetStatus("Flipped monitor to opposite side of Primary.");
    }

    private void OnSetPrimaryClick(object sender, RoutedEventArgs e)
    {
        if (LayoutCanvas.SelectedMonitor == null || LayoutCanvas.SelectedMonitor.IsPrimary)
            return;

        LayoutCanvas.SetSelectedAsPrimary();
        SetStatus($"\"{LayoutCanvas.SelectedMonitor?.FriendlyName}\" marked as Primary. Click Apply Layout to commit.");
    }

    private void OnApplyLayoutClick(object sender, RoutedEventArgs e)
    {
        ApplyMonitorsWithSafety(LayoutCanvas.Monitors);
    }

    private void ApplyMonitorsWithSafety(IReadOnlyList<MonitorInfo> targetMonitors)
    {
        List<MonitorInfo> previousLive;
        try
        {
            previousLive = DisplayDiscovery.GetActiveMonitors();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not read current monitors:\n{ex.Message}", "DisplayMapper 2", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        bool riskyChange = HasRiskyModeChange(previousLive, targetMonitors);

        _ignoreDisplayChangeUntil = Environment.TickCount64 + 3000;
        var res = DisplayApplyEngine.ApplyLayout(targetMonitors, applyResolutionAndRefresh: true);

        if (!res.Success)
        {
            _logger.Error($"ApplyLayout failed: {res.Message}");
            SetStatus($"Apply failed: {res.Message}");
            MessageBox.Show(this, $"Apply layout failed:\n{res.Message}", "DisplayMapper 2", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        if (riskyChange)
        {
            bool keep = ModernDialogs.ConfirmKeepDisplayChanges(this, seconds: 10);
            if (!keep)
            {
                _ignoreDisplayChangeUntil = Environment.TickCount64 + 3000;
                DisplayApplyEngine.ApplyLayout(previousLive, applyResolutionAndRefresh: true);
                RefreshFromWindows("Display changes reverted.");
                return;
            }
        }

        RefreshFromWindows($"Layout applied via {res.EngineUsed} in {res.ElapsedMilliseconds} ms.");
    }

    private static bool HasRiskyModeChange(IReadOnlyList<MonitorInfo> before, IReadOnlyList<MonitorInfo> after)
    {
        var matches = MonitorMatcher.MatchMonitors(before, after.Select(MonitorMatcher.ToProfileEntry).ToList());
        foreach (var (cur, next) in matches)
        {
            if (cur.Width != next.Width || cur.Height != next.Height || cur.Orientation != next.Orientation)
                return true;
            if (next.RefreshRateHz > 0 && Math.Abs(cur.RefreshRateHz - next.RefreshRateHz) > 2)
                return true;
        }
        return false;
    }

    private void ReloadProfilesList()
    {
        _suppressUiEvents = true;
        try
        {
            _profiles = _store.LoadAllProfiles();
            ProfileCombo.ItemsSource = _profiles;

            var selected = _profiles.FirstOrDefault(p =>
                string.Equals(p.Id, _settings.ActiveProfileId, StringComparison.OrdinalIgnoreCase))
                ?? _profiles.FirstOrDefault();

            ProfileCombo.SelectedItem = selected;
            LoadApplyProfileButton.IsEnabled = selected != null;
            DeleteProfileButton.IsEnabled = selected != null;

            bool showLegacyImport = _profiles.Count == 0 && File.Exists(AppPaths.LegacyV1DefaultProfilePath);
            ImportV1Button.Visibility = showLegacyImport ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            _suppressUiEvents = false;
        }

        UpdateProfileMatchIndicator();
    }

    private void UpdateProfileMatchIndicator()
    {
        if (ProfileCombo.SelectedItem is not DisplayProfile selected)
        {
            ProfileMatchBadge.Visibility = Visibility.Collapsed;
            return;
        }

        ProfileMatchBadge.Visibility = Visibility.Visible;
        bool matched = MonitorMatcher.IsExactHardwareSetMatch(LayoutCanvas.Monitors, selected);
        if (matched)
        {
            ProfileMatchText.Text = "Hardware Matched";
            ProfileMatchBadge.SetResourceReference(Border.BackgroundProperty, "SuccessBgBrush");
            ProfileMatchBadge.SetResourceReference(Border.BorderBrushProperty, "SuccessBorderBrush");
            ProfileMatchText.SetResourceReference(TextBlock.ForegroundProperty, "SuccessTextBrush");
        }
        else
        {
            ProfileMatchText.Text = "Different Displays";
            ProfileMatchBadge.SetResourceReference(Border.BackgroundProperty, "WarningBgBrush");
            ProfileMatchBadge.SetResourceReference(Border.BorderBrushProperty, "WarningBorderBrush");
            ProfileMatchText.SetResourceReference(TextBlock.ForegroundProperty, "WarningTextBrush");
        }
    }

    private void OnProfileSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents) return;

        if (ProfileCombo.SelectedItem is DisplayProfile p)
        {
            _settings.ActiveProfileId = p.Id;
            _store.SaveSettings(_settings);
            StartupManager.NotifyAgentReload();
            LoadApplyProfileButton.IsEnabled = true;
            DeleteProfileButton.IsEnabled = true;
        }
        UpdateProfileMatchIndicator();
    }

    private void OnSaveProfileClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var current = ProfileCombo.SelectedItem as DisplayProfile;
            string name = current?.Name ?? "Default";
            string id = current?.Id ?? "default";

            var saved = _store.SaveProfile(name, LayoutCanvas.Monitors, autoMatch: true, existingId: id);
            _settings.ActiveProfileId = saved.Id;
            _store.SaveSettings(_settings);
            StartupManager.NotifyAgentReload();

            ReloadProfilesList();
            SetStatus($"Profile \"{saved.Name}\" saved ({saved.Monitors.Count} displays with EDID hardware IDs).");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Save failed:\n{ex.Message}", "DisplayMapper 2", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnSaveProfileAsClick(object sender, RoutedEventArgs e)
    {
        string defaultName = LayoutCanvas.Monitors.Count == 1 ? "Single Monitor" : $"Setup ({LayoutCanvas.Monitors.Count} Displays)";
        string? name = ModernDialogs.PromptText(this, "Save Profile As", "Enter a name for this display profile:", defaultName);
        if (string.IsNullOrWhiteSpace(name))
            return;

        try
        {
            var saved = _store.SaveProfile(name, LayoutCanvas.Monitors, autoMatch: true);
            _settings.ActiveProfileId = saved.Id;
            _store.SaveSettings(_settings);
            StartupManager.NotifyAgentReload();

            ReloadProfilesList();
            SetStatus($"Created profile \"{saved.Name}\".");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Save failed:\n{ex.Message}", "DisplayMapper 2", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnLoadApplyProfileClick(object sender, RoutedEventArgs e)
    {
        if (ProfileCombo.SelectedItem is not DisplayProfile selected)
            return;

        try
        {
            var updated = MonitorMatcher.ApplyProfileToMonitors(LayoutCanvas.Monitors, selected, _settings.ApplyResolutionAndRefresh);
            LayoutCanvas.SetMonitors(updated, preserveSelection: true);
            ApplyMonitorsWithSafety(updated);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Load + Apply failed:\n{ex.Message}", "DisplayMapper 2", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnDeleteProfileClick(object sender, RoutedEventArgs e)
    {
        if (ProfileCombo.SelectedItem is not DisplayProfile selected)
            return;

        var confirm = MessageBox.Show(
            this,
            $"Delete profile \"{selected.Name}\"?",
            "DisplayMapper 2",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes)
            return;

        _store.DeleteProfile(selected.Id);
        StartupManager.NotifyAgentReload();
        ReloadProfilesList();
        SetStatus($"Deleted profile \"{selected.Name}\".");
    }

    private void OnImportV1Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var imported = _store.ImportLegacyV1Profile(
                AppPaths.LegacyV1DefaultProfilePath,
                LayoutCanvas.Monitors,
                "Default");

            if (imported == null)
            {
                SetStatus("No valid v1 profile found to import.");
                return;
            }

            _settings.ActiveProfileId = imported.Id;
            _store.SaveSettings(_settings);
            StartupManager.NotifyAgentReload();
            ReloadProfilesList();
            SetStatus("Imported v1 profile into DisplayMapper 2 (enriched with EDID hardware IDs).");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Import failed:\n{ex.Message}", "DisplayMapper 2", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnIdentifyClick(object sender, RoutedEventArgs e)
    {
        foreach (var m in LayoutCanvas.Monitors)
        {
            var overlay = new IdentifyOverlayWindow(m);
            overlay.Show();
        }
        SetStatus($"Identifying {LayoutCanvas.Monitors.Count} display(s)...");
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e)
    {
        RefreshFromWindows("Refreshed active monitors from Windows CCD.");
    }

    private async Task CheckUpdatesQuietlyAsync()
    {
        var res = await UpdateService.CheckForUpdatesAsync();
        if (res.Status == UpdateCheckStatus.UpdateAvailable)
        {
            _latestUpdateResult = res;
            await Dispatcher.InvokeAsync(() =>
            {
                UpdateAvailableBadge.Content = $"Update v{res.LatestVersion}";
                UpdateAvailableBadge.Visibility = Visibility.Visible;
            });
        }
    }

    private void OnCheckUpdatesClick(object sender, RoutedEventArgs e)
    {
        var win = new UpdateWindow(_latestUpdateResult) { Owner = this };
        win.ShowDialog();
    }

    private void OnToggleThemeClick(object sender, RoutedEventArgs e)
    {
        string next = ThemeManager.IsDark ? "Light" : "Dark";
        ThemeManager.ApplyTheme(next);
        if (!_demoMode)
        {
            _settings.Theme = next;
            _store.SaveSettings(_settings);
        }
        UpdateThemeButtonLabel();
        LayoutCanvas.InvalidateVisual();
    }

    private void UpdateThemeButtonLabel()
    {
        ThemeToggleButton.Content = ThemeManager.IsDark ? "Light" : "Dark";
    }

    private void OnSettingsChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || _demoMode) return;

        _settings.AutoMatchProfiles = AutoMatchCheckBox.IsChecked == true;
        _settings.ApplyAtLogon = TriggerLogonCheck.IsChecked == true;
        _settings.ApplyOnUnlock = TriggerUnlockCheck.IsChecked == true;
        _settings.ApplyOnWake = TriggerWakeCheck.IsChecked == true;
        _settings.ApplyOnDisplayChange = TriggerDisplayChangeCheck.IsChecked == true;
        _settings.ShowTrayIcon = ShowTrayIconCheck.IsChecked == true;

        _store.SaveSettings(_settings);
        StartupManager.NotifyAgentReload();
        SetStatus("Agent preferences saved.");
    }

    private void UpdateAgentRunningIndicator()
    {
        bool running = StartupManager.IsAgentRunning();
        AgentStatusDot.Fill = new SolidColorBrush(running ? Color.FromRgb(16, 185, 129) : Color.FromRgb(148, 163, 184));
        AgentStatusText.Text = running ? "Running" : "Stopped";
        StartAgentButton.IsEnabled = !running;
        StopAgentButton.IsEnabled = running;
    }

    private async Task RefreshStartupStatusAsync()
    {
        var startup = await Task.Run(StartupManager.GetStartupStatus);
        await Dispatcher.InvokeAsync(() =>
        {
            if (startup.IsEnabled)
            {
                string detail = startup.Method == "TaskScheduler"
                    ? "Instant Logon Task (0s delay)"
                    : "Registry Run Fallback";
                StartupStatusText.Text = startup.IsTargetValid
                    ? $"Startup: {detail}"
                    : $"Startup: {detail} (target missing!)";
            }
            else
            {
                StartupStatusText.Text = "Startup: Disabled";
            }

            EnableStartupButton.IsEnabled = !startup.IsEnabled || !startup.IsTargetValid;
            DisableStartupButton.IsEnabled = startup.IsEnabled;
        });
    }

    private void OnStartAgentClick(object sender, RoutedEventArgs e)
    {
        if (StartupManager.StartAgent(out string msg))
        {
            SetStatus(msg);
        }
        else
        {
            MessageBox.Show(this, msg, "DisplayMapper 2", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        t.Tick += (_, _) => { t.Stop(); UpdateAgentRunningIndicator(); };
        t.Start();
    }

    private void OnStopAgentClick(object sender, RoutedEventArgs e)
    {
        bool sent = StartupManager.StopAgent();
        SetStatus(sent ? "Stopped DisplayMapper2 background agent." : "Agent was not running.");

        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        t.Tick += (_, _) => { t.Stop(); UpdateAgentRunningIndicator(); };
        t.Start();
    }

    private async void OnEnableStartupClick(object sender, RoutedEventArgs e)
    {
        EnableStartupButton.IsEnabled = false;
        var (ok, _, msg) = await Task.Run(() => StartupManager.EnableFastLogonStartup());
        await RefreshStartupStatusAsync();
        SetStatus(msg);
        if (!ok)
            MessageBox.Show(this, msg, "DisplayMapper 2", MessageBoxButton.OK, MessageBoxImage.Error);
    }

    private async void OnDisableStartupClick(object sender, RoutedEventArgs e)
    {
        DisableStartupButton.IsEnabled = false;
        var (_, msg) = await Task.Run(StartupManager.DisableStartup);
        await RefreshStartupStatusAsync();
        SetStatus(msg);
    }

    private void OnViewLogsClick(object sender, RoutedEventArgs e)
    {
        var viewer = new LogViewerWindow(AppPaths.AgentLogPath) { Owner = this };
        viewer.ShowDialog();
    }

    private void SetDirty(bool dirty)
    {
        _hasUnappliedEdits = dirty;
        DirtyBadge.Visibility = dirty ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetStatus(string text)
    {
        StatusText.Text = text;
    }

    private static bool TryParseResolution(string label, out int w, out int h)
    {
        w = 0; h = 0;
        var parts = label.Split('×', 'x', 'X');
        if (parts.Length != 2) return false;
        return int.TryParse(parts[0].Trim(), out w) && int.TryParse(parts[1].Trim(), out h);
    }
}
