# LinuXperience

A lightweight, reversible, Linux-inspired look for Windows 10 and 11. Native C# / .NET 10 (LTS) / WPF. No Electron, no services, no kernel or system-file changes, no administrator rights.

**Turn on:** Windows looks like a Linux desktop. **Turn off:** Windows returns to exactly what it was. No reinstall, no data migration, nothing deleted.

![Built-in themes](docs/images/theme-gallery.jpg)
![Cursor packs and icon pack](docs/images/cursors-and-icons.png)

*The images above are the real built-in wallpapers, cursors and icons. Screenshots of the windows themselves must be taken on Windows; see [documentation/screenshots.md](documentation/screenshots.md).*

> **Status: v0.8.0 (work in progress), NOT yet run on a real Windows machine.** v0.8.0 migrates to .NET 10 LTS and fixes the data-loss and unsafe-shutdown problems found in a source audit (Windows Terminal files, uninstaller process handling, theme import, backup integrity). The portable logic is compiled and tested (**168 automated tests pass, 0 fail, 0 skipped** on .NET 10 under Linux; see [documentation/TESTING.md](documentation/TESTING.md)); the Windows API layer, the WPF windows, the installer script and the release workflow were written without access to Windows and have **not been compiled or run**. Read [documentation/SECURITY_AUDIT_V080.md](documentation/SECURITY_AUDIT_V080.md) and [documentation/UPGRADE_REPORT_V080.md](documentation/UPGRADE_REPORT_V080.md) for exactly what is fixed, what is untested and what is still missing, plus the [Roadmap](ROADMAP.md).

> **Signing and Smart App Control.** Release builds can be Authenticode-signed (optional). **Everything else is an UNSIGNED development build**: it is labelled `-UNSIGNED`, it is not trusted by Windows Smart App Control, and Windows may block it (error `0x800711C7`). A valid signature from a trusted authority is *necessary* for Smart App Control but is **not a guarantee**, and **nothing signed has been produced or tested yet**. This project provides no way around application control. See [documentation/SMART_APP_CONTROL.md](documentation/SMART_APP_CONTROL.md), [documentation/SIGNING.md](documentation/SIGNING.md) and the [upgrade report](documentation/UPGRADE_REPORT_V080_SIGNING.md).

## What it does
* **Themes (7 built in)**: Arch-, Ubuntu-, GNOME-, KDE-, Fedora-inspired, Minimal and AMOLED. Each sets wallpaper, light/dark mode, accent colour, cursors, and dock style. Import and export your own (`.lxtheme`).
* **Reversible by design**: your original settings are backed up before the first change; "Turn off and restore Windows" puts them back exactly; failed changes roll back; crashes are recoverable; `LinuXperience.exe --restore` works without the window.
* **Dock** (bottom/top/left/right, centered or taskbar style, auto-hide) with pinned and running programs, clock and battery; **launcher** (Ctrl+Alt+Space) with search, categories, favorites, recents and keyboard navigation; **Files** browser (browse and open only); **window tiling** hotkeys; **Windows Terminal** colour scheme; **cursor** and **icon** packs. Details and limits: [documentation/DESKTOP.md](documentation/DESKTOP.md).
* **Power and performance**: Battery Saver / Balanced / Plugged-in Premium profiles, event-driven AC/battery detection, opt-in automatic switching, a dashboard, and `LinuXperience.BatteryBench.exe` to **measure** battery and resource impact instead of claiming it ([documentation/POWER.md](documentation/POWER.md)).
* **Installer and uninstaller** (Inno Setup, per-user, no admin): selectable components, optional startup entry, uninstall restores Windows first.

## Install
* **Installer** (when released): `LinuXperience-v<version>-Setup.exe` from the Releases page. A file whose name ends in `-UNSIGNED` is an unsigned development build, not a signed release. It needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64); setup checks for it and never downloads anything itself. A `-SelfContained` setup file that carries its own runtime is built with `scripts\build.ps1 -SelfContained`, which also prints the measured size difference.
* **Portable**: unzip `LinuXperience-v<version>-Portable.zip` (`…-Portable-UNSIGNED.zip` for an unsigned build) and run `LinuXperience.exe`. It registers nothing and changes no Windows setting until you click **Turn on**.
* **From source** (Windows 11, or a Windows 10 release that .NET 10 supports, x64; .NET 10 SDK):

```powershell
powershell -ExecutionPolicy Bypass -File scripts\build.ps1
artifacts\publish\LinuXperience.exe
```

The script builds, runs the tests and reports how many were discovered, passed, failed and skipped (it stops if any fail, if none ran, or if Windows blocked the unsigned test program), publishes, signs and verifies when a certificate is configured, stages and, if Inno Setup is installed, builds the installer. Without a certificate the result is an **unsigned development build** and says so.

## Testing, signing and releases
```powershell
scripts\build.ps1                      # development build: tests, publish, unsigned unless a certificate is configured
scripts\build.ps1 -Release             # release build: needs a code-signing certificate; signs and verifies everything, or fails
scripts\verify-signatures.ps1 -Path artifacts\publish -Mode Report
scripts\selftest.ps1                   # checks the release scripts themselves (runs on any platform with PowerShell)
```
| | Development build | Signed release |
|---|---|---|
| Names | `…-UNSIGNED` | no suffix |
| Trusted by Smart App Control | **no** | only if the certificate chains to a Microsoft-trusted CA, and not guaranteed even then |
| Made by | `build.ps1`, CI, `release.yml` (draft pre-release) | `build.ps1 -Release` in `release-signed.yml` (optional; needs your certificate in CI secrets) |

