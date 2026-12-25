---
name: bell-exchange-clock
description: engine/final-exchange-clock (2026-12-24) - bell-exchange finishes stamped inside the round; which pins move on a time-only change and how to prove it
metadata:
  type: project
---

Finishes in the last exchange were stamped at the full round length (5.4% of in-round finishes over the
golden pairings + Origins rule sets). Fix: `_bellStamp` (hash of `_clockKey`, derived from the opening-bell
subSeed with salt ...0005, no draw) = 35-90% of the way from exchange start to the bell; Say counts down from
the same whole second as the result. Commit fcecd05 on engine/final-exchange-clock.

New pins: GoldenResults fb24b2fb16a31285 (scorecards unchanged e286d0b0b0908954), TextGolden b09c56b96e241d1a,
FinishClockTests timeless hash a293a9217e36c10b (must never move on a display-only change).

**Why it matters:** any change to EndTimeSeconds moves EVERY world digest pin (TickIdentity, FoundedWorld w6),
since the digest holds the field. Readers that can move outcomes: Storylines.Awards POTN tie-break (moved two
Origins worlds) and OneNightBracket fatigue minutes (now read BoutCondition.EndClockSeconds, the sim clock).

**How to apply:** to prove a time-only change, add "FightOutcome.EndTimeSeconds" to TickIdentityTests.Skip
temporarily, capture with TICK_IDENTITY_OUT / FOUNDED_IDENTITY_OUT on branch and on main's engine files,
compare; then drop the POTN tie-break on both sides to attribute the rest. The 10 world runs take ~20 s.
