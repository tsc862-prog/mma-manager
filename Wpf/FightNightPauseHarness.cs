using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MmaManager.Core.Model;
using MmaManager.Core.Sim.Booking;
using MmaManager.Core.Sim.Generation;
using MmaManager.Core.Sim.Living;
using MmaManager.Core.Sim.Rng;
using MmaManager.Wpf.ViewModels;

namespace MmaManager.Wpf;

/// <summary>
/// `MmaManager.Wpf --renderpause &lt;main|onebout|onebout-nothing|weight|quiet&gt; &lt;dir&gt;`: the fight-night pause, forced.
/// Each case books a card for tonight on a fresh world and picks the event id whose night does what the case wants,
/// the way Tests/FightNightPauseTests does: the night's stream is keyed on the world seed and the event id only, so a
/// replica of fight week's draws (the pullout and weigh-in rolls, in the sim's order) is run over candidate ids, and
/// the card is re-created on the chosen one (burnt ids, the same bouts). Nothing in the sim is touched; the replica is
/// checked against the real report, so a change to fight week's draws fails here instead of passing vacuously.
/// The pause is answered through <see cref="MainViewModel.HeadlessPauseAnswer"/> (headless: no dialog), rendered
/// before and after each answer at the window's size on a 1500x950 and a 1366x768 screen, and the night then runs
/// through the real door (Sim Result or Watch Live). Exit 1 on a failed check.
/// </summary>
internal static class FightNightPauseHarness
{
    private enum Kind { EightBouts, TitleMain, OneLocalBout }

    private static int _fails;
    private static void Check(bool ok, string what)
    {
        Console.WriteLine($"PAUSE {(ok ? "ok" : "FAIL")}: {what}");
        if (!ok) _fails++;
    }

    private static string? Dir;
    private static MainWindow? LastShell;

    public static int Run(string scenario, string dir)
    {
        Directory.CreateDirectory(dir);
        Dir = dir;
        try
        {
            switch (scenario)
            {
                case "main": MainEventLost(dir); break;
                case "moved": MainEventMoved(dir); break;
                case "retry": Retry(); break;
                case "broken": Broken("events/after-card", live: false); break;
                case "brokenweek": Broken("events/weight-misses", live: false); break;
                case "brokenweek-live": Broken("events/pullouts", live: true); break;
                case "onebout": OneBout(dir, answer: true); break;
                case "onebout-nothing": OneBout(dir, answer: false); break;
                case "weight": WeightMiss(dir); break;
                case "quiet": Quiet(); break;
                default: Console.WriteLine($"PAUSE FAIL: unknown case '{scenario}'"); return 1;
            }
        }
        catch (Exception ex) { Console.WriteLine("PAUSE FAIL: " + ex); _fails++; }
        finally { MainViewModel.HeadlessPauseAnswer = null; }
        Console.WriteLine(_fails == 0 ? $"PAUSE {scenario} OK" : $"PAUSE {scenario} FAIL: {_fails} checks");
        return _fails == 0 ? 0 : 1;
    }

    // ---- the cases ----

