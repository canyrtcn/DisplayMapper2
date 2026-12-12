using System.Diagnostics;
using System.IO;
using System.Windows;
using DisplayMapper2.App.Themes;
using DisplayMapper2.Core.Storage;

namespace DisplayMapper2.App.Windows;

public partial class LogViewerWindow : Window
{
    private readonly string _logPath;

    public LogViewerWindow(string logPath)
    {
        InitializeComponent();
        _logPath = logPath;
        PathText.Text = logPath;
        SourceInitialized += (_, _) => ThemeManager.ApplyWindowChrome(this);
        LoadLogs();
    }

    private void LoadLogs()
    {
        LogTextBox.Text = AppLogger.ReadRecentLines(_logPath, 250);
        LogTextBox.ScrollToEnd();
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e) => LoadLogs();

    private void OnOpenExternalClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (File.Exists(_logPath))
            {
                Process.Start(new ProcessStartInfo { FileName = _logPath, UseShellExecute = true });
            }
        }
        catch { }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
