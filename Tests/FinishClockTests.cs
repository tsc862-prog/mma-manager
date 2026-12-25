using System.Text.RegularExpressions;
using MmaManager.Core.Model;
using MmaManager.Core.Sim.Engine;
using MmaManager.Core.Sim.Generation.Origins;
using MmaManager.Core.Sim.Rng;

namespace MmaManager.Tests;

/// <summary>
/// The finish clock. A finish in the last exchange of a round used to be stamped at the full round
/// length ("R2 5:00", as if it came at the bell) because that exchange is clamped to end on the
/// bell. Only a stoppage BETWEEN rounds (doctor, corner) is stamped at the round's end. The fix is
/// display only: who wins, how, in which round, the stats, the card and every word of commentary
/// stay exactly as they were.
/// </summary>
public class FinishClockTests
{
    private static readonly Regex Stamp = new(@"^R(\d+) (\d+):(\d\d) — ", RegexOptions.Compiled);

    private sealed record Bout(FightOutcome O, string? Detail, int RoundLength);

    /// <summary>The golden pairings (today's rules, 3 or 5 rounds of 3, 4 or 5 minutes), then each
    /// Origins rule set, text on.</summary>
    private static IEnumerable<Bout> Bouts(int modern = 4000, int perRuleSet = 600)
    {
        var pool = FightLab.GoldenFighters(400);
        var rng = new SimRandom(0x601D_3A57_E200UL);
        var engine = new FightEngine();
        for (int i = 0; i < modern; i++)
        {
            int r = rng.Next(0, pool.Count);
            int b = rng.Next(0, pool.Count - 1);
            if (b >= r) b++;
            int rounds = rng.Chance(0.2) ? 5 : 3;
            int roundSeconds = rng.Next(0, 10) switch { 0 => 180, 1 => 240, _ => 300 };
            var p = new FightParams { ScheduledRounds = rounds, RoundSeconds = roundSeconds, GeneratePlayByPlay = true, TextSeed = (ulong)(7 + i) };
            var o = engine.Simulate(pool[r], pool[b], p, SimRandom.Mix(0x601D_B007UL, (ulong)i), out var detail);
            yield return new Bout(o, detail, roundSeconds);
        }
        for (int k = 0; k < OriginsPromotions.All.Count; k++)
        {
            var rules = OriginsPromotions.All[k].ToFightRules();
            for (int i = 0; i < perRuleSet; i++)
            {
                int r = rng.Next(0, pool.Count);
                int b = rng.Next(0, pool.Count - 1);
                if (b >= r) b++;
                var p = new FightParams { Rules = rules, GeneratePlayByPlay = true, TextSeed = (ulong)(31 + i) };
                var o = engine.Simulate(pool[r], pool[b], p, SimRandom.Mix(0x601D_C10CUL + (ulong)k, (ulong)i), out var detail);
                int len = rules.RoundMinutes is int m ? m * 60 : p.RoundSeconds;
                yield return new Bout(o, detail, Math.Clamp(len, 60, 3600));
            }
        }
    }

    private static bool BetweenRounds(string? detail) => detail is "TKO: corner" or "TKO: doctor, between rounds";

    private static bool InRoundFinish(Bout x) =>
        x.Detail is not null && !BetweenRounds(x.Detail) && x.O.Winner is not null;

    /// <summary>
    /// Over the same bouts: everything but the time (winner, method, round, finish detail, both
    /// statlines, the stored card) and every play-by-play line with its clock stamp cut off.
    /// Captured on main (591b115) BEFORE the clock fix; the fix must leave it exactly as it was.
    /// </summary>
    private const string TimelessMain = "a293a9217e36c10b";

    private sealed record Tally(int Finishes, int AtBell, int Disagree, int LateStamps, string Timeless);

    private static Tally Run()
    {
        int finishes = 0, atBell = 0, mismatched = 0, late = 0;
        var cards = new FightLab.Fnv();
        foreach (var x in Bouts())
        {
            var o = x.O;
            // Everything but the time, and every line with its clock stamp cut off.
            cards.Add(o.Winner?.Value ?? -1); cards.Add((int)o.Method); cards.Add(o.EndRound);
            cards.Add(x.Detail ?? "-");
            foreach (var s in o.Stats.OrderBy(kv => kv.Key.Value).Select(kv => kv.Value))
            {
                cards.Add(s.SignificantStrikesLanded); cards.Add(s.SignificantStrikesAttempted);
                cards.Add(s.TakedownsLanded); cards.Add(s.TakedownsAttempted);
                cards.Add(s.SubmissionAttempts); cards.Add(s.KnockdownsScored); cards.Add(s.ControlTimeSeconds);
            }
            FightLab.HashCard(cards, o);
            foreach (var line in o.PlayByPlay!) cards.Add(Stamp.Replace(line, "R$1 — "));

            if (!InRoundFinish(x)) continue;
            finishes++;
            if (o.EndTimeSeconds >= x.RoundLength) atBell++;
            else if (o.EndTimeSeconds >= x.RoundLength - 30) late++;
            var last = o.PlayByPlay!.LastOrDefault(l => Stamp.IsMatch(l));
            var m = last is null ? null : Stamp.Match(last);
            if (m is null || int.Parse(m.Groups[1].Value) != o.EndRound
                || int.Parse(m.Groups[2].Value) * 60 + int.Parse(m.Groups[3].Value) != x.RoundLength - o.EndTimeSeconds)
                mismatched++;
        }
        return new Tally(finishes, atBell, mismatched, late, cards.Hex);
    }

