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
        Width = vm.WindowWidth;
        Height = vm.WindowHeight;
        if (interactive)
            vm.Confirm = (body, detail) => MessageWindow.Ask($"Open {vm.Name.Trim()}?", body, detail, "Open the doors", "Not yet");
        vm.Done = () => { if (IsLoaded) DialogResult = true; };
        Loaded += (_, _) => Find<TextBox>(this, "NameBox")?.Focus();
    }

    public FoundingForm Model => (FoundingForm)DataContext;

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
