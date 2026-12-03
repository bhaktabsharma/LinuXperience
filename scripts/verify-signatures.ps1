#Requires -Version 5.1
<#
  Reads the Authenticode signature of every .exe and .dll under the given files or folders (and of an installer given as a file).
    -Mode Report   (default) prints what is signed and what is not; never fails. Use it to label a development build honestly.
    -Mode Release  fails (exit code 1) unless every LinuXperience file is validly signed, timestamped, RSA-signed and, when
                   -ExpectedThumbprint is given, signed by exactly that certificate.
  Files that are not LinuXperience's own (the Microsoft runtime in a self-contained build) are checked for tampering; an absent
  signature on them is only a warning, because they are not ours to sign.
  Windows only. This script reads signatures; it changes nothing.
  Usage:  scripts\verify-signatures.ps1 -Path artifacts\publish -Mode Release -ExpectedThumbprint <thumbprint> -OutJson artifacts\signature-report.json
#>
param(
    [Parameter(Mandatory)][string[]]$Path,
    [ValidateSet('Report', 'Release')][string]$Mode = 'Report',
    [string]$ExpectedThumbprint = $env:LX_SIGN_EXPECTED_THUMBPRINT,
    [string]$OutJson = ''
)
$ErrorActionPreference = 'Stop'
. (Join-Path (Join-Path $PSScriptRoot 'lib') 'signing.ps1')

$report = Get-LxSignatureReport -Path $Path -ExpectedThumbprint $ExpectedThumbprint
Write-LxSignatureReport -Report $report -Title ("Signatures ({0} mode)" -f $Mode)
if ($OutJson) {
    $dir = Split-Path -Parent ([IO.Path]::GetFullPath($OutJson))
    if ($dir) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
    ($report | ConvertTo-Json -Depth 5) | Set-Content -LiteralPath $OutJson -Encoding UTF8
}
if ($Mode -eq 'Release' -and -not $report.Passed) {
    Write-Host 'Release verification FAILED: this is not a verified signed release.' -ForegroundColor Red
    exit 1
}
exit 0
