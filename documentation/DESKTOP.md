# Desktop features (Phases 3 and 4)

Everything here runs only while `LinuXperience.exe` is running. Nothing is resident when the program is closed, and nothing replaces Windows Explorer.

## Dock
* A strip on the **bottom, top, left or right** edge of the primary monitor, registered with the standard AppBar API, so maximized windows stop at it just like at the Windows taskbar. The Windows taskbar stays where it is; the dock sits beside it.
* Pinned programs, running programs (a dot marks running, a tint marks the active window), and a launcher button. Click a running program: bring it forward, or minimize it if it is already active. Right-click: pin/unpin, move the dock, open Files or settings, hide the dock.
* **Centered dock** or **taskbar** style (items start at the edge), icon size 24-72, theme-driven or your own choice ("Use theme settings" resets).
* **Auto-hide**: overlay mode, no screen space reserved, 2 px strip stays on screen, reveals on pointer entry, hides after a short delay; never while a menu is open.
* Clock (updates once a minute, stops while the PC is locked) and battery percentage.
* Windows events drive everything: a shell hook reports windows opening and closing (the mechanism the Windows taskbar uses), display and DPI changes re-layout, and fullscreen apps send the dock behind them.

## Launcher (Ctrl+Alt+Space, or the dock's first button)
Search as you type with ranking (exact > prefix > word > initials > substring > fuzzy), categories (heuristic: Internet, Development, Media, Office, Games, Utilities, System, Other), favorites (Ctrl+D), pin to dock (Ctrl+P), recents, arrow-key navigation, Enter to open, Esc to close. Programs come from the Start Menu shortcuts of all users and the current user; uninstallers, readmes and the Startup folder are filtered out. Favorites and launch counts are written to disk only when the launcher closes.

## Files (browse only)
Places (Home, Desktop, Downloads, Documents, Pictures, Videos, Music, drives), breadcrumbs, back/forward/up, list and grid views, hidden-file toggle, name search of a folder and its subfolders, recent files, "Show in Explorer" and "Terminal here". Files open through Windows, so file associations and security prompts behave as in Explorer. **It never copies, moves, renames or deletes**; those stay in Explorer.

## Window tiling (opt-in)
While the dock runs: Ctrl+Alt+Left/Right/Up/Down = halves, U/I/J/K = quarters, C = centre, Enter = maximize/restore. Windows' own Win+Arrow snapping is untouched. Invisible window borders are compensated so visible edges meet.

## Cursors, icons, terminal
* **Cursor packs** (Linux Dark / Linux Light: arrow, hand, text, crosshair; other cursors keep your own). Applied with the theme and restored from the backup. Files are copied to your user folder first so uninstalling can never leave Windows pointing at a missing cursor.
* **Icon packs** change only the dock and launcher (a bundled "Tiles" pack; Windows' own icons are never modified).
* **Windows Terminal**: adds the theme's colour scheme through a *fragment extension* file and applies it to PowerShell, Command Prompt and installed WSL distributions. Your `settings.json` is not edited; "Remove terminal style" deletes the one file. A profile that sets its own scheme keeps it. Nothing is installed; no WSL distribution is created.

## Known limitations
| Not in this version | Why / plan |
|---|---|
| System tray icons in the dock | Windows has no supported way for another program to host the tray. The Windows taskbar tray stays available. |
| Microsoft Store (UWP) apps in the launcher | They have no Start Menu shortcut files; needs the shell AppsFolder API. Running Store windows do appear in the dock. |
| Hiding the Windows taskbar | Only reversible via its documented auto-hide setting; deliberately not automated yet. |
| Transparency / blur on the dock | Needs per-pixel or DWM backdrop support; kept off to stay light. |
| Multiple monitors | The dock uses the primary monitor. Tiling works on whichever monitor the window is on. |
| Desktop icons, widgets, grid | Would need hosting inside the desktop shell window (undocumented). |
| Login and lock screen | Requires administrator rights or policy; excluded. |
| Crisp icons above 32 px | Icons come from the standard 32 px shell icon, scaled up. |
| Screen readers in the dock | The dock is a non-focus window; the launcher and settings are keyboard accessible. Dock buttons have accessible names. |
