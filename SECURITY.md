# Security policy

## Supported versions
Only the latest release receives security fixes.

## Reporting a vulnerability
Please **do not** open a public issue. Use GitHub's private "Report a vulnerability" (Security advisories) on this repository. Include the version, steps to reproduce and the impact. We aim to acknowledge reports within a week and to fix confirmed issues in the next release; this is a volunteer project, so these are goals, not guarantees.

## What matters most here
LinuXperience runs as a normal user and changes only per-user Windows settings. The areas we care about:
* **Hostile theme, cursor or icon packages**: path traversal ("zip slip"), oversized files, files that are not what they claim to be, schema abuse. Import code validates names, sizes, signatures and schema; reports of bypasses are in scope.
* **Backup and restore integrity**: any way to make "Turn off" fail to restore, restore the wrong values, or delete something that is not LinuXperience's.
* **The uninstaller and `--uninstall-cleanup`**: deleting anything outside LinuXperience's own folders.
* **Privilege**: anything that makes the program need or use administrator rights, or that lets a lower-privileged process influence a higher-privileged one.

## v0.8.0 safeguards (see documentation/SECURITY_AUDIT_V080.md)
* A file that already exists where LinuXperience wants to write (for example a Windows Terminal fragment) is copied and verified first, and put back on removal. Only a file whose hash proves LinuXperience wrote it is ever deleted.
* The uninstaller and installer never end a process by name. Only the one instance recorded by the app (same executable path, same start time, same user and session) is asked to close, and force-ended only if it ignores the request.
* Importing a theme never replaces an existing one without confirmation, and the replaced version is kept in a backup folder.
* The Windows backup is verified by reading it back, protected by a SHA-256 digest, and a damaged backup is refused instead of applied.

## Signing and release integrity
* Releases may be Authenticode-signed; every other build is labelled **UNSIGNED** and is not trusted by Windows Smart App Control. A valid signature is necessary but not sufficient for Smart App Control (`documentation/SMART_APP_CONTROL.md`).
* Signing keys and passwords live only in a protected CI environment. They are never committed, never placed on a command line and never written to disk by the scripts; tests enforce this. See `documentation/SIGNING.md`.
* No script or workflow in this repository changes, excludes files from, or works around Smart App Control, WDAC / Code Integrity, AppLocker, Windows Defender or the machine's certificate stores, and tests check for it.
* Report a leaked key or a way to make the pipeline publish an unverified "signed" build as a vulnerability.

## Design commitments
No administrator rights; no services, drivers or scheduled tasks; no network access or remote code; no changes to Windows system files, Defender or Windows Update; startup entry only on explicit user choice.

## Out of scope
Problems that need an attacker who already controls the user's account, issues in Windows or .NET themselves, and the contents of themes you choose to import (they are data only: wallpapers and colours).
