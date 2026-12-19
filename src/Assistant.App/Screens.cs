using System.Windows;
using Assistant.Core;

namespace Assistant.App;

/// <summary>The monitors' work areas (the screen without the taskbar) in WPF units, for placing the character and the bubble.</summary>
static class Screens
{
    // The app is system-DPI aware (no per-monitor manifest): Windows gives every screen in pixels of the same DPI,
    // so one ratio, the main screen's, turns them all into WPF units.
    static double Scale() => System.Windows.Forms.Screen.PrimaryScreen is { Bounds.Width: > 0 } primary
        ? SystemParameters.PrimaryScreenWidth / primary.Bounds.Width
        : 1;

    /// <summary>The work area of the monitor the window in front (a game) is on; null if there's none.</summary>
    public static Rect? WorkAreaOfForeground()
    {
        nint window = GetForegroundWindow();
        if (window == 0) return null;
        System.Drawing.Rectangle area = System.Windows.Forms.Screen.FromHandle(window).WorkingArea;
        double scale = Scale();
        return new Rect(area.Left * scale, area.Top * scale, area.Width * scale, area.Height * scale);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern nint GetForegroundWindow();

    /// <summary>Every monitor's work area.</summary>
    public static IReadOnlyList<ScreenRect> WorkAreas()
    {
        double scale = Scale();
        return System.Windows.Forms.Screen.AllScreens
            .Select(screen => screen.WorkingArea)
            .Select(area => new ScreenRect(area.Left * scale, area.Top * scale, area.Width * scale, area.Height * scale))
            .ToList();
    }

    /// <summary>The work area of the monitor showing most of this rectangle (or the nearest one); the main one if none.</summary>
    public static Rect WorkAreaOf(Rect window) =>
        ScreenAreas.Nearest(WorkAreas(), new ScreenRect(window.Left, window.Top, window.Width, window.Height)) is { } area
            ? new Rect(area.Left, area.Top, area.Width, area.Height)
            : SystemParameters.WorkArea;
}
