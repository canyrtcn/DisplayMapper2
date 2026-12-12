using DisplayMapper2.Core.Models;

namespace DisplayMapper2.Core.Engine;

public sealed record SnapGuide(
    bool IsVertical,
    int WorldCoord,
    int SpanStart,
    int SpanEnd);

public sealed record SnapPlacement(
    int X,
    int Y,
    List<SnapGuide> Guides);

public static class LayoutValidator
{
    public const int DefaultMinOverlapPixels = 100;
    public const int EdgeAlignThreshold = 140;

    /// <summary>
    /// Ensures exactly one primary monitor exists and shifts all coordinates so Primary sits at (0, 0).
    /// </summary>
    public static List<MonitorInfo> NormalizeToPrimaryOrigin(IEnumerable<MonitorInfo> monitors)
    {
        var list = monitors.Select(m => m.Clone()).ToList();
        if (list.Count == 0)
            throw new InvalidOperationException("No monitors available.");

        var primary = list.FirstOrDefault(m => m.IsPrimary) ?? list[0];
        foreach (var m in list)
            m.IsPrimary = ReferenceEquals(m, primary);

        int ox = primary.X;
        int oy = primary.Y;
        if (ox != 0 || oy != 0)
        {
            foreach (var m in list)
            {
                m.X -= ox;
                m.Y -= oy;
            }
        }

        return list;
    }

    public static bool Overlaps(int x1, int y1, int w1, int h1, int x2, int y2, int w2, int h2)
    {
        return x1 < x2 + w2 && x1 + w1 > x2 &&
               y1 < y2 + h2 && y1 + h1 > y2;
    }

    public static bool TouchesEdge(MonitorInfo a, MonitorInfo b)
    {
        bool touchHoriz = (a.X + a.Width == b.X || b.X + b.Width == a.X) &&
                          (a.Y < b.Y + b.Height && a.Y + a.Height > b.Y);
        bool touchVert = (a.Y + a.Height == b.Y || b.Y + b.Height == a.Y) &&
                         (a.X < b.X + b.Width && a.X + a.Width > b.X);
        return touchHoriz || touchVert;
    }

    /// <summary>
    /// Checks whether all monitors form a single connected touching graph with zero overlaps.
    /// </summary>
    public static bool IsLayoutValid(IReadOnlyList<MonitorInfo> monitors)
    {
        if (monitors.Count == 0) return false;
        if (monitors.Count == 1) return true;

        // No overlaps
        for (int i = 0; i < monitors.Count; i++)
        {
            for (int j = i + 1; j < monitors.Count; j++)
            {
                var a = monitors[i];
                var b = monitors[j];
                if (Overlaps(a.X, a.Y, a.Width, a.Height, b.X, b.Y, b.Width, b.Height))
                    return false;
            }
        }

        // BFS connectivity
        var visited = new HashSet<int> { 0 };
        var queue = new Queue<int>();
        queue.Enqueue(0);

        while (queue.Count > 0)
        {
            int cur = queue.Dequeue();
            for (int next = 0; next < monitors.Count; next++)
            {
                if (!visited.Contains(next) && TouchesEdge(monitors[cur], monitors[next]))
                {
                    visited.Add(next);
                    queue.Enqueue(next);
                }
            }
        }

        return visited.Count == monitors.Count;
    }

    /// <summary>
    /// Computes the nearest valid, non-overlapping, edge-touching snap placement for a dragged monitor,
    /// including magnetic edge-alignment guides (top/bottom/center alignment).
    /// </summary>
    public static SnapPlacement ComputeSnapPlacement(
        MonitorInfo moving,
        int proposedX,
        int proposedY,
        IReadOnlyList<MonitorInfo> allMonitors)
    {
        var others = allMonitors.Where(m => !ReferenceEquals(m, moving) && m.HardwareKey != moving.HardwareKey).ToList();
        if (others.Count == 0)
            return new SnapPlacement(proposedX, proposedY, []);

        int bestX = proposedX;
        int bestY = proposedY;
        long bestDist = long.MaxValue;
        MonitorInfo? bestTarget = null;
        string bestSide = string.Empty;

        foreach (var target in others)
        {
            var candidates = new (string Side, int X, int Y)[]
            {
                ("left", target.X - moving.Width, proposedY),
                ("right", target.X + target.Width, proposedY),
                ("top", proposedX, target.Y - moving.Height),
                ("bottom", proposedX, target.Y + target.Height)
            };

            foreach (var (side, rawX, rawY) in candidates)
            {
                int cx = rawX;
                int cy = rawY;

                if (side is "left" or "right")
                {
                    cy = ClampOverlap(cy, moving.Height, target.Y, target.Height);
                    // Magnetic alignment to target top, bottom, or center
                    cy = MagneticAlign(cy, moving.Height, target.Y, target.Height);
                }
                else
                {
                    cx = ClampOverlap(cx, moving.Width, target.X, target.Width);
                    cx = MagneticAlign(cx, moving.Width, target.X, target.Width);
                }

                // Reject candidates that overlap ANY other monitor
                bool collides = others.Any(o => Overlaps(cx, cy, moving.Width, moving.Height, o.X, o.Y, o.Width, o.Height));
                if (collides)
                    continue;

                long dist = (long)Math.Abs(proposedX - cx) + Math.Abs(proposedY - cy);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    bestX = cx;
                    bestY = cy;
                    bestTarget = target;
                    bestSide = side;
                }
            }
        }

