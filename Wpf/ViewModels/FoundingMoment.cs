using System.Windows.Input;
using MmaManager.Core.Model;
using MmaManager.Core.Sim.Living;
using MmaManager.Core.Sim.Org;
using MmaManager.Wpf.Art;

namespace MmaManager.Wpf.ViewModels;

/// <summary>One thing to do next on the founding moment: a number, what, why, and the door to it.</summary>
public sealed record FoundingStep(string Number, string Title, string Detail, ICommand Command);

/// <summary>
/// DOORS OPEN: the moment a watcher of today's sport founds his own house (<see cref="ModernFounding.Found"/>).
/// His house as it stands that day: the logo, the name and the home, the bank, the backer, the year's ask, the
/// founding class with their faces (his scouts' reads now: <see cref="FighterCardModel"/> reads through his house),
/// and the three things to do next (the accountant's first letter, kept as <see cref="Letter"/>, is the third).
/// Built once from the sim's result and shown at once, so it holds the class as <see cref="FighterCardModel"/>s, which
/// hold that day's <see cref="Fighter"/> and <see cref="World"/> objects, not ids. Nothing re-reads it after a refresh:
/// opening a fighter from a card goes by his id, and the moment is gone once dismissed.
/// </summary>
public sealed class FoundingMoment : MomentViewModel
{
    /// <summary>The founding class as cards (his scouts' reads), the best few first.</summary>
    public IReadOnlyList<FighterCardModel> Class { get; init; } = Array.Empty<FighterCardModel>();
    public string ClassLabel { get; init; } = "";
    public string ClassMore { get; init; } = "";
    public bool HasClassMore => ClassMore.Length > 0;
    public string Letter { get; init; } = "";
    public IReadOnlyList<FoundingStep> Steps { get; init; } = Array.Empty<FoundingStep>();

    /// <summary>How many of the class the moment shows by face (the rest are named in a line).</summary>
    public const int ClassShown = 6;

    /// <param name="go">Carry on from the moment to an app (by its tab), the way the step buttons do.</param>
    public static FoundingMoment For(World w, ModernFoundingResult r, Func<int, ICommand> go)
    {
        var promo = r.Promotion;
        var today = w.CurrentDate;
        var city = promo.HomeCity is { } hc ? w.Get(hc) : null;
        var country = city is null ? null : w.Get(city.Country);
        string where = city is null ? FighterRow.Pretty(promo.BaseRegion.ToString()) : country is null ? city.Name : $"{city.Name}, {country.Name}";
        int shows = promo.Objectives.FirstOrDefault(o => o.Kind == ObjectiveKind.RunEvents)?.Target ?? 0;
        bool late = PlayerFounding.LateInYear(today);

        // The class: his scouts' reads now (the result's order: best read first, id as the last word).
        var cards = r.FoundingClass.Select(p => w.Get(p.Fighter)).OfType<Fighter>().Select(f => new FighterCardModel(f, w)).ToList();
        int more = Math.Max(0, cards.Count - ClassShown);

        return new FoundingMoment
        {
            Weight = 100,
            Kicker = $"OPEN FOR BUSINESS  ·  {today:d MMMM yyyy}".ToUpperInvariant(),
            Headline = "DOORS OPEN.",
            Name = promo.Name,
            Subline = where,
            Org = $"{OrgSizing.Label(OrgSizing.SizeOf(promo))}-tier house  ·  prestige {promo.Prestige.Value}  ·  {promo.Abbreviation}",
            OrgLogo = LogoFactory.ForPromotion(promo),
            Facts = new[]
            {
                new MomentFact("IN THE BANK", promo.Balance.ToString(), "and nobody on the payroll yet"),
                new MomentFact("YOUR BACKER", r.Sponsor ?? "None yet", r.Sponsor is null ? "the sponsors will come with the crowds" : "signed on as the hometown backer"),
                new MomentFact("DIVISIONS", $"{promo.Divisions.Count}, every belt vacant", ""),
                late ? new MomentFact("THIS YEAR", "No targets", $"they start on 1 January {today.Year + 1}")
                     : new MomentFact("THIS YEAR", $"{shows} show{(shows == 1 ? "" : "s")}", "and the year in the black"),
            },
            ClassLabel = cards.Count == 0 ? "NOBODY TRIED OUT" : $"YOUR FOUNDING CLASS  ·  {cards.Count} LOCAL KIDS TRIED OUT  ·  YOUR SCOUTS' FIRST READ",
            Class = cards.Take(ClassShown).ToList(),
            ClassMore = more == 0 ? "" : $"and {more} more: every one is on the free-agent market, discovered by you.",
            Letter = r.Welcome,
            Steps = new[]
            {
                new FoundingStep("1", "Sign the kids", "Green, 0-0 and grateful: they sign for less with you than with anyone. Then fill the gaps off the free-agent market.", go(Tab.Contracts)),
                new FoundingStep("2", "Book your first card", "Pick a date and a hall, and put your new signings on it. The first night is how the town finds out you exist.", go(Tab.BookEvent)),
                new FoundingStep("3", "Read the accountant's letter", "The money, the backer and what the owner wants from your first year, in the inbox.", go(Tab.Inbox)),
            },
        };
    }
}
