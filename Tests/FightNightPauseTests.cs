using MmaManager.Core.Model;
using MmaManager.Core.Sim.Booking;
using MmaManager.Core.Sim.Living;
using MmaManager.Core.Sim.Rng;

namespace MmaManager.Tests;

/// <summary>
/// The player's fight night in two steps (WorldTick.PrepareFightNight, then RunEventLive): the pause changes no
/// outcome when the player answers nothing, rolls fight week once, says what fight week did, and lets a stand-in (a
/// roster man, a free agent or an unnamed local) save a lost bout without moving the night's stream.
/// <para>How the cases are found without touching the stream: the night's stream is keyed only on the world seed and
/// the event id, so each test books the same card on a fresh world after burning N event ids, and a replica of
/// fight week's draws (<see cref="Predict"/>: the pullout and weigh-in rolls, in RollPullouts' and RollWeightMisses'
/// order) picks the N whose stream pulls the bout it wants. The replica is checked against what actually happened, so a
/// change to fight week's draws turns these red rather than letting them pass vacuously.</para>
/// </summary>
public class FightNightPauseTests
{
    private enum Kind { EightBouts, TitleMain, OneLocalBout }

    // ---- setup ----

    private static (World World, Event Card) Setup(ulong seed, int burn, Kind kind)
    {
        World world = kind == Kind.OneLocalBout
            ? new WorldBuilder().Build(new WorldBuilder.Options
            {
                Seed = seed,
                Founding = new WorldBuilder.FoundingSpec { Prestige = 15, Divisions = new[] { WeightClass.Lightweight } },
            })
            : new WorldBuilder().Build(new WorldBuilder.Options { Seed = seed });
        var booking = new PlayerBooking();
        if (kind == Kind.OneLocalBout)
        {
            var a = SignFreeAgent(world, f => f.WeightClass == WeightClass.Lightweight && f.Sex == Sex.Male);
            SignFreeAgent(world, f => f.WeightClass == WeightClass.Lightweight && f.Sex == Sex.Male && f.Id != a.Id);   // a roster body for the stand-in
            for (int i = 0; i < burn; i++) world.NewEventId();
            var night = booking.CreateEvent(world, world.CurrentDate.AddDays(30));
            Assert.True(booking.AddLocalBout(world, night, a.Id, PrimaryStyle.Striker, 3, out var err), err);
            return (world, night);
        }

        var promo = world.Get(world.PlayerPromotion)!;
        for (int i = 0; i < burn; i++) world.NewEventId();
        var ev = booking.CreateEvent(world, world.CurrentDate.AddDays(30));
        if (kind == Kind.TitleMain)
        {
            var div = promo.Divisions.First(d => d.Sex == Sex.Male && d.Title is not null
                && world.Get(d.Title!.Value)?.CurrentChampion is { } c && world.Get(c)!.IsMatchReady(ev.Date)
                && d.Rankings.Count >= 2 && world.Get(d.Rankings[0])!.IsMatchReady(ev.Date));
            var champ = world.Get(div.Title!.Value)!.CurrentChampion!.Value;
            Assert.True(booking.AddBout(world, ev, champ, div.Rankings[0], 5, titleFight: true, out var err), err);
        }
        foreach (var div in promo.Divisions.Where(d => d.Sex == Sex.Male))
        {
            var pool = booking.AvailableRoster(world, ev, div.WeightClass).ToList();
            for (int i = 0; i + 1 < pool.Count && i < 4 && ev.Card.Count < 8; i += 2)
                booking.AddBout(world, ev, pool[i].Id, pool[i + 1].Id, 3, false, out _);
            if (ev.Card.Count >= 8) break;
        }
        Assert.True(ev.Card.Count >= 8, "could not book an eight-bout card");
        return (world, ev);
    }

