#Requires -Version 5.1
<#
  Signs LinuXperience's own executables and libraries (LinuXperience*.exe / .dll, and unins*.exe) under the given files or folders.
  The certificate comes from the environment, never from a file in the repository and never from a command-line argument:
      LX_SIGN_PFX_BASE64            the .pfx file, base64 encoded (a CI secret)
      LX_SIGN_PASSWORD              its password (a CI secret)
      LX_SIGN_EXPECTED_THUMBPRINT   optional: refuse to sign with any other certificate
      LX_SIGN_TIMESTAMP_URL         optional: RFC 3161 timestamp server (default http://timestamp.digicert.com)
  Usage:  scripts\sign.ps1 -Path artifacts\publish
  Then:   scripts\verify-signatures.ps1 -Path artifacts\publish -Mode Release
  This script does not touch any Windows security setting. See documentation\SIGNING.md.
#>
param(
    [Parameter(Mandatory)][string[]]$Path,
    [string]$ExpectedThumbprint = $env:LX_SIGN_EXPECTED_THUMBPRINT
)
$ErrorActionPreference = 'Stop'
. (Join-Path (Join-Path $PSScriptRoot 'lib') 'signing.ps1')
if (-not (Test-LxWindows)) { throw 'Signing needs Windows (signtool.exe).' }

$imported = $null
try {
    $imported = Import-LxSigningCertificate -ExpectedThumbprint $ExpectedThumbprint
    Write-Host ("Signing with certificate {0} ({1}), valid until {2:yyyy-MM-dd}." -f $imported.Thumbprint, $imported.Subject, $imported.NotAfter)
    $files = @(Get-LxPeFiles -Path $Path -FirstPartyOnly | ForEach-Object { $_.FullName })
    if ($files.Count -eq 0) { throw 'No LinuXperience executable or library was found under the given path.' }
    Invoke-LxSign -Files $files -Thumbprint $imported.Thumbprint
    Write-Host ("Signed {0} file(s). Verify them with scripts\verify-signatures.ps1." -f $files.Count) -ForegroundColor Green
}
finally { Remove-LxSigningCertificate -Imported $imported }