* **Tests**: a custom, dependency-free runner that reports discovered / passed / failed / skipped; zero tests, or a run where nothing passed, is never a pass. CI runs them on a clean Windows runner (no skips allowed) and on Linux, and cross-checks the result files. If Windows blocks the unsigned test program on your PC, the build says **tests not run**; it never pretends. Audit of the runner and CI: [documentation/TEST_HARNESS_AUDIT_V080.md](documentation/TEST_HARNESS_AUDIT_V080.md). [documentation/TESTING.md](documentation/TESTING.md)
* **Signing**: every LinuXperience executable and library, the setup file and the uninstaller; keys and passwords only in CI secrets, never in the repository or on a command line. [documentation/SIGNING.md](documentation/SIGNING.md)
* **Smart App Control**: what signing does and does not buy, and what to do about unsigned builds. [documentation/SMART_APP_CONTROL.md](documentation/SMART_APP_CONTROL.md)
* **Release checks**: installer integrity, install, startup, upgrade, uninstall, restore and file preservation, run on a disposable CI runner; what stays manual is in [documentation/RELEASE_CHECKLIST.md](documentation/RELEASE_CHECKLIST.md).

## Windows versions
.NET 10 is supported by Microsoft on Windows 11 (26H1, 25H2, 24H2, and 23H2 Enterprise/Education) and on only some Windows 10 releases (21H2 Enterprise/Education/IoT, 1809 Enterprise/Education, 1607 Enterprise/Education), according to the .NET 10 supported-OS list (dotnet/core, last updated 2026-09-28). Other Windows 10 editions, including consumer 22H2, are not on that list: LinuXperience may run there, but that is **unsupported and unverified**, and setup warns you. x64 only.

## Safe first run (5 minutes)
1. Start `LinuXperience.exe`. Nothing changes yet.
2. Pick a theme and click **Turn on**: wallpaper, app light/dark mode, title-bar colour and cursors change.
3. Click **Turn off and restore Windows**: everything returns.
4. Optional: turn on again, close the program, run `LinuXperience.exe --restore`.
5. If anything looks wrong, open an issue with `%LOCALAPPDATA%\LinuXperience\linuxperience.log`.

Manual fallback at any time: Windows Settings > Personalization (Background, Colors, Themes > Mouse pointer). Your original values are saved in `%LOCALAPPDATA%\LinuXperience\backup`.

## Verification status
| Item | Status |
|---|---|
| Portable core: themes, import safety, backup/restore engine (with injected failures), power policy, benchmark maths, app discovery, launcher, dock model, file browsing, tiling maths, terminal fragments, cleanup, the test runner itself, release-engineering rules | **Compiled; 168 passed, 0 failed, 0 skipped** (168 discovered; Linux, .NET 10.0.115) |
| Windows adapter (registry, Win32, AppBar, hooks) and the battery/resource recorder | Compile-checked; **never run on Windows** |
| WPF windows (settings, power, launcher, dock, files) | **Not compiled here.** Structurally cross-checked only (XAML well-formed, every handler/name/binding resolves, no syntax errors). The first build on Windows is the real test; CI runs it |
| Installer script (including its optional signing hook) | **Not built** (no Inno Setup here) |
| Signing, signature verification, release checks, CI and release workflows | **Never run.** The decision logic is tested on Linux (`scripts/selftest.ps1`); workflows pass `actionlint`; the rest needs Windows, GitHub Actions and a certificate |
| Smart App Control | **Not tested** (no SAC-enforcing PC). No signed build exists yet |
| Assets | Generated and visually reviewed; cursor files parsed back and rendered with alpha and hotspots |
| CPU / RAM / disk of the app | **Not measured** |
| Battery impact | **Not measured.** No claim is made. Use BatteryBench |

Design choices that limit the risk of unverified code: backup before every change, automatic rollback, retryable restore, read-back verification with warnings when a policy or update refuses a setting, per-user changes only, and strict validation of imported files.

## Not included, and why
System tray hosting, desktop icons/widgets, lock/login screen, Store apps in the launcher, dock transparency/blur, multi-monitor docks: see [documentation/DESKTOP.md](documentation/DESKTOP.md) and the [Roadmap](ROADMAP.md).

## Documentation
[Architecture](documentation/ARCHITECTURE.md) - [Desktop features](documentation/DESKTOP.md) - [Power and benchmarks](documentation/POWER.md) - [Themes](documentation/THEMES.md) - [Development](documentation/DEVELOPMENT.md) - [Testing](documentation/TESTING.md) - [Signing](documentation/SIGNING.md) - [Smart App Control](documentation/SMART_APP_CONTROL.md) - [Release checklist](documentation/RELEASE_CHECKLIST.md) - [Upgrade report: signing and Smart App Control](documentation/UPGRADE_REPORT_V080_SIGNING.md) - [Contributing](CONTRIBUTING.md) - [Security](SECURITY.md) - [Roadmap](ROADMAP.md) - [Changelog](CHANGELOG.md) - [Third-party notices](THIRD_PARTY_NOTICES.md)

## License
MIT. "Linux" is a trademark of Linus Torvalds; distribution names describe visual inspiration only. This project is not affiliated with or endorsed by any distribution or by Microsoft.