    private static Fighter SignFreeAgent(World world, Func<Fighter, bool> pick)
    {
        var promo = world.Get(world.PlayerPromotion)!;
        var f = world.FreeAgents().Where(x => !x.LocalTalent && x.IsMatchReady(world.CurrentDate.AddDays(30)) && pick(x))
            .OrderBy(x => x.Id.Value).First();
        var exp = new MmaManager.Core.Sim.Contracts.FighterValuation().Evaluate(world, f);
        MmaManager.Core.Sim.Contracts.ContractLifecycle.Sign(world, f, new ContractOffer
        {
            Fighter = f.Id, Promotion = promo.Id,
            PursePerFight = exp.AskingPurse, WinBonus = exp.AskingWinBonus, Fights = exp.DesiredFights,
        }, world.CurrentDate);
        return f;
    }

    // ---- the replica of fight week's draws ----

    private sealed record Prediction(List<(int Bout, FighterId Out)> Pulls, List<int> Misses);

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

    // The fewest burnt event ids whose night does what we want (the card is the same for every burn).
    private static int Find(ulong seed, Kind kind, Func<Event, Prediction, bool> want)
    {
        var (probe, ev) = Setup(seed, 0, kind);
        for (int burn = 0; burn < 5000; burn++)
            if (want(ev, Predict(probe, ev, ev.Id.Value + burn))) return burn;
        throw new InvalidOperationException("no event id in range gives that night");
    }

    // ---- comparison ----

    // The paused world's pullout letter may name stand-ins; the one-call world's never does. Anything else differing fails.
    private static void AlignPulloutLetters(World plain, World paused)
    {
        Assert.Equal(plain.Mail.Count, paused.Mail.Count);
        for (int i = 0; i < plain.Mail.Count; i++)
        {
            Assert.Equal(plain.Mail[i].Subject, paused.Mail[i].Subject);
            if (plain.Mail[i].Body == paused.Mail[i].Body) continue;
            Assert.True(paused.Mail[i].Subject.StartsWith("Pullout:") || paused.Mail[i].Subject.Contains(" is off "), paused.Mail[i].Subject);
            Assert.True(paused.Mail[i].Body.Contains("before the doors open") || paused.Mail[i].Body.Contains("gone back to the scene"), paused.Mail[i].Body);
            var m = paused.Mail[i];
            paused.Mail[i] = new MailMessage
            {
                Date = m.Date, Category = m.Category, From = m.From, Subject = m.Subject, Body = plain.Mail[i].Body,
                Read = m.Read, AboutFighter = m.AboutFighter, AboutEvent = m.AboutEvent,
            };
        }
        // The feed's withdrawal line, likewise: held at the doors the bout is off "unless a replacement is found".
        Assert.Equal(plain.News.Count, paused.News.Count);
        for (int i = 0; i < plain.News.Count; i++)
        {
            Assert.Equal(plain.News[i].Headline, paused.News[i].Headline);
            if (plain.News[i].Body == paused.News[i].Body) continue;
            Assert.Contains("withdraws from", paused.News[i].Headline);
            Assert.Contains("before the doors open", paused.News[i].Body);
            paused.News[i] = paused.News[i] with { Body = plain.News[i].Body };
        }
    }

    private static void AssertSameNight(ulong seed, int burn, Kind kind, Action<FightNightReport, Prediction>? check = null)
    {
        var (a, evA) = Setup(seed, burn, kind);
        var (b, evB) = Setup(seed, burn, kind);
        var predicted = Predict(b, evB, evB.Id.Value);

        new WorldTick().RunEventLive(a, evA, playByPlay: false);

        var tick = new WorldTick();
        var report = tick.PrepareFightNight(b, evB)!;
        Assert.NotNull(report);
        Assert.Same(report, tick.PrepareFightNight(b, evB));   // twice: the same report, nothing rolled again
        Assert.Equal(predicted.Pulls.Count, report.Lost.Count);
        Assert.Equal(predicted.Misses.Count, report.WeightMisses.Count);
        check?.Invoke(report, predicted);
        tick.RunEventLive(b, evB, playByPlay: false);

        Assert.Equal(evA.Status, evB.Status);
        AlignPulloutLetters(a, b);
        Assert.Equal(TickIdentityTests.Digest(a), TickIdentityTests.Digest(b));
    }

