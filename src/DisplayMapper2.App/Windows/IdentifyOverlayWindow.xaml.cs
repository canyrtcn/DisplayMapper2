using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using DisplayMapper2.Core.Models;

namespace DisplayMapper2.App.Windows;

public partial class IdentifyOverlayWindow : Window
{
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOACTIVATE = 0x0010;
    private static readonly IntPtr HWND_TOPMOST = new(-1);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    private readonly MonitorInfo _monitor;

    public IdentifyOverlayWindow(MonitorInfo monitor, int durationMs = 2400)
    {
        InitializeComponent();
        _monitor = monitor;

        IndexText.Text = monitor.DisplayIndex.ToString();
        NameText.Text = monitor.FriendlyName;

        string hz = monitor.RefreshRateHz > 0 ? $" • {monitor.RefreshRateHz} Hz" : "";
        string primary = monitor.IsPrimary ? " • PRIMARY" : "";
        DetailsText.Text = $"{monitor.Width} × {monitor.Height}{hz}{primary}";

        SourceInitialized += (_, _) => PositionAtPhysicalCenter();

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(durationMs) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            Close();
        };
        timer.Start();
    }

    private void PositionAtPhysicalCenter()
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        var source = PresentationSource.FromVisual(this);
        double scaleX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double scaleY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

        int physW = (int)Math.Round(Width * scaleX);
        int physH = (int)Math.Round(Height * scaleY);

        int centerX = _monitor.X + (_monitor.Width - physW) / 2;
        int centerY = _monitor.Y + (_monitor.Height - physH) / 2;

        SetWindowPos(hwnd, HWND_TOPMOST, centerX, centerY, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
    }
}
