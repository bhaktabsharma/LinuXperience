# Signing and release builds

> **Status: written and checked without a Windows machine, Inno Setup, GitHub Actions or a code-signing certificate.** The decision logic (what counts as "signed", what counts as "the tests ran") is tested on Linux. **Real signing, the installer's signing hook and both release workflows have never been run.** Watch the first run and use the [release checklist](RELEASE_CHECKLIST.md).

Signing is **optional**. The project builds, tests and releases without it, and then says so everywhere.

## The two kinds of build
| | Development build (default) | Release build (`-Release`) |
|---|---|---|
| Made by | `scripts\build.ps1`, CI (`ci.yml`), `release.yml` | `scripts\build.ps1 -Release` in `release-signed.yml` |
| Signing | none, or whatever verifies | **required**: certificate, every signature verified, or the build **fails** |
| Tests | run (or recorded "not run" with `-SkipTests`) | run; `-SkipTests` is refused |
| File names | `…-Portable-UNSIGNED.zip`, `…-Setup-UNSIGNED.exe` | `…-Portable.zip`, `…-Setup.exe` |
| Inside | `BUILD-INFO.txt`: "UNSIGNED DEVELOPMENT BUILD …" | `BUILD-INFO.txt`: "SIGNED … not a guarantee …" |
| Status files | `BUILD_STATUS.json`: `"signed": false` | `"signed": true`, `"channel": "release"` |
| GitHub release | draft **pre-release** titled "(UNSIGNED build)" | draft release |
| App log line | `LinuXperience 0.8.0 (development build, not a signed release)` | `LinuXperience 0.8.0 (release build)` |

The *channel* (`development`/`release`) is stamped into every assembly by the build (`LxBuildChannel`, see `BuildInfo`). It says how a build was **made**. It is not proof that a copy is signed: signatures are checked with `scripts\verify-signatures.ps1` or by Windows itself. A missing or unknown channel counts as development.

## What is signed
| File | Signed? |
|---|---|
| `LinuXperience.exe`, `LinuXperience.BatteryBench.exe` | yes |
| `LinuXperience.dll`, `LinuXperience.Core.dll`, `LinuXperience.Platform.Windows.dll`, `LinuXperience.BatteryBench.dll` | **yes** (a signed program that loads an unsigned library is still blocked by application control) |
| Setup files (`…-Setup[-SelfContained].exe`) and the uninstaller `unins000.exe` that Inno Setup generates | yes (Inno signs both through one sign tool) |
| Microsoft runtime files in the self-contained build | **not re-signed**; they ship with Microsoft's own signature, and verification only rejects tampered ones |
| Themes, cursors, icons, documentation | data files: not executable, not signed |
| The test executable and DLL | not shipped, not signed |

## Certificate requirements
* A **code-signing** certificate (Extended Key Usage `1.3.6.1.5.5.7.3.3`) with its private key, **RSA, 2048 bits or more**. Smart App Control does not support ECC signatures, so `Import-LxSigningCertificate` refuses ECC keys.
* For Smart App Control to count the signature, the certificate must come from a CA in the **Microsoft Trusted Root Program**. A self-signed or private-CA certificate is useful for experiments but the release verification (`Valid` status) rejects it, deliberately: this project will not label such a build "signed".
* **Getting one.** Public CAs generally issue code-signing keys on hardware or in a managed HSM, so a downloadable `.pfx` is often not available for a newly issued certificate; check with your CA. Microsoft's managed service **Artifact Signing** (formerly Trusted Signing, formerly Azure Code Signing; keys in HSMs, GitHub Actions integration) is one route to a trusted signature without a token. **It is not implemented here.** To add it, replace `Import-LxSigningCertificate` / `Invoke-LxSign` in `scripts/lib/signing.ps1` and keep `Test-LxSignatureRecords` (verification) unchanged. Read Microsoft's current documentation first; names and flows have changed before.
* What **is** implemented is the PFX path: a certificate you can export as a `.pfx`, supplied through CI secrets.

