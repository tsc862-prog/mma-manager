using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MmaManager.Wpf.Art;
using MmaManager.Wpf.Shell;
using MmaManager.Wpf.ViewModels;

namespace MmaManager.Wpf;

/// <summary>
/// `MmaManager.Wpf --renderreadable <screenW> <screenH> <outdir> <tag>`: what a new player sees on a whole
/// monitor of that size at 100% scaling, out of the box. Default display settings (no display.json), no
/// remembered window layout, apps opened floating the way the desk opens them, the main window at the size
/// it opens at (centred on the screen, or maximised), the fight-night and negotiation windows at theirs,
/// centred on the main window. Each shot is the whole screen: a stand-in wallpaper, the Windows taskbar
/// strip (48 px) and a plain caption bar for each OS window. Writes <outdir>/<screenH>-<shot>-<tag>.png for
/// home, book, inbox, fighter, desktop (three apps cascaded), table and watch.
/// </summary>
internal static class ReadableHarness
{
    private const int Taskbar = 48;

    public static void Run(string[] args)
    {
        int at = Array.IndexOf(args, "--renderreadable");
        int SW = int.Parse(args[at + 1]), SH = int.Parse(args[at + 2]);
        string dir = args[at + 3], tag = args[at + 4];
        Directory.CreateDirectory(dir);
        var work = new Rect(0, 0, SW, SH - Taskbar);
        ScreenArea.Override = work;
        DesktopViewModel.OpenAsPlayer = true;

        var win = new MainWindow();
        var vm = (MainViewModel)win.DataContext;
        vm.AdvanceMonthCommand.Execute(null);
        // A next card, booked the way a player would: one bout per division, the top two.
        var bk = vm.Booking;
        bk.NewEventCommand.Execute(null);
        foreach (var div in bk.Divisions.ToList())
        {
            bk.SelectedDivision = div;
            if (bk.RedOptions.Count > 0)
            {
                bk.SelectedRed = bk.RedOptions[0];
                if (bk.BlueOptions.Count > 0) { bk.SelectedBlue = bk.BlueOptions[0]; bk.AddBoutCommand.Execute(null); }
            }
        }
        vm.Contracts.OnChanged?.Invoke();

        // The main window as it opens on this screen.
        bool max = win.WindowState == WindowState.Maximized;
        Rect frame = max ? work : Centre(new Size(Math.Min(win.Width, SW), Math.Min(win.Height, SH - Taskbar)), work);
        Size client = Client(frame, max);
        Console.WriteLine($"READABLE screen {SW}x{SH}: main window {(max ? "maximised" : "normal")} {frame.Width:0}x{frame.Height:0}, desk client {client.Width:0}x{client.Height:0}, "
            + $"text size {DisplayPreferences.Current.TextSize}%, body {Application.Current.Resources["BodyFontSize"]} px");
        var root = (FrameworkElement)win.Content;

        void CloseAll() { foreach (var w in vm.Desktop.Windows.ToList()) vm.Desktop.Close(w); }
        BitmapSource Desk(string shot)
        {
            var bmp = Snap(root, client);
            foreach (var w in vm.Desktop.Windows)
                Console.WriteLine($"READABLE   {shot}: {w.Spec.Id} at {w.X:0},{w.Y:0} {w.W:0}x{w.H:0}{(w.IsMaximized ? " maximised" : "")} (desk {vm.Desktop.Area.Width:0}x{vm.Desktop.Area.Height:0})");
            return bmp;
        }
        void Shot(string shot, BitmapSource desk, params (Rect Frame, bool Max, string Title, BitmapSource Client)[] over)
        {
            var list = new List<(Rect, bool, string, BitmapSource)> { (frame, max, vm.Title, desk) };
            list.AddRange(over.Select(o => (o.Frame, o.Max, o.Title, o.Client)));
            string path = Path.Combine(dir, $"{SH}-{shot}-{tag}.png");
            Compose(path, SW, SH, list);
            Console.WriteLine($"READABLE OK -> {Path.GetFullPath(path)}");
        }

        Snap(root, client);   // the desk lays out (its size known) before anything opens
        CloseAll();
        vm.Desktop.Open("home");
        var homeDesk = Desk("home");
        Shot("home", homeDesk);

        CloseAll();
        vm.Desktop.Open("book");
        Shot("book", Desk("book"));

        CloseAll();
        vm.Desktop.Open("inbox");
        vm.Mail.Selected = vm.Mail.Letters.FirstOrDefault(l => l.HasActions) ?? vm.Mail.Letters.FirstOrDefault();
        Shot("inbox", Desk("inbox"));

        var w0 = vm.LiveWorld!;
        var star = w0.RosterOf(w0.PlayerPromotion).Where(f => f.Status == MmaManager.Core.Model.FighterStatus.Active)
            .OrderByDescending(f => f.BoutHistory.Count).ThenBy(f => f.Id.Value).First();
        CloseAll();
        vm.OpenFighter(star.Id.Value);
        Shot("fighter", Desk("fighter"));

        // A working desk: the Dashboard, then the Inbox and a profile opened over it.
        CloseAll();
        vm.Desktop.Open("home");
        vm.Desktop.Open("inbox");
        vm.OpenFighter(star.Id.Value);
        Shot("desktop", Desk("desktop"));

        // The start menu (a popup: drawn on its own, at the size it opens at).
        if (FindAll<System.Windows.Controls.Primitives.Popup>(root).FirstOrDefault(p => p.Child is System.Windows.Controls.Border) is { Child: FrameworkElement menu })
        {
            menu.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var ms = new Size(Math.Ceiling(menu.DesiredSize.Width), Math.Ceiling(menu.DesiredSize.Height));
            var mbmp = Snap(menu, ms);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(mbmp));
            string mp = Path.Combine(dir, $"{SH}-startmenu-{tag}.png");
            using (var fs = File.Create(mp)) enc.Save(fs);
            Console.WriteLine($"READABLE OK -> {Path.GetFullPath(mp)} ({ms.Width}x{ms.Height})");
        }

