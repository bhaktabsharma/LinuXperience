# LinuXperience v0.8.0 — Release Readiness Report

Date: 2026-12-03
Environment: Windows 11 (Smart App Control / Windows Application Control enforced), .NET SDK 10.0.404 (targeting `net10.0` / `net10.0-windows`).

---

## FIXED

1. **Smart App Control test-outcome classification (`scripts/lib/signing.ps1`)**
   - **Defect found:** When `LinuXperience.Tests` was launched via `dotnet run` on this Smart App Control–enforcing Windows 11 machine, `LinuXperience.Tests.dll` started and wrote `summary.json`, while 135 tests that loaded the unsigned `LinuXperience.Core.dll` failed with `FileLoadException` (`0x800711C7`). Because `summary.json` existed, `Resolve-LxTestOutcome` reported `Status = 'failed'` (`"135 test(s) failed."`) instead of distinguishing an Application Control block.
   - **Fix:** `Resolve-LxTestOutcome` now inspects `summary.failures` when `failed > 0` and classifies all 5 scenarios accurately:
     - **A. All tests execute and pass:** `Status = 'passed'` (`ExitCode == 0`, `summary.status == 'passed'`, `Discovered > 0`, `Failed == 0`).
     - **B. All blocked, none execute:** `Status = 'blocked'` (`"TESTS WERE NOT RUN: ..."`), whether blocked at executable startup (no `summary.json`) or with `Passed == 0` and `Skipped == 0`.
     - **C. Some execute, others blocked:** `Status = 'blocked'` (`"TEST RUN INCOMPLETE / BLOCKED: <passed> passed, <skipped> skipped, and <blocked> test(s) were blocked by Windows Application Control (0x800711C7)..."`).
     - **D. Genuine failures + blocked tests:** `Status = 'failed'` (`"TEST RUN FAILED / INCOMPLETE: <realFailed> test(s) failed and <blocked> test(s) were blocked by Windows Application Control (0x800711C7) (<passed> passed, <skipped> skipped)."`). Genuine test failures are never classified as merely blocked.
     - **E. Zero tests discovered:** `Status = 'invalid-result'` (non-zero exit; `TestExit.NothingDiscovered = 2` in the runner and rejected by `verify-test-results.ps1`).
   - **Regression tests:** Updated and verified in [scripts/selftest.ps1](../scripts/selftest.ps1) (50 passed, 0 failed).

2. **Investigation of the earlier `47 passed, 3 skipped, 135 failed` local run**
   - **47 passed:** Source-scan and runner-only tests in `SafetyTests`, `HarnessTests`, and `ReleaseEngineeringTests` whose lambdas never JIT-loaded any type from `LinuXperience.Core.dll`.
   - **3 skipped:** Two symbolic-link tests (`IOException` without Developer Mode / symlink rights) and the PowerShell 7 (`pwsh`) self-test (`pwsh` not on `PATH`).
   - **135 failures (0 assertion failures):** 134 were repeated `FileLoadException`s (`0x800711C7`) when loading `LinuXperience.Core.dll`, and 1 (`Registration: every suite class and every part of a suite is registered, and nothing is registered twice`) threw `ReflectionTypeLoadException` while enumerating types in `LinuXperience.Tests.dll` that reference `LinuXperience.Core.dll`. None were code or assertion defects.

3. **P/Invoke DLL search-order hardening (`src/LinuXperience.Platform.Windows/NativeMethods.cs`)**
   - **Fix:** Added `[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]` in [NativeMethods.cs](../src/LinuXperience.Platform.Windows/NativeMethods.cs).
   - **Verification:** Audited all `DllImport` declarations across `src/` (`NativeMethods.cs`, `NativeDock.cs`, `ResourceServices.cs`, `WindowsProcessInspector.cs`). All 5 target native libraries (`user32.dll`, `kernel32.dll`, `dwmapi.dll`, `shell32.dll`, `advapi32.dll`) are Windows `System32` DLLs; no non-`System32` native dependency exists.
   - **Regression test:** Added `Security guard: Windows P/Invoke assembly restricts DLL search paths to System32` in [ReleaseEngineeringTests.cs](../tests/LinuXperience.Tests/ReleaseEngineeringTests.cs) (186 total registered tests).

