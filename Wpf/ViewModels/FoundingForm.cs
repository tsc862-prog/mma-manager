using System.Windows.Input;
using MmaManager.Core.Model;
using MmaManager.Wpf.Mvvm;

namespace MmaManager.Wpf.ViewModels;

/// <summary>
/// What every "Found your promotion" form shares, whichever world it founds in: the name, the abbreviation (suggested
/// from the name by the sim until he types his own, handed back when he clears the box), the sim's refusal of the last
/// try, the ask-first hook and the close-on-success hook, and the words over the window and on its button. The Origins
/// form (<see cref="FoundingViewModel"/>) and today's (<see cref="ModernFoundingViewModel"/>) derive from it; the window
/// (<c>FoundPromotionWindow</c>) draws the header and the commit bar from here and the body from the form's own template.
/// </summary>
public abstract class FoundingForm : ObservableObject
{
    protected readonly World _w;

    protected FoundingForm(World w) => _w = w;

    // --- the window's words
    public virtual string Kicker => "FOUND YOUR PROMOTION";
    public virtual string Heading => "Open the doors";
    public abstract string Lede { get; }
    public virtual string FoundButton => "Open the doors…";
    public virtual string FoundTip => "Asks once more first: there is no going back to ringside";
    /// <summary>The window's size for this form, on a screen with room for it (the window shrinks to a smaller work area).</summary>
    public virtual double WindowWidth => 1120;
    public virtual double WindowHeight => 760;
    /// <summary>The smallest the window may be dragged to (or shrunk to fit a screen) before its columns stop reading.</summary>
    public virtual double MinWindowWidth => 960;
    public virtual double MinWindowHeight => 600;

    /// <summary>The abbreviation the sim suggests for a name (never one it would refuse).</summary>
    protected abstract string Suggest(string name);

    /// <summary>The name, the abbreviation or anything else on the form changed: re-check what blocks the doors.</summary>
    protected abstract void Changed();

    // --- the name
    private string _name = "";
    public string Name
    {
        get => _name;
        set
        {
            if (!Set(ref _name, value ?? "")) return;
            if (!_abbreviationEdited) { _abbreviation = Suggest(_name); OnPropertyChanged(nameof(Abbreviation)); }
            Error = "";
            Changed();
        }
    }

    private bool _abbreviationEdited;
    private string _abbreviation = "";
    public string Abbreviation
    {
        get => _abbreviation;
        set
        {
            string v = (value ?? "").ToUpperInvariant();
            if (!Set(ref _abbreviation, v)) return;
            // Typing his own letters stops the suggestion following the name; clearing the box hands it back.
            _abbreviationEdited = v.Length > 0 && v != Suggest(_name);
            Error = "";
            Changed();
        }
    }

    /// <summary>Why the doors can't open yet, checked before he is asked anything (empty when they can).</summary>
    public abstract string BlockReason { get; }
    public bool IsBlocked => BlockReason.Length > 0;

    private string _error = "";
    /// <summary>The sim's refusal of the last try, word for word.</summary>
    public string Error { get => _error; set => Set(ref _error, value ?? ""); }

    /// <summary>Asks before the doors open (wired to a dialog by the window; null in harness renders = yes).</summary>
    public Func<string, string, bool>? Confirm { get; set; }

    /// <summary>The house, once founded (the window closes on it).</summary>
    public Promotion? Founded { get; protected set; }
    public Action? Done { get; set; }

    public abstract ICommand FoundCommand { get; }

    /// <summary>The ask-first line every founding shares: it is for good.</summary>
    protected const string NoWayBack = "This ends watching from ringside: from today you run a promotion, and there is no going back to the seats.";
}