    // ---- (a) + (b): answering nothing is the one-call night, bit for bit; preparing twice rolls once ----

    [Theory]
    [InlineData(3UL)]
    [InlineData(7UL)]
    public void APausedNightThePlayerDoesNothingWith_IsTheOneCallNight(ulong seed)
    {
        // a pullout...
        AssertSameNight(seed, Find(seed, Kind.EightBouts, (_, p) => p.Pulls.Count > 0), Kind.EightBouts,
            (r, p) => Assert.Equal(p.Pulls.Select(x => x.Out), r.Lost.Select(l => l.Out)));
        // ...a weight miss...
        AssertSameNight(seed, Find(seed, Kind.EightBouts, (_, p) => p.Misses.Count > 0), Kind.EightBouts,
            (r, _) => Assert.All(r.WeightMisses, m => Assert.Equal(m.Bout.WeightMissBy, m.Misser)));
        // ...and a quiet night.
        AssertSameNight(seed, Find(seed, Kind.EightBouts, (_, p) => p.Pulls.Count == 0 && p.Misses.Count == 0), Kind.EightBouts,
            (r, _) => Assert.False(r.AnythingHappened));
    }

    [Fact]
    public void PreparingTwice_RollsFightWeekOnce()
    {
        const ulong seed = 3;
        int burn = Find(seed, Kind.EightBouts, (_, p) => p.Pulls.Count > 0);
        var (w, ev) = Setup(seed, burn, Kind.EightBouts);
        var tick = new WorldTick();
        var first = tick.PrepareFightNight(w, ev)!;
        var state = tick.HeldStreamState(w, ev);
        int bouts = ev.Card.Count;
        string digest = TickIdentityTests.Digest(w);
        var again = tick.PrepareFightNight(w, ev);
        Assert.Same(first, again);
        Assert.Equal(state, tick.HeldStreamState(w, ev));
        Assert.Equal(bouts, ev.Card.Count);
        Assert.Equal(digest, TickIdentityTests.Digest(w));
    }

    [Fact]
    public void APreparationOnAnotherWorld_IsDropped_AndTheNightRunsInOneCall()
    {
        const ulong seed = 7;
        int burn = Find(seed, Kind.EightBouts, (_, p) => p.Pulls.Count > 0);
        var (a, evA) = Setup(seed, burn, Kind.EightBouts);
        var (b, evB) = Setup(seed, burn, Kind.EightBouts);
        var (c, evC) = Setup(seed, burn, Kind.EightBouts);
        var tick = new WorldTick();
        Assert.NotNull(tick.PrepareFightNight(a, evA));
        tick.RunEventLive(b, evB, playByPlay: false);   // a "loaded" world: one call, a's pause is dropped
        Assert.Null(tick.PreparedFightNight(a, evA));
        new WorldTick().RunEventLive(c, evC, playByPlay: false);
        Assert.Equal(TickIdentityTests.Digest(c), TickIdentityTests.Digest(b));
    }

    [Fact]
    public void ACardThePauseDoesNotCover_IsNotPrepared()
    {
        var (w, ev) = Setup(3, 0, Kind.EightBouts);
        var rival = w.Promotions.Values.First(p => p.Id != w.PlayerPromotion);
        var theirs = new Event { Id = w.NewEventId(), Promotion = rival.Id, Name = "Theirs", Date = ev.Date, Status = EventStatus.Scheduled };
        w.Events[theirs.Id] = theirs;
        var tick = new WorldTick();
        Assert.Null(tick.PrepareFightNight(w, theirs));
        ev.Status = EventStatus.Completed;
        Assert.Null(tick.PrepareFightNight(w, ev));
    }

    // ---- (c): the report names the lost main event and the belt ----

