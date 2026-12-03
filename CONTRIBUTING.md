# Contributing to LinuXperience

Thanks for helping. The project's promise is simple: **Turn ON, Windows looks like Linux. Turn OFF, Windows is exactly as it was.** Contributions are judged against that, and against staying light on CPU, memory and battery.

## Before you start
* Read [documentation/DEVELOPMENT.md](documentation/DEVELOPMENT.md) (setup, rules) and [documentation/ARCHITECTURE.md](documentation/ARCHITECTURE.md).
* For anything bigger than a small fix, open an issue first so we can agree on the approach.
* Security problems: do not open a public issue, see [SECURITY.md](SECURITY.md).

## Pull request checklist
- [ ] `scripts\build.ps1` passes on Windows (build + all tests), or `dotnet run --project tests/LinuXperience.Tests` passes for a portable-core-only change.
- [ ] New logic is in `LinuXperience.Core` with tests; the Windows/WPF layer stays thin.
- [ ] A change to `scripts/`, `.github/workflows/` or `installer/` keeps `scripts\selftest.ps1` and the test suite passing, adds no key, certificate or password to the repository, and weakens no Windows security control (the tests check this).
- [ ] Any new change to Windows settings is captured in the backup snapshot and restored by "Turn off" (with a test using the fake Windows settings).
- [ ] No new background polling, resident process, service, scheduled task or startup entry without an opt-in and a stated reason.
- [ ] No administrator rights needed.
- [ ] Imported or user-supplied files are validated (names, sizes, signatures, schema).
- [ ] Docs and `CHANGELOG.md` updated. No performance or battery numbers unless they came from a recorded run (attach the CSV files).
- [ ] New assets are original or under a compatible license, listed in `THIRD_PARTY_NOTICES.md`.

## Style
C# 12, nullable enabled, no new NuGet dependencies without discussion (the project currently has none). Prefer small functions with tests. Comments explain *why*, not what. UI text: plain, short sentences.

## Reporting measurements
Run `LinuXperience.BatteryBench.exe` as described in [documentation/POWER.md](documentation/POWER.md) and attach the CSV files, your Windows version, hardware and whether the PC was idle. Measurements from different machines are welcome; they are how the budget targets get checked.

## Conduct
Everyone is expected to follow the [Code of Conduct](CODE_OF_CONDUCT.md).
