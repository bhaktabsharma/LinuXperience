#Requires -Version 5.1
<#
  Shared Authenticode helpers. Dot-source it:  . (Join-Path (Join-Path $PSScriptRoot 'lib') 'signing.ps1')
  Used by build.ps1, sign.ps1, verify-signatures.ps1, release-checks.ps1 and selftest.ps1.

  Rules for this file (checked by tests/LinuXperience.Tests/ReleaseEngineeringTests.cs):
    * It never changes a Windows security setting: not Smart App Control, Windows Defender, WDAC / Code Integrity, AppLocker,
      the PowerShell execution policy, nor the machine's trusted-certificate stores.
    * A signing secret is never written to disk and never placed on a command line. The certificate is imported from an
      environment variable straight into the CURRENT USER's certificate store, without the right to export the key, and is
      removed again afterwards.
    * Only Windows PowerShell 5.1 syntax is used (scripts\selftest.ps1 checks this).
  The functions that DECIDE something (Test-LxSignatureRecords, Resolve-LxTestOutcome, ...) take plain objects, so selftest.ps1 can
  test them on any platform. Only reading real signatures needs Windows.
#>

Set-StrictMode -Version 2.0

$script:LxCodeSigningEku = '1.3.6.1.5.5.7.3.3'

function Test-LxWindows {
    return ([Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT)
}

function ConvertTo-LxThumbprint {
    param([string]$Value)
    if ([string]::IsNullOrWhiteSpace($Value)) { return '' }
    return (($Value -replace '[\s:]', '').ToUpperInvariant())
}

# ---------------------------------------------------------------- which files

# LinuXperience's own files are the ones we sign: LinuXperience*.exe / LinuXperience*.dll (including the setup file) and the
# uninstaller that Inno Setup generates (unins000.exe). Everything else (the Microsoft .NET runtime in a self-contained build)
# is not ours to sign and is never re-signed.
function Get-LxFileOrigin {
    param([Parameter(Mandatory)][string]$Path)
    $name = ($Path -split '[\\/]')[-1]   # both separators, so the result does not depend on the platform running the script
    if ($name -like 'LinuXperience*.exe' -or $name -like 'LinuXperience*.dll') { return 'first-party' }
    if ($name -match '^unins\d+\.exe$') { return 'first-party' }
    return 'other'
}

function Get-LxPeFiles {
    param([Parameter(Mandatory)][string[]]$Path, [switch]$FirstPartyOnly)
    foreach ($p in $Path) {
        if (Test-Path -LiteralPath $p -PathType Leaf) {
            $items = @(Get-Item -LiteralPath $p)
        }
        elseif (Test-Path -LiteralPath $p -PathType Container) {
            $items = @(Get-ChildItem -LiteralPath $p -Recurse -File | Where-Object { $_.Extension -in '.exe', '.dll' })
        }
        else { throw "Path not found: $p" }
        foreach ($item in $items) {
            if ((-not $FirstPartyOnly) -or ((Get-LxFileOrigin -Path $item.FullName) -eq 'first-party')) { $item }
        }
    }
}

# ---------------------------------------------------------------- reading and judging signatures

function Get-LxSignatureRecord {
    param([Parameter(Mandatory)][string]$Path, [string]$Root = '')
    $sig = Get-AuthenticodeSignature -LiteralPath $Path
    $cert = $sig.SignerCertificate
    $display = $Path
    if ($Root -and $Path.StartsWith($Root, [StringComparison]::OrdinalIgnoreCase)) { $display = $Path.Substring($Root.Length).TrimStart('\', '/') }
    $thumb = ''; $subject = ''; $algorithm = ''
    if ($cert) { $thumb = $cert.Thumbprint; $subject = $cert.Subject; $algorithm = $cert.PublicKey.Oid.FriendlyName }
    return [pscustomobject]@{
        Path          = $display
        Origin        = Get-LxFileOrigin -Path $Path
        Status        = [string]$sig.Status
        StatusMessage = [string]$sig.StatusMessage
        Thumbprint    = $thumb
        Subject       = $subject
        KeyAlgorithm  = $algorithm
        HasTimestamp  = [bool]$sig.TimeStamperCertificate
    }
}

<#
  Judges signature records (plain objects with Path, Origin, Status, StatusMessage, Thumbprint, KeyAlgorithm, HasTimestamp).
    first-party file : must be 'Valid', timestamped, RSA (Smart App Control does not support ECC signatures) and, when a thumbprint is
                       expected, signed by exactly that certificate.
    other file       : 'NotSigned' is only a warning (it is not ours to sign); any other bad status (tampered, untrusted) is a problem.
  Overall: signed | unsigned | partial | invalid | none.   Passed is true only for 'signed' with no problems.
#>
function Test-LxSignatureRecords {
    [CmdletBinding()]
    param(
        [object[]]$Records = @(),
        [string]$ExpectedThumbprint = ''
    )
    $expected = ConvertTo-LxThumbprint $ExpectedThumbprint
    $problems = New-Object System.Collections.Generic.List[string]
    $warnings = New-Object System.Collections.Generic.List[string]
    $records = @($Records)
    $first = @($records | Where-Object { $_.Origin -eq 'first-party' })
    $other = @($records | Where-Object { $_.Origin -ne 'first-party' })
    $firstUnsigned = @($first | Where-Object { $_.Status -eq 'NotSigned' })
    $firstBad = @($first | Where-Object { $_.Status -ne 'Valid' -and $_.Status -ne 'NotSigned' })

    foreach ($r in $first) {
        if ($r.Status -eq 'NotSigned') { $problems.Add("$($r.Path): NOT SIGNED") }
        elseif ($r.Status -ne 'Valid') { $problems.Add("$($r.Path): signature is $($r.Status) ($($r.StatusMessage))") }
        else {
            if (-not $r.HasTimestamp) { $problems.Add("$($r.Path): signed without a timestamp, so it would stop validating when the certificate expires") }
            if ($r.KeyAlgorithm -ne 'RSA') { $problems.Add("$($r.Path): the signing key is '$($r.KeyAlgorithm)', not RSA (Smart App Control does not support ECC signatures)") }
            if ($expected -and ((ConvertTo-LxThumbprint $r.Thumbprint) -ne $expected)) { $problems.Add("$($r.Path): signed by certificate $($r.Thumbprint), expected $expected") }
        }
    }
    foreach ($r in $other) {
        if ($r.Status -eq 'NotSigned') { $warnings.Add("$($r.Path): not signed (not a LinuXperience file; it ships exactly as it was received)") }
        elseif ($r.Status -ne 'Valid') { $problems.Add("$($r.Path): signature is $($r.Status) ($($r.StatusMessage))") }
    }
    if ($first.Count -eq 0) { $problems.Add('No LinuXperience executable or library was found to check.') }

    if ($first.Count -eq 0) { $overall = 'none' }
    elseif ($firstBad.Count -gt 0) { $overall = 'invalid' }
    elseif ($firstUnsigned.Count -eq $first.Count) { $overall = 'unsigned' }
    elseif ($firstUnsigned.Count -gt 0) { $overall = 'partial' }
    elseif ($problems.Count -gt 0) { $overall = 'invalid' }
    else { $overall = 'signed' }

    return [pscustomobject]@{
        Overall         = $overall
        Passed          = ($overall -eq 'signed' -and $problems.Count -eq 0)
        Problems        = $problems.ToArray()
        Warnings        = $warnings.ToArray()
        FirstPartyCount = $first.Count
        FirstPartyValid = @($first | Where-Object { $_.Status -eq 'Valid' }).Count
        OtherCount      = $other.Count
        Records         = $records
    }
}

function Get-LxSignatureReport {
    param([Parameter(Mandatory)][string[]]$Path, [string]$ExpectedThumbprint = '', [switch]$FirstPartyOnly)
    if (-not (Test-LxWindows)) { throw 'Authenticode signatures can only be read on Windows.' }
    $root = ''
    if ($Path.Count -eq 1 -and (Test-Path -LiteralPath $Path[0] -PathType Container)) { $root = (Resolve-Path -LiteralPath $Path[0]).Path }
    $files = @(Get-LxPeFiles -Path $Path -FirstPartyOnly:$FirstPartyOnly)
    $records = @($files | ForEach-Object { Get-LxSignatureRecord -Path $_.FullName -Root $root })
    return Test-LxSignatureRecords -Records $records -ExpectedThumbprint $ExpectedThumbprint
}

function Write-LxSignatureReport {
    param([Parameter(Mandatory)]$Report, [string]$Title = 'Signatures')
    Write-Host "== $Title ==" -ForegroundColor Cyan
    foreach ($r in @($Report.Records | Where-Object { $_.Origin -eq 'first-party' })) {
        $colour = 'Green'; if ($r.Status -ne 'Valid') { $colour = 'Red' }
        Write-Host ("  {0,-12} {1}" -f $r.Status, $r.Path) -ForegroundColor $colour
    }
    Write-Host ("  {0} LinuXperience file(s): {1} valid. {2} other file(s) checked. Overall: {3}" -f $Report.FirstPartyCount, $Report.FirstPartyValid, $Report.OtherCount, $Report.Overall.ToUpperInvariant())
    foreach ($w in $Report.Warnings) { Write-Host "  note: $w" -ForegroundColor Yellow }
    foreach ($p in $Report.Problems) { Write-Host "  PROBLEM: $p" -ForegroundColor Red }
}

# ---------------------------------------------------------------- the signing certificate

function Test-LxSigningConfigured {
    return [bool]($env:LX_SIGN_PFX_BASE64 -and $env:LX_SIGN_PASSWORD)
}

function Assert-LxSigningCertificate {
    param([Parameter(Mandatory)]$Certificate, [string]$ExpectedThumbprint = '')
    $now = [DateTime]::UtcNow
    if (-not $Certificate.HasPrivateKey) { throw 'The signing certificate has no private key.' }
    if ($now -lt $Certificate.NotBefore.ToUniversalTime()) { throw 'The signing certificate is not valid yet.' }
    if ($now -gt $Certificate.NotAfter.ToUniversalTime()) { throw 'The signing certificate has expired.' }
    $ekuValues = @()
    foreach ($ext in $Certificate.Extensions) {
        if ($ext -is [System.Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension]) {
            foreach ($usage in $ext.EnhancedKeyUsages) { $ekuValues += $usage.Value }
        }
    }
    if ($ekuValues -notcontains $script:LxCodeSigningEku) { throw 'The certificate is not a code-signing certificate (missing the Code Signing extended key usage).' }
    $rsa = [System.Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPublicKey($Certificate)
    if ($null -eq $rsa) { throw 'The certificate key is not RSA. Smart App Control does not support ECC signatures, so such a certificate is refused.' }
    # The key size is read from the public modulus: PowerShell's adapter reports RSA.KeySize as a write-only property on some runtimes.
    $bits = $rsa.ExportParameters($false).Modulus.Length * 8
    if ($bits -lt 2048) { throw ("The RSA key is only {0} bits; at least 2048 is required." -f $bits) }
    $expected = ConvertTo-LxThumbprint $ExpectedThumbprint
    if ($expected -and (ConvertTo-LxThumbprint $Certificate.Thumbprint) -ne $expected) {
        throw ("The configured certificate ({0}) is not the expected one ({1}). Refusing to sign." -f $Certificate.Thumbprint, $expected)
    }
    $days = ($Certificate.NotAfter.ToUniversalTime() - $now).TotalDays
    if ($days -lt 30) { Write-Warning ("The signing certificate expires in {0} day(s)." -f [int]$days) }
}

# Imports the PFX from LX_SIGN_PFX_BASE64 / LX_SIGN_PASSWORD into Cert:\CurrentUser\My (key NOT exportable, never written to disk).
# Returns Thumbprint and AddedByUs; only a certificate that WE added is removed again by Remove-LxSigningCertificate.
function Import-LxSigningCertificate {
    param([string]$ExpectedThumbprint = '')
    if (-not (Test-LxSigningConfigured)) { throw 'No signing certificate is configured (secrets LX_SIGN_PFX_BASE64 and LX_SIGN_PASSWORD).' }
    $bytes = [Convert]::FromBase64String($env:LX_SIGN_PFX_BASE64)
    $secure = New-Object System.Security.SecureString
    foreach ($c in $env:LX_SIGN_PASSWORD.ToCharArray()) { $secure.AppendChar($c) }
    $secure.MakeReadOnly()
    $flags = [System.Security.Cryptography.X509Certificates.X509KeyStorageFlags]::PersistKeySet -bor [System.Security.Cryptography.X509Certificates.X509KeyStorageFlags]::UserKeySet
    $cert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2 -ArgumentList $bytes, $secure, $flags
    Assert-LxSigningCertificate -Certificate $cert -ExpectedThumbprint $ExpectedThumbprint

    $store = New-Object System.Security.Cryptography.X509Certificates.X509Store -ArgumentList 'My', 'CurrentUser'
    $store.Open('ReadWrite')
    try {
        $already = @($store.Certificates.Find('FindByThumbprint', $cert.Thumbprint, $false)).Count -gt 0
        if (-not $already) { $store.Add($cert) }
    }
    finally { $store.Close() }
    return [pscustomobject]@{ Thumbprint = $cert.Thumbprint; Subject = $cert.Subject; NotAfter = $cert.NotAfter; AddedByUs = (-not $already) }
}

function Remove-LxSigningCertificate {
    param($Imported)
    if ($null -eq $Imported -or -not $Imported.AddedByUs) { return }
    $store = New-Object System.Security.Cryptography.X509Certificates.X509Store -ArgumentList 'My', 'CurrentUser'
    $store.Open('ReadWrite')
    try {
        foreach ($c in @($store.Certificates.Find('FindByThumbprint', $Imported.Thumbprint, $false))) {
            try {
                $key = [System.Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPrivateKey($c)
                if ($key -is [System.Security.Cryptography.RSACng]) { $key.Key.Delete() }
                elseif ($key -is [System.Security.Cryptography.RSACryptoServiceProvider]) { $key.PersistKeyInCsp = $false; $key.Clear() }
            }
            catch { Write-Warning ("Could not delete the private key of the temporary signing certificate: " + $_.Exception.Message) }
            $store.Remove($c)
        }
    }
    finally { $store.Close() }
}

function Find-LxSignTool {
    $cmd = Get-Command signtool.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    $roots = @("${env:ProgramFiles(x86)}\Windows Kits\10\bin", "$env:ProgramFiles\Windows Kits\10\bin")
    foreach ($root in $roots) {
        if (-not (Test-Path -LiteralPath $root)) { continue }
        $found = Get-ChildItem -LiteralPath $root -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match '\\x64\\' } | Sort-Object FullName -Descending | Select-Object -First 1
        if ($found) { return $found.FullName }
    }
    throw 'signtool.exe (part of the Windows SDK) was not found.'
}

function Get-LxTimestampUrl {
    $url = $env:LX_SIGN_TIMESTAMP_URL
    if ([string]::IsNullOrWhiteSpace($url)) { $url = 'http://timestamp.digicert.com' }
    if ($url -notmatch '^https?://[A-Za-z0-9.\-]+(:\d+)?(/[\w./\-]*)?$') { throw "LX_SIGN_TIMESTAMP_URL is not a plain http(s) address: $url" }
    return $url
}

# Signs with the certificate (by thumbprint, from the current user's store) and an RFC 3161 timestamp. The password is never needed here.
function Invoke-LxSign {
    param([Parameter(Mandatory)][string[]]$Files, [Parameter(Mandatory)][string]$Thumbprint, [string]$TimestampUrl = '', [string]$SignTool = '')
    $list = @($Files)
    if ($list.Count -eq 0) { return }
    if (-not $SignTool) { $SignTool = Find-LxSignTool }
    if (-not $TimestampUrl) { $TimestampUrl = Get-LxTimestampUrl }
    for ($i = 0; $i -lt $list.Count; $i += 20) {
        $last = [Math]::Min($i + 19, $list.Count - 1)
        $batch = @($list[$i..$last])
        $attempt = 0
        while ($true) {
            $attempt++
            & $SignTool sign /fd SHA256 /sha1 $Thumbprint /s My /tr $TimestampUrl /td SHA256 @batch | Out-Host   # Out-Host keeps signtool's text out of the function's return value
            if ($LASTEXITCODE -eq 0) { break }
            if ($attempt -ge 3) { throw "signtool failed (exit code $LASTEXITCODE) after $attempt attempts." }
            Write-Warning "signtool failed (exit code $LASTEXITCODE); the timestamp server may be busy. Retrying."
            Start-Sleep -Seconds (5 * $attempt)
        }
    }
}

# ---------------------------------------------------------------- tests: what did the test run actually do?

# Windows Application Control (Smart App Control / WDAC) refuses unsigned binaries with HRESULT 0x800711C7 and the message
# "An Application Control policy has blocked this file." Only those two exact signals count. The bare words "Smart App Control" must NOT
# match: they appear in the names of real tests, so a finished run would be misreported as blocked.
function Test-LxApplicationControlBlock {
    param([string]$Text)
    if ([string]::IsNullOrEmpty($Text)) { return $false }
    return ($Text -match '0x800711C7' -or $Text -match 'Application Control policy has blocked')
}

<#
  Decides what a test run proves. 'passed' only when the runner exited 0, wrote a summary, found at least one test and reports no failure.
  Anything else is never a pass:  failed | blocked (Windows Application Control stopped the executable) | no-result | invalid-result.
#>
function Resolve-LxTestOutcome {
    param([int]$ExitCode, [string]$OutputText = '', [string]$SummaryPath = '')
    $summary = $null
    if ($SummaryPath -and (Test-Path -LiteralPath $SummaryPath)) {
        try { $summary = Get-Content -LiteralPath $SummaryPath -Raw | ConvertFrom-Json } catch { $summary = $null }
    }
    $counts = [pscustomobject]@{ Status = ''; Discovered = 0; Passed = 0; Failed = 0; Skipped = 0; Message = '' }
    if ($null -ne $summary) {
        $counts.Discovered = [int]$summary.discovered; $counts.Passed = [int]$summary.passed
        $counts.Failed = [int]$summary.failed; $counts.Skipped = [int]$summary.skipped
        if ($counts.Failed -gt 0) {
            $failures = @()
            if ($null -ne $summary.PSObject.Properties['failures'] -and $null -ne $summary.failures) {
                $failures = @($summary.failures)
            }
            $blockedCount = @($failures | Where-Object { Test-LxApplicationControlBlock -Text ([string]$_) }).Count
            if ($blockedCount -gt 0 -and $blockedCount -eq $counts.Failed) {
                $counts.Status = 'blocked'
                if ($counts.Passed -eq 0 -and $counts.Skipped -eq 0) {
                    $counts.Message = "TESTS WERE NOT RUN: $blockedCount test(s) were blocked by Windows Application Control (0x800711C7) when loading unsigned assemblies. This is neither a pass nor a code failure. Run the tests on a machine or CI runner that is authorised to run them (see documentation/SMART_APP_CONTROL.md)."
                }
                else {
                    $counts.Message = "TEST RUN INCOMPLETE / BLOCKED: $($counts.Passed) passed, $($counts.Skipped) skipped, and $blockedCount test(s) were blocked by Windows Application Control (0x800711C7) when loading unsigned assemblies. This is neither a full pass nor a code failure. Run the tests on a machine or CI runner that is authorised to run them (see documentation/SMART_APP_CONTROL.md)."
                }
            }
            elseif ($blockedCount -gt 0) {
                $realFailed = $counts.Failed - $blockedCount
                $counts.Status = 'failed'
                $counts.Message = "TEST RUN FAILED / INCOMPLETE: $realFailed test(s) failed and $blockedCount test(s) were blocked by Windows Application Control (0x800711C7) ($($counts.Passed) passed, $($counts.Skipped) skipped)."
            }
            else {
                $counts.Status = 'failed'
                $counts.Message = "$($counts.Failed) test(s) failed."
            }
        }
        elseif ($ExitCode -eq 0 -and $summary.status -eq 'passed' -and $counts.Discovered -gt 0) {
            $counts.Status = 'passed'
            $counts.Message = 'All discovered tests passed.'
        }
        else {
            $counts.Status = 'invalid-result'
            $counts.Message = "The test runner exited with code $ExitCode and reported status '$($summary.status)' with $($counts.Discovered) test(s) discovered. That is not a pass."
        }
        return $counts
    }
    # A runner that printed test lines was not blocked: it started and ran. Only a run that never produced output can be a block.
    $runnerStarted = $OutputText -match '(?m)^(PASS|FAIL|SKIP)  '
    if (-not $runnerStarted -and (Test-LxApplicationControlBlock -Text $OutputText)) {
        $counts.Status = 'blocked'
        $counts.Message = 'TESTS WERE NOT RUN: Windows Application Control (Smart App Control or a WDAC policy) blocked the unsigned test executable (0x800711C7). This is neither a pass nor a code failure. Run the tests on a machine or CI runner that is authorised to run them (see documentation/SMART_APP_CONTROL.md).'
        return $counts
    }
    $counts.Status = 'no-result'
    if ($runnerStarted) {
        $counts.Message = "TESTS RAN BUT THEIR RESULT WAS NOT RECORDED: the runner printed test results and then exited with code $ExitCode without a valid result file (exit code 3 means a result file could not be written). That is not a pass, and it is not an application-control block."
    }
    else {
        $counts.Message = "TESTS DID NOT RUN TO COMPLETION: the runner exited with code $ExitCode and wrote no result file. That is not a pass."
    }
    return $counts
}

# ---------------------------------------------------------------- build labels

<#
  Cross-checks the files a test run left behind and returns the problems it found (an empty result means the run passed and the files agree).
  Call it as @(Get-LxTestResultProblems ...): PowerShell turns an empty list into $null. CI runs it after the test step, so a run whose exit
  code was lost or whose files disagree still cannot be reported as passed.
    - summary.json: status 'passed', at least one test discovered and passed, none failed, counts add up, skips within -MaxSkipped (-1 = no limit)
    - junit.xml: well-formed, one testcase per discovered test, failure and skip counts equal the summary, no duplicate testcase
    - list.txt (optional, the output of --list): its "N tests discovered" equals the summary's discovered count
#>
function Get-LxTestResultProblems {
    param([string]$SummaryPath, [string]$JUnitPath, [string]$ListPath = '', [int]$MaxSkipped = -1)
    $problems = New-Object System.Collections.Generic.List[string]
    $summary = $null
    if (-not (Test-Path -LiteralPath $SummaryPath)) { $problems.Add("The summary file '$SummaryPath' does not exist.") }
    else {
        try { $summary = Get-Content -LiteralPath $SummaryPath -Raw | ConvertFrom-Json }
        catch { $problems.Add("The summary file '$SummaryPath' is not valid JSON.") }
    }
    $junit = $null
    if (-not (Test-Path -LiteralPath $JUnitPath)) { $problems.Add("The JUnit file '$JUnitPath' does not exist.") }
    else {
        try {
            $junit = New-Object System.Xml.XmlDocument
            $junit.XmlResolver = $null
            $junit.Load((Resolve-Path -LiteralPath $JUnitPath).ProviderPath)
        }
        catch { $junit = $null; $problems.Add("The JUnit file '$JUnitPath' is not well-formed XML.") }
    }

    $discovered = 0; $passed = 0; $failed = 0; $skipped = 0
    if ($null -ne $summary) {
        $missingFields = @('discovered', 'passed', 'failed', 'skipped', 'status' | Where-Object { $null -eq $summary.PSObject.Properties[$_] })
        if ($missingFields.Count -gt 0) {
            $problems.Add("The summary file lacks the field(s): $($missingFields -join ', ').")
            $summary = $null
        }
    }
    if ($null -ne $summary) {
        $discovered = [int]$summary.discovered; $passed = [int]$summary.passed; $failed = [int]$summary.failed; $skipped = [int]$summary.skipped
        if ($summary.status -ne 'passed') { $problems.Add("The runner's status is '$($summary.status)', not 'passed'.") }
        if ($discovered -le 0) { $problems.Add('No test was discovered.') }
        if ($passed -le 0) { $problems.Add('No test passed.') }
        if ($failed -ne 0) { $problems.Add("$failed test(s) failed.") }
        if (($passed + $failed + $skipped) -ne $discovered) { $problems.Add("The counts do not add up: $passed passed + $failed failed + $skipped skipped is not $discovered discovered.") }
        if ($MaxSkipped -ge 0 -and $skipped -gt $MaxSkipped) { $problems.Add("$skipped test(s) were skipped but at most $MaxSkipped may be.") }
    }
    if ($null -ne $summary -and $null -ne $junit) {
        $root = $junit.DocumentElement
        # LocalName, not Name: PowerShell's XML adapter would return the root's name="..." attribute for .Name.
        if ($root.LocalName -ne 'testsuites') { $problems.Add("The JUnit root element is '$($root.LocalName)', not 'testsuites'.") }
        $cases = @($junit.SelectNodes('//testcase'))
        if ($cases.Count -ne $discovered) { $problems.Add("The JUnit file has $($cases.Count) testcase(s) but the summary discovered $discovered.") }
        if ([int]$root.GetAttribute('tests') -ne $discovered) { $problems.Add("The JUnit 'tests' total is '$($root.GetAttribute('tests'))', not $discovered.") }
        $junitFailed = @($junit.SelectNodes('//testcase[failure or error]')).Count
        if ($junitFailed -ne $failed) { $problems.Add("The JUnit file records $junitFailed failed testcase(s) but the summary says $failed.") }
        $junitSkipped = @($junit.SelectNodes('//testcase[skipped]')).Count
        if ($junitSkipped -ne $skipped) { $problems.Add("The JUnit file records $junitSkipped skipped testcase(s) but the summary says $skipped.") }
        $duplicates = @($cases | Group-Object -Property { $_.GetAttribute('classname') + '|' + $_.GetAttribute('name') } | Where-Object { $_.Count -gt 1 })
        if ($duplicates.Count -gt 0) { $problems.Add("The JUnit file has $($duplicates.Count) testcase name(s) that appear more than once.") }
    }
    if ($ListPath) {
        if (-not (Test-Path -LiteralPath $ListPath)) { $problems.Add("The --list output '$ListPath' does not exist.") }
        elseif ($null -ne $summary) {
            $m = [regex]::Match((Get-Content -LiteralPath $ListPath -Raw), '(?m)^(\d+) tests discovered')
            if (-not $m.Success) { $problems.Add("The --list output has no '<n> tests discovered' line.") }
            elseif ([int]$m.Groups[1].Value -ne $discovered) { $problems.Add("--list discovered $($m.Groups[1].Value) test(s) but the run discovered ${discovered}; discovery is inconsistent.") }
        }
    }
    return @($problems)
}

function Write-LxBuildInfo {
    param(
        [Parameter(Mandatory)][string]$Directory,
        [Parameter(Mandatory)][string]$Version,
        [Parameter(Mandatory)][string]$Channel,
        [Parameter(Mandatory)][ValidateSet('signed', 'unsigned')][string]$Signing,
        [string]$Detail = '',
        [string]$Commit = ''
    )
    $lines = @("LinuXperience $Version", "Build channel: $Channel")
    if ($Signing -eq 'signed') {
        $lines += 'Signing: SIGNED. The signatures of LinuXperience''s own executables and libraries were verified when this build was made.'
        if ($Detail) { $lines += "         $Detail" }
        $lines += 'A valid signature is necessary for Windows Smart App Control, but it is not a guarantee that Smart App Control or any other'
        $lines += 'Windows policy will allow this software to run. See docs\SMART_APP_CONTROL.md.'
    }
    else {
        $lines += 'Signing: UNSIGNED DEVELOPMENT BUILD. Not signed, not trusted by Windows Smart App Control, and Windows may block it.'
        $lines += 'Do not distribute it as a release. Releases are made by the signed release workflow only.'
    }
    if ($Commit) { $lines += "Source commit: $Commit" }
    $lines += ("Built (UTC): " + [DateTime]::UtcNow.ToString('yyyy-MM-dd HH:mm:ss'))
    New-Item -ItemType Directory -Path $Directory -Force | Out-Null
    [IO.File]::WriteAllText((Join-Path $Directory 'BUILD-INFO.txt'), (($lines -join "`r`n") + "`r`n"), (New-Object System.Text.UTF8Encoding($false)))
}