    [Fact]
    public void TheReport_NamesTheLostMainEventAndItsBelt()
    {
        const ulong seed = 3;
        int burn = Find(seed, Kind.TitleMain, (ev, p) => p.Pulls.Any(x => x.Bout == ev.Card.Count - 1));
        var (w, ev) = Setup(seed, burn, Kind.TitleMain);
        var main = ev.Card[^1];
        Assert.True(main.IsTitleFight);
        var tick = new WorldTick();
        var r = tick.PrepareFightNight(w, ev)!;
        Assert.Same(main, r.AnnouncedMain);
        Assert.True(r.MainEventLost);
        Assert.True(r.BeltLost);
        var lost = r.Lost.Single(l => l.WasMainEvent);
        Assert.Same(main, lost.Bout);
        Assert.Equal(main.Title, lost.Belt);
        Assert.Equal(LostBoutCause.FightWeekInjury, lost.Cause);
        Assert.Equal(FighterStatus.Injured, w.Get(lost.Out)!.Status);
        Assert.DoesNotContain(main, ev.Card);
        Assert.False(r.WouldBeCancelled);
        // the letter says a stand-in can still be found
        Assert.Contains(w.Mail, m => m.Subject.StartsWith("Pullout:") && m.Body.Contains("short-notice replacement"));
        // ...and neither the letter nor the feed calls the bout off before the player has answered at the doors
        Assert.DoesNotContain(w.Mail, m => m.Body.Contains("has been scrapped"));
        Assert.Contains(w.News, n => n.Headline.Contains("withdraws from") && n.Body.Contains("before the doors open"));
        Assert.DoesNotContain(w.News, n => n.Body == "Pulled with a camp injury; the bout is off.");
    }

    // ---- a man the guard pulled (released between ticks: a free agent now) never stands in on the same card ----

    [Fact]
    public void AManTheGuardPulled_IsNeverOfferedBackAsAStandInOnTheSameCard()
    {
        var (w, ev) = Setup(3, 0, Kind.EightBouts);
        var pair = ev.Card.GroupBy(f => (f.WeightClass, w.Get(f.RedCorner)!.Sex)).First(g => g.Count() >= 2).Take(2).ToList();
        var released = new[] { pair[0].RedCorner, pair[0].BlueCorner }.Select(id => w.Get(id)!)
            .FirstOrDefault(f => f.Record.TotalBouts >= 3);
        Assert.NotNull(released);
        released!.Contract = null;                                   // released after the week's last audit
        w.Get(pair[1].RedCorner)!.Status = FighterStatus.Retired;    // and the other bout of his division loses a man too

        var tick = new WorldTick();
        var r = tick.PrepareFightNight(w, ev)!;
        var first = r.Lost.Single(l => ReferenceEquals(l.Bout, pair[0]));
        var second = r.Lost.Single(l => ReferenceEquals(l.Bout, pair[1]));
        Assert.Equal(LostBoutCause.Unavailable, first.Cause);
        Assert.Equal(released.Id, first.Out);
        // The pool alone would phone him for the other lost bout (a free agent of that division, in camp shape) ...
        Assert.Contains(Storylines.ReplacementPool(w, ev, second.Bout, new HashSet<FighterId>(), second.Stranded), c => c.Id == released.Id);
        // ... but nobody fight week took off this card comes back onto it tonight.
        Assert.DoesNotContain(FightNight.StandIns(w, ev, second, 500), s => s.Fighter.Id == released.Id);
        Assert.DoesNotContain(FightNight.StandIns(w, ev, first, 500), s => s.Fighter.Id == released.Id);
        Assert.False(tick.BookStandIn(w, ev, second, released.Id, out _));
        Assert.Null(released.Contract);

        // The guard's letter is the one for a card held at the doors, not "rebook from the event screen".
        var letter = Assert.Single(w.Mail, m => m.Subject == $"{released.FullName} is off {ev.Name}");
        Assert.Contains("before the doors open", letter.Body);
        Assert.DoesNotContain("event screen", letter.Body);
    }

