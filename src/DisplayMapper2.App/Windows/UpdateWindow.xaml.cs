using System.Diagnostics;
using System.Windows;
using DisplayMapper2.App.Themes;
using DisplayMapper2.Core.SystemServices;

namespace DisplayMapper2.App.Windows;

public partial class UpdateWindow : Window
{
    private UpdateCheckResult? _result;
    private readonly CancellationTokenSource _cts = new();

    public UpdateWindow(UpdateCheckResult? preloaded = null)
    {
        InitializeComponent();
        _result = preloaded;
        SourceInitialized += (_, _) => ThemeManager.ApplyWindowChrome(this);
        Loaded += OnLoaded;
        Closed += (_, _) => _cts.Cancel();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_result == null)
        {
            _result = await UpdateService.CheckForUpdatesAsync(_cts.Token);
        }
        RenderResult(_result);
    }

    private void RenderResult(UpdateCheckResult res)
    {
        VersionSummaryText.Text = $"Current: v{res.CurrentVersion}  •  Latest: v{res.LatestVersion}";

        switch (res.Status)
        {
            case UpdateCheckStatus.UpdateAvailable:
                HeadlineText.Text = $"New update available (v{res.LatestVersion})";
                NotesText.Text = string.IsNullOrWhiteSpace(res.ReleaseNotes)
                    ? $"{res.ReleaseName}\n\nReady to download and install."
                    : res.ReleaseNotes;
                InstallButton.Visibility = !string.IsNullOrWhiteSpace(res.DownloadUrl)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
                break;

            case UpdateCheckStatus.UpToDate:
                HeadlineText.Text = "You are up to date";
                NotesText.Text = res.Message;
                InstallButton.Visibility = Visibility.Collapsed;
                break;

            case UpdateCheckStatus.NoReleasesYet:
                HeadlineText.Text = "No GitHub releases published yet";
                NotesText.Text = $"{res.Message}\n\nOnce a release ZIP is published to GitHub Releases, DisplayMapper 2 will detect and install updates automatically.";
                InstallButton.Visibility = Visibility.Collapsed;
                break;

            default:
                HeadlineText.Text = "Could not check for updates";
                NotesText.Text = res.Message;
                InstallButton.Visibility = Visibility.Collapsed;
                break;
        }
    }

    private async void OnInstallClick(object sender, RoutedEventArgs e)
    {
        if (_result == null || string.IsNullOrWhiteSpace(_result.DownloadUrl))
            return;

        InstallButton.IsEnabled = false;
        CloseButton.IsEnabled = false;
        ProgressPanel.Visibility = Visibility.Visible;

        var progress = new Progress<double>(pct =>
        {
            DownloadProgressBar.Value = pct * 100.0;
            ProgressLabel.Text = pct < 1.0
                ? $"Downloading {_result.AssetName}... {(int)(pct * 100)}%"
                : "Extracting and preparing update...";
        });

        try
        {
            await UpdateService.DownloadAndLaunchUpdaterAsync(_result, progress, _cts.Token);
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            InstallButton.IsEnabled = true;
            CloseButton.IsEnabled = true;
            ProgressLabel.Text = $"Update failed: {ex.Message}";
            MessageBox.Show(this, $"Failed to install update:\n{ex.Message}", "DisplayMapper 2", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnOpenGitHubClick(object sender, RoutedEventArgs e)
    {
        try
        {
            string url = _result?.HtmlUrl ?? UpdateService.ReleasesPageUrl;
            Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
        }
        catch { }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