4. **CI Markdown summary artifacts & signing status**
   - Updated [.github/workflows/ci.yml](file:///D:/LinuXperince/LinuXperience-v0.8.0/.github/workflows/ci.yml) so both `windows` and `portable-core` (Linux) jobs write `--summary-md artifacts/test-results/summary.md` and append it to `$GITHUB_STEP_SUMMARY`, ensuring `test-results-windows` and `test-results-linux` artifacts contain `junit.xml`, `summary.json`, `summary.md`, and `list.txt`.
   - Confirmed `ci.yml` uses `permissions: contents: read`, has no `secrets.*` references, and pins all third-party actions to full 40-char commit SHAs.
   - Marked [.github/workflows/release-signed.yml](file:///D:/LinuXperince/LinuXperience-v0.8.0/.github/workflows/release-signed.yml) explicitly as `SIGNING STATUS: NOT CONFIGURED`.
   - Updated [SMART_APP_CONTROL.md](SMART_APP_CONTROL.md) and [TESTING.md](TESTING.md).

---

## VERIFIED LOCALLY

- **Build status:** `dotnet build LinuXperience.sln -c Release --no-restore -m:1 /nr:false` succeeded with **0 warnings, 0 errors** across all 5 projects (`LinuXperience.Core`, `LinuXperience.Platform.Windows`, `LinuXperience.Shell`, `LinuXperience.BatteryBench`, `LinuXperience.Tests`). *(Single-node `/nr:false` used because sandbox named pipes block MSBuild multi-proc node reuse.)*
- **PowerShell self-test:** `powershell -ExecutionPolicy Bypass -File scripts\selftest.ps1` passed **50/50** after all edits.
- **Authenticode check:** `Get-AuthenticodeSignature` on `LinuXperience.Core.dll`, `LinuXperience.Tests.dll`, and `LinuXperience.exe` confirmed `Status: NotSigned`.

---

## VERIFIED IN GITHUB CI

- **Pending (not yet run).** This workspace (`D:\LinuXperince\LinuXperience-v0.8.0`) has no `.git` repository initialized (`Test-Path .git` is `False`) and has not been pushed to GitHub. No GitHub Actions workflow has executed yet.

---

## BLOCKED BY SMART APP CONTROL

- **Local `LinuXperience.Tests` execution:**
  - After the final rebuild, `LinuXperience.Tests.dll` itself is blocked at load by Windows Application Control (`FileLoadException`, `0x800711C7`) for both `--list` and test execution.
  - Earlier (prior to rebuild), `LinuXperience.Tests.dll` loaded and ran 47 non-Core tests, skipped 3, and hit `0x800711C7` on all 135 tests touching `LinuXperience.Core.dll`.
- **No Windows security settings were altered.**

---

## NOT TESTED

- Live execution of all **186** tests in `LinuXperience.Tests` on `windows-latest` and `ubuntu-latest` GitHub Actions runners.
- `dotnet format whitespace` (blocked in sandbox by named-pipe restrictions) and `dotnet list package --vulnerable` (requires network).
- Inno Setup compilation (`installer/LinuXperience.iss`) and `scripts/release-checks.ps1` (install, upgrade, `--stop-instance`, `--restore`, uninstall, `/PURGEDATA`).
- Runtime WPF UI (`LinuXperience.Shell`), `LinuXperience.BatteryBench`, and real-hardware performance/battery measurements.

---

## REQUIRES SIGNING CERTIFICATE

- Signing credentials (`LX_SIGN_PFX_BASE64`, `LX_SIGN_PASSWORD`, `LX_SIGN_EXPECTED_THUMBPRINT`, `LX_SIGNING_ENABLED = true`) are **NOT CONFIGURED**.
- A legitimate RSA (>= 2048-bit) code-signing certificate from a CA in the **Microsoft Trusted Root Program** is required for `.github/workflows/release-signed.yml`. A valid signature is necessary for Smart App Control but does not guarantee acceptance.

---

## RELEASE BLOCKERS

1. **GitHub CI not yet executed:** Repository is not yet pushed to GitHub; `ci.yml` (`windows` and `portable-core` jobs) must run and pass all 186 tests.
2. **Code-signing certificate not configured:** Signed releases (`release-signed.yml`) cannot be produced until CA credentials are configured in the `release-signing` environment.
3. **Installer & upgrade checks unverified:** `LinuXperience.iss` and `scripts/release-checks.ps1` have not yet been executed on a disposable Windows runner.
4. **No runtime performance/battery measurements:** Startup, CPU/RAM/GPU, and battery impact have not been measured on target hardware.

---

## RECOMMENDED NEXT ACTION

1. Initialize/commit to Git and push to GitHub to trigger `.github/workflows/ci.yml` and verify both the `windows` (`--max-skipped 0`, 186/186 passing) and `portable-core` (`--max-skipped 1`, 185 passing, 1 skipped) jobs, along with the uploaded `test-results-windows` and `test-results-linux` artifacts.
2. Once CI is green, either run `release.yml` on a test tag for an explicitly labeled `UNSIGNED` draft pre-release validation (including `release-checks.ps1` on the GitHub runner), or configure a CA-issued RSA code-signing certificate in the `release-signing` environment for `release-signed.yml`.