    // (a) The title main event loses a corner in fight week; a roster stand-in takes the slot and tops the bill.
    private static void MainEventLost(string dir)
    {
        var (vm, w, ev) = Night(3, Kind.TitleMain, (card, p) => p.Pulls.Any(x => x.Bout == card.Count - 1) && p.Misses.Count == 0);
        var announced = ev.Card[^1];
        FighterId? sub = null;
        MainViewModel.HeadlessPauseAnswer = pause =>
        {
            var r = pause.Report;
            Check(r.MainEventLost && r.Lost.Any(l => l.Belt is not null), $"the report has the title main event lost ({r.Lost.Count} lost)");
            Check(pause.Headline.StartsWith("Your main event is off"), $"headline: '{pause.Headline}'");
            Check(!vm.StatusText.Contains("in the books"), $"strip before the run does not claim the books: '{vm.StatusText}'");
            Check(pause.PrimaryText == "Open the doors", $"primary button: '{pause.PrimaryText}'");
            var card = pause.Lost.First(l => l.IsMainEvent);
            Check(card.Options.Count > 0, $"stand-ins listed: {string.Join(" | ", card.Options.Select(o => $"{o.Name} {o.Record} {o.Where} {o.Scouted} {o.CostLine} [{o.BeltLine}] <{o.ButtonText}>"))}");
            Check(card.Options.All(o => o.FreeAgent ? o.ButtonText.StartsWith("Sign for the night: $") : o.ButtonText.StartsWith("Put ")), "free agents say they sign for the night at the price; roster men are put in");
            Render(pause, dir, "main-before");
            var pick = card.Options.FirstOrDefault(o => !o.FreeAgent) ?? card.Options[0];
            sub = pick.Model.Fighter.Id;
            pick.BookCommand.Execute(null);
            Check(card.IsAnswered && card.ErrorLine == "", $"answered: '{card.AnsweredLine}' (error '{card.ErrorLine}')");
            Check(pause.Report.Headliner == card.Model.Replacement, $"the stand-in bout tops the bill again: '{pause.TopLine}'");
            Check(pause.Headline.StartsWith("Your main event was saved"), $"headline re-read: '{pause.Headline}'");
            // Ruslan was another lost bout's stranded man: that bout is now settled, not open.
            foreach (var other in pause.Lost.Where(l => l != card && l.Model.StrandedRebooked(ev) is not null))
                Check(other.IsAnswered && other.AnsweredLine.StartsWith("Settled:") && other.Options.Count == 0 && !other.CanLocal,
                    $"the moved man's own bout reads settled: '{other.AnsweredLine}'");
            Check(pause.OpenLine == "" || !pause.OpenLine.StartsWith("2"), $"open count re-read: '{pause.OpenLine}'");
            Render(pause, dir, "main-after");
            pause.RunCommand.Execute(null);
            Check(pause.IsFinished, "Open the doors finished the pause");
        };
        vm.SimTonightCommand.Execute(null);
        Check(vm.LastPause is not null, "the Sim Result door paused");
        Check(ev.Status == EventStatus.Completed, $"the card ran: {ev.Status}");
        var top = ev.Card[^1];
        Check(sub is { } s && (top.RedCorner == s || top.BlueCorner == s) && top.Outcome is not null,
            $"the stand-in fought on top of the bill: {w.Get(top.RedCorner)?.FullName} vs {w.Get(top.BlueCorner)?.FullName} ({top.Outcome?.Method})");
        Check(!ev.Card.Contains(announced), "the announced main event is not on the card");
        Check(vm.StatusText.Contains($"{ev.Name} is in the books"), $"strip after: '{vm.StatusText}'");
    }

    // (a2) Two lost bouts in one division: the main event's stranded man is booked into the OTHER lost bout. The main
    // event is then settled by the move (still off, nothing left to answer) and must say so, not offer a choice.
    private static void MainEventMoved(string dir)
    {
        var (vm, w, ev) = Night(3, Kind.TitleMain, (card, p) => p.Pulls.Any(x => x.Bout == card.Count - 1) && p.Pulls.Count >= 2 && p.Misses.Count == 0);
        FighterId? diego = null;
        Fight? into = null;
        MainViewModel.HeadlessPauseAnswer = pause =>
        {
            var main = pause.Lost.First(l => l.IsMainEvent);
            diego = main.Model.Stranded;
            var other = pause.Lost.FirstOrDefault(l => !l.IsMainEvent && l.Options.Any(o => o.Model.Fighter.Id == main.Model.Stranded));
            Check(other is not null, "another lost bout offers the main event's stranded man as its stand-in");
            if (other is null) { pause.RunCommand.Execute(null); return; }
            other.Options.First(o => o.Model.Fighter.Id == main.Model.Stranded).BookCommand.Execute(null);
            into = other.Model.Replacement;
            Check(other.IsAnswered && other.AnsweredLine.StartsWith("Answered:"), $"the other bout is answered: '{other.AnsweredLine}'");
            Check(main.IsAnswered && main.AnsweredLine.StartsWith("Settled:") && main.Options.Count == 0 && !main.CanLocal,
                $"the main event reads settled by the move: '{main.AnsweredLine}'");
            Check(pause.Headline.StartsWith("Your main event is off") && pause.Headline.Contains("instead") && !pause.Lede.Contains("left without an opponent"),
                $"headline is honest (off, nothing to answer): '{pause.Headline}' / '{pause.Lede}'");
            Check(pause.Report.Unanswered.Count() == pause.Lost.Count(l => !l.IsAnswered), $"open count agrees with the sim: '{pause.OpenLine}'");
            Render(pause, dir, "moved-after");
            pause.RunCommand.Execute(null);
        };
        vm.SimTonightCommand.Execute(null);
        Check(ev.Status == EventStatus.Completed, $"the card ran: {ev.Status}");
        Check(into is not null && ev.Card.Contains(into) && into.Outcome is not null && diego is { } d
              && ev.Card.Count(f => f.RedCorner == d || f.BlueCorner == d) == 1,
            "the moved man fought once, in the other bout's slot");
    }

