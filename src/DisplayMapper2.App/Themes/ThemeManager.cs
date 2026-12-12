using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace DisplayMapper2.App.Themes;

public static class ThemeManager
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_ROUND = 2;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public static bool IsDark { get; private set; }

    public static bool IsWindowsSystemDarkMode()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", writable: false);
            if (key?.GetValue("AppsUseLightTheme") is int val)
                return val == 0;
        }
        catch
        {
            // Fallback to Light if registry unavailable
        }
        return false;
    }

    public static void ApplyTheme(string? themeName)
    {
        bool dark = string.Equals(themeName, "Dark", StringComparison.OrdinalIgnoreCase)
            || ((string.IsNullOrWhiteSpace(themeName) || string.Equals(themeName, "System", StringComparison.OrdinalIgnoreCase))
                && IsWindowsSystemDarkMode());
        IsDark = dark;

        var res = Application.Current.Resources;

        if (dark)
        {
            // Sleek neutral Carbon-Black & Charcoal-Gray palette (Windows 11 native feel, zero blue/slate wash)
            SetBrush(res, "WindowBgBrush", "#0A0A0B");
            SetBrush(res, "PanelBgBrush", "#121214");
            SetBrush(res, "PanelBorderBrush", "#232327");
            SetBrush(res, "InnerSectionBgBrush", "#18181B");
            SetBrush(res, "InnerSectionBorderBrush", "#27272A");

            SetBrush(res, "TextPrimaryBrush", "#F4F4F5");
            SetBrush(res, "TextSecondaryBrush", "#A1A1AA");
            SetBrush(res, "TextMutedBrush", "#71717A");

            SetBrush(res, "ControlBgBrush", "#202024");
            SetBrush(res, "ControlBorderBrush", "#323238");
            SetBrush(res, "ControlHoverBgBrush", "#2A2A30");
            SetBrush(res, "ControlHoverBorderBrush", "#45454D");

            SetBrush(res, "SuccessBgBrush", "#122119");
            SetBrush(res, "SuccessBorderBrush", "#1E3A2B");
            SetBrush(res, "SuccessTextBrush", "#86EFAC");

            SetBrush(res, "AccentBgBrush", "#171C28");
            SetBrush(res, "AccentBorderBrush", "#273452");
            SetBrush(res, "AccentTextBrush", "#93C5FD");

            SetBrush(res, "WarningBgBrush", "#241A12");
            SetBrush(res, "WarningBorderBrush", "#3F2B1B");
            SetBrush(res, "WarningTextBrush", "#FDBA74");

            SetBrush(res, "DangerBgBrush", "#251416");
            SetBrush(res, "DangerBorderBrush", "#422024");
            SetBrush(res, "DangerTextBrush", "#FCA5A5");

            SetBrush(res, "CanvasBgBrush", "#0D0D0F");
            SetBrush(res, "CanvasGridBrush", "#18181C");
            SetBrush(res, "MonitorCardBgBrush", "#1A1A1E");
            SetBrush(res, "MonitorCardBorderBrush", "#2E2E34");
            SetBrush(res, "MonitorCardSelectedBorderBrush", "#E4E4E7");
            SetBrush(res, "MonitorPrimaryBgBrush", "#171B22");
            SetBrush(res, "MonitorPrimaryBorderBrush", "#3B82F6");
        }
        else
        {
            SetBrush(res, "WindowBgBrush", "#F1F5F9");
            SetBrush(res, "PanelBgBrush", "#FFFFFF");
            SetBrush(res, "PanelBorderBrush", "#E2E8F0");
            SetBrush(res, "InnerSectionBgBrush", "#F8FAFC");
            SetBrush(res, "InnerSectionBorderBrush", "#E2E8F0");

            SetBrush(res, "TextPrimaryBrush", "#0F172A");
            SetBrush(res, "TextSecondaryBrush", "#475569");
            SetBrush(res, "TextMutedBrush", "#64748B");

            SetBrush(res, "ControlBgBrush", "#FFFFFF");
            SetBrush(res, "ControlBorderBrush", "#CBD5E1");
            SetBrush(res, "ControlHoverBgBrush", "#F8FAFC");
            SetBrush(res, "ControlHoverBorderBrush", "#94A3B8");

            SetBrush(res, "SuccessBgBrush", "#ECFDF5");
            SetBrush(res, "SuccessBorderBrush", "#A7F3D0");
            SetBrush(res, "SuccessTextBrush", "#166534");

            SetBrush(res, "AccentBgBrush", "#EEF2FF");
            SetBrush(res, "AccentBorderBrush", "#C7D2FE");
            SetBrush(res, "AccentTextBrush", "#3730A3");

            SetBrush(res, "WarningBgBrush", "#FFF7ED");
            SetBrush(res, "WarningBorderBrush", "#FED7AA");
            SetBrush(res, "WarningTextBrush", "#9A3412");

            SetBrush(res, "DangerBgBrush", "#FEF2F2");
            SetBrush(res, "DangerBorderBrush", "#FECACA");
            SetBrush(res, "DangerTextBrush", "#991B1B");

            SetBrush(res, "CanvasBgBrush", "#F8FAFC");
            SetBrush(res, "CanvasGridBrush", "#E9EFF6");
            SetBrush(res, "MonitorCardBgBrush", "#FFFFFF");
            SetBrush(res, "MonitorCardBorderBrush", "#CBD5E1");
            SetBrush(res, "MonitorCardSelectedBorderBrush", "#0F172A");
            SetBrush(res, "MonitorPrimaryBgBrush", "#EFF6FF");
            SetBrush(res, "MonitorPrimaryBorderBrush", "#2563EB");
        }

        foreach (Window win in Application.Current.Windows)
        {
            ApplyWindowChrome(win, dark);
        }
    }

    public static void ApplyWindowChrome(Window window, bool? forceDark = null)
    {
        try
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero)
                return;

            int darkVal = (forceDark ?? IsDark) ? 1 : 0;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkVal, sizeof(int));

            int roundVal = DWMWCP_ROUND;
            DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref roundVal, sizeof(int));
        }
        catch
        {
            // Safe ignore on older Windows builds
        }
    }

    private static void SetBrush(ResourceDictionary res, string key, string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        res[key] = brush;
    }
}
