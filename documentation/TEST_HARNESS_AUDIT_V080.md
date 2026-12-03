# Test-harness audit, v0.8.0

Scope: the custom, dependency-free runner (`tests/LinuXperience.Tests`: `Program.cs`, `Harness.cs`, every suite file), `scripts/build.ps1`, `scripts/lib/signing.ps1`, `.github/workflows/ci.yml`.
Method: read the code, **reproduce each suspected defect against the unmodified runner**, fix it, add a regression test, then **mutation-test the new tests** (put each defect back into a scratch copy and confirm a test fails).
Dates: 2-3 December 2026. Everything below was executed in a Linux sandbox. **Nothing was run on Windows or on GitHub Actions.**

## 1. Verdict and status (PASSED / FAILED / BLOCKED / NOT RUN are different things)

| Where | Status | Evidence |
|---|---|---|
| Linux sandbox (Ubuntu 24.04, .NET SDK 10.0.115, PowerShell 7.7.0), original runner, no `pwsh` | **PASSED** | 168 discovered, 167 passed, 0 failed, **1 skipped**, exit 0 |
| Same, `pwsh` on PATH (the setup the repo's reports assumed) | **PASSED** | 168 / 168 / 0 / 0, exit 0 |
| Linux sandbox, **final** runner and suites | **PASSED** | **185 discovered, 184 passed, 0 failed, 1 skipped**, exit 0 |
| Same, no `pwsh` on PATH | **PASSED** | 185 discovered, 183 passed, 0 failed, 2 skipped, exit 0 (discovery unchanged) |
| PowerShell self-test (`scripts/selftest.ps1`, pwsh 7.7.0) | **PASSED** | 48 passed, 0 failed |
| GitHub Actions (Windows and Linux jobs) | **NOT RUN** | No run exists; `README` has no repository URL and the project's own reports say `ci.yml` was never run. No CI result is claimed. |
| Windows, Windows PowerShell 5.1, Smart App Control | **NOT RUN** | The sandbox is Linux. |
| BLOCKED (Smart App Control / WDAC) | **never observed** | The block-detection logic was tested only against simulated text. |

The one skipped test is `Release scripts: the PowerShell self-test passes under Windows PowerShell 5.1`, because Windows PowerShell 5.1 exists only on Windows. It is a skip, not a pass.

Tests: 168 -> 185. Added: 13 runner tests (suite `TestRunner` 8 -> 21), 1 (the symlink check split into its own test), 3 in `ReleaseEngineering` (the 5.1 host test and two workflow rules).

## 2. The twelve requirements

| # | Requirement | Finding before | After | Evidence |
|---|---|---|---|---|
| 1 | Every test registered and discovered consistently | Registration is manual (one list in `Program.cs`). Today **nothing is missing**: all 12 suite classes are listed and every private suite part is called. But nothing would notice a new suite that is not listed, and the PowerShell self-test registered 1 or 2 tests, under different names, depending on which hosts the machine had. | One `SuiteRegistry`. `Registration:` tests fail on an unlisted suite class, an uncalled suite part, an empty suite, or a discovered count that differs from the number of `T.Run`/`T.Skip` call sites (185 = 185). Registration no longer depends on the machine. | mutations M7, M8 killed; 185 discovered with and without `pwsh` |
| 2 | `--list` reports exactly what a run discovers | **No.** `--list` skipped the duplicate-name check and ignored suite crashes (exit 0). | One code path for both. Real binary: 185 listed, 185 run, same names, same order, all unique. | probe P1, P2; M1, M12 killed; `final-verification.txt` |
| 3 | Duplicate names caught across all suites | A single global set already caught them **in a run**, but not in `--list`, and `x\u0001y` vs `x?y` (identical in XML) were not treated as duplicates. Blank names were accepted. | Caught in both modes, across suites, including names identical after XML sanitising; blank names fail. | real exit codes: duplicate -> `--list` 1, run 1 |
| 4 | Every failed assertion fails and exits non-zero | **No.** An assertion caught by the test, by the code under test, or on another thread passed. | The failure is recorded on the running test before the exception is thrown (flows to threads); an assertion exception that reaches the runner always fails; a late failure after the test ended is a failure. The other 166 existing tests still passed, so **no existing test was hiding a failure**. | probe P3; M2, M11 killed; real: swallowed assertion -> exit 1 |
| 5 | Exceptions outside tests are suite failures | Correct in a run; invisible in `--list`. The logic lived in `Program.cs` and could not be tested. | `TestRunner.RunSuite`, tested; counts in a run and in `--list`. | real: suite crash -> `--list` 1, run 1 |
| 6 | Skips are not counted as passes | Counts were separate, **but** a test could not skip itself, and `SafetyTests` ended a symlink check with `return;`, which was reported as **PASSED**. | `T.SkipTest(reason)`; the symlink check is its own test that reports SKIPPED; the runner states the reason. | M13 killed |
| 7 | Zero tests never succeeds | Exit 2 for zero tests (correct), but a run where **everything is skipped** exited 0 and printed PASSED. | Exit 4 (nothing passed); `--max-skipped N` -> exit 5. | probe P4; real: zero tests -> 2 (both modes), all skipped -> 4 |
| 8 | JUnit valid and accurate | **Not schema-valid**: 13 errors against the Jenkins `junit-10` schema (no `errors` on any `<testsuite>`, `skipped` not allowed on `<testsuites>`); failures had no `type`; a lone surrogate in a name made the file unwritable. | Validates against the real schema (`xmllint`); `type` added; one testcase per record, counts add up. | `junit-real-run.xml`, `junit-mixed.xml` validate; baseline output: 13 and 3 errors; M4, M5, M14 killed |
| 9 | JSON and Markdown correct | Counts were correct. Markdown and console output were not sanitised (a name with a newline could start a console line with `::error::`; pipes and HTML broke the summary). | Escaped and flattened; JUnit, JSON and Markdown checked against each other for counts and every failure/skip name. | probes P9, P10; M10, M15 killed |
| 10 | Unwritable destination -> documented non-zero code | Exit 3 existed, **but the first failure stopped the other reports** (so the step summary was lost), and an invalid character lost every file. | Every requested file is attempted; writes are atomic; exit 3. | probes P5, P6; real: path under a file -> 3, a directory -> 3; M6 killed |
| 11 | Temp cleanup safe | **Already safe by construction** (only folders from `T.TempDir()`); a symlink inside one was not followed (verified on Linux). | Hardened: only a direct child named `lxtest-<32 hex>` of the temp root it was made in is deleted; read-only files are handled; leftovers are reported. A full run left no `lxtest-*` folder and nothing in a custom `TMPDIR`. | probe P8; M9 killed; `determinism` evidence |
| 12 | Deterministic where practical | Fixed order, seeded randomness. **Confirmed.** | Same ordered outcome list (identical digest) in 12 configurations: 3 repeats, `de-DE`, `tr-TR`, `fr-FR`, `ar-SA`, 3 time zones (+5:30, -8, +13), a `TMPDIR` with spaces and non-ASCII, an empty `HOME`, cwd `/proc`. | `evidence/determinism/` |

## 3. Defects fixed

| ID | Severity | Defect |
|---|---|---|
| H-01 | Medium | `--list` did not detect duplicate or blank names (exit 0 while a run fails). |
| H-02 | High | `--list` hid a suite that crashed while registering. |
| H-03 | High | A failed assertion could be swallowed and reported as PASSED. |
| H-04 | Medium | No way to skip from inside a test; one real instance counted as a pass (`SafetyTests`, symlink check). |
| H-05 | Medium | A run in which every test was skipped exited 0 / PASSED. |
| H-06 | Medium | The PowerShell self-test registered a different set of tests per machine; a missing host silently became a skip while `ci.yml` claimed both hosts ran. The repo's "168 passed, 0 skipped" held only where `pwsh` existed. |
| H-07 | Medium | JUnit output was not schema-valid; failures lacked `type`. |
| H-08 | Medium | One unwritable destination suppressed the other reports (including `$GITHUB_STEP_SUMMARY`); non-atomic writes. |
| H-09 | Low | An unpaired surrogate in a name or message lost every result file and gave a misleading exit 3. |
| H-10 | Low | `--list` silently ignored `--results`/`--summary-*`. Now a usage error (64). |
| H-11 | Low | Console and Markdown output could be broken or spoofed by test names and messages. |
| H-12 | Medium | `Resolve-LxTestOutcome` reported a **finished** run as `blocked` ("TESTS WERE NOT RUN") whenever its result file was missing, because the bare words "Smart App Control" appear in three test names. Reproduced with the real run output. Whether it said `blocked` or `no-result` also depended on how far the output had got. |
| H-13 | Medium | CI: no job timeouts; no cross-check of the result files; any skip accepted; a missing results folder only a warning. |
| H-14 | Medium | Workflow rules: `workflow_run`, `issue_comment`, review and `repository_dispatch` triggers were not forbidden, and the signing workflow's trigger set was not pinned. Reproduced: with the original tests, `workflow_run` added to `ci.yml` and the signing workflow moved from `v*` tags to pushes to `main` both left **168 passed**. (`pull_request_target` *was* already forbidden repo-wide by another guard; my first reading of the rules was wrong on that point.) |
| H-15 | Medium | No safety net against an unregistered suite (no case exists today). |

## 4. CI (`.github/workflows/ci.yml`)

Both jobs now: `timeout-minutes`; list the tests first (a duplicate name or a crashing suite fails the job); run with `--label` and an explicit skip budget (**Windows `--max-skipped 0`**, so both PowerShell hosts must really run; **Linux `--max-skipped 1`**, exactly the 5.1 test); write JUnit, JSON and a Markdown step summary; run `scripts/verify-test-results.ps1` (summary, JUnit and `--list` count must agree and the run must have passed); upload the results with `if: always()` and `if-no-files-found: error`. No step can ignore its own failure (`continue-on-error`, `|| true` are forbidden by a test). `ci.yml` triggers only on push and pull_request, has a read-only token, no secrets and no environment.
Signing secrets: only `release-signed.yml` references them; a test pins its triggers to `v*` tags and manual dispatch, and `workflow_run`, `pull_request_target`, `issue_comment` and similar are forbidden in every workflow.

Evidence obtained (all local):
* `actionlint` 1.7.12 (checksum verified) on all four workflows: clean.
* All 8 distinct pinned actions re-checked against upstream tags with `git ls-remote`: all match.
* The Linux job's steps executed in order with a `GITHUB_STEP_SUMMARY` stand-in: build (0 warnings) -> list (exit 0) -> run (exit 0, 184/0/1) -> verify (exit 0); the summary shows `PASSED` with the skip and its reason. **This is an emulation, not a GitHub run.**
* The CI formatting gate (`dotnet format whitespace ... --verify-no-changes`) passes on the Core and test projects.
* `--max-skipped 0` on this Linux box exits 5 (one skip), which is what the Windows job relies on.

Not evidenced: any real GitHub-hosted run; the Windows job; that `ubuntu-latest` has `pwsh` (if it did not, the Linux job would fail loudly with 2 skips, not pass).

## 5. Migration decision

No concrete technical reason to move to xUnit, NUnit or MSTest was found: every defect was in the runner's own code, was fixable there, and is now covered by regression tests that were shown to fail when the defect is put back. The earlier reason in `TESTING.md` still holds for this environment: NuGet is not reachable here, so a port could not be compiled or run.

## 6. Evidence that the new tests are not vacuous

15 runner mutations and 8 workflow mutations, each applied to a scratch copy, rebuilt and run: **23 of 23 killed** by the test intended to catch them. Mutation testing also found a real hole in my own first fix (an `AssertionException` thrown directly, not through `T.True`, passed because the runner relied on a record made earlier); it is fixed and has its own assertion. Two of my own test assertions were wrong at first (a Markdown check that matched "NO TEST PASSED", and a schema I had written to agree with my own output instead of the Jenkins schema, which `xmllint` exposed); both corrected.

## 7. Behaviour changes to be aware of

* An all-skipped run now exits **4** (was 0). Anything consuming exit codes should expect 4 and 5.
* `--list` with `--results`/`--summary-json`/`--summary-md`/`--max-skipped` is a usage error (64).
* The JUnit root no longer carries `skipped` (the schema forbids it); skips are on each `<testsuite>`.
* Test names changed: the old conditional skip name is gone; the PowerShell self-test is now two tests with fixed names. Counts in older reports (`168 ... 0 skipped`) describe the old runner and are left as history.
* `build.ps1 -Release` and any run with `GITHUB_ACTIONS=true` allow no skipped test.

## 8. Remaining limitations

* Not run: Windows, Windows PowerShell 5.1 (its syntax rules are checked by the repo's own parse test under pwsh only), the full solution build (WPF), `dotnet list package --vulnerable` (NuGet unreachable here), GitHub Actions, Smart App Control. The block path (`0x800711C7`) is tested with simulated text only.
* Windows junctions are not verified; non-following cleanup was verified for a Linux symlink and relies on .NET's behaviour on Windows.
* Windows symlink checks need symlink rights; if a Windows runner lacked them, `--max-skipped 0` would fail the job (intended, but unverified).
* Assertions are tracked across threads only where the execution context flows; a thread started with context flow suppressed, or an unhandled exception on a worker thread, crashes the process (non-zero, no report).
* A test with no assertions passes; the runner cannot know that. Tests run sequentially.
* Timing: one Engine test sleeps 3 ms between archive writes (names have millisecond resolution), and one asserts a negative after 50 ms (can only false-pass). Neither flaked in 12 configurations.
* JUnit failure bodies include stack traces (file paths). The strict legacy `windyroad` JUnit schema is not targeted (it demands `package`, `id`, `hostname`, `timestamp`, `properties`, `system-out`/`system-err`).
* Third-party check-run annotations (a JUnit publisher action) were not added: it needs a pinned action and `checks: write`, which fork pull requests do not get. Reports are published as artifacts and step summaries.
* Hidden state under `HOME` seen in the matrix came from the child `pwsh` (its telemetry id), not the tests: with `pwsh` off PATH nothing was created.

## 9. Reproduce

```
dotnet build tests/LinuXperience.Tests -c Release
dotnet run --project tests/LinuXperience.Tests -c Release --no-build -- --list
dotnet run --project tests/LinuXperience.Tests -c Release --no-build -- --label Linux --max-skipped 1 --results artifacts/test-results/junit.xml --summary-json artifacts/test-results/summary.json
pwsh scripts/verify-test-results.ps1 -ResultsDir artifacts/test-results -MaxSkipped 1 -RequireList
pwsh scripts/selftest.ps1
```
Tools installed in the sandbox for this audit: .NET SDK 10.0.115 (Ubuntu archive), PowerShell 7.7.0 and actionlint 1.7.12 (both from GitHub releases, SHA-256 checked), `xmllint`.
