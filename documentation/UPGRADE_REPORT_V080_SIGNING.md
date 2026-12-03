# Upgrade report: Smart App Control compatibility and release signing (v0.8.0 update)

Date of work: 2026-12-02. Scope: the existing v0.8.0 source, improved in place; the WPF application architecture, the lightweight design, the reversible customization and the user-data safety rules are unchanged.

> **Read this first.** Nothing here has run on Windows, on GitHub Actions, with Inno Setup, or with a code-signing certificate. **No signed file exists. No build was tested against Smart App Control.** What *was* run is the portable code, the test suite, the decision logic of the PowerShell scripts, and a lint of the workflows. The sections below separate those clearly.

## 1. Environment this was prepared in
| Item | Value |
|---|---|
| OS / SDK | Ubuntu 24.04, .NET SDK **10.0.115** (from the Ubuntu archive). Not 10.0.404: that SDK could not be installed here |
| PowerShell | 7.7.0 (Linux). Windows PowerShell 5.1 was **not** available; the scripts avoid 7-only syntax and a self-test checks that |
| Other tools | actionlint 1.7.12 |
| Not available | Windows, NuGet (so no WPF targeting pack, no Shell/Platform.Windows/BatteryBench build), Inno Setup, signtool, a certificate, GitHub Actions, a PC with Smart App Control |

## 2. Findings
**Test framework.** `tests/LinuXperience.Tests` is a custom console runner (`T.Run`), not xUnit or MSTest, with no NuGet packages. It printed "N passed, M failed" only: no discovered count, no skip, no result files, and a suite that threw outside a test would end the process. **Decision: not migrated** (reasons in [TESTING.md](TESTING.md): a framework still loads an unsigned test DLL that application control blocks anyway; a port could not be compiled or run here; zero dependencies is valuable for this project). The missing reporting was added instead.

