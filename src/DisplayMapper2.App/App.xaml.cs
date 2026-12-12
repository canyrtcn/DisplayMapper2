using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DisplayMapper2.App.Themes;
using DisplayMapper2.Core.Storage;

namespace DisplayMapper2.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        AppPaths.EnsureDirectories();

        var logger = new AppLogger(AppPaths.AppLogPath);
        DispatcherUnhandledException += (_, args) =>
        {
            logger.Error("Unhandled UI exception", args.Exception);
            MessageBox.Show(
                $"An unexpected error occurred:\n{args.Exception.Message}",
                "DisplayMapper 2",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            args.Handled = true;
        };

        var store = new ProfileStore();
        var settings = store.LoadSettings();

        string theme = settings.Theme;
        string? previewOut = null;
        bool demoMode = false;
        int demoCount = 2;
        for (int i = 0; i < e.Args.Length; i++)
        {
            if (e.Args[i].Equals("--preview-light", StringComparison.OrdinalIgnoreCase) && i + 1 < e.Args.Length)
            {
                theme = "Light";
                previewOut = e.Args[++i];
            }
            else if (e.Args[i].Equals("--preview-dark", StringComparison.OrdinalIgnoreCase) && i + 1 < e.Args.Length)
            {
                theme = "Dark";
                previewOut = e.Args[++i];
            }
            else if (e.Args[i].Equals("--demo-light", StringComparison.OrdinalIgnoreCase) && i + 1 < e.Args.Length)
            {
                theme = "Light";
                demoMode = true;
                previewOut = e.Args[++i];
            }
            else if (e.Args[i].Equals("--demo-dark", StringComparison.OrdinalIgnoreCase) && i + 1 < e.Args.Length)
            {
                theme = "Dark";
                demoMode = true;
                previewOut = e.Args[++i];
            }
            else if (e.Args[i].Equals("--demo4-dark", StringComparison.OrdinalIgnoreCase) && i + 1 < e.Args.Length)
            {
                theme = "Dark";
                demoMode = true;
                demoCount = 4;
                previewOut = e.Args[++i];
            }
        }

        ThemeManager.ApplyTheme(theme);

        if (!string.IsNullOrWhiteSpace(previewOut))
        {
            var win = new MainWindow(demoMode, demoCount);
            win.ShowActivated = false;
            win.ContentRendered += (_, _) =>
            {
                Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
                {
                    try
                    {
                        var dpi = VisualTreeHelper.GetDpi(win);
                        var content = (FrameworkElement)win.Content;
                        int pxW = Math.Max(1, (int)Math.Round(content.ActualWidth * dpi.DpiScaleX));
                        int pxH = Math.Max(1, (int)Math.Round(content.ActualHeight * dpi.DpiScaleY));
                        var rtb = new RenderTargetBitmap(pxW, pxH, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
                        rtb.Render(win);

                        var encoder = new PngBitmapEncoder();
                        encoder.Frames.Add(BitmapFrame.Create(rtb));
                        Directory.CreateDirectory(Path.GetDirectoryName(previewOut)!);
                        using var fs = File.Create(previewOut);
                        encoder.Save(fs);
                    }
                    finally
                    {
                        Shutdown(0);
                    }
                });
            };
            win.Show();
            return;
        }

        var mainWin = new MainWindow();
        mainWin.Show();
    }
}