    // The hold: up from fight week until the night has run, through a failure in the pause itself. The first pause
    // throws (as a broken window would); the night stays held and unsaveable, and a second press of Sim Result picks
    // up the same report (nothing rolled twice), runs the card, and only then releases the hold.
    private static void Retry()
    {
        var (vm, w, ev) = Night(3, Kind.TitleMain, (card, p) => p.Pulls.Any(x => x.Bout == card.Count - 1) && p.Misses.Count == 0);
        Check(!vm.NightOnHold, "no hold before fight week");
        FightNightReport? first = null;
        MainViewModel.HeadlessPauseAnswer = pause =>
        {
            first = pause.Report;
            Check(vm.NightOnHold, "held while the pause is up");
            throw new InvalidOperationException("the pause window failed (harness)");
        };
        bool threw = false;
        try { vm.SimTonightCommand.Execute(null); } catch (InvalidOperationException) { threw = true; }
        Check(threw && ev.Status == EventStatus.Scheduled, $"the failure left the card unrun: {ev.Status}");
        Check(vm.NightOnHold, "still held after the failure: Save, Autosave, Advance and the rescue save refuse");
        Check(!vm.NightBroken && CrashGuard.RescueRefusal(vm) == "a fight night was on hold",
            "a failure in the pause window leaves the night held, not broken (the bar can still run it)");
        // The way back to the doors: the red fight-night bar is still up and both its buttons still answer.
        Check(vm.IsFightNight && vm.SimTonightCommand.CanExecute(null) && vm.WatchTonightCommand.CanExecute(null),
            $"the fight-night bar is still up after the failure (bar {vm.IsFightNight}, Sim {vm.SimTonightCommand.CanExecute(null)}, Watch {vm.WatchTonightCommand.CanExecute(null)})");
        // (only safe because the hold is up: otherwise Save would open its file dialog)
        var day = w.CurrentDate;
        vm.SaveCommand.Execute(null);
        Check(vm.StatusText.StartsWith("Tonight's card is waiting at the doors"), $"Save says why it refused: '{vm.StatusText}'");
        vm.AdvanceWeekCommand.Execute(null);
        Check(vm.StatusText.StartsWith("Tonight's card is waiting at the doors") && w.CurrentDate == day, $"Advance says why it refused: '{vm.StatusText}'");
        int cardNow = ev.Card.Count;
        bool same = false;
        MainViewModel.HeadlessPauseAnswer = pause =>
        {
            same = ReferenceEquals(pause.Report, first);
            Check(ev.Card.Count == cardNow, "the retry rolled nothing: the card is as fight week left it");
            Check(vm.NightOnHold, "held on the retry");
            pause.RunCommand.Execute(null);
        };
        vm.SimTonightCommand.Execute(null);
        Check(same, "the retry got the same report back");
        Check(ev.Status == EventStatus.Completed, $"the night ran: {ev.Status}");
        Check(!vm.NightOnHold, "the hold is released once the night has run (the autosave after it is not blocked)");
    }

