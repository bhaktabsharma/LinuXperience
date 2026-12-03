# Development

## Setup
* Windows 11 (or a Windows 10 release supported by .NET 10) x64, [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (`global.json` requires 10.0.100 or newer). Visual Studio 2026, Rider or VS Code all work. The portable Core and the test project also build and run on Linux (`dotnet run --project tests/LinuXperience.Tests -c Release`); the Windows projects need Windows.
* Optional: [Inno Setup 6.3+](https://jrsoftware.org/isinfo.php) for the installer, Python 3 + Pillow (`pip install pillow`) to regenerate assets.

## Build, test, run
```powershell
dotnet build LinuXperience.sln -c Release
dotnet run --project tests/LinuXperience.Tests -c Release --no-build   # exit 0 = tests discovered, one or more passed, none failed; other codes in TESTING.md
dotnet run --project src/LinuXperience.Shell                            # the app
scripts\build.ps1                                                        # development build: build + test + publish + stage + installer (unsigned unless a certificate is configured)
scripts\build.ps1 -Release                                               # release build: signs and verifies everything, or fails (see SIGNING.md)
scripts\selftest.ps1                                                     # checks the release scripts themselves
```
The test runner prints `N passed, N failed, N skipped (N discovered)`; zero tests, a missing result or a contradictory exit code is never a pass. On a PC where Windows Application Control (Smart App Control / WDAC) blocks the unsigned test program (`0x800711C7`), `build.ps1` reports that the tests were **not run** and stops; see [SMART_APP_CONTROL.md](SMART_APP_CONTROL.md). [TESTING.md](TESTING.md) explains the runner and why it was not replaced by xUnit.
On Linux or macOS you can build and run only the portable core and its tests: `dotnet build tests/LinuXperience.Tests && dotnet run --project tests/LinuXperience.Tests --no-build`. The WPF and Windows projects need Windows.

## Layout
`src/LinuXperience.Core` (portable logic) - `src/LinuXperience.Platform.Windows` (Win32/registry) - `src/LinuXperience.Shell` (WPF) - `src/LinuXperience.BatteryBench` (recorder) - `tests/LinuXperience.Tests` (dependency-free runner) - `themes/`, `cursors/`, `iconpacks/` (assets) - `installer/` - `scripts/`.

## Rules that keep it safe and light
1. **Decisions go in Core, with a test.** The Windows and WPF layers only call APIs and draw.
2. **Every change to Windows settings goes through the snapshot** (`WindowsSnapshot`): capture it, apply it, restore it. A setting that cannot be captured must not be changed. Absent values are restored by deleting them.
3. **No polling and no resident work.** Use Windows events or single-shot timers. A new timer needs a reason in the pull request.
4. **No administrator rights, no services, no system files.** Per-user settings only.
5. **Treat imported files as hostile** (themes, packs): flat file names, size limits, signature checks, schema validation.
6. **Say what is not measured.** Never write a CPU, memory or battery figure that did not come from a recorded run.

## Adding things
* **Theme**: a folder in `themes/<id>/` with `theme.json` and a wallpaper ([THEMES.md](THEMES.md)). The tests load every shipped theme.
* **Cursor pack**: `cursors/<id>/pack.json` + `.cur`/`.ani` files (roles listed in `CursorRoles`). `scripts/generate_assets.py` shows how the built-in ones are produced.
* **Icon pack**: `iconpacks/<id>/pack.json` + PNG files (per category or per app name).
* **Core feature**: add the class, add tests in `tests/LinuXperience.Tests`, register the test class in `Program.cs`.

## Releasing
Update `Version` in `Directory.Build.props` and `CHANGELOG.md`, tag `vX.Y.Z`. Which workflow runs depends on the repository variable `LX_SIGNING_ENABLED`:
* not `true` (default): `release.yml` builds, tests, builds the installers, runs the installer release checks and drafts an **UNSIGNED pre-release**;
* `true`: `release-signed.yml` (optional; needs the `release-signing` environment and your certificate in secrets) builds with `-Release`, signs, verifies, runs the release checks and drafts a **signed release**.

Either way the result is a draft for a person to inspect. [SIGNING.md](SIGNING.md) has the setup; [RELEASE_CHECKLIST.md](RELEASE_CHECKLIST.md) lists what is automated and what is not.

## Scripts
`scripts/build.ps1` (build, test, publish, sign, verify, stage, package) · `scripts/sign.ps1` · `scripts/verify-signatures.ps1` · `scripts/release-checks.ps1` (installs and uninstalls on a **disposable** machine only) · `scripts/selftest.ps1` · `scripts/lib/signing.ps1` (shared logic). They target Windows PowerShell 5.1; the self-test rejects PowerShell-7-only syntax. No script changes a Windows security setting; tests enforce that.

## Troubleshooting builds

* **`error CS0102: The type 'App' already contains a definition for 'Main'`** (in `obj\...\App.g.cs`). WPF generates the one application entry point, `public static void Main()`, from `App.xaml`. This error means some other member of the `App` class is also called `Main` (v0.8.0 had a property for the settings window with that name; it is now `_mainWindow`), or a second entry point such as a `Program.cs` was added. Do not add a `Program.cs` or disable the generated entry point: rename the member. A portable test (`Shell: one entry point …`) now checks this on every platform.
* **Strange duplicate-definition errors after switching versions or branches.** Remove stale generated files: `powershell -ExecutionPolicy Bypass -File scripts\build.ps1 -Clean -SkipInstaller`, or by hand: `Get-ChildItem src,tests -Recurse -Directory -Force | Where-Object { $_.Name -in 'bin','obj' } | Remove-Item -Recurse -Force`.
