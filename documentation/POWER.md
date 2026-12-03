# Battery and power optimization

(In the app: **Power and performance**. CPU/memory benchmarking is documented in the section at the end.)

## What exists

| Requirement | Implementation | Verified |
|---|---|---|
| Near-zero idle CPU, no polling | No timers anywhere except a 60 s dashboard refresh that runs **only while the Power and performance window is open and focused**. Power changes arrive as Windows events. | Unit test: no reads between events. CPU at runtime: **not measured** |
| Detect battery vs AC automatically | `GetSystemPowerStatus` read when Windows reports a change | Policy tested; the Windows call itself not run here |
| Switch to Ultra Light on battery, only if allowed | Setting "Switch to Battery Saver when I am on battery", **off by default** | Tested |
| Disable blur, transparency, heavy animations on battery | Setting on by default; Premium is AC-only | Tested |
| Stop animations when the desktop is inactive | Session lock/disconnect and suspend pause animations | Policy tested; session events not run here |
| Minimize disk operations | Battery history is in memory only; settings are written only when you change them | by design |
| Dashboard | Source, level, time left, current profile and why, level chart, drain rate, own CPU/RAM, benchmark report | Not run here |
| Three profiles | Battery Saver (= Ultra Light), Balanced, Plugged-in Premium (= Premium Visual) | Tested |

The effects flags (`Animations`, `Transparency`, `Blur`, `ExpensiveAnimations`, `HoverEffects`, ...) are produced and kept current. The dock consumes `HoverEffects` today (hover scaling is off in Battery Saver and while the desktop is idle). The other flags are reserved for effects that do not exist yet (blur, transparency, richer animation); they are on the roadmap, and the app does not pretend they change anything now.

## Policy

1. On battery with **automatic switching allowed** (or Windows Battery Saver on): Battery Saver.
2. Otherwise on battery: your chosen mode, except that with "reduce effects" on (default) Premium becomes Balanced and blur, transparency and heavy animations are off.
3. On AC: your chosen mode, or Plugged-in Premium if you enabled it.
4. Desktop PCs and unknown readings count as plugged in: visuals are never reduced on a guess.
5. Locked/idle desktop: animations paused in every profile.

## Benchmarking against "the same Windows setup without LinuXperience"

The target is read as: **no more than 1 extra percentage point of battery per hour** versus the same setup without LinuXperience. (A relative "1% of the drain" reading would be about 0.1 point/hour, below what whole-percent battery readings can resolve. Both figures are shown in the report.)

`LinuXperience.BatteryBench.exe` is a neutral recorder: one reading per minute appended to a CSV. The **same tool records both conditions**, so its own cost cancels out.

Protocol (about 2 hours, unplugged throughout, same brightness/Wi-Fi/apps):

```
1. Turn off and restore Windows, close LinuXperience
   LinuXperience.BatteryBench.exe record --condition baseline --minutes 60
2. Charge back to a similar level, turn LinuXperience on (and leave it running)
   LinuXperience.BatteryBench.exe record --condition linuxperience --minutes 60
3. Best: baseline, linuxperience, linuxperience, baseline (cancels drift)
4. LinuXperience.BatteryBench.exe report     (or open Power and performance in the app)
```

Statistics: least-squares slope of battery % against time per run, with a standard error that never drops below what 1% rounding alone causes; runs with AC connected, gaps (sleep), under 20 minutes, fewer than 10 readings or a rising level are rejected with a stated reason; repeated runs are pooled by inverse variance. Reported ranges are +/- 2 standard errors. The verdict is one of: no detectable difference / measurably faster / measurably slower, and the target is **met**, **not met** or **inconclusive** (including the uncertainty).

Honest limits: battery percentage is whole-number; thermals, background updates and brightness changes add noise the maths cannot see; per-app energy is not exposed by Windows to ordinary apps, so the dashboard shows LinuXperience's own CPU and memory, not its energy. The statistics are validated against synthetic runs with known drain rates (the tests recover a 10 %/h drain within 0.4 and flag a 2.5 %/h difference), not against real batteries.

## Measured results

**None yet.** No battery measurements have been taken, so no saving or cost is claimed. Results appear in the app (Power and performance > Measured battery impact) and from `BatteryBench report` as soon as runs exist.

## Resource benchmark (CPU, memory, disk)

`LinuXperience.BatteryBench.exe resources record --condition baseline|linuxperience --minutes 5` samples the whole PC (CPU, memory in use, process count) and LinuXperience's own processes separately every few seconds; `resources report` compares the two conditions with +/- 2 standard error ranges and labels differences "measurable" or "within noise". With no recordings it prints "No resource measurements yet" and no figures. GPU use is not measured. Disk writes of LinuXperience itself are shown live in the dashboard from Windows' own I/O counters.
