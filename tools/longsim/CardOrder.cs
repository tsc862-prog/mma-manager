using MmaManager.Core.Model;
using MmaManager.Core.Sim.Org;

namespace LongSim;

/// <summary>
/// Where an AI house puts its draws on the night (compare's CARD ORDER block). For every AI card that runs, with the
/// fighters' popularity read the week BEFORE (what the public knew when the bill was set; a man added on the night,
/// local filler or a late stand-in, is read after) and the running order and main-card split as the card was FOUGHT
/// (DURABLE: Event.Card, Event.MainCardFights), by the house's tier then:
/// <list type="bullet">
/// <item>cards with a split at all (a house nobody airs fights its whole card as the main card);</item>
/// <item>of the bouts with a corner at 50+ / 70+, the share on the prelims;</item>
/// <item>cards whose best-known fighter is on the prelims (nobody as well known on the main card);</item>
/// <item>MISORDERED cards: a prelim bout whose better-known man outdraws the better-known man of some main-card bout
/// that is neither the main event nor a title fight (what a sort could fix without touching who fights whom);</item>
/// <item>cards whose main event is not a title fight and is not among the top two bouts by combined popularity.</item>
/// </list>
/// Observes only; no draws.
/// </summary>
public sealed class CardOrder
{
    public sealed class Row
    {
        public int Cards, Split, Bouts50, Prelim50, Bouts70, Prelim70, PrelimBouts, StarOnPrelims, Misordered, Misordered50,
            NonTitleMain, MainNotTop2;
    }

    public readonly Dictionary<string, Row> By = new();
    /// <summary>Set: watch only this house's cards (shoesweep's founded org, which the harness runs as an AI house).</summary>
    public PromotionId? Only;
    private readonly Dictionary<EventId, string> _pending = new();
    private readonly Dictionary<FighterId, int> _pop = new();

    public void BeforeWeek(World world)
    {
        _pending.Clear();
        _pop.Clear();
        var horizon = world.CurrentDate.AddDays(8);
        foreach (var ev in world.Events.Values)
        {
            if (ev.Status != EventStatus.Scheduled || ev.Date > horizon || ev.Promotion == world.PlayerPromotion) continue;
            if (Only is { } only && ev.Promotion != only) continue;
            if (world.Get(ev.Promotion) is not { } p || p.Defunct) continue;
            _pending[ev.Id] = p.Abbreviation == "AFC" ? "AFC" : OrgSizing.Label(OrgSizing.SizeOf(p));
            foreach (var f in ev.Card)
                foreach (var id in new[] { f.RedCorner, f.BlueCorner })
                    if (world.Get(id) is { } x) _pop[id] = x.Intangibles.Popularity.Value;
        }
    }

    public void AfterWeek(World world)
    {
        foreach (var (id, tier) in _pending)
        {
            if (world.Get(id) is not { Status: EventStatus.Completed } ev || ev.Card.Count < 2) continue;
            int Pop(FighterId f) => _pop.TryGetValue(f, out var v) ? v : world.Get(f)?.Intangibles.Popularity.Value ?? 0;
            int Draw(Fight f) => Math.Max(Pop(f.RedCorner), Pop(f.BlueCorner));
            int Sum(Fight f) => Pop(f.RedCorner) + Pop(f.BlueCorner);

            if (!By.TryGetValue(tier, out var r)) By[tier] = r = new Row();
            r.Cards++;
            bool split = ev.EffectiveMainCard < ev.Card.Count;
            if (split) r.Split++;
            var main = ev.Card[^1];
            int top = ev.Card.Max(Draw);
            bool topOnMain = false;
            int minMainDraw = int.MaxValue;
            foreach (var f in ev.Card)
            {
                bool pre = ev.IsPrelim(f);
                int d = Draw(f);
                if (d >= 50) { r.Bouts50++; if (pre) r.Prelim50++; }
                if (d >= 70) { r.Bouts70++; if (pre) r.Prelim70++; }
                if (pre) r.PrelimBouts++;
                else
                {
                    if (d == top) topOnMain = true;
                    if (!ReferenceEquals(f, main) && !f.IsTitleFight) minMainDraw = Math.Min(minMainDraw, d);
                }
            }
            if (split && !topOnMain) r.StarOnPrelims++;
            if (split && minMainDraw != int.MaxValue)
            {
                var beat = ev.Card.Where(f => ev.IsPrelim(f) && Draw(f) > minMainDraw).ToList();
                if (beat.Count > 0) r.Misordered++;
                if (beat.Any(f => Draw(f) >= 50)) r.Misordered50++;
            }
            if (!main.IsTitleFight)
            {
                r.NonTitleMain++;
                int ms = Sum(main);
                if (ev.Card.Count(f => !ReferenceEquals(f, main) && Sum(f) > ms) >= 2) r.MainNotTop2++;
            }
        }
    }

    public static void Print(List<CardOrder> runs, string who = "AI cards that ran")
    {
        if (runs.Count == 0) return;
        Console.WriteLine();
        Console.WriteLine($"  --- CARD ORDER ({who}; popularity read the week before; order and split as fought; DURABLE: Event.Card, MainCardFights) ---");
        Console.WriteLine("    draw = the better-known corner's popularity. misordered = a prelim bout outdraws a main-card bout that is neither the main event nor a title fight.");
        foreach (var t in new[] { "AFC", "International", "Continental", "National", "Regional", "City", "Local" })
        {
            var rows = runs.Select(x => x.By.GetValueOrDefault(t)).Where(x => x is not null).Select(x => x!).ToList();
            int cards = rows.Sum(x => x.Cards);
            if (cards == 0) continue;
            int split = rows.Sum(x => x.Split);
            static string P(int a, int b) => b == 0 ? "   -  " : $"{100.0 * a / b,5:0.0}%";
            Console.WriteLine($"    {t,-14} cards {cards,6} · split {P(split, cards)} · prelim bouts/split card {(split == 0 ? 0 : rows.Sum(x => x.PrelimBouts) / (double)split),4:0.0}"
                + $" · 50+ bouts on prelims {P(rows.Sum(x => x.Prelim50), rows.Sum(x => x.Bouts50))} (of {rows.Sum(x => x.Bouts50)})"
                + $" · 70+ on prelims {P(rows.Sum(x => x.Prelim70), rows.Sum(x => x.Bouts70))} (of {rows.Sum(x => x.Bouts70)})");
            Console.WriteLine($"    {"",-14} best-known man on prelims: {P(rows.Sum(x => x.StarOnPrelims), cards)} of cards ({P(rows.Sum(x => x.StarOnPrelims), split)} of split)"
                + $" · misordered {P(rows.Sum(x => x.Misordered), cards)} of cards ({P(rows.Sum(x => x.Misordered), split)} of split; with a 50+ prelim {P(rows.Sum(x => x.Misordered50), cards)})"
                + $" · non-title main event outside top 2 by combined pop {P(rows.Sum(x => x.MainNotTop2), rows.Sum(x => x.NonTitleMain))} (of {rows.Sum(x => x.NonTitleMain)})");
        }
    }
}
