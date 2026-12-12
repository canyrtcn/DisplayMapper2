using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using DisplayMapper2.App.Themes;

namespace DisplayMapper2.App.Windows;

public static class ModernDialogs
{
    public static string? PromptText(Window owner, string title, string prompt, string defaultValue = "")
    {
        var win = new Window
        {
            Title = title,
            Width = 410,
            Height = 195,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = owner,
            Background = (Brush)Application.Current.FindResource("WindowBgBrush")
        };
        win.SourceInitialized += (_, _) => ThemeManager.ApplyWindowChrome(win);

        var root = new Grid { Margin = new Thickness(18) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var lbl = new TextBlock
        {
            Text = prompt,
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)Application.Current.FindResource("TextPrimaryBrush"),
            Margin = new Thickness(0, 0, 0, 10)
        };
        Grid.SetRow(lbl, 0);

        var tb = new TextBox
        {
            Text = defaultValue,
            Height = 36,
            FontSize = 13.5,
            Padding = new Thickness(10, 6, 10, 6),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        Grid.SetRow(tb, 1);

        var btnPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0)
        };
        Grid.SetRow(btnPanel, 3);

        string? result = null;
        var cancelBtn = new Button
        {
            Content = "Cancel",
            Width = 90,
            Style = (Style)Application.Current.FindResource("ModernButton"),
            Margin = new Thickness(0, 0, 8, 0),
            IsCancel = true
        };
        var okBtn = new Button
        {
            Content = "Save",
            Width = 96,
            Style = (Style)Application.Current.FindResource("PrimaryButton"),
            Height = 38,
            IsDefault = true
        };
        okBtn.Click += (_, _) =>
        {
            string val = tb.Text.Trim();
            if (!string.IsNullOrEmpty(val))
            {
                result = val;
                win.DialogResult = true;
            }
        };

        btnPanel.Children.Add(cancelBtn);
        btnPanel.Children.Add(okBtn);

        root.Children.Add(lbl);
        root.Children.Add(tb);
        root.Children.Add(btnPanel);
        win.Content = root;

        win.Loaded += (_, _) =>
        {
            tb.Focus();
            tb.SelectAll();
        };

        return win.ShowDialog() == true ? result : null;
    }

    /// <summary>
    /// Shows a 10-second safety countdown after resolution/orientation changes.
    /// Returns true if user confirms Keep, false if user clicks Revert or timer expires.
    /// </summary>
    public static bool ConfirmKeepDisplayChanges(Window owner, int seconds = 10)
    {
        int remaining = seconds;
        var win = new Window
        {
            Title = "Keep display settings?",
            Width = 420,
            Height = 190,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Topmost = true,
            Owner = owner,
            Background = (Brush)Application.Current.FindResource("WindowBgBrush")
        };
        win.SourceInitialized += (_, _) => ThemeManager.ApplyWindowChrome(win);

        var root = new Grid { Margin = new Thickness(20) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var title = new TextBlock
        {
            Text = "Keep these display changes?",
            FontSize = 16,
            FontWeight = FontWeights.Bold,
            Foreground = (Brush)Application.Current.FindResource("TextPrimaryBrush")
        };
        Grid.SetRow(title, 0);

        var countdown = new TextBlock
        {
            Text = $"Reverting to previous display settings in {remaining} seconds...",
            FontSize = 13,
            Foreground = (Brush)Application.Current.FindResource("TextSecondaryBrush"),
            Margin = new Thickness(0, 8, 0, 0),
            TextWrapping = TextWrapping.Wrap
        };
        Grid.SetRow(countdown, 1);

        var btnPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        Grid.SetRow(btnPanel, 2);

        bool kept = false;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };

        var revertBtn = new Button
        {
            Content = "Revert",
            Width = 100,
            Style = (Style)Application.Current.FindResource("DangerButton"),
            Margin = new Thickness(0, 0, 8, 0),
            IsCancel = true
        };
        revertBtn.Click += (_, _) =>
        {
            timer.Stop();
            kept = false;
            win.DialogResult = false;
        };

        var keepBtn = new Button
        {
            Content = "Keep Changes",
            Width = 128,
            Style = (Style)Application.Current.FindResource("PrimaryButton"),
            Height = 38,
            IsDefault = true
        };
        keepBtn.Click += (_, _) =>
        {
            timer.Stop();
            kept = true;
            win.DialogResult = true;
        };

        timer.Tick += (_, _) =>
        {
            remaining--;
            if (remaining <= 0)
            {
                timer.Stop();
                kept = false;
                win.DialogResult = false;
            }
            else
            {
                countdown.Text = $"Reverting to previous display settings in {remaining} seconds...";
            }
        };

        btnPanel.Children.Add(revertBtn);
        btnPanel.Children.Add(keepBtn);

        root.Children.Add(title);
        root.Children.Add(countdown);
        root.Children.Add(btnPanel);
        win.Content = root;

        win.Loaded += (_, _) => timer.Start();
        win.Closed += (_, _) => timer.Stop();

        win.ShowDialog();
        return kept;
    }
}
