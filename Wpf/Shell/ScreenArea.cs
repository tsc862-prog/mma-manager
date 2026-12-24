using System.Windows;

namespace MmaManager.Wpf.Shell;

/// <summary>The screen's work area (above the Windows taskbar), with a harness override for renders of other screens.</summary>
public static class ScreenArea
{
    /// <summary>Harness only: the work area of the screen being rendered (null: this machine's own).</summary>
    internal static Rect? Override;

    public static Rect Work => Override ?? SystemParameters.WorkArea;

    /// <summary>
    /// Size a big window (fight night, the Table) to the screen as it opens: its content zooms with the
    /// text size, so its designed size grows by the same factor; on a roomy screen it takes most of the
    /// work area, up to a reading maximum (also zoomed); and it never opens bigger than the work area
    /// (a 1366 x 768 screen used to get a fight-night window taller than itself).
    /// </summary>
    public static void FitBigWindow(Window w, double maxW, double maxH)
    {
        // Harness renders keep the designed size unless they say which screen they draw (this machine's
        // own screen must not leak into review renders).
        if (ViewModels.MainViewModel.HeadlessAutoBoot && Override is null) return;
        var work = Work;
        double zoom = DisplayPreferences.Current.TextSize / 100.0;
        double baseW = w.Width * zoom, baseH = w.Height * zoom;
        double width = Math.Min(Math.Max(baseW, Math.Round(work.Width * 0.82)), maxW * zoom);
        double height = Math.Min(Math.Max(baseH, Math.Round(work.Height * 0.92)), maxH * zoom);
        w.MinWidth = Math.Min(w.MinWidth * zoom, work.Width);
        w.MinHeight = Math.Min(w.MinHeight * zoom, work.Height);
        w.Width = Math.Min(width, work.Width);
        w.Height = Math.Min(height, work.Height);
    }
}
