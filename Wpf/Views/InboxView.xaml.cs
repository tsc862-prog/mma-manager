using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using MmaManager.Core.Model;
using MmaManager.Wpf.ViewModels;

namespace MmaManager.Wpf.Views;

/// <summary>
/// The Inbox. The letter list is rebuilt whenever the world moves on (every app refresh), so the view keeps the
/// player's place across a rebuild: a list at the top stays at the top (the new letters come in there, in view), and a
/// list scrolled down keeps the same letter at the same height. Only a letter opened from elsewhere (the briefing's
/// "The letter") scrolls the list to it; a refresh that keeps the open letter open never does (playtest: the list
/// jumped down to the open letter after every advance, so the new letters above it were out of sight).
/// </summary>
public partial class InboxView : UserControl
{
    private MailViewModel? _vm;

    public InboxView()
    {
        InitializeComponent();
        // Wired when the list gets the inbox (the app window sets the view's data context), released on Unloaded. A view
        // closed without ever being loaded or unloaded (a never-shown harness shell; a window closed in the frame it
        // opened) keeps its data context and gets no Unloaded, so every handler also checks the view is still an open
        // window on the desk and lets go if not (OnDesk): a closed inbox never answers, nor takes a deep link's scroll.
        LettersList.DataContextChanged += (_, e) => Wire(e.NewValue as MailViewModel);
        Unloaded += (_, _) => Wire(null);
        Loaded += (_, _) => Wire(LettersList.DataContext as MailViewModel);   // (back in the tree after an unload)
    }

    private void Wire(MailViewModel? vm)
    {
        if (ReferenceEquals(vm, _vm)) return;
        if (_vm is not null)
        {
            _vm.Rebuilding -= Capture;
            _vm.Rebuilt -= Restore;
            _vm.Revealed -= Reveal;
            Wired--;
        }
        _vm = vm;
        if (vm is null) return;
        Wired++;
        vm.Rebuilding += Capture;
        vm.Rebuilt += Restore;
        vm.Revealed += Reveal;
        // Opened by a deep link (before this view existed): show the letter it was opened on. Opened any other way it
        // starts at the top, where new mail lands, even if an old letter is still open on the right.
        Reveal();
    }

    // Where the list was before a rebuild: at the top, or the first letter showing and how far down it sat.
    private enum Place { Unknown, Top, Anchor }
    private Place _place;
    private MailMessage? _anchor;
    private double _anchorY;

    private ScrollViewer? Scroller => FirstChild<ScrollViewer>(LettersList);

    /// <summary>This view is the content of a window open on the desk (false once its window has closed).</summary>
    private bool OnDesk() => DataContext is MainViewModel m && m.Desktop.Windows.Any(w => ReferenceEquals(w.Content, this));

    /// <summary>Views wired to an inbox right now (harness: a closed one must not stay wired past its next event).</summary>
    internal static int Wired { get; private set; }

    private void Capture()
    {
        _place = Place.Unknown;
        _anchor = null;
        if (!OnDesk()) { Wire(null); return; }
        if (Scroller is not { } sv || LettersList.ActualHeight <= 0) return;
        if (sv.VerticalOffset <= 0.5) { _place = Place.Top; return; }
        for (int i = 0; i < LettersList.Items.Count; i++)
        {
            if (LettersList.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement row || !row.IsArrangeValid) continue;
            double y = row.TransformToAncestor(sv).Transform(new Point(0, 0)).Y;
            if (y + row.ActualHeight <= 0) continue;
            if (LettersList.Items[i] is LetterModel l) { _anchor = l.Model; _anchorY = y; _place = Place.Anchor; }
            return;
        }
    }

    private void Restore()
    {
        var place = _place;
        var anchor = _anchor;
        double anchorY = _anchorY;
        _place = Place.Unknown;
        if (place == Place.Unknown) return;
        // After the rebuilt list has been laid out (its rows exist then).
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (!OnDesk() || Scroller is not { } sv) return;
            int at = anchor is null ? -1 : IndexOf(anchor);
            if (place == Place.Top || at < 0) { sv.ScrollToTop(); return; }
            // Rows are near enough one height: jump close, then correct on the row itself.
            double rowH = LettersList.Items.Count > 0 ? sv.ExtentHeight / LettersList.Items.Count : 0;
            sv.ScrollToVerticalOffset(Math.Max(0, at * rowH - anchorY));
            sv.UpdateLayout();
            if (LettersList.ItemContainerGenerator.ContainerFromIndex(at) is FrameworkElement row && row.IsArrangeValid)
            {
                double y = row.TransformToAncestor(sv).Transform(new Point(0, 0)).Y;
                sv.ScrollToVerticalOffset(Math.Max(0, sv.VerticalOffset + y - anchorY));
            }
        }));
    }

    // A letter opened from elsewhere may sit far down the list: bring it into view (after any restore above). Only when
    // the inbox asks for it (OpenLetter), once: a hook-up or a refresh never scrolls on its own.
    private void Reveal()
    {
        if (_vm is null) return;
        // Checked once the window is on the desk (a view being opened is wired just before its window is added).
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (_vm is not { } vm) return;
            if (!OnDesk()) { Wire(null); return; }   // a closed inbox: let go, and leave the scroll to the open one
            if (!vm.TakeScrollToOpen() || vm.Selected is not { } open || !LettersList.Items.Contains(open)) return;
            // A list just made (the inbox opened by the link) may not be laid out yet: lay it out, so its rows exist to scroll to.
            if (!LettersList.IsArrangeValid || LettersList.ActualHeight <= 0) LettersList.UpdateLayout();
            LettersList.ScrollIntoView(open);
        }));
    }

    private int IndexOf(MailMessage m)
    {
        for (int i = 0; i < LettersList.Items.Count; i++)
            if (LettersList.Items[i] is LetterModel l && ReferenceEquals(l.Model, m)) return i;
        return -1;
    }

    private static T? FirstChild<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T hit) return hit;
            if (FirstChild<T>(child) is { } deeper) return deeper;
        }
        return null;
    }
}
