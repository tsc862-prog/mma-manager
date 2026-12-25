using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using MmaManager.Wpf.ViewModels;

namespace MmaManager.Wpf;

/// <summary>
/// Fight night, paused between fight week and the card (<see cref="FightNightPauseViewModel"/>). Modal over the shell;
/// it cannot be closed or escaped: the night is held in memory, and the only way out runs the card.
/// </summary>
public partial class FightNightPauseWindow : Window
{
    private bool _done;

    public FightNightPauseWindow()
    {
        InitializeComponent();
        // A laptop screen: never taller than the work area (the panel scrolls).
        Height = Math.Min(Height, SystemParameters.WorkArea.Height - 16);
        // Wired only while the window is up (a harness render builds one and never shows it).
        Loaded += (_, _) =>
        {
            if (DataContext is not FightNightPauseViewModel vm) return;
            vm.Confirm = (heading, body, detail, confirm, keep) => MessageWindow.Ask(heading, body, detail, confirm, keep);
            vm.Finished += OnFinished;
        };
        Closed += (_, _) =>
        {
            if (DataContext is not FightNightPauseViewModel vm) return;
            vm.Finished -= OnFinished;
            vm.Confirm = null;
        };
    }

    private void OnFinished() { _done = true; DialogResult = true; }

    private void OnDragBar(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left) DragMove();
    }

    // Esc does nothing here (there is no cancel button); Alt+F4 and the like are refused until the night runs.
    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_done) e.Cancel = true;
        base.OnClosing(e);
    }
}