    [Fact]
    public void TheGuardsLetter_OnAOneCallNight_IsUnchanged()
    {
        var (w, ev) = Setup(3, 0, Kind.EightBouts);
        var gone = w.Get(ev.Card[0].RedCorner)!;
        gone.Contract = null;
        new WorldTick().RunEventLive(w, ev, playByPlay: false);
        var letter = Assert.Single(w.Mail, m => m.Subject == $"{gone.FullName} is off {ev.Name}");
        Assert.Contains("rebook from the event screen", letter.Body);
    }

    // ---- (d): a stand-in fills the hole, fights, and moves no draw ----

    [Fact]
    public void AStandIn_FillsTheLostMainEvent_Fights_AndMovesNothingElse()
    {
        const ulong seed = 3;
        int burn = Find(seed, Kind.TitleMain, (ev, p) => p.Pulls.Any(x => x.Bout == ev.Card.Count - 1));
        var (a, evA) = Setup(seed, burn, Kind.TitleMain);
        var (b, evB) = Setup(seed, burn, Kind.TitleMain);
        var booked = evA.Card.Select(f => f.Id).ToHashSet();   // (padding and the stand-in take new fight ids)
        new WorldTick().RunEventLive(a, evA, playByPlay: false);   // nothing done: the co-main tops the bill

        var tick = new WorldTick();
        var r = tick.PrepareFightNight(b, evB)!;
        var lost = r.Lost.Single(l => l.WasMainEvent);
        var options = FightNight.StandIns(b, evB, lost);
        Assert.NotEmpty(options);
        // roster first, each group by the scouts' read
        int firstFa = options.ToList().FindIndex(s => s.FreeAgent);
        if (firstFa >= 0) Assert.All(options.Skip(firstFa), s => Assert.True(s.FreeAgent));
        var pick = options[0];
        ulong? before = tick.HeldStreamState(b, evB);
        Assert.True(tick.BookStandIn(b, evB, lost, pick.Fighter.Id, out var err), err);
        Assert.Equal(before, tick.HeldStreamState(b, evB));   // the stand-in drew nothing from the night's stream
        Assert.False(tick.BookStandIn(b, evB, lost, pick.Fighter.Id, out _));   // answered once
        var bout = lost.Replacement!;
        Assert.Same(bout, evB.Card[^1]);   // back on top of the bill
        Assert.Null(bout.WeightMissBy);
        // the belt rule: the champion out takes it off; a challenger's stand-in keeps it only if ranked
        var title = b.Get(lost.Belt!.Value)!;
        bool champOut = title.CurrentChampion == lost.Out;
        Assert.Equal(!champOut && pick.KeepsBelt, bout.IsTitleFight);

        tick.RunEventLive(b, evB, playByPlay: false);
        Assert.Equal(EventStatus.Completed, evB.Status);
        Assert.NotNull(bout.Outcome);
        Assert.Same(bout, evB.Card[^1]);

        // Every bout both nights fought (the booked ones that survived fight week) came out the same.
        var plain = evA.Card.Where(f => f.Outcome is not null && booked.Contains(f.Id)).ToDictionary(f => f.Id);
        int same = 0;
        foreach (var f in evB.Card.Where(f => plain.ContainsKey(f.Id)))
        {
            var o = plain[f.Id].Outcome!;
            Assert.Equal(o.Winner, f.Outcome!.Winner);
            Assert.Equal(o.Method, f.Outcome.Method);
            Assert.Equal(o.EndRound, f.Outcome.EndRound);
            Assert.Equal(o.EndTimeSeconds, f.Outcome.EndTimeSeconds);
            same++;
        }
        Assert.Equal(booked.Count - r.Lost.Count, same);
    }

    // ---- a stranded man who stands in for another lost bout settles his own: nobody fights twice on one card ----

