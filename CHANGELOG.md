# Changelog

## 0.8.0 (test-harness audit)
Details, evidence and limits: `documentation/TEST_HARNESS_AUDIT_V080.md`. Run on Linux only; nothing here has run on Windows or GitHub Actions.
* **Runner.** `--list` and a run now share one discovery path, so duplicate or blank names and suites that crash while registering fail in both (they were invisible in `--list`). A failed assertion fails its test even if the exception is caught. `T.SkipTest(reason)` makes a real skip from inside a test (an early `return` was counted as a pass). A run where nothing passed (all skipped) exits 4, not 0; `--max-skipped N` exits 5. All requested result files are written even if one destination fails (exit 3). Names and messages cannot break the JUnit/JSON/Markdown files or inject console workflow commands. The JUnit file now validates against the Jenkins `junit-10` schema. Temp-folder cleanup only deletes folders it made.
* **Registration.** One `SuiteRegistry`; tests fail if a suite class or a private suite part is not registered, or if the discovered count differs from the `T.Run`/`T.Skip` call sites. The PowerShell self-test is always registered under fixed names (one per host) and skips with a reason instead of changing the test list per machine; the symbolic-link check is its own test that can report a skip.
* **CI.** Both jobs list tests first, state their expected skips (Windows 0, Linux 1), run `scripts/verify-test-results.ps1`, have timeouts, and fail if the results folder is missing. Rules now pin the signing workflow's exact triggers and forbid `workflow_run`/`issue_comment`-style triggers everywhere.
* **Scripts.** A finished run that lost its result file is no longer reported as an application-control block just because test names say "Smart App Control". `build.ps1 -Release` and GitHub Actions runs allow no skipped test.

## 0.8.0 (update) - Smart App Control awareness, honest test reporting, optional release signing
Details, actual results and open items: `documentation/UPGRADE_REPORT_V080_SIGNING.md`. Nothing in this update has been run on Windows, GitHub Actions or with a certificate.
* **Tests.** The dependency-free runner now reports discovered / passed / failed / skipped, supports real skips, never treats zero tests as a pass, counts a crashed suite as a failure, rejects duplicate names, and writes JUnit XML, JSON and Markdown results. It was deliberately **not** migrated to xUnit/MSTest (reasons in `documentation/TESTING.md`). 137 existing tests are unchanged; the runner and release-engineering rules add tests.
* **Build script.** `scripts\build.ps1` judges the runner's result file instead of trusting an exit code, reports an application-control block (`0x800711C7`) as **tests not run**, and writes `BUILD_STATUS`. New `-Release` (signed and verified, or it fails; refuses `-SkipTests`) and `-SkipTests` (development only, recorded as not run). Every LinuXperience executable **and library** is signed, not only two `.exe` files; the password is no longer passed on a command line and no `.pfx` is written to disk.
* **Installer.** Optional `/DSign`: Inno Setup signs the setup file **and the generated uninstaller**. Without it the setup file is named `-UNSIGNED`.
* **Labelling.** Unsigned archives and setup files end in `-UNSIGNED`; `BUILD-INFO.txt` ships inside; `BUILD_STATUS`/`SIGNING_STATUS` record the verified state; the build channel is stamped into every assembly and logged at startup (`BuildInfo`).
* **Workflows.** `ci.yml` reports test counts and keeps results. `release.yml` is now the unsigned path (draft **pre-release**, never sees a secret). New optional `release-signed.yml` (protected environment, pinned certificate, independent verification). The two are mutually exclusive through `LX_SIGNING_ENABLED`. Action SHAs re-verified.
* **Release checks.** `scripts\release-checks.ps1`: installer integrity, signature state, install, startup, `--restore`, upgrade, uninstall (keep and purge) and preservation of the user's files, on a disposable machine only; skipped checks are reported as skipped.
* **Docs.** `SMART_APP_CONTROL.md`, `SIGNING.md`, `TESTING.md`, `RELEASE_CHECKLIST.md`; README and DEVELOPMENT updated. Signing is necessary for Smart App Control, **not a guarantee**.
* Changes to the app itself: one log line at startup (build kind) and the `using System.IO;` fix for the six CS0103 errors in the Shell project.

