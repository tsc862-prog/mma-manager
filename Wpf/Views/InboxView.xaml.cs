using System.Windows.Controls;

namespace MmaManager.Wpf.Views;

public partial class InboxView : UserControl
{
    public InboxView() { InitializeComponent(); }

    // A letter opened from elsewhere (the briefing's "The letter") may sit far down the list: bring it into view.
    private void Letters_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox list && list.SelectedItem is { } item) list.ScrollIntoView(item);
    }
}
