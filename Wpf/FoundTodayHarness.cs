using System.IO;
using MmaManager.Core.Model;
using MmaManager.Core.Sim.Living;
using MmaManager.Core.Sim.Scouting;
using MmaManager.Wpf.ViewModels;

namespace MmaManager.Wpf;

/// <summary>
/// Harness side of founding a house from ringside in today's world (<see cref="ModernFoundingViewModel"/>): the form
/// filled as a player would fill it, the founding itself through the form's own command, and the checks that the desk
/// then belongs to an owner and nothing a watcher had is left behind. Used by `--renderapp --watch --foundtoday`,
/// `--smokeapps` (foundtoday, foundlate) and `--closecheck` (foundtoday).
/// </summary>
internal static class FoundTodayHarness
{
    public const string DefaultName = "Harbour Lights Fighting";
    public const string DefaultCity = "Toronto";

    static string Arg(string[] args, string flag, string fallback) =>
        args.Contains(flag) ? args[Array.IndexOf(args, flag) + 1] : fallback;

    /// <summary>
    /// The form in a state: empty (as it opens), filled (--name, --city, --scale N, --lane N, --nowomens), or refused
    /// (filled, with the name of the biggest live house: the sim says it is taken).
    /// </summary>
    public static ModernFoundingViewModel Form(World w, string state, string[] args)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var f = new ModernFoundingViewModel(w);
        Console.WriteLine($"FOUNDTODAY form built in {clock.ElapsedMilliseconds} ms: {f.ShownCities.Count} lead cities of {f.CityCount}; "
                          + $"scales [{string.Join(" | ", f.Scales.Select(s => $"{s.Name} {s.Bank} {s.Standing}"))}]; presets [{string.Join(" | ", f.Presets.Select(p => p.Name))}]");
        if (state == "empty") { Say(f, "empty"); return f; }

