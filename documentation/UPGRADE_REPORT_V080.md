# Upgrade report: v0.7.0 → v0.8.0 (phase 8a: safety, stability, .NET 10)

> **Later update:** Smart App Control awareness, honest test reporting and optional release signing were added afterwards. Their report, with actual results and open items, is [UPGRADE_REPORT_V080_SIGNING.md](UPGRADE_REPORT_V080_SIGNING.md).


**Read this first.** This is the first of several phases. It fixes the data-loss and unsafe-process problems and moves the solution to .NET 10. It does **not** complete the whole v0.8.0 master prompt, and nothing in it has been run on Windows. Section 5 lists every requirement honestly as Done / Done but NOT VERIFIED / Not done.

## 1. What was verified, and how

| Check | Result |
|---|---|
| Baseline: the unmodified v0.7.0 tests retargeted to `net10.0` | 102 passed, 0 failed |
| Final: `dotnet build` of Core + tests with `--no-incremental`, analyzers on | 0 errors, 0 warnings |
| `dotnet build LinuXperience.sln -c Release` on Linux | Fails with NETSDK1100 (Windows targets cannot be built on Linux); with `EnableWindowsTargeting` it fails at restore (NU1301, nuget.org unreachable). Needs a Windows machine. |
| Final: `dotnet run --project tests/LinuXperience.Tests -c Release` | **137 passed, 0 failed** (102 existing + 35 new, in `SafetyTests.cs`) |
| `dotnet format whitespace --verify-no-changes` on Core and tests | clean |
| YAML syntax of the three workflows | parses (semantics not run) |
| Environment | Ubuntu 24.04, .NET SDK 10.0.115 / runtime 10.0.15 from the Ubuntu archive. Not a Windows machine. |
| `Platform.Windows` sources compiled in a surrogate `net10.0` project against the real .NET 10 reference assemblies (CA1416 platform warnings suppressed) | 0 errors, 0 warnings, all 11 files. This checks the C#, not the `net10.0-windows` target framework. The surrogate also reproduces the two diagnostics reported from the first Windows build (CS0103 at column 92, CS8604 at column 64) on the pre-fix code. |
| **Windows projects** (`Platform.Windows`, `Shell`, `BatteryBench`) as real projects | **Not built here.** `dotnet build` failed at restore (`NU1301`: no access to nuget.org from the build sandbox, so the Windows targeting packs could not be fetched). Every change in those projects is unreviewed by a compiler. |

### Addendum: first Windows compile (reported by the maintainer)
* **CS0103 `EventWaitHandleRights`**: .NET 10 has no `EventWaitHandle.OpenExisting(string, EventWaitHandleRights)`. The replacement is `System.Threading.EventWaitHandleAcl.OpenExisting(string, EventWaitHandleRights)` (assembly System.Threading.AccessControl; the enum lives in `System.Security.AccessControl`). Same right as before, `Modify` only (no read, delete, change-permissions or full control).
* **CS8604 `SecurityIdentifier.Equals`**: its parameter is non-nullable, and `WindowsIdentity.User` can be null for either identity. The comparison now goes through `UserSid.AreSameUser(string?, string?)` (Core): both SIDs must be present, well-formed (S-1-authority-sub-authorities, numbers in range, 1 to 15 sub-authorities) and identical, otherwise the process is treated as a different user and is refused. Failure is closed.
* Tests: `UserSid: …` and `WindowsProcessInspector: access rights stay minimal …` (fails if a broader right, `PROCESS_ALL_ACCESS`-style constant or the old `.Equals(me.User)` returns).
* Still not compiled at that point: `Shell` (WPF); see Addendum 2 for what the Shell's first compile found.