    // A failure from fight week onward, planted with a tick probe that throws on entering a phase: inside fight week
    // (weigh-in day, after the guard and the pullouts have been applied: "brokenweek") or inside the card (after its
    // bouts are fought, before their aftermath: "broken"). Either way the night is not held (the tick keeps only a week
    // it finished rolling, and the card run takes the hold first), so the world is half-run: it must not be saved,
    // rescued, moved on or run again, through Sim or Watch, and fight week must never roll a second time. Loading
    // another world ends that.
    private static void Broken(string phase, bool live)
    {
        var (vm, w, ev) = Night(3, Kind.TitleMain, (card, p) => p.Pulls.Any(x => x.Bout == card.Count - 1) && p.Misses.Count == 0);
        MainViewModel.HeadlessPauseAnswer = pause => pause.RunCommand.Execute(null);
        bool threw = false;
        TickProbe.Current = new ThrowOnPhase(phase);
        try { if (live) vm.WatchTonightCommand.Execute(null); else vm.SimTonightCommand.Execute(null); }
        catch (InvalidOperationException) { threw = true; }
        finally { TickProbe.Current = null; }
        int fought = ev.Card.Count(f => f.Outcome is not null);
        int bouts = ev.Card.Count;
        Check(threw, $"the failure planted in {phase} came out of {(live ? "Watch Live" : "Sim Result")} (card {ev.Status}, {fought} of {bouts} bouts with a result)");
        Check(!vm.NightOnHold, "no night is held after it (so the hold alone does not guard it)");
        Check(vm.NightBroken, "the world is marked as broken off");
        Check(CrashGuard.RescueRefusal(vm) is not null, $"the crash guard writes no rescue file: '{CrashGuard.RescueRefusal(vm)}'");
        var day = w.CurrentDate;
        vm.SaveCommand.Execute(null);   // (refused before any file dialog)
        Check(vm.StatusText.StartsWith($"{ev.Name} broke off part-way through"), $"Save says why it refused: '{vm.StatusText}'");
        vm.AdvanceWeekCommand.Execute(null);
        Check(vm.StatusText.StartsWith($"{ev.Name} broke off") && w.CurrentDate == day, $"Advance refused: '{vm.StatusText}' ({w.CurrentDate:d MMM})");
        // Both of the bar's buttons, with a probe counting any fight week or card that starts.
        var count = new CountPhases();
        TickProbe.Current = count;
        try
        {
            vm.SimTonightCommand.Execute(null);
            bool simSaid = vm.StatusText.StartsWith($"{ev.Name} broke off");
            vm.WatchTonightCommand.Execute(null);
            bool watchSaid = vm.StatusText.StartsWith($"{ev.Name} broke off");
            Check(simSaid && watchSaid, $"Sim Result and Watch Live both refuse and say why (bar {vm.IsFightNight}; strip '{vm.StatusText}')");
        }
        finally { TickProbe.Current = null; }
        Check(count.Started == 0 && ev.Card.Count(f => f.Outcome is not null) == fought && ev.Card.Count == bouts && w.CurrentDate == day,
            $"nothing ran again: {count.Started} fight-week or card phases started, {ev.Card.Count(f => f.Outcome is not null)} results, {ev.Card.Count} bouts");
        vm.StartWorld(new WorldBuilder.Options { Seed = 5 }, "harness: a new world after a broken night");
        Check(!vm.NightBroken && CrashGuard.RescueRefusal(vm) is null, "a new world is not broken, and can be rescued again");
    }

    private sealed class CountPhases : ITickProbe
    {
        public int Started { get; private set; }
        public void Enter(string phase) { if (phase.StartsWith("events/", StringComparison.Ordinal)) Started++; }
        public void Exit(string phase) { }
        public void Count(string helper) { }
    }

    private sealed class ThrowOnPhase : ITickProbe
    {
        private readonly string _phase;
        public ThrowOnPhase(string phase) => _phase = phase;
        public void Enter(string phase) { if (phase == _phase) throw new InvalidOperationException($"planted failure in {phase} (harness)"); }
        public void Exit(string phase) { }
        public void Count(string helper) { }
    }

