using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using DisplayMapper2.App.Themes;
using DisplayMapper2.Core.Engine;
using DisplayMapper2.Core.Models;

namespace DisplayMapper2.App.Controls;

public sealed class DisplayLayoutCanvas : FrameworkElement
{
    private const double CanvasPadding = 38;
    private const double MinScale = 0.04;
    private const double MaxScale = 0.24;

    private static readonly FontFamily UiFont = new("Segoe UI Variable Text, Segoe UI");
    private static readonly Typeface TfRegular = new(UiFont, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface TfMedium = new(UiFont, FontStyles.Normal, FontWeights.Medium, FontStretches.Normal);
    private static readonly Typeface TfSemiBold = new(UiFont, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface TfBold = new(UiFont, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    private static readonly Brush PrimaryAccentBrush = Freeze(new SolidColorBrush(Color.FromRgb(37, 99, 235)));
    private static readonly Brush GhostFillLight = Freeze(new SolidColorBrush(Color.FromArgb(30, 37, 99, 235)));
    private static readonly Brush GhostFillDark = Freeze(new SolidColorBrush(Color.FromArgb(46, 59, 130, 246)));
    private static readonly Pen GhostBorderPen = Freeze(new Pen(new SolidColorBrush(Color.FromArgb(190, 59, 130, 246)), 1.8) { DashStyle = DashStyles.Dash });
    private static readonly Pen GuidePen = Freeze(new Pen(new SolidColorBrush(Color.FromArgb(220, 59, 130, 246)), 1.8) { DashStyle = DashStyles.Dash });
    private static readonly Brush SeamDotBrush = Freeze(new SolidColorBrush(Color.FromArgb(170, 59, 130, 246)));
    private static readonly Brush ShadowLight = Freeze(new SolidColorBrush(Color.FromArgb(24, 15, 23, 42)));
    private static readonly Brush ShadowDark = Freeze(new SolidColorBrush(Color.FromArgb(88, 0, 0, 0)));
    private static readonly Brush DragShadowLight = Freeze(new SolidColorBrush(Color.FromArgb(42, 37, 99, 235)));
    private static readonly Brush DragShadowDark = Freeze(new SolidColorBrush(Color.FromArgb(120, 0, 0, 0)));
    private static readonly Brush BadgeBgLight = Freeze(new SolidColorBrush(Color.FromRgb(226, 232, 240)));
    private static readonly Brush BadgeBgDark = Freeze(new SolidColorBrush(Color.FromRgb(42, 42, 48)));

    private List<MonitorInfo> _monitors = [];
    private MonitorInfo? _selected;
    private MonitorInfo? _hovered;
    private MonitorInfo? _dragging;

    private Point _dragStartMouse;
    private (int X, int Y) _dragStartWorld;
    private double _dragScale;
    private double _dragOffsetX;
    private double _dragOffsetY;
    private SnapPlacement? _snapPreview;

    /// <summary>Fires only when the selected monitor changes or properties/modes need full refresh.</summary>
    public event EventHandler<MonitorInfo?>? SelectionChanged;

    /// <summary>Lightweight high-frequency event fired during drag (updates coordinate label only, zero API calls).</summary>
    public event EventHandler<MonitorInfo>? MonitorPositionChanged;

    /// <summary>Fires when layout coordinates or primary status have been modified.</summary>
    public event EventHandler? LayoutEdited;

    public IReadOnlyList<MonitorInfo> Monitors => _monitors;
    public MonitorInfo? SelectedMonitor => _selected;

    public DisplayLayoutCanvas()
    {
        Focusable = true;
        ClipToBounds = true;
    }

    public void SetMonitors(IEnumerable<MonitorInfo> monitors, bool preserveSelection = true)
    {
        string? prevKey = preserveSelection ? _selected?.HardwareKey : null;
        _monitors = monitors.Select(m => m.Clone()).ToList();

        if (!string.IsNullOrEmpty(prevKey))
        {
            _selected = _monitors.FirstOrDefault(m =>
                string.Equals(m.HardwareKey, prevKey, StringComparison.OrdinalIgnoreCase))
                ?? _monitors.FirstOrDefault(m => m.IsPrimary)
                ?? _monitors.FirstOrDefault();
        }
        else
        {
            _selected = _monitors.FirstOrDefault(m => m.IsPrimary) ?? _monitors.FirstOrDefault();
        }

        _dragging = null;
        _snapPreview = null;
        InvalidateVisual();
        SelectionChanged?.Invoke(this, _selected);
    }

    public void NotifyMonitorPropertyEdited()
    {
        _monitors = LayoutValidator.EnsureValidAdjacency(_monitors);
        ReselectByKey();
        InvalidateVisual();
        SelectionChanged?.Invoke(this, _selected);
        LayoutEdited?.Invoke(this, EventArgs.Empty);
    }

    public void SetSelectedAsPrimary()
    {
        if (_selected == null) return;
        string targetKey = _selected.HardwareKey;
        foreach (var m in _monitors)
            m.IsPrimary = string.Equals(m.HardwareKey, targetKey, StringComparison.OrdinalIgnoreCase);

        _monitors = LayoutValidator.NormalizeToPrimaryOrigin(_monitors);
        ReselectByKey(targetKey);
        InvalidateVisual();
        SelectionChanged?.Invoke(this, _selected);
        LayoutEdited?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Quickly aligns the selected secondary monitor's top, vertical center, or bottom edge with Primary.</summary>
    public bool QuickAlignSelected(string mode)
    {
        if (_selected == null || _selected.IsPrimary || _monitors.Count < 2)
            return false;

        var primary = _monitors.FirstOrDefault(m => m.IsPrimary);
        if (primary == null) return false;

        int targetY = mode switch
        {
            "top" => primary.Y,
            "center" => primary.Y + (primary.Height - _selected.Height) / 2,
            "bottom" => primary.Y + primary.Height - _selected.Height,
            _ => _selected.Y
        };

        var snap = LayoutValidator.ComputeSnapPlacement(_selected, _selected.X, targetY, _monitors);
        // Prefer exact alignment on the same side if non-overlapping
        int candidateX = _selected.X;
        bool touchesPrimaryHoriz = (candidateX + _selected.Width == primary.X) || (candidateX == primary.X + primary.Width);
        if (touchesPrimaryHoriz && !OverlapsAnyOther(_selected, candidateX, targetY))
        {
            _selected.Y = targetY;
        }
        else
        {
            _selected.X = snap.X;
            _selected.Y = snap.Y;
        }

        _monitors = LayoutValidator.EnsureValidAdjacency(_monitors);
        ReselectByKey();
        InvalidateVisual();
        MonitorPositionChanged?.Invoke(this, _selected!);
        LayoutEdited?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Quickly flips the selected secondary monitor to the opposite horizontal side of Primary.</summary>
    public bool SwapSelectedSide()
    {
        if (_selected == null || _selected.IsPrimary || _monitors.Count < 2)
            return false;

        var primary = _monitors.FirstOrDefault(m => m.IsPrimary);
        if (primary == null) return false;

        bool currentlyLeft = (_selected.X + _selected.Width / 2) < (primary.X + primary.Width / 2);
        int proposedX = currentlyLeft ? primary.X + primary.Width : primary.X - _selected.Width;

        var snap = LayoutValidator.ComputeSnapPlacement(_selected, proposedX, _selected.Y, _monitors);
        _selected.X = snap.X;
        _selected.Y = snap.Y;

        _monitors = LayoutValidator.EnsureValidAdjacency(_monitors);
        ReselectByKey();
        InvalidateVisual();
        MonitorPositionChanged?.Invoke(this, _selected!);
        LayoutEdited?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private bool OverlapsAnyOther(MonitorInfo target, int x, int y)
    {
        foreach (var o in _monitors)
        {
            if (ReferenceEquals(o, target)) continue;
            if (LayoutValidator.Overlaps(x, y, target.Width, target.Height, o.X, o.Y, o.Width, o.Height))
                return true;
        }
        return false;
    }

    private void ReselectByKey(string? key = null)
    {
        string? k = key ?? _selected?.HardwareKey;
        if (string.IsNullOrEmpty(k)) return;
        _selected = _monitors.FirstOrDefault(m =>
            string.Equals(m.HardwareKey, k, StringComparison.OrdinalIgnoreCase));
    }

    private (int MinX, int MinY, int MaxX, int MaxY) GetWorldBounds()
    {
        if (_monitors.Count == 0)
            return (0, 0, 1920, 1080);

        int minX = _monitors[0].X;
        int minY = _monitors[0].Y;
        int maxX = _monitors[0].X + _monitors[0].Width;
        int maxY = _monitors[0].Y + _monitors[0].Height;

        for (int i = 1; i < _monitors.Count; i++)
        {
            var m = _monitors[i];
            if (m.X < minX) minX = m.X;
            if (m.Y < minY) minY = m.Y;
            if (m.X + m.Width > maxX) maxX = m.X + m.Width;
            if (m.Y + m.Height > maxY) maxY = m.Y + m.Height;
        }

        return (minX, minY, maxX, maxY);
    }

    private (double Scale, double OffsetX, double OffsetY) ComputeTransform((int MinX, int MinY, int MaxX, int MaxY) bounds)
    {
        double worldW = Math.Max(1, bounds.MaxX - bounds.MinX);
        double worldH = Math.Max(1, bounds.MaxY - bounds.MinY);

        double availW = Math.Max(1, ActualWidth - CanvasPadding * 2);
        double availH = Math.Max(1, ActualHeight - CanvasPadding * 2);

        double scale = Math.Clamp(Math.Min(availW / worldW, availH / worldH), MinScale, MaxScale);

        double contentW = worldW * scale;
        double contentH = worldH * scale;

        double offsetX = (ActualWidth - contentW) / 2.0 - bounds.MinX * scale;
        double offsetY = (ActualHeight - contentH) / 2.0 - bounds.MinY * scale;

        return (scale, offsetX, offsetY);
    }

    private (double Scale, double OffsetX, double OffsetY) CurrentTransform()
    {
        // Lock camera transform completely during drag so the canvas NEVER shifts or jitters under the cursor!
        if (_dragging != null)
            return (_dragScale, _dragOffsetX, _dragOffsetY);

        return ComputeTransform(GetWorldBounds());
    }

    private static Rect MakeRect(int worldX, int worldY, int worldW, int worldH, double scale, double offsetX, double offsetY)
    {
        double x = worldX * scale + offsetX;
        double y = worldY * scale + offsetY;
        // True proportional sizing guarantees 3-4+ monitors (including portrait & mixed 4K/1080p) NEVER visually overlap!
        double w = Math.Max(36, worldW * scale);
        double h = Math.Max(36, worldH * scale);
        return new Rect(x, y, w, h);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        var bgBrush = GetBrush("CanvasBgBrush", "#F8FAFC");
        var gridBrush = GetBrush("CanvasGridBrush", "#E9EFF6");
        var textPrimary = GetBrush("TextPrimaryBrush", "#0F172A");
        var textSecondary = GetBrush("TextSecondaryBrush", "#475569");
        var textMuted = GetBrush("TextMutedBrush", "#64748B");

        dc.DrawRoundedRectangle(bgBrush, null, new Rect(0, 0, ActualWidth, ActualHeight), 12, 12);

        // Crisp subtle grid
        var gridPen = new Pen(gridBrush, 1);
        gridPen.Freeze();
        const double step = 28;
        for (double gx = step; gx < ActualWidth; gx += step)
            dc.DrawLine(gridPen, new Point(gx, 0), new Point(gx, ActualHeight));
        for (double gy = step; gy < ActualHeight; gy += step)
            dc.DrawLine(gridPen, new Point(0, gy), new Point(ActualWidth, gy));

        if (_monitors.Count == 0)
        {
            DrawCenteredEmptyState(dc, textMuted);
            return;
        }

        var (scale, offsetX, offsetY) = CurrentTransform();
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        // 1. Draw translucent ghost snap target preview underneath the dragged monitor
        if (_dragging != null && _snapPreview != null)
        {
            var ghostRect = MakeRect(_snapPreview.X, _snapPreview.Y, _dragging.Width, _dragging.Height, scale, offsetX, offsetY);
            dc.DrawRoundedRectangle(ThemeManager.IsDark ? GhostFillDark : GhostFillLight, GhostBorderPen, ghostRect, 14, 14);
        }

        // 2. Draw stationary monitor cards
        for (int i = 0; i < _monitors.Count; i++)
        {
            var m = _monitors[i];
            if (ReferenceEquals(m, _dragging)) continue;
            var rect = MakeRect(m.X, m.Y, m.Width, m.Height, scale, offsetX, offsetY);
            DrawMonitorCard(dc, m, rect, dpi, textPrimary, textSecondary, textMuted);
        }

        // 3. Draw subtle seam indicators between touching monitors when not dragging
        if (_dragging == null && _monitors.Count > 1)
        {
            DrawSeamIndicators(dc, scale, offsetX, offsetY);
        }

        // 4. Draw live snap alignment guides
        if (_dragging != null && _snapPreview is { Guides.Count: > 0 })
        {
            foreach (var g in _snapPreview.Guides)
            {
                if (g.IsVertical)
                {
                    double x = g.WorldCoord * scale + offsetX;
                    double y1 = g.SpanStart * scale + offsetY - 14;
                    double y2 = g.SpanEnd * scale + offsetY + 14;
                    dc.DrawLine(GuidePen, new Point(x, y1), new Point(x, y2));
                }
                else
                {
                    double y = g.WorldCoord * scale + offsetY;
                    double x1 = g.SpanStart * scale + offsetX - 14;
                    double x2 = g.SpanEnd * scale + offsetX + 14;
                    dc.DrawLine(GuidePen, new Point(x1, y), new Point(x2, y));
                }
            }
        }

        // 5. Draw dragged card cleanly on top
        if (_dragging != null)
        {
            var dragRect = MakeRect(_dragging.X, _dragging.Y, _dragging.Width, _dragging.Height, scale, offsetX, offsetY);
            DrawMonitorCard(dc, _dragging, dragRect, dpi, textPrimary, textSecondary, textMuted);
        }
    }

    private void DrawSeamIndicators(DrawingContext dc, double scale, double offsetX, double offsetY)
    {
        for (int i = 0; i < _monitors.Count; i++)
        {
            for (int j = i + 1; j < _monitors.Count; j++)
            {
                var a = _monitors[i];
                var b = _monitors[j];

                if (a.X + a.Width == b.X || b.X + b.Width == a.X)
                {
                    int overlapStart = Math.Max(a.Y, b.Y);
                    int overlapEnd = Math.Min(a.Y + a.Height, b.Y + b.Height);
                    if (overlapEnd > overlapStart)
                    {
                        double seamX = (a.X + a.Width == b.X ? b.X : a.X) * scale + offsetX;
                        double midY = ((overlapStart + overlapEnd) / 2.0) * scale + offsetY;
                        dc.DrawRoundedRectangle(SeamDotBrush, null, new Rect(seamX - 2.5, midY - 12, 5, 24), 2.5, 2.5);
                    }
                }
                else if (a.Y + a.Height == b.Y || b.Y + b.Height == a.Y)
                {
                    int overlapStart = Math.Max(a.X, b.X);
                    int overlapEnd = Math.Min(a.X + a.Width, b.X + b.Width);
                    if (overlapEnd > overlapStart)
                    {
                        double seamY = (a.Y + a.Height == b.Y ? b.Y : a.Y) * scale + offsetY;
                        double midX = ((overlapStart + overlapEnd) / 2.0) * scale + offsetX;
                        dc.DrawRoundedRectangle(SeamDotBrush, null, new Rect(midX - 12, seamY - 2.5, 24, 5), 2.5, 2.5);
                    }
                }
            }
        }
    }

    private void DrawMonitorCard(
        DrawingContext dc,
        MonitorInfo m,
        Rect rect,
        double dpi,
        Brush textPrimary,
        Brush textSecondary,
        Brush textMuted)
    {
        bool isSelected = _selected != null && string.Equals(_selected.HardwareKey, m.HardwareKey, StringComparison.OrdinalIgnoreCase);
        bool isHovered = _hovered != null && string.Equals(_hovered.HardwareKey, m.HardwareKey, StringComparison.OrdinalIgnoreCase);
        bool isDragging = ReferenceEquals(_dragging, m);

        Brush fill = m.IsPrimary
            ? GetBrush("MonitorPrimaryBgBrush", "#EFF6FF")
            : GetBrush("MonitorCardBgBrush", "#FFFFFF");

        Brush borderBrush = isDragging
            ? PrimaryAccentBrush
            : (m.IsPrimary
                ? GetBrush("MonitorPrimaryBorderBrush", "#2563EB")
                : (isSelected
                    ? GetBrush("MonitorCardSelectedBorderBrush", "#0F172A")
                    : (isHovered ? GetBrush("ControlHoverBorderBrush", "#94A3B8") : GetBrush("MonitorCardBorderBrush", "#CBD5E1"))));

        double borderThickness = isDragging ? 2.5 : (isSelected || m.IsPrimary ? 2.1 : 1.3);

        // Soft elevation shadow
        if (isDragging || isSelected || isHovered)
        {
            Brush shadow = isDragging
                ? (ThemeManager.IsDark ? DragShadowDark : DragShadowLight)
                : (ThemeManager.IsDark ? ShadowDark : ShadowLight);
            double dy = isDragging ? 7 : 3;
            dc.DrawRoundedRectangle(shadow, null, new Rect(rect.X, rect.Y + dy, rect.Width, rect.Height), 14, 14);
        }

        var pen = new Pen(borderBrush, borderThickness);
        pen.Freeze();
        dc.DrawRoundedRectangle(fill, pen, rect, 14, 14);

        dc.PushClip(new RectangleGeometry(rect, 14, 14));
        try
        {
            // Premium subtle top highlight strip on Primary monitor
            if (m.IsPrimary)
            {
                dc.DrawRectangle(PrimaryAccentBrush, null, new Rect(rect.X, rect.Y, rect.Width, 3.5));
            }

            bool compact = rect.Width < 165 || rect.Height < 105;
            double padX = compact ? 9 : Math.Min(15, rect.Width * 0.08);
            double padY = (compact ? 8 : Math.Min(13, rect.Height * 0.10)) + (m.IsPrimary ? 2 : 0);
            double innerX = rect.X + padX;
            double innerY = rect.Y + padY;
            double innerW = Math.Max(16, rect.Width - padX * 2);

            // Display number badge circle
            double badgeSize = compact ? 18 : 22;
            Brush numBg = m.IsPrimary ? PrimaryAccentBrush : (ThemeManager.IsDark ? BadgeBgDark : BadgeBgLight);
            Brush numFg = m.IsPrimary ? Brushes.White : textPrimary;

            dc.DrawRoundedRectangle(numBg, null, new Rect(innerX, innerY, badgeSize, badgeSize), badgeSize / 2.0, badgeSize / 2.0);
            var numText = MakeText(m.DisplayIndex.ToString(), compact ? 9.5 : 11, TfBold, numFg, dpi);
            dc.DrawText(numText, new Point(
                innerX + (badgeSize - numText.Width) / 2.0,
                innerY + (badgeSize - numText.Height) / 2.0));

            // Right-side PRIMARY pill (only when card has comfortable width)
            double primaryPillWidth = 0;
            if (m.IsPrimary && innerW > 165)
            {
                primaryPillWidth = 64;
                var pillRect = new Rect(rect.Right - padX - primaryPillWidth, innerY, primaryPillWidth, 21);
                dc.DrawRoundedRectangle(PrimaryAccentBrush, null, pillRect, 10.5, 10.5);

                var pillText = MakeText("PRIMARY", 9, TfBold, Brushes.White, dpi);
                dc.DrawText(pillText, new Point(
                    pillRect.X + (pillRect.Width - pillText.Width) / 2.0,
                    pillRect.Y + (pillRect.Height - pillText.Height) / 2.0));
            }

            // Monitor friendly name
            double titleX = innerX + badgeSize + (compact ? 6 : 8);
            double titleMaxW = Math.Max(16, innerW - badgeSize - (compact ? 6 : 8) - (primaryPillWidth > 0 ? primaryPillWidth + 8 : 0));
            var titleText = MakeText(m.FriendlyName, compact ? 11 : 13, TfBold, textPrimary, dpi, titleMaxW);
            dc.DrawText(titleText, new Point(titleX, innerY + (compact ? 1 : 2)));

            // Resolution + Refresh Rate + Orientation
            double line2Y = innerY + (compact ? 24 : 32);
            if (line2Y + 15 < rect.Bottom - 4)
            {
                string hzPart = m.RefreshRateHz > 0 ? $" • {m.RefreshRateHz} Hz" : "";
                string rotPart = m.Orientation != MonitorOrientation.Landscape ? $" • {(int)m.Orientation}°" : "";
                var specText = MakeText($"{m.Width} × {m.Height}{hzPart}{rotPart}", compact ? 10 : 11.5, TfSemiBold, textSecondary, dpi, innerW);
                dc.DrawText(specText, new Point(innerX, line2Y));
            }

            // GDI name + Coordinates
            double line3Y = innerY + (compact ? 40 : 52);
            if (line3Y + 14 < rect.Bottom - 4)
            {
                var coordText = MakeText($"{m.ShortGdiName} • ({m.X}, {m.Y})", compact ? 9.5 : 11, TfRegular, textMuted, dpi, innerW);
                dc.DrawText(coordText, new Point(innerX, line3Y));
            }

            // Subtle micro-hint at bottom-right when hovering/dragging
            if ((isHovered || isDragging) && rect.Height >= 110 && rect.Width >= 180)
            {
                string hint = isDragging ? "Release to snap" : (m.IsPrimary ? "Primary anchor (0, 0)" : "Drag to arrange");
                var hintText = MakeText(hint, 10, TfMedium, textMuted, dpi, innerW);
                dc.DrawText(hintText, new Point(rect.Right - padX - hintText.Width, rect.Bottom - padY - hintText.Height + 2));
            }
        }
        finally
        {
            dc.Pop();
        }
    }

    private void DrawCenteredEmptyState(DrawingContext dc, Brush brush)
    {
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var ft = MakeText("No active displays detected.", 14, TfMedium, brush, dpi);
        dc.DrawText(ft, new Point((ActualWidth - ft.Width) / 2, (ActualHeight - ft.Height) / 2));
    }

    private static FormattedText MakeText(string text, double size, Typeface typeface, Brush brush, double dpi, double maxWidth = 0)
    {
        var ft = new FormattedText(
            text,
            CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            typeface,
            size,
            brush,
            dpi);

        if (maxWidth > 0)
        {
            ft.MaxTextWidth = maxWidth;
            ft.MaxLineCount = 1;
            ft.Trimming = TextTrimming.CharacterEllipsis;
        }
        return ft;
    }

    private MonitorInfo? HitTestMonitor(Point pt)
    {
        var (scale, offsetX, offsetY) = CurrentTransform();
        for (int i = _monitors.Count - 1; i >= 0; i--)
        {
            var m = _monitors[i];
            if (MakeRect(m.X, m.Y, m.Width, m.Height, scale, offsetX, offsetY).Contains(pt))
                return m;
        }
        return null;
    }

    private void ClampFreeDragPosition(MonitorInfo moving)
    {
        // Generous soft bounds around the stationary monitors so you can freely drag to any side
        int minOtherX = int.MaxValue, minOtherY = int.MaxValue;
        int maxOtherX = int.MinValue, maxOtherY = int.MinValue;
        bool hasOther = false;

        foreach (var o in _monitors)
        {
            if (ReferenceEquals(o, moving)) continue;
            hasOther = true;
            if (o.X < minOtherX) minOtherX = o.X;
            if (o.Y < minOtherY) minOtherY = o.Y;
            if (o.X + o.Width > maxOtherX) maxOtherX = o.X + o.Width;
            if (o.Y + o.Height > maxOtherY) maxOtherY = o.Y + o.Height;
        }

        if (!hasOther) return;

        int padX = Math.Max(moving.Width / 2, 480);
        int padY = Math.Max(moving.Height / 2, 360);

        moving.X = Math.Clamp(moving.X, minOtherX - moving.Width - padX, maxOtherX + padX);
        moving.Y = Math.Clamp(moving.Y, minOtherY - moving.Height - padY, maxOtherY + padY);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();

        Point pt = e.GetPosition(this);
        var hit = HitTestMonitor(pt);

        bool selectionChanged = !ReferenceEquals(_selected, hit);
        _selected = hit;
        if (selectionChanged)
        {
            SelectionChanged?.Invoke(this, _selected);
        }

        if (hit != null && !hit.IsPrimary)
        {
            // Lock transform BEFORE starting drag so nothing shifts on click
            var (scale, offsetX, offsetY) = ComputeTransform(GetWorldBounds());
            _dragScale = scale;
            _dragOffsetX = offsetX;
            _dragOffsetY = offsetY;

            _dragging = hit;
            _dragStartMouse = pt;
            _dragStartWorld = (hit.X, hit.Y);
            _snapPreview = LayoutValidator.ComputeSnapPlacement(hit, hit.X, hit.Y, _monitors);
            CaptureMouse();
            Cursor = Cursors.SizeAll;
        }

        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Point pt = e.GetPosition(this);

        if (_dragging != null && e.LeftButton == MouseButtonState.Pressed && _dragScale > 0)
        {
            // Smooth 1:1 free dragging under the mouse cursor — NO snapping jumps mid-drag!
            double dxWorld = (pt.X - _dragStartMouse.X) / _dragScale;
            double dyWorld = (pt.Y - _dragStartMouse.Y) / _dragScale;

            _dragging.X = _dragStartWorld.X + (int)Math.Round(dxWorld);
            _dragging.Y = _dragStartWorld.Y + (int)Math.Round(dyWorld);
            ClampFreeDragPosition(_dragging);

            // Compute ghost snap landing preview without jerking the dragged card
            _snapPreview = LayoutValidator.ComputeSnapPlacement(_dragging, _dragging.X, _dragging.Y, _monitors);

            // Ultra-lightweight event: only updates the coordinate text, never calls Win32 APIs!
            MonitorPositionChanged?.Invoke(this, _dragging);
            InvalidateVisual();
            return;
        }

        var hit = HitTestMonitor(pt);
        if (!ReferenceEquals(hit, _hovered))
        {
            _hovered = hit;
            Cursor = hit == null ? Cursors.Arrow : (hit.IsPrimary ? Cursors.Hand : Cursors.SizeAll);
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);

        if (_dragging != null)
        {
            ReleaseMouseCapture();

            if (_snapPreview != null)
            {
                _dragging.X = _snapPreview.X;
                _dragging.Y = _snapPreview.Y;
            }

            bool moved = _dragging.X != _dragStartWorld.X || _dragging.Y != _dragStartWorld.Y;
            _dragging = null;
            _snapPreview = null;
            Cursor = Cursors.Arrow;

            if (moved)
            {
                _monitors = LayoutValidator.EnsureValidAdjacency(_monitors);
                ReselectByKey();
                if (_selected != null)
                    MonitorPositionChanged?.Invoke(this, _selected);
                LayoutEdited?.Invoke(this, EventArgs.Empty);
            }

            InvalidateVisual();
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (_selected == null || _selected.IsPrimary || _monitors.Count < 2)
            return;

        int step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 1 : 20;
        int dx = 0, dy = 0;

        switch (e.Key)
        {
            case Key.Up: dy = -step; break;
            case Key.Down: dy = step; break;
            case Key.Left: dx = -step; break;
            case Key.Right: dx = step; break;
            default: return;
        }

        e.Handled = true;
        var snap = LayoutValidator.ComputeSnapPlacement(_selected, _selected.X + dx, _selected.Y + dy, _monitors);
        _selected.X = snap.X;
        _selected.Y = snap.Y;
        _monitors = LayoutValidator.EnsureValidAdjacency(_monitors);
        ReselectByKey();

        if (_selected != null)
            MonitorPositionChanged?.Invoke(this, _selected);
        LayoutEdited?.Invoke(this, EventArgs.Empty);
        InvalidateVisual();
    }

    private static Brush GetBrush(string key, string fallbackHex)
    {
        if (Application.Current?.TryFindResource(key) is Brush b)
            return b;
        var fb = new SolidColorBrush((Color)ColorConverter.ConvertFromString(fallbackHex));
        fb.Freeze();
        return fb;
    }

    private static T Freeze<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}