    [Fact]
    public void AStrandedManBookedIntoAnotherLostBout_SettlesHisOwn_AndNobodyFightsTwice()
    {
        // Built directly on a quiet night (nothing rolled): two bouts of one division come off the card the way a
        // pullout takes them (the red corner hurt, the bout removed, the loss recorded on the report).
        const ulong seed = 3;
        int burn = Find(seed, Kind.EightBouts, (_, p) => p.Pulls.Count == 0 && p.Misses.Count == 0);
        var (w, ev) = Setup(seed, burn, Kind.EightBouts);
        var tick = new WorldTick();
        var r = tick.PrepareFightNight(w, ev)!;
        Assert.False(r.AnythingHappened);
        var pair = ev.Card.GroupBy(f => (f.WeightClass, w.Get(f.RedCorner)!.Sex)).First(g => g.Count() >= 2).Take(2).ToList();
        var billing = pair.ToDictionary(f => f, f => ev.Card.IndexOf(f));
        LostBout Lose(Fight f)
        {
            var hurt = w.Get(f.RedCorner)!;
            hurt.Status = FighterStatus.Injured;
            hurt.CurrentInjury = new Injury { Severity = InjurySeverity.Minor, Description = "a training-camp injury", OccurredOn = ev.Date, ExpectedReturn = ev.Date.AddDays(30) };
            ev.Card.Remove(f);
            var lost = new LostBout(f, hurt.Id, LostBoutCause.FightWeekInjury, "a training-camp injury", false, billing[f]);
            r.LostList.Add(lost);
            return lost;
        }
        var a = Lose(pair[0]);
        var b = Lose(pair[1]);
        var p = a.Stranded;

        // A's stranded man is a fair name for B (a natural save) ...
        var forA = FightNight.StandIns(w, ev, a, 50).Where(s => s.Fighter.Id != b.Stranded).ToList();
        Assert.NotEmpty(forA);
        Assert.Contains(FightNight.StandIns(w, ev, b, 500), s => s.Fighter.Id == p);
        Assert.True(tick.BookStandIn(w, ev, b, p, out var err), err);

        // ... and that settles A: no names, no local, no booking, not unanswered.
        Assert.Same(b.Replacement, a.StrandedRebooked(ev));
        Assert.Null(b.StrandedRebooked(ev));   // answered with its own stand-in
        Assert.True(a.IsSettled(ev));
        Assert.DoesNotContain(a, r.Unanswered);
        Assert.DoesNotContain(b, r.Unanswered);
        Assert.Empty(FightNight.StandIns(w, ev, a, 500));
        Assert.False(FightNight.CanBookLocal(w, ev, a));
        Assert.False(tick.BookStandIn(w, ev, a, forA[0].Fighter.Id, out err));
        Assert.Contains("already back on the card", err);
        Assert.False(tick.BookLocalStandIn(w, ev, a, PrimaryStyle.Striker, out err));
        Assert.Contains("already back on the card", err);
        Assert.False(r.WouldBeCancelled);

        static void NoOneTwice(Event e)
        {
            var corners = e.Card.SelectMany(f => new[] { f.RedCorner, f.BlueCorner }).ToList();
            Assert.Equal(corners.Count, corners.Distinct().Count());
        }
        NoOneTwice(ev);
        tick.RunEventLive(w, ev, playByPlay: false);
        Assert.Equal(EventStatus.Completed, ev.Status);
        NoOneTwice(ev);
    }

    // ---- (e): no stand-in is hurt, suspended, retired, on this card or on another card ----

