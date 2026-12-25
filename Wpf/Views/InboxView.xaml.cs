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
        // Wired by the list's (inherited) data context, not Loaded: it comes when the app window takes the view and goes
        // (null) when the window closes and the view leaves the tree, so a closed inbox holds no handler on the inbox.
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
        }
        _vm = vm;
        if (vm is null) return;
        vm.Rebuilding += Capture;
        vm.Rebuilt += Restore;
        vm.Revealed += Reveal;
        // A freshly opened inbox shows the letter it was opened on (a deep link before the window existed).
        if (vm.Selected is not null) Reveal();
    }

    // Where the list was before a rebuild: at the top, or the first letter showing and how far down it sat.
    private enum Place { Unknown, Top, Anchor }
    private Place _place;
    private MailMessage? _anchor;
    private double _anchorY;

    private ScrollViewer? Scroller => FirstChild<ScrollViewer>(LettersList);

    private void Capture()
    {
        _place = Place.Unknown;
        _anchor = null;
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
            if (Scroller is not { } sv) return;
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

    // A letter opened from elsewhere may sit far down the list: bring it into view (after any restore above).
    private void Reveal() =>
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (_vm?.Selected is { } open && LettersList.Items.Contains(open)) LettersList.ScrollIntoView(open);
        }));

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