## 0.8.0 - phase 8a: safety, stability, .NET 10 (in progress; not yet run on Windows)
Security and data-loss fixes (details and proof in `documentation/SECURITY_AUDIT_V080.md`):
* Windows Terminal style: a pre-existing `linuxperience.json` is copied and verified before replacement, ownership is recorded, activation is crash-recoverable, and removal deletes only a file proven to be ours and restores the user's original.
* Uninstaller/installer no longer use `taskkill` by image name. `LinuXperience.exe --stop-instance` verifies the exact instance (exe path, start time, user, session), asks it to close, and force-ends only that process if needed.
* Theme import never replaces an existing theme without confirmation; the replaced version is kept in `theme-backups`. Wallpapers are checked against their extension and limited to 10 000 px per side / 64 megapixels.
* Windows backup is verified by read-back, protected by a SHA-256 digest and also kept as a timestamped copy; a damaged backup is refused. 0.7.0 backups still load.
* Atomic writes use unique temp files. The startup entry is removed only if it still points at this install. Forced memory trimming is now opt-in (`TrimMemoryAfterClose`, off).
Platform and release engineering:
* Migrated from .NET 8 to .NET 10 LTS (`global.json`, all projects, CI, installer, docs). Windows 10 support is documented against the official .NET 10 support list.
* Installer rewritten: runtime check, Windows 10 notice, three-way uninstall choice with a second confirmation, every cleanup outcome reported, `-SelfContained` variant. Not yet compiled.
* CI split into CI / Security / Release workflows with SHA-pinned actions, CodeQL, dependency review, secret scan, vulnerable-package and format checks; release creates a draft with checksums, SBOM, build log and provenance. Not yet run.
* 35 new automated tests (137 total).
* Second Windows compile report fixed: `CS0102 … App already contains a definition for Main`. The cause was a property named `Main` (the settings window) in `App.xaml.cs`, which collides with the `public static void Main()` that WPF generates into `App.g.cs` from `App.xaml`. There was never a second entry point. The member is now the private field `_mainWindow`; the single WPF-generated entry point, the startup/shutdown logic and the exception handling are unchanged. `build.ps1` gained `-Clean` for stale generated files, and a portable test now guards against a member named `Main` or a stray `Program.cs`.
* First Windows compile report fixed: `WindowsProcessInspector` now opens the exit event with `EventWaitHandleAcl.OpenExisting(name, EventWaitHandleRights.Modify)` (.NET 10 has no `EventWaitHandle.OpenExisting` overload with access rights; the right requested is unchanged and minimal), and the process-owner check compares validated SID text through `UserSid.AreSameUser` instead of calling `SecurityIdentifier.Equals` with a possibly missing identity.
Not part of this phase: GPU monitor, battery benchmark upgrade, tray, setup wizard, new desktop features, Windows integration tests.

## 0.7.0 - Phase 7: open-source release material
Documentation (architecture, desktop features, power, development, themes), CONTRIBUTING, CODE_OF_CONDUCT, SECURITY, ROADMAP, third-party notices, issue and pull-request templates, CI (Windows build/test/publish plus portable-core tests on Linux) and a tag-driven release workflow. Real-asset gallery images.

## 0.6.0 - Phase 6: reliability
* Read-back verification after applying a theme: a policy, update or another tool that refuses a setting produces a clear warning (nothing is rolled back for a partial result).
* `--uninstall-cleanup [--purge-data]`: restores Windows first, then removes the startup entry, terminal style and cursor copies; purge only after everything succeeded and only for a folder named LinuXperience.
* Compatibility notes per Windows build; Apply is disabled below Windows 10 1809.
* Inno Setup installer script: per-user, no admin, selectable components, optional startup entry, uninstall restores Windows and asks before deleting app data.
* Optional "start the dock at sign-in" (per-user Run key) and `--dock`.
* Build script stages components, builds the portable zip and the installer.

## 0.5.0 - Phase 5: performance engineering
* Resource benchmark (`resources record` / `resources report`): whole-PC CPU, memory and process count recorded separately from LinuXperience's own usage, with noise-aware comparison.
* Dashboard (Power and performance): system and own resources, disk writes, startup state; GPU explicitly not measured.
* Lean runtime (no background GC thread, no tiered-PGO overhead), compacting memory trim after windows close, optional ReadyToRun publish.

## 0.4.0 - Phase 4: advanced customization
Cursor packs (Linux Dark/Light) applied and restored through the backup; icon-pack mechanism and the Tiles pack; Windows Terminal colour schemes via fragment extensions (including WSL distributions); Files browser (browse and open only); window tiling hotkeys; themes can name a cursor pack.

## 0.3.0 - Phase 3: desktop experience
Dock (four edges, centered/taskbar style, auto-hide, pinned and running programs, clock, battery), launcher (search, categories, favorites, recents, keyboard navigation), Start Menu app discovery, shell-hook window tracking, fullscreen handling, theme-driven dock settings.

## 0.2.0 - Phase 2: core application and power engine
Settings window, reversible engine, wallpaper/light-dark/accent, 7 themes with import/export, performance modes, power profiles and battery benchmark tooling.

## 0.1.0 - Phase 1: research and architecture
Technology selection, Windows integration limits, resource budget.