    [Fact]
    public void StandIns_AreNeverHurtSuspendedRetiredOrBookedElsewhere()
    {
        const ulong seed = 7;
        int burn = Find(seed, Kind.EightBouts, (_, p) => p.Pulls.Count > 0);
        var (w, ev) = Setup(seed, burn, Kind.EightBouts);
        var tick = new WorldTick();
        var lost = tick.PrepareFightNight(w, ev)!.Lost[0];
        var roster = FightNight.StandIns(w, ev, lost, 50).Where(s => !s.FreeAgent).Select(s => s.Fighter).ToList();
        Assert.True(roster.Count >= 5, $"only {roster.Count} roster stand-ins to test with");

        var hurt = roster[0];
        hurt.Status = FighterStatus.Injured;
        hurt.CurrentInjury = new Injury { Severity = InjurySeverity.Minor, Description = "test", OccurredOn = w.CurrentDate, ExpectedReturn = ev.Date.AddDays(30) };
        var banned = roster[1];
        banned.Status = FighterStatus.Suspended; banned.SuspendedUntil = ev.Date.AddDays(60);
        var gone = roster[2];
        gone.Status = FighterStatus.Retired;
        var booking = new PlayerBooking();
        var later = booking.CreateEvent(w, ev.Date.AddDays(21));
        Assert.True(booking.AddBout(w, later, roster[3].Id, roster[4].Id, 3, false, out var err), err);

        var now = FightNight.StandIns(w, ev, lost, 500).Select(s => s.Fighter.Id).ToHashSet();
        foreach (var f in roster.Take(5)) Assert.DoesNotContain(f.Id, now);
        foreach (var f in ev.Card) { Assert.DoesNotContain(f.RedCorner, now); Assert.DoesNotContain(f.BlueCorner, now); }
        Assert.DoesNotContain(lost.Out, now);
        Assert.DoesNotContain(lost.Stranded, now);
        Assert.All(FightNight.StandIns(w, ev, lost, 500), s =>
        {
            Assert.Equal(FighterStatus.Active, s.Fighter.Status);
            Assert.True(s.Fighter.IsMatchReady(ev.Date));
            Assert.False(s.Fighter.LocalTalent);
        });
        Assert.False(tick.BookStandIn(w, ev, lost, hurt.Id, out _));
    }

    // ---- the one-bout card: fight week empties it; "would be cancelled"; rescued, or cancelled exactly as on main ----

    private static int LocalOut(ulong seed) =>
        Find(seed, Kind.OneLocalBout, (ev, p) => p.Pulls.Count == 1 && p.Pulls[0].Out == ev.Card[0].BlueCorner);

    [Fact]
    public void AOneBoutCardEmptiedInFightWeek_SaysItWouldBeCancelled_AndIsCancelledAsOnMainIfLeft()
    {
        const ulong seed = 21;
        int burn = LocalOut(seed);
        AssertSameNight(seed, burn, Kind.OneLocalBout, (r, _) =>
        {
            Assert.True(r.WouldBeCancelled);
            Assert.False(r.EmptyBeforeFightWeek);
            Assert.True(r.MainEventLost);
            Assert.Empty(r.Event.Card);
        });
        // and the night itself: cancelled with the standing hit, on both paths (the digest above compared them)
        var (w, ev) = Setup(seed, burn, Kind.OneLocalBout);
        var promo = w.Get(w.PlayerPromotion)!;
        int prestige = promo.PrestigeHundredths, rep = promo.Reputation.Value;
        new WorldTick().RunEventLive(w, ev, playByPlay: false);
        Assert.Equal(EventStatus.Cancelled, ev.Status);
        Assert.True(promo.PrestigeHundredths < prestige || promo.Reputation.Value < rep, "a card that fell apart costs standing");
    }

    [Fact]
    public void AOneBoutCardEmptiedInFightWeek_IsSavedByALocalStandIn()
    {
        const ulong seed = 21;
        var (w, ev) = Setup(seed, LocalOut(seed), Kind.OneLocalBout);
        var tick = new WorldTick();
        var r = tick.PrepareFightNight(w, ev)!;
        Assert.True(r.WouldBeCancelled);
        var lost = Assert.Single(r.Lost);
        Assert.True(w.Get(lost.Out)!.LocalTalent);
        Assert.True(FightNight.CanBookLocal(w, ev, lost));
        ulong? before = tick.HeldStreamState(w, ev);
        Assert.True(tick.BookLocalStandIn(w, ev, lost, PrimaryStyle.Grappler, out var err), err);
        Assert.Equal(before, tick.HeldStreamState(w, ev));
        Assert.False(r.WouldBeCancelled);
        Assert.True(r.Padding(w).BoutsAfter >= CardFiller.MinCardBouts);   // the house pads the rescued card as usual

        tick.RunEventLive(w, ev, playByPlay: false);
        Assert.Equal(EventStatus.Completed, ev.Status);
        Assert.NotNull(lost.Replacement!.Outcome);
        Assert.True(w.Get(lost.Replacement.BlueCorner)!.LocalTalent);
    }