### Addendum 2: duplicate entry point (`CS0102`, reported from the second Windows compile)
* **Cause:** `App.xaml.cs` declared `public MainWindow? Main { get; private set; }`. WPF generates `public static void Main()` into `obj\…\App.g.cs` from `App.xaml` (it is the project's only `ApplicationDefinition`), and a type cannot have a property and a method with the same name. There was no second entry point: no `Program.cs` in the Shell, no `StartupObject`, no disabled default application definition, and no `static Main` outside `BatteryBench` and the test runner (separate programs). The problem was in the v0.7.0 source from the start, which had never been compiled.
* **Fix:** the member is now the private field `_mainWindow` (nothing outside `App` read the property; `DesktopController` and `FileBrowserWindow` only call `ShowMainWindow()` and `ShutdownIfIdle()`). The generated entry point is kept as the single entry point; the startup sequence, `ShutdownMode`, power/session handlers, single-instance mutex, unhandled-exception handler and shutdown path were not touched. The project uses no dependency-injection container (`ShellContext.Create()` builds the services by hand), so there was nothing to move.
* **Verified:** the diagnostic reproduces from the same structure in a stand-in project and disappears after the rename; a new portable test (`Shell: one entry point …`) fails on the old code (confirmed in a scratch copy) and passes now; static checks found no `x:Name`/member clashes and no missing XAML event handlers in any of the six XAML files (heuristic, not a compile).
* **NOT verified:** the Shell has still not been compiled. WPF markup compilation, the Shell build and `scripts\build.ps1 -SkipInstaller` need Windows; PowerShell and the Windows Desktop packs are not available in the sandbox where this was written.
* Stale files: `build.ps1 -Clean` removes `bin` and `obj` under `src` and `tests` (and `artifacts`) first; it was not the cause of this error.

## 2. Changes by area

**Core (portable, tested)**
* `Terminal/TerminalStyle.cs`: ownership-tracking, backup-first Windows Terminal fragment (S-01). `Apply(fragmentDir, json, stateDir)` and `Remove(fragmentDir, stateDir)` replace the old two-argument calls; `AppPaths.TerminalStateDir` added.
* `Themes/ThemePackage.cs`: confirm-before-overwrite with preserved previous version (S-03); `Themes/ImageSniffer.cs`: strict header inspection and size limits (S-04).
* `Backup/SnapshotStore.cs`: verified write, SHA-256 sidecar, timestamped capture copies, integrity-checked load (S-05). `AtomicFile`: unique temp files (S-06). New `FileIntegrity`.
* `Instance/*`: `InstanceRecord`, `InstanceFile`, `InstanceStopper` and the `IProcessInspector` seam (S-02).
* `Settings/AppSettings.cs`: `TrimMemoryAfterClose` (default off) (S-10).

**Windows layer (written, NOT compiled)**
* `WindowsProcessInspector.cs` (new): `OpenProcess`/`QueryFullProcessImageName`/`GetProcessTimes`/token comparison/`TerminateProcess` with minimum access rights; graceful request through the app's own per-session event, `CloseMainWindow` as fallback.
* `StartupRegistration.Disable(expectedExePath)` (S-07).
* `Shell/App.xaml.cs`: `--stop-instance [--timeout-ms N]`; the running app registers itself and waits on an event (no thread, no timer); record removed on exit. `MainWindow.xaml.cs`: overwrite confirmation, new terminal API, backup folder. `DesktopController.cs`: trim timer only when opted in.

**Build, installer, CI**
* All projects `net8.0[-windows]` → `net10.0[-windows]`; `global.json` (SDK ≥ 10.0.100); version 0.8.0; `.editorconfig` with a short list of security analyzers as errors.
* `installer/LinuXperience.iss` rewritten (no `taskkill`; `--stop-instance`; runtime check; Windows 10 notice; three-way uninstall choice with second confirmation; every cleanup outcome reported) — **never compiled**. Output name `LinuXperience-v0.8.0-Setup.exe`, plus `-SelfContained` variant.
* `scripts/build.ps1`: Portable / Source / Setup naming from the prompt, optional self-contained publish with a printed size comparison, honest optional signing, `SHA256SUMS.txt`, empty-file checks.
* Workflows `ci.yml`, `security.yml`, `release.yml`: SHA-pinned actions, CodeQL, dependency review, secret scan, vulnerable-package check, format check, draft release with checksums, SBOM, build log and provenance. **Never run.**

## 3. .NET 10: facts and what a TargetFramework change does not cover

Facts read from the official `dotnet/core` repository on 2026-11-28:
* .NET 10 is **LTS**, support phase *active*, end of life **2028-11-14**. Latest servicing release **10.0.15** (2026-11-10, a security release); latest SDK listed **10.0.404**.
* Supported OS table (last updated 2026-09-28), Windows row: **Windows 11** 26H1, 25H2, 24H2 (including IoT and Enterprise/Education), 23H2 (Enterprise/Education); **Windows 10** 21H2 (Enterprise/Education, IoT), 1809 (Enterprise/Education), 1607 (Enterprise/Education). Architectures Arm64, x64, x86. Consumer Windows 10 22H2 is not listed.

Consequences handled: README and setup now say Windows 10 is "not on the supported list, may work, unverified" instead of claiming support; the installer keeps a floor of Windows 10 1809 but warns. CI uses `global.json` plus `setup-dotnet`, so it takes the current servicing SDK rather than a hard-coded patch number; the runtime a user needs is any 10.0.x Desktop Runtime.

Beyond the TFM, these were adjusted: `global.json`, CI SDK selection, installer runtime detection and self-contained variant, docs, analyzers, build script. **Not checked** (needs Windows): whether the WPF project and the `Microsoft.Win32.SystemEvents` usage compile and behave the same on .NET 10, the `ConcurrentGarbageCollection=false` / `TieredPGO=false` settings still achieving the intended lean runtime, ReadyToRun publish, and the actual measured size of framework-dependent versus self-contained output.

## 4. NOT VERIFIED (do this on Windows before trusting any of it)

1. `dotnet build LinuXperience.sln -c Release` compiles with 0 errors (new code in `WindowsProcessInspector.cs`, `App.xaml.cs`, `MainWindow.xaml.cs`, `StartupRegistration.cs`, `DesktopController.cs`).
2. `--stop-instance`: start the dock, run `LinuXperience.exe --stop-instance` → exit 0 and the app closes; start a **copy** from another folder → exit 4, copy still running; start the app, hang it (suspend its process), run again → force-ended after the timeout; confirm Task Manager shows no other `LinuXperience.exe` was touched.
3. Inno Setup compiles `LinuXperience.iss`; fresh install, upgrade from 0.7.0 (the 0.7.0 uninstaller still contains `taskkill`: it is in the installed copy and cannot be patched), uninstall with Yes / No+confirm / Cancel, silent uninstall with and without `/PURGEDATA`, failed-restore message.
4. Runtime detection registry path (`HKLM\SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App`) on a PC with and without .NET 10 Desktop Runtime.
5. Windows Terminal: with a hand-written `linuxperience.json` already present, Turn on → file backed up under `%LOCALAPPDATA%\LinuXperience\terminal\backup`; Turn off / uninstall → original byte-identical.
6. Theme import overwrite dialog and `theme-backups` folder.
7. All three GitHub workflows (SHAs, CodeQL on a manual C# build, trufflehog base/head on first push, CycloneDX tool name/version/flags, Inno Setup via Chocolatey, provenance permissions).
8. Everything in the repository's "Manual test list" (ROADMAP.md): sleep/wake, multi-monitor, DPI, Explorer stability, crash recovery. **No Windows validation of any kind was performed.**

## 5. Master-prompt requirements: status

| § | Requirement | Status |
|---|---|---|
| 3 | Source audit + `SECURITY_AUDIT_V080.md`, `UPGRADE_REPORT_V080.md` | Done for the files listed as read in the audit; remaining files not reviewed |
| 4A | Terminal config protection | Done (Core, 9 tests). UI wiring not compiled |
| 4B | Uninstaller process termination | Done in code/script. **NOT VERIFIED** |
| 4C | Theme import protection | Done (Core, 8 tests incl. image limits). WebP not supported (not added) |
| 4D | .NET 10 LTS | TFMs, CI, docs, installer done; Core/tests verified on .NET 10; Windows projects **NOT VERIFIED** |
| 4E | Hardening | Atomic writes, safe paths, link refusal, no network/PowerShell (test-enforced): done. Not done: `DefaultDllImportSearchPaths` (S-12) |
| 5 | Zero data loss, backups | Verified atomic backup + digest + timestamped copies done. Existing one-click restore (`Turn off and restore Windows`, `--restore`) kept, not relabelled. Restore after crash/interrupted activation: engine already supported it; terminal piece added |
| 6 | Windows 10/11, DPI, multi-monitor, taskbar | Not changed or reviewed |
| 7 | Desktop, dock, launcher, file manager, tray | Not changed. Tray, desktop widgets, desktop shortcuts/menu, layouts: not implemented |
| 8 | Premium visual engine, WebP/SVG, sounds, asset licences | Not changed. Asset licences not audited |
| 9 | CPU/RAM/GPU/storage optimisation | Only S-10 (opt-in trimming). No profiling, no measured numbers, no `ULTRA LIGHT/BALANCED/PREMIUM` rework |
| 10 | Battery engine and benchmark | Not changed |
| 11 | GPU monitoring | **Not done.** No `LinuXperience.GpuMonitor` project |
| 12 | Installer/uninstaller | Script rewritten, **NOT VERIFIED** |
| 13 | Automated tests | 134 portable tests. **Not done:** Windows integration tests, VM runs, multi-monitor/dock tests, upgrade-from-0.7.0 test on a real install |
| 14 | CI, signing, checksums, SBOM, provenance | Written, never run; signing only with a certificate |
| 15 | UX: 13 settings categories, searchable settings, first-launch wizard | Not done |
| 16 | Project structure | Unchanged (no new projects) |
| 17 | Portable / Setup / Source builds | **Source package produced here.** Portable and Setup **not produced** (need Windows); no placeholder files were created |
| 18 | Windows validation | **NOT VERIFIED**: nothing was run on Windows |
| 19 | Definition of done | **Not met.** Blocking: Windows build, Windows tests, installer build, performance/battery/GPU measurements |

## 6. Continuation summary

* **Current phase:** 8a complete as far as it can be without Windows.
* **Completed:** S-01…S-10, S-15…S-17 (code/docs), .NET 10 migration of project files, 134 passing portable tests, three workflows, installer rewrite, docs.
* **Pending (suggested order):** 8b compile and fix on Windows, then run §4; 8c `GpuMonitor` + BatteryBench baseline/comparison (needs hardware); 8d performance profiles and measured idle numbers; 8e UX (settings categories, first-launch wizard); 8f tray, launcher/file manager features, remaining desktop items; 8g Windows integration tests and release.
* **Decisions kept:** reversible customization layer only (no shell replacement); framework-dependent default with optional self-contained; no WebP in this phase; drafts, not published releases.
* **Known issues:** S-11 to S-14, S-15 residuals (unpinned Inno Setup, unconfirmed CycloneDX flags), 0.7.0's uninstaller still uses `taskkill`.
* **Exact next step:** on a Windows machine with the .NET 10 SDK, run `dotnet build LinuXperience.sln -c Release` and send the compiler output.
