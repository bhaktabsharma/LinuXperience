# Testing

## What the tests are
`tests/LinuXperience.Tests` is a **custom, dependency-free test runner** (a console program with `T.Run("name", () => ...)`), not xUnit or MSTest. It builds and runs on Windows and Linux with only the .NET SDK. It has **no NuGet packages** (a test checks this).

## Why it was not migrated to xUnit or MSTest
This was evaluated, and deliberately **not done**:
1. **It would not fix the problem that prompted the question.** A test framework still loads an unsigned test assembly. Windows Application Control blocks the unsigned file whatever framework is inside it (error `0x800711C7`). Only running the tests where that is authorised, or signing, changes that. See [SMART_APP_CONTROL.md](SMART_APP_CONTROL.md).
2. **It could not be verified.** The environment this change was prepared in could not restore NuGet packages, so an xUnit/MSTest port of the (then 168) tests could be neither compiled nor run. Shipping an unverified rewrite of the safety net risks silently losing coverage. A verified runner that reports honestly is better than an unverified framework.
3. **Zero dependencies is a feature here.** No test packages means no extra supply-chain surface for a security-focused project.
4. **What was actually missing was honest reporting**, and that is fixed (below).

If you later want the IDE test explorer or parallel runs, the port is mechanical (`T.Run` → `[Fact]`, `T.True`/`T.Eq` → `Assert`). Keep the test names and compare the discovered count before and after, so no coverage is lost.

## Running
```powershell
dotnet build LinuXperience.sln -c Release
dotnet run --project tests/LinuXperience.Tests -c Release --no-build -- --results artifacts/test-results/junit.xml --summary-json artifacts/test-results/summary.json
dotnet run --project tests/LinuXperience.Tests -c Release --no-build -- --list     # list without running (same discovery as a run; exits 1 on a duplicate name or a crashing suite)
dotnet run --project tests/LinuXperience.Tests -c Release --no-build -- --label Windows --max-skipped 0   # CI form: no skip is acceptable
scripts\build.ps1                                                                  # builds, runs the tests through the runner, and reports the counts
pwsh scripts/verify-test-results.ps1 -ResultsDir artifacts/test-results -MaxSkipped 0 -RequireList   # CI cross-check of the result files
```
On Linux or macOS only the portable tests are meaningful for the Windows adapter (they are fake-driven), and everything builds with `dotnet build tests/LinuXperience.Tests`.

## What the runner reports
The last lines look like `185 passed, 0 failed, 1 skipped (186 discovered)`. The same 186 tests are discovered on every machine; what can differ is whether one of them runs or is skipped (here: the Windows PowerShell 5.1 self-test, on a machine that is not Windows).

| Word | Meaning |
|---|---|
| **discovered** | every test registered (passed + failed + skipped), identical in `--list` and in a run |
| **passed** | ran, and its condition held |
| **failed** | ran and failed, or a test suite crashed outside a test (that counts as a failure) |
| **skipped** | deliberately not run, **with a printed reason**; a skip is never counted as a pass |

Exit codes (`TestExit`); only `0` is a pass:

| Code | Meaning |
|---:|---|
| `0` | tests were discovered, at least one passed, none failed, and any `--max-skipped` limit was respected |
| `1` | a test failed, a name is duplicated or blank, or a suite crashed outside a test (also in `--list`) |
| `2` | **no tests discovered** (never a success) |
| `3` | a requested results file could not be written (every other requested file is still written) |
| `4` | tests were discovered but **none passed** (all skipped): nothing was verified |
| `5` | more tests were skipped than `--max-skipped` allows |
| `64` | unknown or incomplete option, or `--list` combined with result options (so a typo cannot silently drop a results file) |

Result files (all optional): `--results` JUnit-style XML (one entry per test) · `--summary-json` counts, status and failure list · `--summary-md` a Markdown summary, appended, for example to `$GITHUB_STEP_SUMMARY`. Duplicate and blank test names fail (across **all** suites, in a run and in `--list`), so results stay unambiguous. `--label` names the run in the summaries. The JUnit file follows the Jenkins `junit-10` schema; names and messages are sanitised so a test cannot break the files, the console or a step summary.

`scripts\build.ps1` reads the JSON, cross-checks it against the exit code, and treats anything else as not-a-pass: zero tests, a missing file, a corrupt file, an exit code that contradicts the file. These decisions are in `Resolve-LxTestOutcome` and are themselves tested (`scripts/selftest.ps1`, run by the suite). A run that printed test lines and then lost its result file is reported as **no-result**, never as a Smart App Control block: only the HRESULT `0x800711C7` or the Windows message "Application Control policy has blocked" count as a block (whether the test host was blocked at startup or `LinuXperience.Core.dll` was blocked on load via `dotnet run`). `scripts/verify-test-results.ps1` is the second, independent check that CI runs: summary, JUnit file and `--list` must agree and the run must have passed. Both CI jobs also save `summary.md` alongside `junit.xml`, `summary.json`, and `list.txt` in the uploaded `test-results-*` artifacts.

## Skips
A test that cannot run on this machine calls `T.SkipTest("reason")` from inside the test. It is registered, listed and counted on every machine and ends as **skipped with the reason**; it is never a pass. **Never `return;` early to skip**: the runner cannot tell that from a pass.

Currently skipped when the host is missing: the PowerShell self-test of the release scripts under `pwsh` (needs PowerShell 7) and under Windows PowerShell 5.1 (Windows only), and the symbolic-link checks where links cannot be created. CI states how many skips it expects: Windows `--max-skipped 0` (everything must run there), Linux `--max-skipped 1` (the 5.1 self-test). `scripts\build.ps1 -Release` and any run on GitHub Actions also allow none. Do not add a skip to hide a failure.

## What the tests cover, and what they do not
Covered: themes and import safety, the backup/restore engine (with injected failures), power policy, benchmark maths, launcher/dock/file logic, terminal fragments, uninstall cleanup, the runner itself, and the release engineering rules (no committed keys, no changes to Windows security controls, pinned actions, signing and labelling rules, honest documentation).

**Not covered** (needs Windows, a person, or both): the Windows adapter against a real registry, the WPF windows, compiling and running the installer, real signing, and Smart App Control behaviour. The installer and signing are exercised by `scripts/release-checks.ps1` on a CI runner, and the rest is on the [release checklist](RELEASE_CHECKLIST.md).

## Machines with application control
If Windows blocks the unsigned test executable, the build says so and stops; see [SMART_APP_CONTROL.md](SMART_APP_CONTROL.md). `scripts\build.ps1 -SkipTests` exists for building without running the tests; it records the build as **tests not run** and cannot be combined with `-Release`.

## Adding a test
Add `T.Run("a unique, descriptive name", () => { ... })` (a literal name, never in a loop or behind a condition) to a suite class in `tests/LinuXperience.Tests`, and list a new suite class in `SuiteRegistry.cs`. Put decisions in Core so they can be tested without Windows.

The runner checks this for you: the `Registration:` tests fail if a class with tests is not in `SuiteRegistry`, if a private part of a suite is never called, if a name is not unique across all suites, if a suite registers nothing, or if the number of discovered tests differs from the number of `T.Run`/`T.Skip` call sites. A failed assertion fails its test even if the code under test catches the exception.
