using System.Windows;

namespace MmaManager.Wpf;

/// <summary>
/// The fight-night broadcast, as its own window: opens when the player watches a
/// card live and closes back to the shell when the night is over. DataContext is
/// the shell MainViewModel (the hosted WatchView binds to its Watch property).
/// </summary>
public partial class WatchWindow : Window
{
    public WatchWindow()
    {
        InitializeComponent();
        // Its content zooms with the text size, and the window opens to suit the screen.
        if (Content is FrameworkElement root) Shell.DisplayPreferences.Zoom(root);
        Shell.ScreenArea.FitBigWindow(this, 1900, 1180);
    }
}