    // (b) A one-bout card loses its local in fight week: "would be cancelled". Answered with a local stand-in and
    // watched live (the local is billed "Local <Style>" and revealed only if he wins), or left alone and simmed
    // (called off everywhere, never "in the books").
    private static void OneBout(string dir, bool answer)
    {
        var (vm, w, ev) = Night(21, Kind.OneLocalBout, (card, p) => p.Pulls.Count == 1 && p.Pulls[0].Out == card[0].BlueCorner);
        var mine = ev.Card[0].RedCorner;
        Fighter? local = null;
        string billed = "";
        MainViewModel.HeadlessPauseAnswer = pause =>
        {
            var r = pause.Report;
            Check(r.WouldBeCancelled && pause.IsCancelling, "the panel says the card would be cancelled");
            Check(pause.PrimaryText == "Call the card off", $"primary button: '{pause.PrimaryText}'");
            Check(pause.CancelLine.Contains("CALLS") && pause.CancelLine.Contains("standing"), $"footer: '{pause.CancelLine}'");
            Check(pause.Headline.Contains("emptied the card"), $"headline: '{pause.Headline}'");
            var card = pause.Lost.Single();
            Check(card.CanLocal, "an unnamed local can be booked");
            Check(card.NoneLine.Contains("called off"), $"leaving it says the show is called off: '{card.NoneLine}'");
            Render(pause, dir, answer ? "onebout-before" : "onebout-nothing");
            if (!answer) { pause.RunCommand.Execute(null); return; }
            card.SelectedStyle = card.Styles.First(s => s.Style == PrimaryStyle.Grappler);
            card.BookLocalCommand.Execute(null);
            Check(card.IsAnswered, $"answered: '{card.AnsweredLine}' (error '{card.ErrorLine}')");
            Check(!r.WouldBeCancelled && !pause.IsCancelling && pause.PrimaryText == "Start the broadcast", $"no longer cancelling; button '{pause.PrimaryText}'");
            Check(pause.PaddingLine.Length > 0, $"padding re-read: '{pause.PaddingLine}'");
            var bout = card.Model.Replacement!;
            local = w.Get(bout.RedCorner == mine ? bout.BlueCorner : bout.RedCorner);
            billed = local is null ? "" : LocalScene.BilledName(local);
            // (an undiscovered local's FullName is his billing: nobody knows the name he will have if he wins)
            Check(local is { LocalTalent: true } && pause.TopLine.Contains(billed), $"the stand-in is an unnamed local, billed '{billed}': '{pause.TopLine}'");
            Render(pause, dir, "onebout-after");
            pause.RunCommand.Execute(null);
        };
        var records = w.Fighters.Values.ToDictionary(f => f.Id, f => f.Record.ToString());
        if (answer) vm.WatchTonightCommand.Execute(null); else vm.SimTonightCommand.Execute(null);
        Check(vm.LastPause is not null, "the door paused");
        if (!answer)
        {
            Check(ev.Status == EventStatus.Cancelled, $"left alone, the card is called off: {ev.Status}");
            Check(!vm.StatusText.Contains("in the books") && vm.StatusText.Contains("called off"), $"strip: '{vm.StatusText}'");
            Check(!vm.Briefing.Headline.Contains("in the books") && vm.Briefing.Headline.Contains("called off"), $"briefing: '{vm.Briefing.Headline}'");
            Check(!vm.Booking.Status.Contains("in the books"), $"card desk: '{vm.Booking.Status}'");
            Check(!vm.Moments.IsShowing, "no Moment for a card that was called off");
            return;
        }
        Check(ev.Status == EventStatus.Completed, $"the rescued card ran: {ev.Status} ({ev.Card.Count} bouts)");
        // The broadcast: the stand-in walks out billed, and only a reveal after his result names him.
        var wv = vm.Watch;
        var standInBout = ev.Card.First(f => f.RedCorner == mine || f.BlueCorner == mine);
        int bi = ev.Card.IndexOf(standInBout);
        bool won = standInBout.Outcome?.Winner is { } win && win != mine;
        string real = local?.FullName ?? "";
        bool revealed = false, leaked = false;
        WatchLine? line;
        while ((line = wv.StepLine()) is not null)
        {
            if (line.BoutIndex == bi && line.Kind == "Header" && wv.CurrentBout is { } cb)
            {
                Check(cb.RedName == billed || cb.BlueName == billed, $"he walks out as '{billed}' ({cb.RedName} vs {cb.BlueName})");
                string rec = cb.RedName == billed ? cb.RedRecord : cb.BlueRecord;
                string mineRec = cb.RedName == billed ? cb.BlueRecord : cb.RedRecord;
                Check(won ? rec == "Local circuit" : rec.Length > 0, $"his walkout record: '{rec}'");
                Check(mineRec == records[mine], $"your man's walkout record is the one going in: '{mineRec}' (going in {records[mine]})");
            }
            if (line.Kind == "Reveal" && line.BoutIndex == bi) revealed = true;
            else if (won && !revealed && real.Length > 0 && line.Text.Contains(real)) leaked = true;
        }
        Check(!leaked, "no line names the local before his reveal");
        Check(revealed == won, won ? $"he won and was revealed as {real}" : "he lost: nobody is revealed, he stays a local");
        Check(vm.StatusText.Contains($"{ev.Name} is in the books"), $"strip after: '{vm.StatusText}'");
    }

    // (c) A weigh-in miss in the title main event: the belt comes off the line (or the champion is stripped).
    private static void WeightMiss(string dir)
    {
        var (vm, w, ev) = Night(3, Kind.TitleMain, (card, p) => p.Pulls.Count == 0 && p.Misses.Contains(card.Count - 1));
        MainViewModel.HeadlessPauseAnswer = pause =>
        {
            var r = pause.Report;
            var miss = r.WeightMisses.FirstOrDefault(m => m.TitleOffTheLine is not null);
            Check(miss is not null, $"a title came off the line at the scale ({r.WeightMisses.Count} misses)");
            Check(pause.Misses.Any(m => m.HasWarning && (m.Warning.Contains("OFF THE LINE") || m.Warning.Contains("STRIPPED"))),
                $"the panel says it in the strongest words: '{pause.Misses.FirstOrDefault(m => m.HasWarning)?.Warning}'");
            Check(pause.Headline.Contains("missed weight"), $"headline: '{pause.Headline}'");
            foreach (var m in pause.Misses) Console.WriteLine($"PAUSE   miss: {m.Name}: {m.Line}");
            Render(pause, dir, "weight");
            pause.RunCommand.Execute(null);
        };
        vm.WatchTonightCommand.Execute(null);
        Check(vm.LastPause is not null, "the Watch Live door paused");
        Check(ev.Status == EventStatus.Completed && !ev.Card[^1].IsTitleFight, $"the card ran with the main event as a non-title bout: {ev.Status}");
    }