        // The Table, across from the top free agent, over the Dashboard.
        if (vm.Contracts.FreeAgents.Select(r => w0.Get(r.Id)).FirstOrDefault(f => f is not null) is { } fa && w0.Get(w0.PlayerPromotion) is { } mine)
        {
            var exp = new MmaManager.Core.Sim.Contracts.FighterValuation().Evaluate(w0, fa);
            var session = new MmaManager.Core.Sim.Contracts.NegotiationSession(w0, fa, mine, exp);
            var roomVm = new NegotiationViewModel(w0, fa, mine, exp, session, renewal: false);
            var roomWin = new NegotiationWindow { DataContext = roomVm };
            var roomRoot = (FrameworkElement)roomWin.Content;
            roomWin.Content = null;
            var host = new System.Windows.Controls.Border
            {
                Background = (Brush)Application.Current.Resources["Bg"] ?? Brushes.Black,
                Child = roomRoot, DataContext = roomVm,
            };
            var (rf, rmax) = Modal(roomWin, frame, work);
            Console.WriteLine($"READABLE   table: {roomWin.Width:0}x{roomWin.Height:0}{(rmax ? " maximised" : "")}");
            Shot("table", homeDesk, (rf, rmax, roomWin.Title, Snap(host, Client(rf, rmax))));
            roomWin.Close();
        }

