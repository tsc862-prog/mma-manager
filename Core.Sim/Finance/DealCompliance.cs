using MmaManager.Core.Model;

namespace MmaManager.Core.Sim.Finance;

/// <summary>
/// The one place a partner's contract terms are read against a card. Sponsors
/// and networks share the same requirement vocabulary (<see cref="DealRequirement"/>);
/// this audits a settled event against a term sheet and says, per clause, whether
/// the promotion delivered. Structural clauses (rules, card shape, title fight)
/// can also be audited BEFORE the card runs — that subset powers the booking
/// screen's compliance warnings.
/// </summary>
public static class DealCompliance
{
    public readonly record struct Clause(DealRequirement Requirement, bool Met, string Text);

    /// <summary>Audit every requirement against the (settled) event. Cadence clauses are skipped — they're checked monthly, not per card.</summary>
    public static List<Clause> Audit(World world, Event ev, IEnumerable<DealRequirement> requirements) =>
        requirements.Where(r => r.Kind != DealRequirementKind.EventCadence)
            .Select(r => new Clause(r, Meets(world, ev, r), Describe(r)))
            .ToList();

    /// <summary>The clauses that can be judged from the booking alone (no results or box office needed).</summary>
    public static bool IsStructural(DealRequirementKind kind) => kind is
        DealRequirementKind.StandardRules or DealRequirementKind.TitleFight or
        DealRequirementKind.MinMainCard or DealRequirementKind.MaxMainCard or
        DealRequirementKind.MinStarPower or DealRequirementKind.MinLocalFighters;

    public static bool Meets(World world, Event ev, DealRequirement req)
    {
        var promo = world.Get(ev.Promotion);
        switch (req.Kind)
        {
            case DealRequirementKind.MinCardQuality:
                // nothing ran — judged elsewhere (cancellation)
                return CardAverage(ev) is not { } avg || avg >= req.Threshold;

            case DealRequirementKind.MinLocalFighters:
                return CountLocals(world, ev) >= req.Threshold;

            case DealRequirementKind.StandardRules:
                return promo is null || (promo.Rules.RoundMinutes >= 5 && promo.Rules.StandardRounds >= 3);

            case DealRequirementKind.MinStarPower:
                if (ev.Card.Count == 0) return false;
                var main = ev.Card[^1];
                return Math.Max(
                    world.Get(main.RedCorner)?.Intangibles.Popularity.Value ?? 0,
                    world.Get(main.BlueCorner)?.Intangibles.Popularity.Value ?? 0) >= req.Threshold;

            case DealRequirementKind.MinAttendance:
                return (ev.Financials?.Attendance ?? 0) >= req.Threshold;

            case DealRequirementKind.TitleFight:
                return ev.Card.Any(f => f.IsTitleFight);

            case DealRequirementKind.MinMainCard:
                return ev.EffectiveMainCard >= req.Threshold;

            case DealRequirementKind.MaxMainCard:
                return ev.EffectiveMainCard <= req.Threshold;

            case DealRequirementKind.EventCadence:
                return true;   // a calendar clause — audited by the monthly tick

            default:
                return true;
        }
    }

    /// <summary>The average fight rating of the bouts that were fought (null when none were): what a card-quality clause judges.</summary>
    public static double? CardAverage(Event ev)
    {
        var fought = ev.Card.Where(f => f.Outcome is not null).ToList();
        return fought.Count == 0 ? null : fought.Average(f => (double)Flavor.MatchRating.Of(f));
    }

    /// <summary>
    /// An average fight rating as the post-show mail reads it: cut (never rounded up) to a tenth, with a
    /// whole number shown bare. Cutting means a card under a clause's line can never read as on it
    /// (41.96 against "42+" is "41.9", not "42").
    /// </summary>
    public static string RatingText(double rating)
    {
        // (+1e-9: an average like 41.3 is stored a hair under and must not cut to 41.2. A card's
        // average is a sum of whole ratings over its bouts, so a real miss is short by far more.)
        double cut = Math.Floor(rating * 10 + 1e-9) / 10;
        return cut.ToString(cut == Math.Floor(cut) ? "0" : "0.0", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// A clause that was MISSED, in the post-show mail: what the card delivered next to what the partner asked
    /// ("average fight rating 39.4 against their 42+"). A clause with no figure to show (rules, a belt), or one
    /// that was met, reads as it does on the term sheet (<see cref="Describe"/>). Text only; the verdict is <see cref="Meets"/>.
    /// </summary>
    public static string DescribeMiss(World world, Event ev, DealRequirement req)
    {
        if (Meets(world, ev, req)) return Describe(req);
        int t = req.Threshold;
        switch (req.Kind)
        {
            case DealRequirementKind.MinCardQuality when CardAverage(ev) is { } avg:
                return $"average fight rating {RatingText(avg)} against their {t}+";
            case DealRequirementKind.MinLocalFighters:
                int locals = CountLocals(world, ev);
                return $"{locals} local fighter{(locals == 1 ? "" : "s")} on the card against their {t}+";
            case DealRequirementKind.MinStarPower when ev.Card.Count > 0:
                var main = ev.Card[^1];
                int pop = Math.Max(world.Get(main.RedCorner)?.Intangibles.Popularity.Value ?? 0,
                                   world.Get(main.BlueCorner)?.Intangibles.Popularity.Value ?? 0);
                return $"a main event topped at popularity {pop} against their {t}+";
            case DealRequirementKind.MinAttendance:
                return $"{ev.Financials?.Attendance ?? 0:N0} through the door against their {t:N0}+";
            case DealRequirementKind.MinMainCard:
                return $"{ev.EffectiveMainCard} main-card fight{(ev.EffectiveMainCard == 1 ? "" : "s")} against their {t}+";
            case DealRequirementKind.MaxMainCard:
                return $"{ev.EffectiveMainCard} main-card fight{(ev.EffectiveMainCard == 1 ? "" : "s")} against their {t} at most";
            default:
                return Describe(req);
        }
    }

    /// <summary>A fighter is "local" to the card if they're from the host region (or are local-scene talent).</summary>
    private static int CountLocals(World world, Event ev) =>
        ev.Card.SelectMany(f => new[] { f.RedCorner, f.BlueCorner })
            .Distinct()
            .Select(id => world.Get(id))
            .Count(f => f is not null && (f.LocalTalent
                || f.Nationality == ev.Region
                || (f.HomeCity is { } hc && world.Get(hc)?.Region == ev.Region)));

    /// <summary>The clause as it reads on the term sheet.</summary>
    public static string Describe(DealRequirement req) => req.Kind switch
    {
        DealRequirementKind.MinCardQuality => $"cards must deliver (avg fight rating {req.Threshold}+)",
        DealRequirementKind.MinLocalFighters => $"{req.Threshold}+ local fighters on the card",
        DealRequirementKind.StandardRules => "orthodox rules (5-minute rounds, 3+ round bouts)",
        DealRequirementKind.MinStarPower => $"a main-eventer people know (popularity {req.Threshold}+)",
        DealRequirementKind.MinAttendance => $"a real house ({req.Threshold:N0}+ attendance)",
        DealRequirementKind.TitleFight => "a belt on the line",
        DealRequirementKind.MinMainCard => $"at least {req.Threshold} main-card fights",
        DealRequirementKind.MaxMainCard => $"at most {req.Threshold} main-card fights",
        DealRequirementKind.EventCadence => $"an event at least every {req.Threshold} days",
        _ => req.Kind.ToString(),
    };
}
