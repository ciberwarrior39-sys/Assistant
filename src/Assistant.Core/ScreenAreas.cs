namespace Assistant.Core;

/// <summary>A rectangle on the desktop (a monitor's work area, a window), in the app's units.</summary>
public readonly record struct ScreenRect(double Left, double Top, double Width, double Height)
{
    public double Right => Left + Width;
    public double Bottom => Top + Height;
}

/// <summary>
/// Which monitor a window is on, worked out from each monitor's own work area rather than the box around all of them:
/// with two screens of different sizes (or one above the other) that box has corners no screen shows.
/// </summary>
public static class ScreenAreas
{
    /// <summary>How much of the character has to show on one screen to count as on it (all of it, if it's smaller).</summary>
    public const double MinVisible = 50;

    /// <summary>True when one of the screens shows enough of the window to see and drag it.</summary>
    public static bool IsOnAny(IReadOnlyList<ScreenRect> areas, ScreenRect window)
    {
        double needWidth = Math.Min(MinVisible, window.Width), needHeight = Math.Min(MinVisible, window.Height);
        return areas.Any(area => Overlap(area.Left, area.Right, window.Left, window.Right) >= needWidth
                                 && Overlap(area.Top, area.Bottom, window.Top, window.Bottom) >= needHeight);
    }

    /// <summary>The screen with most of the window on it, or else the one closest to it; null without screens.</summary>
    public static ScreenRect? Nearest(IReadOnlyList<ScreenRect> areas, ScreenRect window)
    {
        if (areas.Count == 0) return null;
        ScreenRect best = areas.MaxBy(area => Overlap(area.Left, area.Right, window.Left, window.Right)
                                              * Overlap(area.Top, area.Bottom, window.Top, window.Bottom));
        if (Overlap(best.Left, best.Right, window.Left, window.Right) * Overlap(best.Top, best.Bottom, window.Top, window.Bottom) > 0) return best;
        double middleX = window.Left + window.Width / 2, middleY = window.Top + window.Height / 2;
        return areas.MinBy(area => Distance(area, middleX, middleY));
    }

    /// <summary>The bottom-right corner of a work area, where the character starts the first time.</summary>
    public static (double Left, double Top) Corner(ScreenRect area, double width, double height) =>
        (area.Right - width - 16, area.Bottom - height - 8);

    static double Overlap(double start, double end, double otherStart, double otherEnd) =>
        Math.Max(0, Math.Min(end, otherEnd) - Math.Max(start, otherStart));

    static double Distance(ScreenRect area, double x, double y)
    {
        double dx = Math.Max(0, Math.Max(area.Left - x, x - area.Right));
        double dy = Math.Max(0, Math.Max(area.Top - y, y - area.Bottom));
        return Math.Sqrt(dx * dx + dy * dy);
    }
}