    [Fact]
    public void AOneBoutCardEmptiedInFightWeek_IsSavedByARosterStandIn()
    {
        const ulong seed = 21;
        var (w, ev) = Setup(seed, LocalOut(seed), Kind.OneLocalBout);
        var tick = new WorldTick();
        var lost = Assert.Single(tick.PrepareFightNight(w, ev)!.Lost);
        var pick = FightNight.StandIns(w, ev, lost).First(s => !s.FreeAgent);
        Assert.True(tick.BookStandIn(w, ev, lost, pick.Fighter.Id, out var err), err);
        tick.RunEventLive(w, ev, playByPlay: false);
        Assert.Equal(EventStatus.Completed, ev.Status);
        Assert.NotNull(lost.Replacement!.Outcome);
    }

    [Fact]
    public void AFreeAgentStandIn_SignsForOneNightAtTheShortNoticePrice()
    {
        const ulong seed = 7;
        int burn = Find(seed, Kind.EightBouts, (_, p) => p.Pulls.Count > 0);
        var (w, ev) = Setup(seed, burn, Kind.EightBouts);
        var tick = new WorldTick();
        var lost = tick.PrepareFightNight(w, ev)!.Lost[0];
        var fa = FightNight.StandIns(w, ev, lost, 500).FirstOrDefault(s => s.FreeAgent);
        Assert.NotNull(fa);
        Assert.True(tick.BookStandIn(w, ev, lost, fa!.Fighter.Id, out var err), err);
        var c = fa.Fighter.Contract!;
        Assert.Equal(w.PlayerPromotion, c.Promotion);
        Assert.Equal(fa.Purse, c.PursePerFight);
        Assert.Equal(1, c.FightsRemaining);
        tick.RunEventLive(w, ev, playByPlay: false);
        Assert.NotNull(lost.Replacement!.Outcome);
    }

    [Fact]
    public void TheTick_FinishesAPausedNightFromItsHeldStream()
    {
        const ulong seed = 3;
        int burn = Find(seed, Kind.EightBouts, (_, p) => p.Pulls.Count > 0);
        World Alone(out Event ev)
        {
            var (w, e) = Setup(seed, burn, Kind.EightBouts);
            // only this card on the calendar, so the tick's due list is this card alone
            foreach (var other in w.Events.Values.Where(x => x.Id != e.Id && x.Status == EventStatus.Scheduled)) other.Status = EventStatus.Cancelled;
            ev = e;
            return w;
        }
        var a = Alone(out var evA);
        var b = Alone(out var evB);
        new WorldTick().RunEventLive(a, evA, playByPlay: false);
        var tick = new WorldTick();
        tick.PrepareFightNight(b, evB);
        // The tick reaching the card first finishes it from the held stream, never rolling fight week again (and
        // never touching the week's shared stream for it).
        var run = typeof(WorldTick).GetMethod("RunDueEvents", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var shared = new SimRandom(1);
        run.Invoke(tick, new object[] { b, evB.Date, shared, new WorldTickReport(), true });
        Assert.Equal(new SimRandom(1).State, shared.State);
        Assert.Equal(EventStatus.Completed, evB.Status);
        Assert.Null(tick.PreparedFightNight(b, evB));
        AlignPulloutLetters(a, b);
        Assert.Equal(TickIdentityTests.Digest(a), TickIdentityTests.Digest(b));
    }
}