    // (d) A quiet night: no pause, and the night is exactly the night of a run without Prepare.
    private static void Quiet()
    {
        var (vm, w, ev) = Night(3, Kind.EightBouts, (_, p) => p.Pulls.Count == 0 && p.Misses.Count == 0);
        // The shell on fight night: the red bar says the weigh-ins come as the doors open.
        Check(vm.FightNightLine.Contains("weigh-ins"), $"the bar: '{vm.FightNightLine}'");
        vm.Briefing.Blocked(w, ev);
        Check(vm.Briefing.Lede.Contains("weigh-ins"), $"the briefing: '{vm.Briefing.Lede}'");
        vm.Desktop.Open("briefing");
        if (Dir is { } d) RenderShell(LastShell!, d, "fightnight-shell");
        var (_, w2, ev2) = Night(3, Kind.EightBouts, (_, p) => p.Pulls.Count == 0 && p.Misses.Count == 0);
        bool asked = false;
        MainViewModel.HeadlessPauseAnswer = _ => asked = true;
        vm.SimTonightCommand.Execute(null);
        Check(!asked && vm.LastPause is null, "no pause on a quiet night");
        new WorldTick().RunEventLive(w2, ev2, playByPlay: false);   // the one-call night, never prepared
        Check(ev.Id == ev2.Id && ev.Status == ev2.Status && ev.Card.Count == ev2.Card.Count, $"same card: {ev.Status}/{ev2.Status}, {ev.Card.Count}/{ev2.Card.Count} bouts");
        int same = ev.Card.Zip(ev2.Card).Count(p => p.First.RedCorner == p.Second.RedCorner && p.First.BlueCorner == p.Second.BlueCorner
            && p.First.Outcome?.Winner == p.Second.Outcome?.Winner && p.First.Outcome?.Method == p.Second.Outcome?.Method
            && p.First.Outcome?.EndRound == p.Second.Outcome?.EndRound && p.First.Outcome?.EndTimeSeconds == p.Second.Outcome?.EndTimeSeconds);
        Check(same == ev.Card.Count, $"every bout came out the same ({same}/{ev.Card.Count})");
        var f1 = ev.Financials; var f2 = ev2.Financials;
        Check(f1 is not null && f2 is not null && f1.Attendance == f2.Attendance && f1.GateRevenue == f2.GateRevenue,
            $"same house and gate: {f1?.Attendance}/{f2?.Attendance}, {f1?.GateRevenue}/{f2?.GateRevenue}");
        var p1 = w.Get(w.PlayerPromotion)!; var p2 = w2.Get(w2.PlayerPromotion)!;
        Check(p1.Balance == p2.Balance, $"same bank balance after the night: {p1.Balance} / {p2.Balance}");
        Check(w.Fighters.Count == w2.Fighters.Count && w.Mail.Count == w2.Mail.Count, $"same fighters ({w.Fighters.Count}/{w2.Fighters.Count}) and letters ({w.Mail.Count}/{w2.Mail.Count})");
    }

    // ---- the night ----

    private sealed record BoutSpec(FighterId Red, FighterId Blue, int Rounds, bool Title, PrimaryStyle? LocalStyle);
    private sealed record Prediction(List<(int Bout, FighterId Out)> Pulls, List<int> Misses);

