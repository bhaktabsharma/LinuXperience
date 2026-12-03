#Requires -Version 5.1
<#
  Release checks for the INSTALLER: integrity, signature state, install, startup, recovery command, upgrade, uninstall (keep and purge) and
  file preservation. Windows only.

  THIS SCRIPT INSTALLS, STARTS AND UNINSTALLS LinuXperience AND WRITES TEST FILES INTO THE CURRENT USER'S PROFILE. Run it only on a disposable
  machine (a CI runner or a throw-away VM). It refuses to run elsewhere unless you pass -AcknowledgeDisposableMachine.
  It changes no Windows security setting and does not try to get around Smart App Control, WDAC, AppLocker or Defender: on a machine where
  application control blocks the files, the checks FAIL and say so.

  What each result means (see documentation/RELEASE_CHECKLIST.md for what stays manual):
    PASS     the check ran and its condition held
    FAIL     the check ran and its condition did not hold, or it could not run
    SKIPPED  the check was NOT run (the reason is printed); a skip is never counted as a pass
  Exit code 0 only when nothing failed. Results: <ReportDir>\release-checks.json and .md (also appended to $GITHUB_STEP_SUMMARY).

  Parameters
    -Installer          the setup file to test; use the -SelfContained one on a CI runner (the framework-dependent one needs the .NET Desktop
                        Runtime to be registered the way Microsoft's own installers register it)
    -PreviousInstaller  an installer of the previous release; enables the real upgrade check (otherwise it is reported as SKIPPED)
    -ExpectSigned       the build must be validly signed (setup file, installed files, uninstaller); without it the build must be labelled UNSIGNED
    -ExpectedThumbprint pins the certificate that must have signed the first-party files
#>
param(
    [Parameter(Mandatory)][string]$Installer,
    [string]$PreviousInstaller = '',
    [string]$SumsFile = '',
    [switch]$ExpectSigned,
    [string]$ExpectedThumbprint = $env:LX_SIGN_EXPECTED_THUMBPRINT,
    [string]$ExpectedVersion = '',
    [string]$WorkDir = '',
    [string]$ReportDir = 'artifacts/release-checks',
    [switch]$AcknowledgeDisposableMachine
)

$ErrorActionPreference = 'Stop'
. (Join-Path (Join-Path $PSScriptRoot 'lib') 'signing.ps1')

if (-not (Test-LxWindows)) { throw 'The release checks need Windows.' }
if ($env:GITHUB_ACTIONS -ne 'true' -and -not $AcknowledgeDisposableMachine) {
    throw 'These checks install, start and uninstall LinuXperience and write files into your user profile. Run them on a disposable machine or CI runner, and pass -AcknowledgeDisposableMachine to confirm that this is one.'
}
Set-Location (Join-Path $PSScriptRoot '..')
if (-not $ExpectedVersion) { $ExpectedVersion = ([xml](Get-Content Directory.Build.props)).Project.PropertyGroup.Version | Select-Object -First 1 }
$Installer = (Resolve-Path -LiteralPath $Installer).Path
if ($PreviousInstaller) { $PreviousInstaller = (Resolve-Path -LiteralPath $PreviousInstaller).Path }
if (-not $WorkDir) {
    $tempRoot = $env:RUNNER_TEMP
    if (-not $tempRoot) { $tempRoot = $env:TEMP }
    $WorkDir = Join-Path $tempRoot ('lx-release-check-' + [Guid]::NewGuid().ToString('N'))
}
New-Item -ItemType Directory -Path $WorkDir -Force | Out-Null
New-Item -ItemType Directory -Path $ReportDir -Force | Out-Null
$InstallDir = Join-Path $WorkDir 'app'
$exe = Join-Path $InstallDir 'LinuXperience.exe'
$unins = Join-Path $InstallDir 'unins000.exe'
$dataDir = Join-Path $env:LOCALAPPDATA 'LinuXperience'
$logFile = Join-Path $dataDir 'linuxperience.log'
$sentinel = Join-Path $dataDir 'release-check-sentinel.txt'
$fragmentDir = Join-Path $env:LOCALAPPDATA 'Microsoft\Windows Terminal\Fragments\LinuXperience'
$fragmentFile = Join-Path $fragmentDir 'linuxperience.json'
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{4203B67F-55D7-461B-BD7F-0795BEA6A756}_is1'
$userFragmentText = '{ "note": "a file that belongs to the user and must survive install, upgrade and uninstall" }'

if (Test-Path -LiteralPath $dataDir) { throw "$dataDir already exists. These checks need a clean profile (they would otherwise delete or change real LinuXperience data). Use a disposable machine." }
if (Test-Path -LiteralPath $fragmentFile) { throw "$fragmentFile already exists. These checks need a clean profile." }

# ---------------------------------------------------------------- result bookkeeping
$script:Results = New-Object System.Collections.Generic.List[object]
function Add-Result {
    param([string]$Name, [string]$Outcome, [string]$Detail)
    $script:Results.Add([pscustomobject]@{ Name = $Name; Outcome = $Outcome; Detail = $Detail })
    $colour = 'Green'
    if ($Outcome -eq 'FAIL') { $colour = 'Red' } elseif ($Outcome -eq 'SKIPPED') { $colour = 'Yellow' }
    Write-Host ("{0,-8} {1}" -f $Outcome, $Name) -ForegroundColor $colour
    if ($Detail) { Write-Host "         $Detail" }
}
function Check {
    param([string]$Name, [scriptblock]$Body)
    try {
        $detail = @(& $Body) | Select-Object -Last 1
        Add-Result -Name $Name -Outcome 'PASS' -Detail ([string]$detail)
    }
    catch { Add-Result -Name $Name -Outcome 'FAIL' -Detail $_.Exception.Message }
}
function Skip-Check {
    param([string]$Name, [string]$Reason)
    Add-Result -Name $Name -Outcome 'SKIPPED' -Detail $Reason
}

# ---------------------------------------------------------------- helpers
function Get-RegistrySnapshot {
    # The per-user values LinuXperience can change (appearance) plus its startup entry. Volatile Windows image caches are left out.
    $lines = New-Object System.Collections.Generic.List[string]
    $keys = @('Control Panel\Desktop', 'Control Panel\Cursors', 'Software\Microsoft\Windows\CurrentVersion\Themes\Personalize', 'Software\Microsoft\Windows\DWM')
    foreach ($sub in $keys) {
        $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($sub)
        if ($null -eq $key) { $lines.Add("$sub|<key missing>"); continue }
        try {
            foreach ($name in $key.GetValueNames()) {
                if ($name -like 'TranscodedImageCache*') { continue }
                $kind = $key.GetValueKind($name)
                $value = $key.GetValue($name, $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
                if ($value -is [byte[]]) { $value = [BitConverter]::ToString($value) }
                elseif ($value -is [array]) { $value = (@($value) | ForEach-Object { "$_" }) -join ',' }
                $lines.Add("$sub|$name|$kind|$value")
            }
        }
        finally { $key.Close() }
    }
    $run = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Software\Microsoft\Windows\CurrentVersion\Run')
    $runValue = '<absent>'
    if ($null -ne $run) { try { $v = $run.GetValue('LinuXperience'); if ($null -ne $v) { $runValue = "$v" } } finally { $run.Close() } }
    $lines.Add("Run|LinuXperience|$runValue")
    return @($lines | Sort-Object)
}

function Assert-SameSnapshot {
    param([string[]]$Before, [string]$When)
    $after = Get-RegistrySnapshot
    $diff = @(Compare-Object -ReferenceObject $Before -DifferenceObject $after)
    if ($diff.Count -gt 0) {
        $shown = ($diff | Select-Object -First 6 | ForEach-Object { "$($_.SideIndicator) $($_.InputObject)" }) -join ' || '
        throw "A per-user Windows setting differs $When ($($diff.Count) difference(s)): $shown"
    }
}

function Invoke-Setup {
    param([Parameter(Mandatory)][string]$Setup)
    $log = Join-Path $WorkDir ('setup-' + [Guid]::NewGuid().ToString('N') + '.log')
    $setupArgs = @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/SP-', '/TYPE=full', ('/DIR="{0}"' -f $InstallDir), ('/LOG="{0}"' -f $log))
    $p = Start-Process -FilePath $Setup -ArgumentList $setupArgs -Wait -PassThru
    if ($p.ExitCode -ne 0) { throw "Setup exited with code $($p.ExitCode). Log: $log" }
    if (-not (Test-Path -LiteralPath $exe)) { throw 'Setup finished but LinuXperience.exe is not in the install folder.' }
}

function Invoke-Uninstall {
    param([switch]$Purge)
    if (-not (Test-Path -LiteralPath $unins)) { throw 'unins000.exe is not in the install folder.' }
    $uninstallArgs = @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART')
    if ($Purge) { $uninstallArgs += '/PURGEDATA' }
    $p = Start-Process -FilePath $unins -ArgumentList $uninstallArgs -Wait -PassThru
    if ($p.ExitCode -ne 0) { throw "The uninstaller exited with code $($p.ExitCode)." }
    # The uninstaller hands over to a temporary copy of itself; wait until the program files are really gone.
    $deadline = (Get-Date).AddSeconds(90)
    while ((Test-Path -LiteralPath $exe) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 500 }
    if (Test-Path -LiteralPath $exe) { throw 'LinuXperience.exe is still in the install folder 90 seconds after uninstalling.' }
}

function Get-UninstallEntries {
    $root = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall'
    if (-not (Test-Path -LiteralPath $root)) { return @() }
    return @(Get-ChildItem -LiteralPath $root | Where-Object { $_.GetValue('DisplayName') -like 'LinuXperience*' })
}

function Get-Sha256 { param([string]$Path) return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }

function Invoke-App {
    param([string[]]$Arguments)
    $p = Start-Process -FilePath $exe -ArgumentList $Arguments -Wait -PassThru -WindowStyle Hidden
    return $p.ExitCode
}

# ---------------------------------------------------------------- the checks
$baseline = $null
try {
    Check 'Installer integrity: the file exists and is not suspiciously small' {
        $len = (Get-Item -LiteralPath $Installer).Length
        if ($len -lt 1MB) { throw "The installer is only $len bytes." }
        "{0:N1} MB" -f ($len / 1MB)
    }

    Check 'Installer integrity: the SHA-256 matches its entry in SHA256SUMS.txt' {
        $sums = $SumsFile
        if (-not $sums) { $sums = Join-Path (Split-Path -Parent (Split-Path -Parent $Installer)) 'SHA256SUMS.txt' }
        if (-not (Test-Path -LiteralPath $sums)) { throw "No checksum file found ($sums). Integrity cannot be confirmed." }
        $name = Split-Path -Leaf $Installer
        $entry = Get-Content -LiteralPath $sums | Where-Object { $_ -match ('^[0-9a-fA-F]{64}\s+' + [Regex]::Escape($name) + '$') } | Select-Object -First 1
        if (-not $entry) { throw "SHA256SUMS.txt has no entry for $name." }
        $expected = ($entry -split '\s+')[0].ToLowerInvariant()
        $actual = Get-Sha256 -Path $Installer
        if ($expected -ne $actual) { throw "Checksum mismatch: SHA256SUMS.txt says $expected, the file is $actual." }
        $actual
    }

    Check 'Signing state: the file name, and the signature of the setup file, say what the build really is' {
        $labelled = ($Installer -like '*-UNSIGNED.exe')
        $report = Get-LxSignatureReport -Path $Installer -ExpectedThumbprint $ExpectedThumbprint
        if ($ExpectSigned) {
            if ($labelled) { throw 'A signed release must not be labelled -UNSIGNED.' }
            if (-not $report.Passed) { throw ('The setup file is not validly signed: ' + ($report.Problems -join '; ')) }
            "signed and verified (setup file)"
        }
        else {
            if (-not $labelled) { throw 'An unsigned build must carry -UNSIGNED in its file name.' }
            "labelled UNSIGNED; signature check: $($report.Overall)"
        }
    }

    # ---- baseline: what the profile looks like before anything is installed, plus things that belong to the user and must survive
    $baseline = Get-RegistrySnapshot
    New-Item -ItemType Directory -Path $fragmentDir -Force | Out-Null
    [IO.File]::WriteAllText($fragmentFile, $userFragmentText)
    $fragmentHash = Get-Sha256 -Path $fragmentFile
    New-Item -ItemType Directory -Path $dataDir -Force | Out-Null
    $sentinelText = 'release-check ' + [Guid]::NewGuid().ToString('N')
    [IO.File]::WriteAllText($sentinel, $sentinelText)

    # ---- install (and upgrade)
    if ($PreviousInstaller) {
        Check 'Upgrade: the previous release installs' { Invoke-Setup -Setup $PreviousInstaller; 'previous release installed' }
        Check 'Upgrade: installing this build over it keeps user data, replaces the program and leaves one uninstall entry' {
            Invoke-Setup -Setup $Installer
            $version = (Get-Item -LiteralPath $exe).VersionInfo.FileVersion
            if (-not "$version".StartsWith($ExpectedVersion)) { throw "After the upgrade LinuXperience.exe reports version '$version', expected $ExpectedVersion." }
            if (-not (Test-Path -LiteralPath $sentinel) -or (Get-Content -LiteralPath $sentinel -Raw) -ne $sentinelText) { throw 'The upgrade changed or removed the user data sentinel file.' }
            if ((Get-Sha256 -Path $fragmentFile) -ne $fragmentHash) { throw 'The upgrade changed the user''s Windows Terminal file.' }
            $entries = @(Get-UninstallEntries)
            if ($entries.Count -ne 1) { throw "Expected exactly one uninstall entry, found $($entries.Count)." }
            "upgraded to $version"
        }
    }
    else {
        Skip-Check 'Upgrade: from the previous release' 'No previous installer was supplied (first release, or none could be downloaded). Only the same-version reinstall below was exercised.'
        Check 'Install: silent, per-user' { Invoke-Setup -Setup $Installer; 'installed' }
        Check 'Upgrade (same version only): reinstalling over the existing install keeps user data and leaves one uninstall entry' {
            Invoke-Setup -Setup $Installer
            if (-not (Test-Path -LiteralPath $sentinel) -or (Get-Content -LiteralPath $sentinel -Raw) -ne $sentinelText) { throw 'The reinstall changed or removed the user data sentinel file.' }
            $entries = @(Get-UninstallEntries)
            if ($entries.Count -ne 1) { throw "Expected exactly one uninstall entry, found $($entries.Count)." }
            'reinstalled'
        }
    }

    Check 'Install: files, version and uninstall entry are in place' {
        foreach ($f in 'LinuXperience.exe', 'LinuXperience.dll', 'unins000.exe', 'BUILD-INFO.txt', 'LICENSE') {
            if (-not (Test-Path -LiteralPath (Join-Path $InstallDir $f))) { throw "Missing after install: $f" }
        }
        if (-not (Test-Path -LiteralPath $uninstallKey)) { throw 'The per-user uninstall entry was not created.' }
        $version = (Get-Item -LiteralPath $exe).VersionInfo.FileVersion
        if (-not "$version".StartsWith($ExpectedVersion)) { throw "LinuXperience.exe reports version '$version', expected $ExpectedVersion." }
        "version $version"
    }

    Check 'Install: every installed executable and library, including the uninstaller, has the expected signature state' {
        $info = Get-Content -LiteralPath (Join-Path $InstallDir 'BUILD-INFO.txt') -Raw
        if ($ExpectSigned) {
            $report = Get-LxSignatureReport -Path $InstallDir -ExpectedThumbprint $ExpectedThumbprint
            Write-LxSignatureReport -Report $report -Title 'installed files'
            if (-not $report.Passed) { throw ('Installed files are not all validly signed: ' + ($report.Problems -join '; ')) }
            if ($info -notmatch 'Signing: SIGNED') { throw 'BUILD-INFO.txt does not say SIGNED.' }
            "$($report.FirstPartyValid) LinuXperience file(s) validly signed (uninstaller included)"
        }
        else {
            if ($info -notmatch 'UNSIGNED DEVELOPMENT BUILD') { throw 'An unsigned build must say so in BUILD-INFO.txt.' }
            $report = Get-LxSignatureReport -Path $InstallDir -FirstPartyOnly
            "unsigned build, labelled as such (signature check: $($report.Overall))"
        }
    }

    Check 'Startup: the program starts, stays up, and stops cleanly through the verified stop command' {
        if ((Invoke-App -Arguments @('--stop-instance', '--timeout-ms', '3000')) -ne 0) { throw '--stop-instance with nothing running did not exit with 0.' }
        $p = Start-Process -FilePath $exe -PassThru
        try {
            Start-Sleep -Seconds 8
            $p.Refresh()
            if ($p.HasExited) { throw "LinuXperience.exe exited within 8 seconds (exit code $($p.ExitCode))." }
            $stop = Invoke-App -Arguments @('--stop-instance', '--timeout-ms', '8000')
            if ($stop -ne 0) { throw "--stop-instance exited with code $stop (0 = stopped, 4 = could not verify the instance, 5 = would not stop)." }
            if (-not $p.WaitForExit(10000)) { throw 'The process was still running after --stop-instance reported success.' }
        }
        finally { if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue } }   # only the one process this script started, by its id
        if (Test-Path -LiteralPath $logFile) {
            $log = Get-Content -LiteralPath $logFile -Raw
            if ($log -match 'Unhandled UI error') { throw 'The log contains "Unhandled UI error".' }
            $wanted = 'development build'
            if ($ExpectSigned) { $wanted = 'release build' }
            if ($log -notmatch [Regex]::Escape("LinuXperience $ExpectedVersion") -or $log -notmatch [Regex]::Escape($wanted)) { throw "The log does not record the build kind ('$wanted')." }
        }
        else { throw "No log file was written ($logFile)." }
        'started, ran 8 seconds, stopped by --stop-instance, build kind recorded in the log'
    }

    Check 'Recovery: "LinuXperience.exe --restore" with nothing turned on succeeds and changes no setting' {
        $code = Invoke-App -Arguments @('--restore')
        if ($code -ne 0) { throw "--restore exited with code $code." }
        Assert-SameSnapshot -Before $baseline -When 'after --restore'
        'exit code 0, per-user settings identical to the baseline'
    }

    Check 'Uninstall (keep data): program removed, Windows settings identical to before, user files untouched' {
        Invoke-Uninstall
        if (Test-Path -LiteralPath $uninstallKey) { throw 'The uninstall entry is still registered.' }
        Assert-SameSnapshot -Before $baseline -When 'after uninstall'
        if ((Get-Sha256 -Path $fragmentFile) -ne $fragmentHash) { throw 'The user''s Windows Terminal file was changed or replaced by the uninstall.' }
        if (-not (Test-Path -LiteralPath $sentinel) -or (Get-Content -LiteralPath $sentinel -Raw) -ne $sentinelText) { throw 'The uninstall removed or changed LinuXperience''s data although data was to be kept.' }
        'program removed; settings, the user''s Terminal file and the data folder are as they were'
    }

    Check 'Uninstall (purge data, /PURGEDATA): data folder removed, settings still identical, the user''s Terminal file still untouched' {
        Invoke-Setup -Setup $Installer
        Invoke-Uninstall -Purge
        if (Test-Path -LiteralPath $dataDir) { throw 'The data folder still exists after an uninstall with /PURGEDATA.' }
        Assert-SameSnapshot -Before $baseline -When 'after the purging uninstall'
        if ((Get-Sha256 -Path $fragmentFile) -ne $fragmentHash) { throw 'The purging uninstall changed or deleted the user''s Windows Terminal file.' }
        'data removed on request; nothing that belongs to the user was touched'
    }
}
finally {
    # Leave the machine as it was found, whatever happened above.
    try { if (Test-Path -LiteralPath $unins) { Start-Process -FilePath $unins -ArgumentList @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/PURGEDATA') -Wait | Out-Null } } catch { Write-Warning "Cleanup uninstall failed: $($_.Exception.Message)" }
    try { if (Test-Path -LiteralPath $fragmentDir) { Remove-Item -LiteralPath $fragmentDir -Recurse -Force } } catch { Write-Warning "Cleanup of the seeded Terminal file failed: $($_.Exception.Message)" }
    try { Get-ChildItem -LiteralPath $WorkDir -Filter 'setup-*.log' -ErrorAction SilentlyContinue | Copy-Item -Destination $ReportDir -Force } catch { Write-Warning 'Could not copy the setup logs.' }
}

# ---------------------------------------------------------------- report
$results = $script:Results.ToArray()
$failed = @($results | Where-Object { $_.Outcome -eq 'FAIL' }).Count
$skipped = @($results | Where-Object { $_.Outcome -eq 'SKIPPED' }).Count
$passed = @($results | Where-Object { $_.Outcome -eq 'PASS' }).Count
$summary = [ordered]@{
    installer = (Split-Path -Leaf $Installer); expectSigned = [bool]$ExpectSigned; passed = $passed; failed = $failed; skipped = $skipped
    checks = $results
}
($summary | ConvertTo-Json -Depth 5) | Set-Content -LiteralPath (Join-Path $ReportDir 'release-checks.json') -Encoding UTF8

$md = New-Object System.Collections.Generic.List[string]
$md.Add('### Release checks: ' + $(if ($failed -eq 0) { 'no failures' } else { 'FAILED' }))
$md.Add('')
$md.Add("Installer: ``$(Split-Path -Leaf $Installer)``. Passed $passed, failed $failed, **skipped $skipped** (skipped checks were not run and are not passes).")
$md.Add('')
$md.Add('| Result | Check | Detail |')
$md.Add('|---|---|---|')
foreach ($r in $results) { $md.Add(('| {0} | {1} | {2} |' -f $r.Outcome, ($r.Name -replace '\|', '/'), (([string]$r.Detail) -replace '[\r\n|]+', ' '))) }
$md.Add('')
$md -join "`r`n" | Set-Content -LiteralPath (Join-Path $ReportDir 'release-checks.md') -Encoding UTF8
if ($env:GITHUB_STEP_SUMMARY) { ($md -join "`r`n") | Add-Content -LiteralPath $env:GITHUB_STEP_SUMMARY -Encoding UTF8 }

Write-Host ''
Write-Host ("Release checks: {0} passed, {1} failed, {2} skipped." -f $passed, $failed, $skipped) -ForegroundColor $(if ($failed -eq 0) { 'Green' } else { 'Red' })
if ($failed -gt 0) { exit 1 }
exit 0