        clock.Restart();
        f.Name = state == "refused"
            ? w.Promotions.Values.Where(p => !p.Defunct).OrderByDescending(p => p.Prestige.Value).ThenBy(p => p.Id.Value).First().Name
            : Arg(args, "--name", DefaultName);
        Console.WriteLine($"FOUNDTODAY name typed: preview in {clock.ElapsedMilliseconds} ms");
        clock.Restart();
        if (!f.PickCity(Arg(args, "--city", DefaultCity))) throw new InvalidOperationException("no such city");
        Console.WriteLine($"FOUNDTODAY city picked: preview in {clock.ElapsedMilliseconds} ms");
        if (args.Contains("--scale")) f.SelectedScale = f.Scales[int.Parse(Arg(args, "--scale", "1"))];
        if (args.Contains("--lane")) f.SelectedPreset = f.Presets[int.Parse(Arg(args, "--lane", "0"))];
        if (args.Contains("--nowomens")) f.Womens = false;
        Say(f, state);
        return f;
    }

    static void Say(ModernFoundingViewModel f, string state) =>
        Console.WriteLine($"FOUNDTODAY {state}: name '{f.Name}' ({f.Abbreviation}); city {f.SelectedCity?.Name}; scale {f.SelectedScale.Name}; preset '{f.SelectedPreset?.Name}'; "
                          + $"bank {f.PreviewBank}; {f.PreviewStanding}; markets {f.Markets.Count} [{string.Join(" | ", f.Markets.Select(m => $"{m.Title}: {m.Count}, {m.Faces.Count} faces"))}]; "
                          + $"class '{f.ClassLine}'; targets '{f.TargetsLine}'; refusal '{f.BlockReason}' "
                          + $"(name '{f.NameRefusal}', abbr '{f.AbbreviationRefusal}', city '{f.CityRefusal}', divisions '{f.DivisionsRefusal}', general '{f.GeneralRefusal}')");

    /// <summary>Found through the form's own command, then hand the result to the shell as the window would.</summary>
    public static ModernFoundingResult Found(MainViewModel vm, ModernFoundingViewModel f)
    {
        if (!vm.FoundPromotionCommand.CanExecute(null)) throw new InvalidOperationException("Found your promotion is not offered to this watcher");
        f.FoundCommand.Execute(null);
        if (f.Result is null) throw new InvalidOperationException("founding refused: " + f.Error);
        vm.AfterFoundingToday(f.Result);
        Console.WriteLine($"FOUNDTODAY founded {f.Result.Promotion.Name} ({f.Result.Promotion.Abbreviation}) on {vm.LiveWorld!.CurrentDate:d MMM yyyy}: "
                          + $"class {f.Result.FoundingClass.Count}, backer '{f.Result.Sponsor}', apps [{string.Join(", ", vm.Desktop.PromotionApps.Select(a => a.Id))}], "
                          + $"open [{string.Join(", ", vm.Desktop.Windows.Select(x => x.Spec.Id))}], moment {vm.Moments.Current?.GetType().Name}; status: {vm.StatusText}");
        return f.Result;
    }

    /// <summary>
    /// Refusals land under the field the sim refused, whatever words they carry; and a picked preset stays picked
    /// even when another preset has the same divisions.
    /// </summary>
    static void CheckRouting(World w, string label)
    {
        var taken = w.Promotions.Values.Where(p => !p.Defunct).OrderByDescending(p => p.Prestige.Value).ThenBy(p => p.Id.Value).First();
        void Expect(string what, ModernFoundingViewModel f, Func<ModernFoundingViewModel, string> field)
        {
            if (f.BlockReason.Length == 0) throw new InvalidOperationException($"{what}: not refused");
            if (field(f) != f.BlockReason) throw new InvalidOperationException(
                $"{what}: '{f.BlockReason}' landed under the wrong field (name '{f.NameRefusal}', abbr '{f.AbbreviationRefusal}', city '{f.CityRefusal}', scale '{f.ScaleRefusal}', divisions '{f.DivisionsRefusal}', general '{f.GeneralRefusal}')");
        }

        // A good name full of other fields' words, with a taken abbreviation: the abbreviation is refused.
        var f1 = new ModernFoundingViewModel(w) { Name = "Capital City Abbreviation FC" };
        f1.PickCity(DefaultCity);
        f1.Abbreviation = taken.Abbreviation;
        Expect("taken abbreviation", f1, f => f.AbbreviationRefusal);
        // The same words, with no city: the city is refused, not the name.
        var f2 = new ModernFoundingViewModel(w) { Name = "Capital City Abbreviation FC" };
        Expect("no city", f2, f => f.CityRefusal);
        // A taken name: the name is refused.
        var f3 = new ModernFoundingViewModel(w) { Name = taken.Name };
        f3.PickCity(DefaultCity);
        Expect("taken name", f3, f => f.NameRefusal);
        // Every men's division off: the divisions are refused.
        var f4 = new ModernFoundingViewModel(w) { Name = "Capital City Abbreviation FC" };
        f4.PickCity(DefaultCity);
        foreach (var l in f4.Lines.Where(l => l.On).ToList()) l.On = false;
        Expect("no divisions", f4, f => f.DivisionsRefusal);

        // Every preset, picked, is the one highlighted (a lane with exactly the size's own set included).
        var f5 = new ModernFoundingViewModel(w) { Name = "Capital City Abbreviation FC" };
        int twins = 0;
        foreach (var s in f5.Scales)
        {
            f5.SelectedScale = s;
            for (int i = 0; i < f5.Presets.Count; i++)
            {
                var pick = f5.Presets[i];
                f5.SelectedPreset = pick;
                if (!ReferenceEquals(f5.SelectedPreset, pick)) throw new InvalidOperationException($"picked '{pick.Name}' at {s.Name}, '{f5.SelectedPreset?.Name}' is highlighted");
                if (i > 0 && pick.Classes.ToHashSet().SetEquals(f5.Presets[0].Classes)) twins++;
            }
            f5.SelectedPreset = f5.Presets[0];
        }
        Console.WriteLine($"OK    {label,-8} refusals land by field (abbr, city, name, divisions; the name 'Capital City Abbreviation FC'); every preset stays picked ({twins} lane(s) equal to a size's set)");
    }

    static string Fingerprint(World w) =>
        $"{w.CurrentDate} player {w.HasPlayer} houses {w.Promotions.Count} fighters {w.Fighters.Count} mail {w.Mail.Count} news {w.News.Count} "
        + $"bank {w.Promotions.Values.Sum(p => p.Balance.Amount)}";

    /// <summary>
    /// A watcher founds in today's world after <paramref name="weeks"/> weeks: a refused try first (a taken name: nothing
    /// changes), then the real one; every check that the desk is an owner's now and nothing watcher-only remains; a week
    /// and a month on; a save and load that comes back as the owner. The caller then opens every app.
    /// </summary>
    public static void Check(MainViewModel vm, string label, int weeks, bool lateInYear = false)
    {
        vm.StartWorld(Core.Sim.Booking.WorldBuilder.Options.ModernObserver(42), NewGameWindow.WatchSummary);
        var w = vm.LiveWorld!;
        if (lateInYear)
            while (w.CurrentDate < new DateOnly(w.CurrentDate.Year, 12, 18)) vm.AdvanceWeekCommand.Execute(null);
        else
            for (int i = 0; i < weeks; i++) vm.AdvanceWeekCommand.Execute(null);
        if (!vm.IsWatchingToday) throw new InvalidOperationException("not watching today's sport");
        if (!vm.Ringside.CanFound) throw new InvalidOperationException("Ringside does not offer founding today: " + vm.Ringside.FoundRefusal);
        Console.WriteLine($"OK    {label,-8} {w.CurrentDate:d MMM yyyy}: Ringside offers it: '{vm.Ringside.FoundLine}' / '{vm.Ringside.FoundDetail}'");

        // A refused try: the name of a house that already exists. Nothing may change.
        string before = Fingerprint(w);
        var refused = Form(w, "refused", Array.Empty<string>());
        refused.FoundCommand.Execute(null);   // pressed anyway (a CommandManager command does not check CanExecute on Execute)
        if (refused.Result is not null || w.HasPlayer) throw new InvalidOperationException("a taken name founded a house");
        if (refused.NameRefusal.Length == 0) throw new InvalidOperationException($"the taken name's refusal was not set by the name: '{refused.BlockReason}'");
        if (Fingerprint(w) != before) throw new InvalidOperationException($"a refused founding changed the world: {before} -> {Fingerprint(w)}");
        Console.WriteLine($"OK    {label,-8} refused as it should: '{refused.Error}', the world unchanged");
        CheckRouting(w, label);

        // The real one.
        var form = Form(w, "filled", Array.Empty<string>());
        var preview = (form.PreviewBank, form.ClassLine, form.TargetsLine);
        var r = Found(vm, form);
        var promo = r.Promotion;

        // An owner's desk now.
        string[] houseApps = { "home", "briefing", "roster", "book", "planner", "contracts", "finance", "media", "org", "inbox" };
        var apps = vm.Desktop.PromotionApps.Select(a => a.Id).ToList();
        var missing = houseApps.Except(apps).ToList();
        if (vm.IsObserving || vm.IsWatchingToday || !w.HasPlayer || w.PlayerPromotion != promo.Id) throw new InvalidOperationException("still a watcher after founding");
        if (missing.Count > 0) throw new InvalidOperationException($"house apps missing after founding: {string.Join(", ", missing)}");
        if (apps.Contains("ringside") || vm.Desktop.Windows.Any(x => x.Spec.Id == "ringside")) throw new InvalidOperationException("Ringside still on an owner's desk");
        if (!vm.Desktop.Windows.Any(x => x.Spec.Id == "home")) throw new InvalidOperationException("the Dashboard did not open");
        if (vm.Moments.Current is not FoundingMoment fm) throw new InvalidOperationException("no doors-open moment");
        if (vm.Desktop.Observing || vm.Desktop.PromotionSectionTitle != "YOUR PROMOTION") throw new InvalidOperationException("the launcher still reads RINGSIDE");
        if (vm.AdvanceQuarterCommand.CanExecute(null) || vm.FoundPromotionCommand.CanExecute(null)) throw new InvalidOperationException("a watcher's command is still offered");
        if (vm.OrgName != promo.Name || !vm.BalanceText.Contains('$')) throw new InvalidOperationException($"the taskbar still reads '{vm.OrgName}' / '{vm.BalanceText}'");
        if (w.Mail.Count(m => !m.Read) == 0 || vm.Mail.UnreadCount == 0) throw new InvalidOperationException("the welcome letter is not in the inbox");
        if (vm.DeskNotes.Any(n => n.Contains("ringside", StringComparison.OrdinalIgnoreCase))) throw new InvalidOperationException("the sticky note still says ringside");
        if (!vm.ScoutTip.StartsWith("Your scouts", StringComparison.Ordinal)) throw new InvalidOperationException("the profile still says the read is the public one");
        if (vm.IsFightNight) throw new InvalidOperationException("a fight-night bar on founding day");
        // His scouts read his kids now (never the truth, never the public read once he has a house).
        foreach (var p in r.FoundingClass)
        {
            var kid = w.Get(p.Fighter)!;
            if (FighterRow.Scouted(w, kid) != ScoutingService.PerceivedAbility(w, promo, kid)) throw new InvalidOperationException("a card reads the public read after founding");
        }
        var card = fm.Class.FirstOrDefault();
        if (card is not null && card.Scout != ScoutingService.PerceivedAbility(w, promo, card.Model)) throw new InvalidOperationException("the moment's class reads someone else's read");
        // The Fighters app's promotion filter knows his house (built while watching, it did not).
        vm.Desktop.Open("fighters");
        if (!vm.FightersPage.PromotionOptions.Any(o => o.Label.StartsWith("My promotion", StringComparison.Ordinal))) throw new InvalidOperationException("the Fighters filter has no 'My promotion'");
        bool late = PlayerFounding.LateInYear(w.CurrentDate);
        if (late != promo.Objectives.All(o => o.Kind != ObjectiveKind.RunEvents)) throw new InvalidOperationException("the year's targets do not match the founding date");
        Console.WriteLine($"OK    {label,-8} owner's desk: apps [{string.Join(", ", apps)}]; taskbar '{vm.OrgName}' {vm.BalanceText}; unread {vm.Mail.UnreadCount}; "
                          + $"notes [{string.Join(" | ", vm.DeskNotes)}]; facts [{string.Join(" | ", fm.Facts.Select(x => $"{x.Label}: {x.Value}"))}]; preview said {preview}");

        // Carry on, a week and a month (the owner's clock: the briefing, no ringside stops).
        vm.Moments.Dismiss();
        vm.AdvanceWeekCommand.Execute(null);
        if (vm.Ringside.Stop is not null) throw new InvalidOperationException("a ringside stop after founding");
        vm.AdvanceMonthCommand.Execute(null);
        if (w.Get(promo.Id) is not { Defunct: false }) throw new InvalidOperationException("the house folded in a month");
        Console.WriteLine($"OK    {label,-8} a week and a month on: {w.CurrentDate:d MMM yyyy}, {vm.BalanceText}, briefing '{vm.Briefing.Headline}', status '{vm.StatusText}'");

        // A save and load comes back as the owner.
        string tmp = Path.Combine(Path.GetTempPath(), $"foundtoday-{label}-{Environment.ProcessId}.mmasave");
        Persistence.SaveGame.Save(w, tmp);
        vm.LoadFromPath(tmp);
        File.Delete(tmp);
        var lw = vm.LiveWorld!;
        if (vm.IsObserving || lw.Get(lw.PlayerPromotion)?.Name != promo.Name) throw new InvalidOperationException("the save loaded back as a watcher");
        if (vm.Desktop.PromotionApps.Any(a => a.Id == "ringside")) throw new InvalidOperationException("Ringside on the desk after a load");
        vm.AdvanceWeekCommand.Execute(null);
        Console.WriteLine($"OK    {label,-8} saved and loaded as the owner of {lw.Get(lw.PlayerPromotion)!.Name}; a week on: {lw.CurrentDate:d MMM yyyy}");
    }
}
