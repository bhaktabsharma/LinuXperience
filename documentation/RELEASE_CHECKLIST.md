# Release checklist

Automated checks narrow what a person has to look at; they do not replace looking. **None of the automation below has run on GitHub Actions or Windows yet**, so treat the first release as the real test of the pipeline.

## What is automated, and where
| Check | Where | Notes |
|---|---|---|
| Build with analyzers as errors, formatting, vulnerable packages | `ci.yml` | |
| Test counts (discovered / passed / failed / skipped); zero tests or a missing result fails | `ci.yml`, `build.ps1` | clean Windows runner and Linux |
| Repository rules: no keys, no security-control changes, pinned actions, labelling | the test suite | |
| PowerShell scripts parse; 5.1-only syntax; signing and test-outcome logic | `scripts/selftest.ps1` (in the suite) | |
| Every LinuXperience executable and library signed, verified, timestamped, RSA, pinned certificate | `build.ps1 -Release`, `verify-signatures.ps1` | signed release only |
| Published files re-verified independently | `release-signed.yml` | portable zip expanded; installers |
| Installer file integrity against `SHA256SUMS.txt`; name and signature say the same thing | `release-checks.ps1` | |
| Silent install; files, version, uninstall entry; every installed file and `unins000.exe` signed | `release-checks.ps1` | self-contained setup, on a disposable runner |
| Startup: runs 8 seconds, stops via `--stop-instance`, build kind in the log | `release-checks.ps1` | needs a desktop session |
| `--restore` with nothing turned on exits 0 and changes no per-user setting | `release-checks.ps1` | |
| Upgrade over the previous release keeps user data, replaces the program, one uninstall entry | `release-checks.ps1` | **SKIPPED** if no previous installer; then only a same-version reinstall runs |
| Uninstall (keep data): settings identical to before, the user's Terminal file untouched, data kept | `release-checks.ps1` | |
| Uninstall `/PURGEDATA`: data removed, everything else untouched | `release-checks.ps1` | |

A check that cannot run is reported **SKIPPED**, never passed. The summary shows the skipped count.

## What stays manual (needs a person on real Windows)
1. **First pipeline run.** Read the run log of `release.yml` / `release-signed.yml` end to end. Check the Inno Setup compile and the sign tool (the signed installer must show *Properties > Digital Signatures* on the setup file **and** on `unins000.exe` after installing).
2. **Smart App Control.** On a clean Windows 11 PC where SAC is enforced, install and start the **signed** build. This is the only real test of acceptance, and the result may differ by certificate and reputation. Record the outcome in the release notes either way. Unsigned builds are expected to be blocked there.
3. **Turn on / turn off round trip** with real settings: pick a theme, *Turn on*, *Turn off and restore Windows*; compare Windows Settings > Personalization before and after. Repeat after closing the program and running `LinuXperience.exe --restore`.
4. **Upgrade** from the last published release on a PC with real settings and a turned-on theme; confirm Windows is restored first by the old uninstaller path or the new installer as designed.
5. **Interactive uninstall** (not silent): the three-way keep/delete/cancel dialog, the second confirmation for deleting data, and the messages when a step fails.
6. **Framework-dependent setup** on a PC without the .NET 10 Desktop Runtime: the check, the warning, and that nothing is downloaded.
7. **Windows 10** notice on a Windows 10 PC.
8. Read `BUILD-INFO.txt` and `SIGNING_STATUS.txt` in the draft: they must say exactly what is true (signed or UNSIGNED).
9. Read the draft release notes and attached `…-ReleaseChecks.json` (look at the skipped checks). Publish the draft only when satisfied.

## Before tagging
`Version` in `Directory.Build.props`, `CHANGELOG.md` updated, tag `vX.Y.Z` equal to the version, `LX_SIGNING_ENABLED` set the way you intend (it decides which workflow runs).
