# Roadmap

## v0.8.0 phases (see documentation/UPGRADE_REPORT_V080.md section 6)
8a safety + .NET 10 (done, unverified on Windows) · 8b compile, fix and validate on Windows · 8c GPU monitor and battery benchmark upgrade · 8d performance profiles with measured numbers · 8e settings categories and first-launch wizard · 8f tray, launcher, file manager and desktop features · 8g Windows integration tests and release.

## Now: validate on real Windows (blocks v1.0.0)
v0.7.0 contained everything in the original plan that can be built safely, but it was written without access to a Windows machine: the WPF layer, the installer script and every Windows API call are untested in practice. Before 1.0:
1. Build and fix anything the compiler or CI finds; run the full test suite on Windows.
2. Walk the manual test list below on Windows 11 and on a Windows 10 release (include a supported one from the .NET 10 list, and 22H2 to learn whether it works there), with multiple DPI settings, a laptop and a desktop.
3. Record real numbers: idle CPU and memory of the settings window and the dock, and battery runs (baseline vs on), with `LinuXperience.BatteryBench`; publish them in `documentation/` with hardware details.
4. Capture screenshots ([documentation/screenshots.md](documentation/screenshots.md)).

### Manual test list
Turn on / off for each theme; `--restore` after a forced kill while on; apply with a policy-controlled wallpaper; cursor apply/restore; dock on all four edges and auto-hide; dock with the Windows taskbar on each edge; fullscreen game or video; lock/unlock; sleep/resume; display unplug/replug and DPI change; launcher with 300+ shortcuts; Files in a large folder; tiling on two monitors; terminal style with and without WSL; install, upgrade, uninstall (with and without purge); startup entry add/remove.

## Later (not committed)
* Store (UWP) apps in the launcher (shell AppsFolder).
* Crisp high-resolution icons in the dock.
* Dock on every monitor; per-monitor settings.
* Optional DWM backdrop (Mica/Acrylic) for the dock on Windows 11, behind the Premium mode.
* Calendar flyout and volume/network indicators in the dock.
* winget and MSIX packaging.
* More themes, cursor packs and icon packs from the community.

## Deliberately not planned
Replacing Explorer or the shell, hosting the system tray, restyling native Windows chrome through undocumented hooks, login-screen replacement, anything needing administrator rights.
