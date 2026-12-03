# Smart App Control and LinuXperience

**Short version.** Windows Smart App Control (SAC) can block LinuXperience if it is unsigned. Signing every file with a certificate from a trusted authority is *necessary* for SAC to accept it, but it is **not a guarantee**. This project does not provide, automate or recommend any workaround for application control; it makes honest, verifiable signed releases and labels everything else as unsigned.

## What Microsoft says SAC does
From Microsoft's documentation (links at the end):
* In enforcement mode SAC lets an app or binary run only if Microsoft's app-intelligence services predict it is safe, **or** it is signed with a certificate issued by a certificate authority in the **Microsoft Trusted Root Program**. Unknown, unsigned code is blocked.
* The signature check supports **RSA** signatures. It does not currently support ECC (elliptic-curve) signatures.
* SAC can only be turned on from a clean installation of Windows (a reset counts), and it evaluates whether a PC is a good fit first. This project therefore never suggests switching it off.

## What LinuXperience does about it
| Measure | Where |
|---|---|
| Every LinuXperience executable **and library** is signed (`LinuXperience*.exe`, `LinuXperience*.dll`), not only the main `.exe`: an unsigned library loaded by a signed program is still a blocked file | `scripts/build.ps1`, `scripts/lib/signing.ps1` |
| Setup file **and the uninstaller Inno Setup generates** (`unins000.exe`) are signed, because the uninstaller runs the "restore Windows" step | `installer/LinuXperience.iss` (`SignTool`, `SignedUninstaller`) |
| Only RSA code-signing certificates (2048 bits or more) are accepted for signing | `Assert-LxSigningCertificate` |
| Signatures are timestamped (RFC 3161), so they stay valid after the certificate expires | `Invoke-LxSign` |
| Signatures are **verified**, not assumed: valid, timestamped, RSA, signed by the pinned certificate. A release build fails if anything is missing | `scripts/verify-signatures.ps1`, `build.ps1 -Release`, `release-signed.yml` |
| Microsoft's own files in a self-contained build are never re-signed; they are only checked for tampering | `Test-LxSignatureRecords` |
| Unsigned builds say so: `-UNSIGNED` in file names, `BUILD-INFO.txt`, `BUILD_STATUS`, pre-release notes, and a line in the app's log | [SIGNING.md](SIGNING.md) |

## What this does **not** promise
This is **not a guarantee** that SAC (or anything else) will run a signed LinuXperience:

* The certificate must chain to a CA in the Microsoft Trusted Root Program. A self-signed certificate, or one from a private or internal CA, is not accepted by SAC. Such signatures also fail the release verification here, on purpose.
* SAC combines the signature rule with Microsoft's cloud **reputation** predictions. A new, rarely seen program can still be treated cautiously, and Microsoft decides.
* Anything that changes a signed file (an antivirus "repair", a bad download, an edit) breaks its signature.
* Enterprise policies (WDAC, AppLocker) and other security software apply their own rules. A managed organization decides what its devices run; this repository ships no policy for that.
* SAC is evaluated by Windows on the user's PC. **No SAC-enforcing machine was available when this was written, so signed builds have never been tested against SAC.** Only a real test on a clean Windows 11 PC with SAC enforced can show acceptance (see the [release checklist](RELEASE_CHECKLIST.md)).

## Unsigned builds
Unsigned development builds, including the ones produced by CI, are **not trusted** by SAC and are expected to be blocked on a PC where SAC is enforcing. The block is reported by Windows as error **0x800711C7** ("An Application Control policy has blocked this file").

This matters for developers: on such a PC the project still *compiles*, but the unsigned program and the unsigned test assemblies cannot *run* there.
* **Two ways a test run can be blocked on Windows 11 with SAC enforced:**
  1. The test executable (`LinuXperience.Tests.exe`) is blocked at startup before any test runs.
  2. When launched via `dotnet run` (which starts the Microsoft-signed `dotnet.exe` host), `LinuXperience.Tests.dll` may start and run tests that only touch the runner or repository files, while every test that loads the unsigned `LinuXperience.Core.dll` fails with `FileLoadException` (`0x800711C7`).
* `scripts/build.ps1` (`Resolve-LxTestOutcome` in `scripts/lib/signing.ps1`) detects `0x800711C7` / "Application Control policy has blocked" both when no result file was written **and** when recorded test failures are `0x800711C7` assembly-load blocks. It reports the run as **blocked** (`TESTS WERE NOT RUN`), never as a pass or a code failure, and stops. If some tests fail normally while others are blocked, both counts are reported.
* Run the tests where running them is authorised: the GitHub-hosted Windows or Linux runner used by CI (which do not enforce SAC), or another machine that you own and that is not enforcing application control. Moving the unsigned files, renaming them or repackaging them does not change what Windows sees, and nothing here attempts it.
* To run LinuXperience itself on an enforcing PC, use a release that is signed with a certificate from a trusted authority.

## Verifying publisher signatures
Before trusting a release binary or installer on Windows:
1. **PowerShell (`Get-AuthenticodeSignature`):** `Get-AuthenticodeSignature <path>` should report `Status : Valid`, a `SignerCertificate` issued to the expected publisher, and a `TimeStamperCertificate` (RFC 3161 timestamp). Unsigned local builds report `Status : NotSigned`.
2. **Repository verification script:** `scripts\verify-signatures.ps1 -Path <dir-or-exe> -Mode Release -ExpectedThumbprint <thumbprint>` checks every first-party `.exe` and `.dll` (including `unins000.exe`) for `Valid`, RSA >= 2048-bit, RFC 3161 timestamp, and the expected certificate thumbprint.
3. **Windows Explorer:** Right-click the `.exe` or `.dll` > **Properties** > **Digital Signatures** tab > **Details** to inspect the signer and timestamp.

## Finding out what was blocked
Windows Security > App & browser control shows whether SAC is off, in evaluation or on. Windows records blocked loads in the Code Integrity event log (Event Viewer > Applications and Services Logs > Microsoft > Windows > CodeIntegrity > Operational); it names the file that was refused, which tells you whether a signed program is being stopped by one unsigned library.

## Sources (read 2026-12-01; re-check them, Microsoft changes these pages)
* Smart App Control overview: <https://learn.microsoft.com/en-us/windows/apps/develop/smart-app-control/overview>
* Code signing for Smart App Control (RSA only; signing options): <https://learn.microsoft.com/en-us/windows/apps/develop/smart-app-control/code-signing-for-smart-app-control>