    // A fresh career, a card for tonight booked on the event id whose fight week does what the case wants.
    private static (MainViewModel Vm, World World, Event Ev) Night(ulong seed, Kind kind, Func<IReadOnlyList<Fight>, Prediction, bool> want)
    {
        var win = new MainWindow();
        var vm = (MainViewModel)win.DataContext;
        vm.StartWorld(kind == Kind.OneLocalBout
            ? new WorldBuilder.Options { Seed = seed, Founding = new WorldBuilder.FoundingSpec { Prestige = 15, Divisions = new[] { WeightClass.Lightweight } } }
            : new WorldBuilder.Options { Seed = seed }, "Harness: a fight-night pause.");
        var w = vm.LiveWorld!;
        var booking = new PlayerBooking();
        var first = Book(w, booking, kind, null);
        var specs = first.Card.Select(f => new BoutSpec(f.RedCorner, f.BlueCorner, f.ScheduledRounds, f.IsTitleFight,
            w.Get(f.BlueCorner) is { LocalTalent: true } l ? l.PrimaryStyle : null)).ToList();
        int burn = -1;
        for (int k = 0; k < 5000 && burn < 0; k++)
            if (want(first.Card, Predict(w, first, first.Id.Value + k))) burn = k;
        if (burn < 0) throw new InvalidOperationException("no event id in range gives that night");
        var ev = first;
        if (burn > 0)
        {
            booking.CancelEvent(w, first);
            w.Events.Remove(first.Id);
            for (int i = 1; i < burn; i++) w.NewEventId();
            ev = Book(w, booking, kind, specs);
        }
        Check(ev.Id.Value == first.Id.Value + burn, $"booked {ev.Name} (event id {ev.Id.Value}, {burn} ids burnt), {ev.Card.Count} bouts");
        var check = Predict(w, ev, ev.Id.Value);
        Check(want(ev.Card, check), $"the replica still wants this night: {check.Pulls.Count} pullouts, {check.Misses.Count} misses");
        vm.Contracts.OnChanged?.Invoke();   // the shell sees tonight's card: fight night
        Check(vm.IsFightNight, $"fight night is up: '{vm.FightNightLine}'");
        LastShell = win;
        return (vm, w, ev);
    }

    private static Event Book(World w, PlayerBooking booking, Kind kind, List<BoutSpec>? again)
    {
        var promo = w.Get(w.PlayerPromotion)!;
        var ev = booking.CreateEvent(w, w.CurrentDate);
        string? err;
        if (again is not null)
        {
            // AddBout puts each new bout first in the running order: book the main event (the last) first.
            foreach (var b in Enumerable.Reverse(again))
            {
                bool ok = b.LocalStyle is { } st
                    ? booking.AddLocalBout(w, ev, b.Red, st, b.Rounds, out err)
                    : booking.AddBout(w, ev, b.Red, b.Blue, b.Rounds, b.Title, out err);
                if (!ok) throw new InvalidOperationException(err);
            }
            return ev;
        }
        if (kind == Kind.OneLocalBout)
        {
            var a = SignFreeAgent(w, f => f.WeightClass == WeightClass.Lightweight && f.Sex == Sex.Male);
            SignFreeAgent(w, f => f.WeightClass == WeightClass.Lightweight && f.Sex == Sex.Male && f.Id != a.Id);   // a roster body for a stand-in
            if (!booking.AddLocalBout(w, ev, a.Id, PrimaryStyle.Striker, 3, out err)) throw new InvalidOperationException(err);
            return ev;
        }
        if (kind == Kind.TitleMain)
        {
            var div = promo.Divisions.First(d => d.Sex == Sex.Male && d.Title is not null
                && w.Get(d.Title!.Value)?.CurrentChampion is { } c && w.Get(c)!.IsMatchReady(ev.Date)
                && d.Rankings.Count >= 2 && w.Get(d.Rankings[0])!.IsMatchReady(ev.Date));
            var champ = w.Get(div.Title!.Value)!.CurrentChampion!.Value;
            if (!booking.AddBout(w, ev, champ, div.Rankings[0], 5, titleFight: true, out err)) throw new InvalidOperationException(err);
        }
        // the undercard (each new bout goes below the first one booked, which stays the main event)
        foreach (var div in promo.Divisions.Where(d => d.Sex == Sex.Male))
        {
            var pool = booking.AvailableRoster(w, ev, div.WeightClass).ToList();
            for (int i = 0; i + 1 < pool.Count && i < 4 && ev.Card.Count < 8; i += 2)
                booking.AddBout(w, ev, pool[i].Id, pool[i + 1].Id, 3, false, out _);
            if (ev.Card.Count >= 8) break;
        }
        return ev;
    }

    private static Fighter SignFreeAgent(World world, Func<Fighter, bool> pick)
    {
        var promo = world.Get(world.PlayerPromotion)!;
        var f = world.FreeAgents().Where(x => !x.LocalTalent && x.IsMatchReady(world.CurrentDate) && pick(x)).OrderBy(x => x.Id.Value).First();
        var exp = new Core.Sim.Contracts.FighterValuation().Evaluate(world, f);
        Core.Sim.Contracts.ContractLifecycle.Sign(world, f, new ContractOffer
        {
            Fighter = f.Id, Promotion = promo.Id,
            PursePerFight = exp.AskingPurse, WinBonus = exp.AskingWinBonus, Fights = exp.DesiredFights,
        }, world.CurrentDate);
        return f;
    }