    private static readonly Lazy<Tally> Result = new(Run);

    [Fact]
    public void NoFinishInsideARound_IsStampedAtTheBell()
    {
        // Before the fix: 161 of 2,960 in-round finishes (5.4%) read the full round length.
        var t = Result.Value;
        Assert.True(t.Finishes > 2000, $"only {t.Finishes} in-round finishes");
        Assert.Equal(0, t.AtBell);
        // The last exchange still finishes fights: they now read late in the round, not at the bell.
        Assert.True(t.LateStamps > 100, $"{t.LateStamps} finishes in the last 30 seconds");
    }

    [Fact]
    public void TheFinishLine_AgreesWithTheResult()
    {
        // The play-by-play counts down from the same whole second the result counts up from
        // (before: 2,796 of 2,960 finish lines were a second off, or read 0:00 against a 5:00 result).
        Assert.Equal(0, Result.Value.Disagree);
    }

    [Fact]
    public void OnlyTheClockMoved()
    {
        // Who won, how, when (the round), the stats, the card and every word of commentary are what
        // they were on main; only the clock stamps changed.
        Assert.Equal(TimelessMain, Result.Value.Timeless);
    }

    [Fact]
    public void ABellExchangeFinish_EndsOnTheSimClockAtTheBell_ButIsStampedInsideTheRound()
    {
        var pool = FightLab.GoldenFighters(60);
        var engine = new FightEngine();
        int found = 0;
        for (int i = 0; i < 4000 && found < 5; i++)
        {
            var (red, blue) = (pool[i % 60], pool[(i * 7 + 1) % 60]);
            if (red == blue) continue;
            var p = new FightParams { GeneratePlayByPlay = false };
            var o = engine.Simulate(red, blue, p, new SimRandom(SimRandom.Mix(5151, (ulong)i)), out var redEnd, out var blueEnd);
            if (o.Winner is null || redEnd.EndClockSeconds != p.RoundSeconds) continue;
            if (o.Method is FightMethod.UnanimousDecision or FightMethod.SplitDecision or FightMethod.MajorityDecision) continue;
            if (o.EndTimeSeconds == p.RoundSeconds) continue;   // a stoppage on the stool: really at the round's end
            found++;
            Assert.Equal(redEnd.EndClockSeconds, blueEnd.EndClockSeconds);
            Assert.InRange(o.EndTimeSeconds, p.RoundSeconds - 30, p.RoundSeconds - 1);
        }
        Assert.True(found >= 5, $"only {found} bell-exchange finishes found");
    }

    [Fact]
    public void TheBracket_ChargesCageTimeOffTheSimClock_NotTheStamp()
    {
        // A first-round bout stamped at 0:10 whose sim clock ran the full 20 minutes: the winner carries the debt of
        // 20 minutes into the final, not of 10 seconds.
        var rules = OriginsPromotions.All[0].ToFightRules();
        var field = FightLab.GoldenFighters(4);
        var top = field[0];
        BoutCondition? carried = null;
        int bout = 0;
        OneNightBracket.Run(field, null, rules, 1200, (r, b, p) =>
        {
            bout++;
            if (r == top && bout > 1) carried = p.RedStart;
            if (b == top && bout > 1) carried = p.BlueStart;
            var end = BoutCondition.Fresh with { EndClockSeconds = 1200 };
            return new BracketBoutResult(new FightOutcome
            {
                Winner = r.Id, Loser = b.Id, Method = FightMethod.SubmissionTap, EndRound = 1, EndTimeSeconds = 10,
            }, end, end);
        });
        Assert.NotNull(carried);
        var expected = BoutCondition.Fresh.AfterRest(top, 1200 / 60.0);
        Assert.Equal(expected.Stamina, carried!.Stamina, 9);
        Assert.NotEqual(BoutCondition.Fresh.AfterRest(top, 10 / 60.0).Stamina, carried.Stamina, 3);
    }

    [Fact]
    public void TheClockIsTheSameWithTextOnOrOff()
    {
        var pool = FightLab.GoldenFighters(60);
        var engine = new FightEngine();
        for (int i = 0; i < 600; i++)
        {
            var (red, blue) = (pool[i % 60], pool[(i * 7 + 1) % 60]);
            if (red == blue) continue;
            var on = engine.Simulate(red, blue, new FightParams { GeneratePlayByPlay = true }, SimRandom.Mix(4242, (ulong)i));
            var off = engine.Simulate(red, blue, new FightParams { GeneratePlayByPlay = false }, SimRandom.Mix(4242, (ulong)i));
            Assert.Equal((on.Winner, on.Method, on.EndRound, on.EndTimeSeconds), (off.Winner, off.Method, off.EndRound, off.EndTimeSeconds));
        }
    }
}