**Smart App Control** (Microsoft's documentation, read 2026-12-01): enforcement lets code run if Microsoft's app intelligence predicts it safe **or** it is signed by a CA in the Microsoft Trusted Root Program; RSA signatures only; can be turned on only from a clean Windows install. Details and limits: [SMART_APP_CONTROL.md](SMART_APP_CONTROL.md).

**Problems found in the existing release engineering** (all fixed, none verified on Windows):
1. Only two `.exe` files were signed; `LinuXperience.dll`, `.Core.dll`, `.Platform.Windows.dll` and the BatteryBench library were not. An unsigned library loaded by a signed program is still a blocked file.
2. Signing the finished `Setup.exe` does not sign the uninstaller that Inno Setup generates (`unins000.exe`), yet that file runs the restore step. It would have been blocked.
3. The signing password was passed to `signtool` on a command line and the `.pfx` was written to a temporary file. Now the certificate is imported in memory (not exportable) and selected by thumbprint.
4. Signatures were never verified by anything except one `signtool verify` call; a "release" was possible with nothing checked.
5. `artifacts\` was deleted after the tests ran, so no test result could be kept.
6. Nothing in the file names or the artifacts said whether a build was signed.
7. The README quoted a stale test count (102).

**Defects in my own work, found by running it** (worth knowing because the same care is needed on Windows): the first self-test passed while checking nothing (assertion helpers wrapped in a stray script block); `Get-LxFileOrigin` failed on Windows-style paths when run on Linux; `RSA.KeySize` is a write-only property in PowerShell's adapter, so the certificate gate would have rejected every certificate, including a valid one; a guard test matched `Move-Item` inside `Remove-Item`; PowerShell variable names are case-insensitive, so `$release` would have overwritten the `-Release` switch. All were found by tests or review and fixed; a mutation check confirmed the self-tests fail when the logic is broken.

## 3. Actual results
| What | Result | How obtained |
|---|---|---|
| Automated tests (Linux, .NET 10.0.115) | **168 discovered, 168 passed, 0 failed, 0 skipped** | `dotnet run --project tests/LinuXperience.Tests`, clean build, exit code 0 |
| Original coverage | **137 of 137 original tests still present and passing**; 31 added (runner self-tests, build info, release-engineering rules, PowerShell self-test) | names compared before and after |
| Compiler | Core and Tests: **0 errors, 0 warnings** | `dotnet build` (clean) |
| PowerShell self-test | **40 passed, 0 failed** (parse, 5.1-only syntax, signing and test-outcome decisions, certificate gate on real in-memory certificates, file discovery) | `pwsh scripts/selftest.ps1`; also run inside the suite |
| `build.ps1` test step | the real code, extracted and run against the real runner: `passed`, 168/168. Against simulated runs: blocked (0x800711C7) → `blocked`, failures → `failed`, crash → `no-result`, exit 0 with zero tests → `invalid-result`; only a real pass → `passed` | PowerShell on Linux |
| Workflows | 4 files lint-clean | actionlint; YAML parsed; the five action SHAs re-checked against upstream tags |
| Inno sign hook syntax | `$f` expands to the quoted file name, `$q` to a quote, `SignedUninstaller` signs the uninstaller via the same tool, `/S<name>=<command>` is accepted | read in Inno Setup's compiler source (GitHub), **not compiled** |
| **Not run, any of:** Shell, Platform.Windows, BatteryBench builds (so the earlier `System.IO` fix is still unconfirmed on Windows) · `build.ps1` end to end · signing · `verify-signatures.ps1` on real signatures · Inno Setup compile · `release-checks.ps1` · the three workflows · Smart App Control | **unknown** | no Windows, certificate or Actions access |

**Signing status:** unsigned. No certificate was available and nothing was signed. The scripts, workflows and docs are ready for a certificate; their first real run is still to come.

## 4. Requirements checklist
| # | Requirement | Status |
|---|---|---|
| 1 | Inspect the test project | Done: custom runner, no framework |
| 2 | Migrate if appropriate | Evaluated; **not appropriate now**; reasons in TESTING.md |
| 3 | Build script runs the right runner, reports discovered / passed / failed / skipped | Done and exercised (section 3); reports "tests not run" when blocked |
| 4 | Windows CI workflow on a clean runner | `ci.yml` written, lint-clean, **not run** |
| 5 | Optional Authenticode release-signing workflow | `release-signed.yml` written, lint-clean, **not run** |
| 6 | Keys and passwords only in CI secrets | Done by design; guard tests fail on any committed key, `.pfx` or literal secret |
| 7 | Verify signatures (app, native binaries, installer) | Scripts written and logic tested; real signature reading **not run**. Microsoft's runtime files are verified, not re-signed |
| 8 | Unsigned dev builds vs signed releases | `-UNSIGNED` names, `BUILD-INFO.txt`, `BUILD_STATUS`, pre-release vs release, build channel logged by the app |
| 9 | Document Smart App Control limits honestly | [SMART_APP_CONTROL.md](SMART_APP_CONTROL.md): signing is necessary, **not a guarantee**; nothing tested on SAC |
| 10 | Release checks: integrity, startup, upgrade, uninstall, rollback, file restoration | `release-checks.ps1` written, **not run**; what stays manual: [RELEASE_CHECKLIST.md](RELEASE_CHECKLIST.md) |
| Restrictions | No change to or workaround for Smart App Control, WDAC, Code Integrity, AppLocker, Defender; no broad exclusions; no renamed or disguised binaries; no fake test success; no claim that an unsigned build is trusted | Honoured. A test scans every script, workflow and the installer for the commands that would do such things, and for renaming or moving executables; the only renaming is the visible `-UNSIGNED` label on archives and setup files |

## 5. Changed files
**New:** `.github/workflows/release-signed.yml` · `scripts/lib/signing.ps1`, `sign.ps1`, `verify-signatures.ps1`, `release-checks.ps1`, `selftest.ps1` · `src/LinuXperience.Core/Build/BuildInfo.cs` · `tests/LinuXperience.Tests/HarnessTests.cs`, `ReleaseEngineeringTests.cs` · `documentation/SMART_APP_CONTROL.md`, `SIGNING.md`, `TESTING.md`, `RELEASE_CHECKLIST.md`, this report.

**Modified:** `scripts/build.ps1` (rewritten around the same stages) · `.github/workflows/ci.yml`, `release.yml` (now the unsigned path) · `installer/LinuXperience.iss` (optional signing, `-UNSIGNED` label) · `Directory.Build.props` (build channel metadata) · `tests/LinuXperience.Tests/Harness.cs`, `Program.cs` · `src/LinuXperience.Shell/App.xaml.cs` (one `using` and one log line), `ShellContext.cs`, `PowerWindow.xaml.cs` (the earlier `using System.IO;` fix) · `.gitignore`, `README.md`, `CHANGELOG.md`, `CONTRIBUTING.md`, `SECURITY.md`, `documentation/DEVELOPMENT.md`, `documentation/UPGRADE_REPORT_V080.md` (pointer).

Application behaviour is unchanged apart from one startup log line saying which kind of build is running.

## 6. Known limitations
* Everything Windows-specific is unverified (section 3). Treat the first run of each script and workflow as the test of it.
* A valid signature does not guarantee Smart App Control will accept the software; reputation, the certificate's chain and other policies matter. Unsigned builds, including CI artifacts, are expected to be blocked on a PC that enforces it.
* The PFX path needs an exportable certificate; public CAs often issue keys on hardware. Artifact Signing (Microsoft's managed service) is described in SIGNING.md but **not implemented**.
* `release-checks.ps1` tests the **self-contained** installer on a runner; the framework-dependent setup's .NET runtime detection is not exercised. The upgrade check is **skipped** when no earlier release exists. A GUI run needs a desktop session. A GUI turn-on/turn-off round trip is manual.
* Inno Setup (Chocolatey) and the CycloneDX tool (version 6.3.2) are not pinned or hash-checked, as before.
* The recorded build kind (`development`/`release`) states how a build was made, not that a copy is signed.

## 7. Remaining work, in order
1. On a Windows PC with the .NET 10 SDK: `dotnet build src\LinuXperience.Shell` (confirms the `System.IO` fix and the new log line), then `scripts\build.ps1` for a development build. If application control blocks the tests there, the script says so; run the tests on CI or another authorised machine.
2. Install Inno Setup and compile the installer both ways.
3. Push a branch and read the first `ci.yml` run.
4. Obtain a code-signing certificate from a CA in the Microsoft Trusted Root Program (or implement Artifact Signing). Configure the `release-signing` environment, secrets and variables ([SIGNING.md](SIGNING.md)). First try the mechanics with a throw-away test certificate that is **not** installed as trusted anywhere: signing works, release verification correctly refuses it.
5. Run `release-signed.yml` from a tag; read every log; work through [RELEASE_CHECKLIST.md](RELEASE_CHECKLIST.md).
6. Test the signed build on a clean Windows 11 PC with Smart App Control enforced, and record the outcome honestly either way.
7. Pin Inno Setup and the SBOM tool; consider xUnit only if the IDE test explorer is wanted.

## 8. Commands
```powershell
dotnet run --project tests/LinuXperience.Tests -c Release            # tests: "N passed, N failed, N skipped (N discovered)"
pwsh scripts/selftest.ps1                                            # or powershell -File scripts\selftest.ps1
powershell -ExecutionPolicy Bypass -File scripts\build.ps1 -SkipInstaller      # development build, unsigned
powershell -ExecutionPolicy Bypass -File scripts\build.ps1 -Release            # needs the signing secrets in the environment
```