        var guides = new List<SnapGuide>();
        if (bestTarget != null)
        {
            if (bestSide is "left" or "right")
            {
                int seamX = bestSide == "left" ? bestTarget.X : bestTarget.X + bestTarget.Width;
                guides.Add(new SnapGuide(
                    IsVertical: true,
                    WorldCoord: seamX,
                    SpanStart: Math.Min(bestY, bestTarget.Y),
                    SpanEnd: Math.Max(bestY + moving.Height, bestTarget.Y + bestTarget.Height)));

                if (bestY == bestTarget.Y)
                {
                    guides.Add(new SnapGuide(
                        IsVertical: false,
                        WorldCoord: bestY,
                        SpanStart: Math.Min(bestX, bestTarget.X),
                        SpanEnd: Math.Max(bestX + moving.Width, bestTarget.X + bestTarget.Width)));
                }
                else if (bestY + moving.Height == bestTarget.Y + bestTarget.Height)
                {
                    int bottom = bestY + moving.Height;
                    guides.Add(new SnapGuide(
                        IsVertical: false,
                        WorldCoord: bottom,
                        SpanStart: Math.Min(bestX, bestTarget.X),
                        SpanEnd: Math.Max(bestX + moving.Width, bestTarget.X + bestTarget.Width)));
                }
            }
            else
            {
                int seamY = bestSide == "top" ? bestTarget.Y : bestTarget.Y + bestTarget.Height;
                guides.Add(new SnapGuide(
                    IsVertical: false,
                    WorldCoord: seamY,
                    SpanStart: Math.Min(bestX, bestTarget.X),
                    SpanEnd: Math.Max(bestX + moving.Width, bestTarget.X + bestTarget.Width)));

                if (bestX == bestTarget.X)
                {
                    guides.Add(new SnapGuide(
                        IsVertical: true,
                        WorldCoord: bestX,
                        SpanStart: Math.Min(bestY, bestTarget.Y),
                        SpanEnd: Math.Max(bestY + moving.Height, bestTarget.Y + bestTarget.Height)));
                }
                else if (bestX + moving.Width == bestTarget.X + bestTarget.Width)
                {
                    int right = bestX + moving.Width;
                    guides.Add(new SnapGuide(
                        IsVertical: true,
                        WorldCoord: right,
                        SpanStart: Math.Min(bestY, bestTarget.Y),
                        SpanEnd: Math.Max(bestY + moving.Height, bestTarget.Y + bestTarget.Height)));
                }
            }
        }

        return new SnapPlacement(bestX, bestY, guides);
    }

    /// <summary>
    /// Repairs any overlaps or disconnected monitors (e.g., after a resolution or orientation change)
    /// by keeping Primary at (0,0) and snapping each subsequent monitor to the nearest valid adjacent spot.
    /// </summary>
    public static List<MonitorInfo> EnsureValidAdjacency(IEnumerable<MonitorInfo> monitors)
    {
        var normalized = NormalizeToPrimaryOrigin(monitors);
        if (IsLayoutValid(normalized))
            return normalized;

        var primary = normalized.First(m => m.IsPrimary);
        var placed = new List<MonitorInfo> { primary };
        var remaining = normalized.Where(m => !ReferenceEquals(m, primary))
            .OrderBy(m => Math.Abs(m.X) + Math.Abs(m.Y))
            .ToList();

        foreach (var m in remaining)
        {
            var snap = ComputeSnapPlacement(m, m.X, m.Y, placed);
            m.X = snap.X;
            m.Y = snap.Y;
            placed.Add(m);
        }

        return placed;
    }

    private static int ClampOverlap(int pos, int movingSpan, int targetPos, int targetSpan)
    {
        int minOverlap = Math.Min(DefaultMinOverlapPixels, Math.Min(movingSpan, targetSpan));
        int minVal = targetPos - movingSpan + minOverlap;
        int maxVal = targetPos + targetSpan - minOverlap;
        return Math.Clamp(pos, minVal, maxVal);
    }

    private static int MagneticAlign(int pos, int movingSpan, int targetPos, int targetSpan)
    {
        // Top/Left align
        if (Math.Abs(pos - targetPos) <= EdgeAlignThreshold)
            return targetPos;

        // Bottom/Right align
        int alignedEnd = targetPos + targetSpan - movingSpan;
        if (Math.Abs(pos - alignedEnd) <= EdgeAlignThreshold)
            return alignedEnd;

        // Center align
        int alignedCenter = targetPos + (targetSpan - movingSpan) / 2;
        if (Math.Abs(pos - alignedCenter) <= EdgeAlignThreshold / 2)
            return alignedCenter;

        return pos;
    }
}