    // The replica of fight week's draws (Tests/FightNightPauseTests.Predict): pullouts, then weigh-ins, on the
    // night's keyed stream. Read-only: it builds its own generator and touches nothing in the world.
    private static Prediction Predict(World w, Event ev, int eventId)
    {
        var rng = new SimRandom(SimRandom.Mix(w.RngSeed, 0xE0E0_0000UL ^ (ulong)eventId));
        var card = ev.Card.ToList();
        var pulls = new List<(int, FighterId)>();
        var gone = new HashSet<int>();
        for (int i = 0; i < card.Count; i++)
            foreach (var id in new[] { card[i].RedCorner, card[i].BlueCorner })
            {
                if (w.Get(id) is not { Status: FighterStatus.Active }) continue;
                if (!rng.Chance(0.03)) continue;
                rng.Range(3, 8);
                pulls.Add((i, id)); gone.Add(i);
                break;
            }
        var misses = new List<int>();
        for (int i = 0; i < card.Count; i++)
        {
            if (gone.Contains(i) || card[i].WeightMissBy is not null || card[i].OpenWeight) continue;
            var m = rng.Chance(0.5) ? card[i].RedCorner : card[i].BlueCorner;
            var other = m == card[i].RedCorner ? card[i].BlueCorner : card[i].RedCorner;
            if (!rng.Chance(Miss(w.Get(m))))
            {
                m = other;
                if (!rng.Chance(Miss(w.Get(m)))) continue;
            }
            if (w.Get(m) is not { Status: FighterStatus.Active } f || f.LocalTalent) continue;
            rng.Range(2, 5);
            misses.Add(i);
        }
        return new Prediction(pulls, misses);
    }

    private static double Miss(Fighter? f) => f is null ? 0 : 0.02 * (1.9 - f.Temperament.Professionalism.Value / 100.0 * 1.6);

    // ---- the picture ----

    // The whole shell on fight night (the red bar and the briefing), at both screen sizes.
    private static void RenderShell(MainWindow win, string dir, string name)
    {
        foreach (var (tag, sw, sh) in new[] { ("1500x950", 1500, 950), ("1366x768", 1366, 768) })
        {
            var root = (FrameworkElement)win.Content;
            var size = new Size(sw, sh);
            root.Measure(size); root.Arrange(new Rect(size)); root.UpdateLayout();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(System.Windows.Threading.DispatcherPriority.SystemIdle, new Action(() => { }));
            root.Measure(size); root.Arrange(new Rect(size)); root.UpdateLayout();
            var rtb = new RenderTargetBitmap(sw, sh, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(root);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(rtb));
            string p = Path.Combine(dir, $"{name}-{tag}.png");
            using (var fs = File.Create(p)) enc.Save(fs);
            Console.WriteLine($"PAUSE PNG -> {Path.GetFullPath(p)}");
        }
    }

    // The panel at its window size on a 1500x950 screen and on a 1366x768 laptop (work area less the taskbar).
    private static void Render(FightNightPauseViewModel pause, string dir, string name)
    {
        foreach (var (tag, sw, sh) in new[] { ("1500x950", 1500, 950), ("1366x768", 1366, 768) })
        {
            var win = new FightNightPauseWindow { DataContext = pause };
            var root = (FrameworkElement)win.Content;
            win.Content = null;
            double width = Math.Min(win.Width, sw - 40), height = Math.Min(820, sh - 40 - 16);
            var host = new System.Windows.Controls.Border { Background = (Brush)Application.Current.Resources["Bg"], Child = root, DataContext = pause };
            var size = new Size(width, height);
            host.Measure(size); host.Arrange(new Rect(size)); host.UpdateLayout();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(System.Windows.Threading.DispatcherPriority.SystemIdle, new Action(() => { }));
            host.Measure(size); host.Arrange(new Rect(size)); host.UpdateLayout();
            var rtb = new RenderTargetBitmap((int)width, (int)height, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(host);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(rtb));
            string p = Path.Combine(dir, $"{name}-{tag}.png");
            using (var fs = File.Create(p)) enc.Save(fs);
            Console.WriteLine($"PAUSE PNG -> {Path.GetFullPath(p)} ({width}x{height})");
            host.Child = null;
            win.Close();
        }
    }
}
