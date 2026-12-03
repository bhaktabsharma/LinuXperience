# LinuXperience architecture (Phase 1) and current state (Phase 2 + power engine)

## 1. Technology decision

| Option | Idle RAM, rule of thumb* | Verdict |
|---|---|---|
| **WPF on .NET 10 (chosen)** | roughly 30-80 MB for a small window | In-box on Windows 10/11 with the .NET 10 Desktop Runtime, mature Win32 interop, per-monitor DPI, UI Automation (screen readers). |
| WinUI 3 | roughly 60-120 MB | Heavier runtime and packaging; no benefit for a settings UI and a dock. |
| Win32 / C++ | roughly 5-20 MB | Lightest. Kept as the fallback for the always-resident dock if Phase 5 measurements show WPF misses the budget. |
| Electron / WebView2 shell | roughly 150 MB+ in several processes | Rejected by the project rules. |

\*Rule-of-thumb ranges from general experience, **not measured for this project**. Phase 5 replaces them with measurements.

The settings window itself has no resident process: themes live in Windows' own per-user settings, so with the dock off and the window closed LinuXperience uses 0 MB and 0% CPU. The dock and launcher are the only resident parts, and only while you choose to run them (optionally at sign-in); they must meet the budget below or be rewritten leaner (a C++ dock is the fallback if measurements show WPF is too heavy).

## 2. What Windows allows (integration limits)

| Capability | Approach | Status |
|---|---|---|
| Wallpaper, fit mode | `SystemParametersInfo` + HKCU `Control Panel\Desktop` | Done |
| Light/dark mode | HKCU `...\Themes\Personalize` + `WM_SETTINGCHANGE` | Done; widely used, not formally documented by Microsoft |
| Title-bar accent colour | HKCU `...\DWM` (`AccentColor`, `ColorPrevalence`) | Done, best effort; taskbar/Start accent is not touched |
| Cursors | HKCU `Control Panel\Cursors` + `SPI_SETCURSORS`, assets copied to the user folder | Done |
| Dock / top panel | Own window with the AppBar API (`SHAppBarMessage`); overlay mode for auto-hide | Done |
| Window list for the dock | `EnumWindows` + shell hook (`RegisterShellHookWindow`), no polling | Done |
| App discovery | Start Menu `.lnk` files; targets read via `WScript.Shell` | Done (desktop apps) |
| Launcher hotkey, window tiling | `RegisterHotKey` | Done |
| Windows Terminal styling | Terminal *fragment extensions* (per-user JSON), no edits to `settings.json` | Done |
| Start at sign-in | Per-user `Run` key, opt-in | Done |
| Replace Explorer / the shell | **Not done.** Too risky, not reversible enough | Never |
| Restyle native title bars, Start, taskbar chrome | No supported API; undocumented hooks excluded | Never |
| System tray hosting, desktop icons/widgets, lock screen | See [DESKTOP.md](DESKTOP.md) limitations | Not planned |
| Kernel, bootloader, system files, Defender, Windows Update | **Never touched** | Never |

## 3. Layers

```
LinuXperience.Shell (WPF, thin)        windows, dialogs, event wiring only
        |
LinuXperience.Platform.Windows         registry, Win32, AppBar, hooks, COM automation (no WPF)
        |  implements IWindowsSettings, IPowerSource, IShortcutResolver
LinuXperience.Core (net10.0, portable)  all decisions and data handling, unit-tested on any OS:
   Themes  Backup  Engine  Power  Bench  Resources  Apps  Launcher  Dock  Cursors
   Icons   Terminal  Files  WindowManagement  Reliability  Settings
LinuXperience.BatteryBench (console)   neutral recorder for battery and resource measurements
```

Everything with decisions in it lives in Core. The Windows adapter and the WPF layer are deliberately thin, because they are the part that cannot be unit-tested without Windows.

Deviation from the suggested folder tree: one folder per theme under `themes/` replaces a separate `wallpapers/`; `cursors/` and `iconpacks/` hold packs; there is no separate `Desktop/`, `Dock/` ... project per feature, they are folders inside Core and Shell, which keeps the number of assemblies (and memory) down.

## 4. Reversibility design

* **One source of truth.** A backup file (`%LOCALAPPDATA%\LinuXperience\backup\original-snapshot.json`) exists exactly while customization is on. There is no separate "enabled" flag that can disagree with reality.
* **Turn on:** capture the original settings, write them to disk (flushed, atomic), only then change Windows. If the backup cannot be written, nothing is changed.
* **Switching themes** never overwrites the original backup.
* **Apply fails midway:** automatic rollback. If rollback also fails, the backup is kept and "Turn off" retries.
* **Turn off:** restore every value exactly (a value that did not exist is deleted, not invented). Each item is attempted even if another fails. Only when everything succeeded is the backup archived (last 10 kept in `history\`).
* **Interrupted session** (crash, power loss): the backup is still there; the next start offers Turn off.
* **Corrupt backup:** never overwritten silently; moved to `history\corrupt-*.json` before a new one is taken, and the user is told.
* **Recovery without the UI:** `LinuXperience.exe --restore`.
* Per-user only (HKCU). No administrator rights, no services, no scheduled tasks, no startup entries.

## 5. Resource budget (targets, not results)

| Item | Target | Status |
|---|---|---|
| Process running when the program is closed | none | by design |
| Settings window open | small-WPF-app range (about 30-80 MB) | **not measured** |
| Dock running | <= 60 MB working set, idle CPU about 0.0-0.1% | **not measured** |
| Timers while idle | clock once a minute (stopped while locked); everything else single-shot | by design |
| Extra battery use vs. same Windows setup | <= 1 percentage point per hour | **not measured**, see [POWER.md](POWER.md) |

Measure with `LinuXperience.BatteryBench.exe` (`record`, `resources record`, `report`). The dashboard (Power and performance) shows LinuXperience's own CPU, memory and disk writes, separate from whole-PC figures. Performance measures built in: no background GC thread, no tiered-PGO overhead, icon cache capped at 160 entries, thumbnails and icons decoded at small sizes, a compacting memory trim a few seconds after a window closes, optional ReadyToRun publishing.

## 6. Security model

* Themes are data only. Import accepts a zip with exactly `theme.json` and one image: flat file names only (zip-slip proof), size caps (64 KB JSON, 30 MB image), image signature check, strict schema validation, built-in ids protected.
* Theme wallpaper names cannot be paths, UNC shares, drive letters or alternate data streams.
* No remote downloads, no scripts executed, no elevation.

## 7. Phase status

| Phase | State |
|---|---|
| 1 Research and architecture | this document |
| 2 Core application | implemented |
| 3 Desktop experience (dock, launcher, app discovery, styling) | implemented; see [DESKTOP.md](DESKTOP.md) for what is not included |
| 4 Advanced customization (cursors, icon packs, terminal, files, window tiling) | implemented |
| 5 Performance engineering | dashboard, resource benchmark, runtime settings and trimming implemented; **no measurements taken yet** |
| 6 Reliability (verification, installer, uninstaller, cleanup, CI) | implemented; installer script not yet built by its author |
| 7 Open-source release | documentation, templates and release workflow in place; **v1.0.0 waits for validation on real Windows machines** |
| 21 Power and battery engine | implemented; **battery results: none yet** |