        // Fight night, the card run live and watched to the end, over the Dashboard.
        bk.RunLiveCommand.Execute(null);
        vm.Watch.SkipToEnd();
        if (vm.Watch.BoutWithScorecard is >= 0 and var scored) vm.Watch.ShowBout(scored);
        var watchWin = new WatchWindow { DataContext = vm };
        var wroot = (FrameworkElement)watchWin.Content;
        watchWin.Content = null;
        var whost = new System.Windows.Controls.Border
        {
            Background = (Brush)Application.Current.Resources["Bg"] ?? Brushes.Black,
            Child = wroot, DataContext = vm,
        };
        var (wf, wmax) = Modal(watchWin, frame, work);
        Console.WriteLine($"READABLE   watch: {watchWin.Width:0}x{watchWin.Height:0}{(wmax ? " maximised" : "")}");
        Shot("watch", homeDesk, (wf, wmax, watchWin.Title, Snap(whost, Client(wf, wmax))));
    }

    private static IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T hit) yield return hit;
            foreach (var deeper in FindAll<T>(child)) yield return deeper;
        }
    }

    private static Rect Centre(Size s, Rect within) =>
        new(within.X + Math.Max(0, (within.Width - s.Width) / 2), within.Y + Math.Max(0, (within.Height - s.Height) / 2), s.Width, s.Height);

    // A modal window as Windows places it: its own size, centred on the owner, kept on the work area.
    private static (Rect, bool) Modal(Window w, Rect owner, Rect work)
    {
        if (w.WindowState == WindowState.Maximized) return (work, true);
        var s = new Size(Math.Min(w.Width, work.Width), Math.Min(w.Height, work.Height));
        var r = Centre(s, owner);
        r.X = Math.Max(work.X, Math.Min(r.X, work.Right - s.Width));
        r.Y = Math.Max(work.Y, Math.Min(r.Y, work.Bottom - s.Height));
        return (r, false);
    }

    // The client area under the caption bar (a normal window's outer size also carries its 8 px resize borders).
    private static Size Client(Rect frame, bool max) => max
        ? new Size(frame.Width, frame.Height - 23)
        : new Size(frame.Width - 16, frame.Height - 39);

    private static BitmapSource Snap(FrameworkElement root, Size size)
    {
        void Layout()
        {
            root.Measure(size); root.Arrange(new Rect(size)); root.UpdateLayout();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(System.Windows.Threading.DispatcherPriority.SystemIdle, new Action(() => { }));
            root.Measure(size); root.Arrange(new Rect(size)); root.UpdateLayout();
        }
        Layout();
        var t = System.Diagnostics.Stopwatch.StartNew();
        while (Portraits.PendingThumbs > 0 && t.ElapsedMilliseconds < 15000)
        {
            System.Threading.Thread.Sleep(2);
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() => { }));
        }
        Layout();
        var rtb = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(root);
        rtb.Freeze();
        return rtb;
    }

    private static void Compose(string path, int SW, int SH, List<(Rect Frame, bool Max, string Title, BitmapSource Client)> windows)
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x1E, 0x3A, 0x5C), Color.FromRgb(0x0E, 0x1C, 0x2E), 90), null, new Rect(0, 0, SW, SH));
            var face = new Typeface("Segoe UI");
            foreach (var (f, max, title, client) in windows)
            {
                // The visible frame (a normal window's resize borders are invisible), caption, then the client.
                var vis = max ? f : new Rect(f.X + 8, f.Y, f.Width - 16, f.Height - 8);
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)), new Pen(new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x3A)), 1), vis);
                var text = new FormattedText(title, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, 12, Brushes.White, 1.0);
                double cap = max ? 23 : 31;
                dc.DrawText(text, new Point(vis.X + 12, vis.Y + (cap - text.Height) / 2));
                dc.DrawText(new FormattedText("—    ☐    ✕", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, 12, Brushes.White, 1.0),
                    new Point(vis.Right - 110, vis.Y + (cap - text.Height) / 2));
                dc.DrawImage(client, new Rect(vis.X, vis.Y + cap, client.PixelWidth, client.PixelHeight));
            }
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x1B, 0x1B, 0x1B)), null, new Rect(0, SH - Taskbar, SW, Taskbar));
            for (int i = 0; i < 6; i++)
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x3C, 0x3C, 0x3C)), null, new Rect(SW / 2.0 - 150 + i * 50, SH - Taskbar + 8, 32, 32), 5, 5);
        }
        var rtb = new RenderTargetBitmap(SW, SH, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(path);
        enc.Save(fs);
    }
}