## One-time CI setup (PFX path)
1. Create the GitHub **environment** `release-signing`. Require reviewers, and restrict it to release tags (deployment protection rules). Environment secrets are released only to jobs that reference it, after approval.
2. In that environment, add secrets:
   * `LX_SIGN_PFX_BASE64`: the `.pfx`, base64. On a trusted machine: `[Convert]::ToBase64String([IO.File]::ReadAllBytes('<your-cert>.pfx')) | Set-Clipboard`, paste into the secret, then delete every local copy of the file and clear the clipboard.
   * `LX_SIGN_PASSWORD`: the file's password.
3. Add repository **variables** (public values): `LX_SIGN_EXPECTED_THUMBPRINT` (the certificate's thumbprint; it pins *which* certificate may sign a release), `LX_SIGNING_ENABLED` = `true`, optionally `LX_SIGN_TIMESTAMP_URL` (default `http://timestamp.digicert.com`, an RFC 3161 server).
4. Tag `vX.Y.Z` (it must equal `Version` in `Directory.Build.props`). With `LX_SIGNING_ENABLED=true`, `release-signed.yml` runs instead of `release.yml`; you can also start it by hand from the tag. Approve the environment when asked. The result is a **draft** release for you to inspect before publishing.

Never commit a key, a `.pfx` or a password. `.gitignore` blocks the common containers and a test fails if one, or a literal secret, appears in the repository.

## How the secret is handled
* The PFX is decoded in memory and imported **straight into the runner user's certificate store**, key **not exportable**; it is never written to a file. Signing selects it **by thumbprint**, so the password is never on any command line (neither `signtool` nor `iscc`).
* The imported certificate and key are removed again when the build ends, and by a separate `always()` step. A certificate that was already in the store is left alone.
* Before signing, the certificate is checked: has a private key, valid now, code-signing usage, RSA ≥ 2048, and equals `LX_SIGN_EXPECTED_THUMBPRINT` if set (the workflow requires it).
* Only `release-signed.yml` references secrets, only inside the approved environment, only for the one build step. Pull requests cannot reach them. Tests enforce all of this.
* A malicious change to the repository could still try to read secrets in an approved run. The environment's required reviewers and tag restriction are the defence; review what you approve.

## Verifying
```powershell
scripts\verify-signatures.ps1 -Path artifacts\publish -Mode Report                                  # what is signed; never fails
scripts\verify-signatures.ps1 -Path artifacts\publish -Mode Release -ExpectedThumbprint <thumbprint> # fails unless every LinuXperience file is valid, timestamped, RSA and ours
scripts\verify-signatures.ps1 -Path artifacts\installer\LinuXperience-v0.8.0-Setup-SelfContained.exe -Mode Release
```
`Get-AuthenticodeSignature <file>` and the file's *Properties > Digital Signatures* tab show the same. `release-signed.yml` verifies the published files **independently** of the build script (the portable zip is expanded and checked as a user would receive it), and `scripts\release-checks.ps1 -ExpectSigned` checks the installed files and the generated uninstaller after a real install.

## Signing by hand
```powershell
$env:LX_SIGN_PFX_BASE64 = '<base64>'; $env:LX_SIGN_PASSWORD = '<password>'; $env:LX_SIGN_EXPECTED_THUMBPRINT = '<thumbprint>'
scripts\sign.ps1 -Path artifacts\publish
```
Use a throw-away shell; do not paste secrets into shared history.

## Rotation and compromise
Renewal: import the new certificate's secrets, update `LX_SIGN_EXPECTED_THUMBPRINT`, release. If a key may have leaked: revoke the certificate with the CA, replace the secrets, publish a new release, and say so in the release notes. Old signed files stay valid until revoked; timestamps keep earlier releases verifiable.

## Known gaps
* Nothing here has run on Windows, GitHub Actions or with a real certificate.
* The Inno Setup sign hook uses the documented `$f` (quoted file name) and `$q` (quote) placeholders, checked against Inno Setup's compiler source, but never compiled.
* Inno Setup itself is installed unpinned from Chocolatey (see `SECURITY_AUDIT_V080.md`).
* No cloud signing service is implemented (above).
