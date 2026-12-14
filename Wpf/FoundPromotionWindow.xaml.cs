using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MmaManager.Wpf.ViewModels;

namespace MmaManager.Wpf;

/// <summary>
/// The FOUND YOUR PROMOTION window, from ringside in either world: Origins (<see cref="FoundingViewModel"/>) or today's
/// sport (<see cref="ModernFoundingViewModel"/>). Founding itself is the form's (which calls the sim); the window
/// wires the ask-first dialog, sizes itself to the form, and closes once the house exists.
/// </summary>
public partial class FoundPromotionWindow : Window
{
    public FoundPromotionWindow(FoundingForm vm, bool interactive = true)
    {
        InitializeComponent();
        DataContext = vm;
        // The form's size where the screen has room; on a smaller work area (a laptop at 125% or 150% scaling), the
        // work area less a margin, so the commit bar never falls under the taskbar. The columns scroll inside.
        var fit = Fit(vm, WorkAreaOverride ?? SystemParameters.WorkArea);
        Width = fit.Width; Height = fit.Height;
        MinWidth = fit.MinWidth; MinHeight = fit.MinHeight;
        // CenterOwner can still put it past the work area's edge (an owner on its own monitor, or moved): pull it back in.
        Loaded += (_, _) =>
        {
            var wa = WorkAreaOverride ?? SystemParameters.WorkArea;
            if (Left + ActualWidth > wa.Right) Left = Math.Max(wa.Left, wa.Right - ActualWidth);
            if (Top + ActualHeight > wa.Bottom) Top = Math.Max(wa.Top, wa.Bottom - ActualHeight);
            if (Left < wa.Left) Left = wa.Left;
            if (Top < wa.Top) Top = wa.Top;
        };
        if (interactive)
            vm.Confirm = (body, detail) => MessageWindow.Ask($"Open {vm.Name.Trim()}?", body, detail, "Open the doors", "Not yet");
        vm.Done = () => { if (IsLoaded) DialogResult = true; };
        Loaded += (_, _) => Find<TextBox>(this, "NameBox")?.Focus();
    }

    public FoundingForm Model => (FoundingForm)DataContext;

    /// <summary>Harness: pretend the screen's work area is this (render the window as a small laptop would show it).</summary>
    internal static Rect? WorkAreaOverride;

    /// <summary>Room kept between the window and the work area's edges when it has to shrink.</summary>
    public const double ScreenMargin = 16;

    /// <summary>The window's size and minimum on a work area: the form's own size, capped to the area less a margin.</summary>
    internal static (double Width, double Height, double MinWidth, double MinHeight) Fit(FoundingForm vm, Rect workArea)
    {
        double maxW = Math.Max(320, workArea.Width - 2 * ScreenMargin), maxH = Math.Max(320, workArea.Height - 2 * ScreenMargin);
        double w = Math.Min(vm.WindowWidth, maxW), h = Math.Min(vm.WindowHeight, maxH);
        return (w, h, Math.Min(vm.MinWindowWidth, w), Math.Min(vm.MinWindowHeight, h));
    }

    private static T? Find<T>(DependencyObject root, string name) where T : FrameworkElement
    {
        var stack = new Stack<DependencyObject>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var d = stack.Pop();
            if (d is T t && t.Name == name) return t;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) stack.Push(VisualTreeHelper.GetChild(d, i));
        }
        return null;
    }
}
