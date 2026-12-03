#Requires -Version 5.1
<#
  Builds LinuXperience, runs the tests, publishes win-x64 builds, signs and verifies them when a certificate is configured, stages them per
  installer component and produces (in artifacts\):
    LinuXperience-v<ver>-Portable[-UNSIGNED].zip
    LinuXperience-v<ver>-Source.zip
    installer\LinuXperience-v<ver>-Setup[-UNSIGNED].exe                 (needs Inno Setup 6.3+; framework-dependent)
    installer\LinuXperience-v<ver>-Setup-SelfContained[-UNSIGNED].exe   (only with -SelfContained)
    SHA256SUMS.txt, SIGNING_STATUS.txt, BUILD_STATUS.txt / BUILD_STATUS.json, test-results\ (junit.xml, summary.json)
  Prerequisite: .NET 10 SDK (see global.json) on Windows, x64.

  Usage:  powershell -ExecutionPolicy Bypass -File scripts\build.ps1 [-Configuration Release] [-Clean] [-ReadyToRun] [-SelfContained] [-SkipInstaller] [-Release] [-SkipTests]

  Two kinds of build, never confused:
    DEVELOPMENT (default)  Signing is optional. A build whose signatures were not all verified is named *-UNSIGNED, carries
                           BUILD-INFO.txt saying so, and is recorded as unsigned in BUILD_STATUS. It is not a release.
    RELEASE (-Release)     Needs a code-signing certificate (LX_SIGN_PFX_BASE64 + LX_SIGN_PASSWORD, optionally LX_SIGN_EXPECTED_THUMBPRINT).
                           Signs every LinuXperience executable and library (and the installer and its uninstaller), then verifies every
                           signature. If anything is missing or invalid the script FAILS; it never produces a "release" it could not verify.
                           -Release cannot be combined with -SkipTests.

  Tests: runs tests\LinuXperience.Tests through its real runner and reports the DISCOVERED, PASSED, FAILED and SKIPPED counts it recorded.
  -Release and runs on GitHub Actions allow no skipped test (--max-skipped 0); on your own PC a skip is allowed and reported.
  If Windows Application Control (Smart App Control / WDAC) blocks the unsigned test executable (0x800711C7), the script says the tests
  were NOT RUN and stops. It does not pretend. -SkipTests (development only) builds without running them and records "not run".
  This script never changes a Windows security setting and never tries to get around one.

  -Clean deletes every bin and obj folder under src and tests (and artifacts) first, so stale generated WPF files cannot leak into this build.
  -SelfContained also publishes a build that carries its own runtime (needs internet access once for the runtime pack).
  -ReadyToRun precompiles the code for a faster start (needs internet access once for the runtime pack).
#>
param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release',
    [switch]$Clean,
    [switch]$ReadyToRun,
    [switch]$SelfContained,
    [switch]$SkipInstaller,
    [switch]$Release,
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
. (Join-Path (Join-Path $PSScriptRoot 'lib') 'signing.ps1')

$version = ([xml](Get-Content Directory.Build.props)).Project.PropertyGroup.Version | Select-Object -First 1
$channel = 'development'
if ($Release) { $channel = 'release' }

if ($Release -and $Configuration -ne 'Release') { throw '-Release needs -Configuration Release.' }
if ($Release -and $SkipTests) { throw '-Release cannot be combined with -SkipTests: a release is never made from untested code.' }
if ($Release -and -not (Test-LxSigningConfigured)) {
    throw 'A release build needs a signing certificate: set LX_SIGN_PFX_BASE64 and LX_SIGN_PASSWORD (CI secrets). This script does not create "release" builds without one. For an unsigned development build, leave out -Release.'
}
if ($Release -and -not $env:LX_SIGN_EXPECTED_THUMBPRINT) {
    Write-Warning 'LX_SIGN_EXPECTED_THUMBPRINT is not set, so nothing pins WHICH certificate may sign. Set it (it is public information) so a wrong secret cannot produce a release.'
}
if ($Release -and -not $SkipInstaller -and -not (Get-Command iscc.exe -ErrorAction SilentlyContinue) -and -not (Test-Path "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe") -and -not (Test-Path "$env:ProgramFiles\Inno Setup 6\ISCC.exe") -and -not (Test-Path "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe")) {
    throw 'A release needs the installer: install Inno Setup 6.3+ (or pass -SkipInstaller for a build that is not a complete release).'
}

if ($Release) { Write-Host "LinuXperience $version  -  RELEASE BUILD (signed and verified, or it fails)" -ForegroundColor Cyan }
else { Write-Host "LinuXperience $version  -  DEVELOPMENT BUILD (unsigned unless every signature below is verified)" -ForegroundColor Cyan }

function Get-FolderMb($path) { [math]::Round(((Get-ChildItem $path -Recurse -File | Measure-Object Length -Sum).Sum / 1MB), 1) }

if ($Clean) {
    Write-Host '== Clean: removing stale bin/obj folders and artifacts ==' -ForegroundColor Cyan
    # Materialise the list first: deleting while enumerating would skip nested folders.
    $stale = @(Get-ChildItem -Path src, tests -Recurse -Directory -Force | Where-Object { $_.Name -in 'bin', 'obj' })
    foreach ($d in $stale) { if (Test-Path $d.FullName) { Remove-Item $d.FullName -Recurse -Force } }
    Write-Host ("Removed {0} folder(s)." -f $stale.Count)
}
if (Test-Path artifacts) { Remove-Item artifacts -Recurse -Force }
New-Item -ItemType Directory artifacts | Out-Null

$commit = ''
if ((Get-Command git -ErrorAction SilentlyContinue) -and (Test-Path .git)) {
    $c = & git rev-parse --short=12 HEAD 2>$null
    if ($LASTEXITCODE -eq 0 -and $c) { $commit = "$c".Trim() }
}

# ---------------------------------------------------------------- 1. build
Write-Host '== 1/6 Build ==' -ForegroundColor Cyan
dotnet build LinuXperience.sln -c $Configuration "-p:LxBuildChannel=$channel"
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

# ---------------------------------------------------------------- 2. tests
Write-Host '== 2/6 Tests ==' -ForegroundColor Cyan
$testOutcome = [pscustomobject]@{ Status = 'not-run'; Discovered = 0; Passed = 0; Failed = 0; Skipped = 0; Message = 'Skipped by -SkipTests.' }
if ($SkipTests) {
    Write-Host 'TESTS WERE NOT RUN (-SkipTests). This build is recorded as untested.' -ForegroundColor Yellow
}
else {
    $resultsDir = 'artifacts/test-results'
    New-Item -ItemType Directory $resultsDir -Force | Out-Null
    # A release, and any run on GitHub Actions, must not skip a test: a skipped test verifies nothing. On a developer's own PC a skip is allowed (and reported).
    $skipLimit = @()
    if ($Release -or $env:GITHUB_ACTIONS -eq 'true') { $skipLimit = @('--max-skipped', '0') }
    $summaryPath = Join-Path $resultsDir 'summary.json'
    $previousPreference = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'   # native stderr must not abort the script before the outcome is judged
    try {
        $testLines = & dotnet run --project tests/LinuXperience.Tests -c $Configuration --no-build -- --results (Join-Path $resultsDir 'junit.xml') --summary-json $summaryPath @skipLimit 2>&1 |
            ForEach-Object { $line = "$_"; Write-Host $line; $line }
        $testExit = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = $previousPreference }
    $testOutcome = Resolve-LxTestOutcome -ExitCode $testExit -OutputText (@($testLines) -join "`n") -SummaryPath $summaryPath
    if ($testOutcome.Status -eq 'passed') {
        Write-Host ("Tests: discovered {0}, passed {1}, failed {2}, skipped {3}." -f $testOutcome.Discovered, $testOutcome.Passed, $testOutcome.Failed, $testOutcome.Skipped) -ForegroundColor Green
    }
    else {
        if ($testOutcome.Discovered -gt 0) {
            Write-Host ("Tests: discovered {0}, passed {1}, failed {2}, skipped {3}." -f $testOutcome.Discovered, $testOutcome.Passed, $testOutcome.Failed, $testOutcome.Skipped) -ForegroundColor Red
        }
        throw ("Tests did not pass ({0}). {1}" -f $testOutcome.Status, $testOutcome.Message)
    }
}

# ---------------------------------------------------------------- 3. publish
Write-Host '== 3/6 Publish ==' -ForegroundColor Cyan
$r2r = '-p:PublishReadyToRun=false'
if ($ReadyToRun) { $r2r = '-p:PublishReadyToRun=true' }
$channelProperty = "-p:LxBuildChannel=$channel"
dotnet publish src/LinuXperience.Shell -c $Configuration -r win-x64 --self-contained false $r2r $channelProperty -o artifacts/publish
if ($LASTEXITCODE -ne 0) { throw 'Publish failed (app).' }
dotnet publish src/LinuXperience.BatteryBench -c $Configuration -r win-x64 --self-contained false $r2r $channelProperty -o artifacts/publish-bench
if ($LASTEXITCODE -ne 0) { throw 'Publish failed (battery recorder).' }
# The recorder shares most files with the app; keep the portable folder complete.
Copy-Item artifacts/publish-bench/LinuXperience.BatteryBench.* artifacts/publish -Force
foreach ($f in 'artifacts/publish/LinuXperience.exe') { if (-not (Test-Path $f)) { throw "Publish output is missing $f" } }

$sizeFd = Get-FolderMb artifacts/publish
if ($SelfContained) {
    dotnet publish src/LinuXperience.Shell -c $Configuration -r win-x64 --self-contained true $r2r $channelProperty -o artifacts/publish-sc
    if ($LASTEXITCODE -ne 0) { throw 'Publish failed (self-contained app).' }
    $sizeSc = Get-FolderMb artifacts/publish-sc
    Write-Host ("Measured install size: framework-dependent {0} MB, self-contained {1} MB (+{2} MB)" -f $sizeFd, $sizeSc, ($sizeSc - $sizeFd)) -ForegroundColor Yellow
}

$script:imported = $null
$script:signReports = @()
$publishSigned = $false
$signingNote = ''
try {
    # ------------------------------------------------------------ 4. sign and verify
    Write-Host '== 4/6 Sign and verify ==' -ForegroundColor Cyan
    if (Test-LxSigningConfigured) {
        $script:imported = Import-LxSigningCertificate -ExpectedThumbprint $env:LX_SIGN_EXPECTED_THUMBPRINT
        Write-Host ("Signing certificate: {0} (thumbprint {1}, valid until {2:yyyy-MM-dd})" -f $script:imported.Subject, $script:imported.Thumbprint, $script:imported.NotAfter)
    }
    else {
        Write-Host 'No signing certificate is configured: this is an UNSIGNED development build.' -ForegroundColor Yellow
    }
    $expectedThumb = ''
    if ($script:imported) { $expectedThumb = $script:imported.Thumbprint }

    function Invoke-SignAndVerify {
        param([string]$Dir, [string]$Title)
        if ($script:imported) {
            # Every LinuXperience executable AND library: an unsigned DLL loaded by a signed EXE is still blocked by application control.
            $files = @(Get-LxPeFiles -Path $Dir -FirstPartyOnly | ForEach-Object { $_.FullName })
            Invoke-LxSign -Files $files -Thumbprint $script:imported.Thumbprint
        }
        if ($Release) { $report = Get-LxSignatureReport -Path $Dir -ExpectedThumbprint $expectedThumb }
        else { $report = Get-LxSignatureReport -Path $Dir -ExpectedThumbprint $expectedThumb -FirstPartyOnly }
        Write-LxSignatureReport -Report $report -Title $Title
        if ($Release -and -not $report.Passed) { throw "Release verification failed for $Title. A release is never produced from files whose signatures were not verified." }
        return $report
    }

    $dirs = @(, @('artifacts/publish', 'app (framework-dependent)'))
    if ($SelfContained) { $dirs += , @('artifacts/publish-sc', 'app (self-contained)') }
    foreach ($d in $dirs) { $script:signReports += , (Invoke-SignAndVerify -Dir $d[0] -Title $d[1]) }
    $publishSigned = (@($script:signReports | Where-Object { $_.Passed }).Count -eq $script:signReports.Count)

    # Labels travel with the files: BUILD-INFO.txt ends up in the portable zip and in the installed folder.
    $signedDetail = ''
    if ($publishSigned) { $signedDetail = "Certificate: $($script:imported.Subject) (thumbprint $($script:imported.Thumbprint))" }
    $infoSigning = 'unsigned'
    if ($publishSigned) { $infoSigning = 'signed' }
    foreach ($d in $dirs) { Write-LxBuildInfo -Directory $d[0] -Version $version -Channel $channel -Signing $infoSigning -Detail $signedDetail -Commit $commit }

    # ------------------------------------------------------------ 5. stage, zips, installer
    Write-Host '== 5/6 Stage, zips and installer ==' -ForegroundColor Cyan
    function Stage-Layout($publishDir, $stage) {
        New-Item -ItemType Directory "$stage/main", "$stage/bench" -Force | Out-Null
        foreach ($pack in 'themes', 'cursors', 'iconpacks') { Copy-Item "$publishDir/$pack" "$stage/$pack" -Recurse }
        Get-ChildItem $publishDir | Where-Object { $_.Name -notin @('themes', 'cursors', 'iconpacks') -and $_.Name -notlike 'LinuXperience.BatteryBench.*' } |
            ForEach-Object { Copy-Item $_.FullName "$stage/main" -Recurse -Force }
        Copy-Item "$publishDir/LinuXperience.BatteryBench.*" "$stage/bench" -Force -ErrorAction SilentlyContinue
    }
    Stage-Layout 'artifacts/publish' 'artifacts/stage'

    $unsignedSuffix = ''
    if (-not $publishSigned) { $unsignedSuffix = '-UNSIGNED' }

    # Portable: runs from any folder, registers nothing and changes no Windows setting until the user asks inside the app.
    Compress-Archive -Path 'artifacts/publish/*' -DestinationPath "artifacts/LinuXperience-v$version-Portable$unsignedSuffix.zip" -Force

    # Source: tracked files only (git), otherwise a copy that leaves out build output.
    $sourceZip = "artifacts/LinuXperience-v$version-Source.zip"
    if ((Get-Command git -ErrorAction SilentlyContinue) -and (Test-Path .git)) {
        git archive --format=zip --prefix="LinuXperience-v$version/" -o $sourceZip HEAD
        if ($LASTEXITCODE -ne 0) { throw 'git archive failed.' }
    }
    else {
        $tmp = Join-Path $env:TEMP "lx-src-$([guid]::NewGuid().ToString('N'))"
        New-Item -ItemType Directory "$tmp/LinuXperience-v$version" | Out-Null
        Get-ChildItem -Force | Where-Object { $_.Name -notin @('bin', 'obj', 'artifacts', '.vs') } |
            ForEach-Object { Copy-Item $_.FullName "$tmp/LinuXperience-v$version" -Recurse -Force }
        Get-ChildItem "$tmp/LinuXperience-v$version" -Recurse -Directory -Include bin, obj | Remove-Item -Recurse -Force
        Compress-Archive -Path "$tmp/*" -DestinationPath $sourceZip -Force
        Remove-Item $tmp -Recurse -Force
    }

    $iscc = @(
        (Get-Command iscc.exe -ErrorAction SilentlyContinue).Source,
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    ) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1

    # Inno Setup signs the setup file AND the uninstaller it generates (unins000.exe) through one sign tool, so the uninstaller that runs the
    # restore step is signed too. Placeholders (documented by Inno Setup): $f = the quoted file name, $q = a double quote. The password is
    # not needed: the certificate is already in the current user's store and is selected by thumbprint.
    $isccBase = @("/DAppVersion=$version")
    if ($publishSigned) {
        $signtool = Find-LxSignTool
        $signCommand = '$q' + $signtool + '$q sign /fd SHA256 /sha1 ' + $script:imported.Thumbprint + ' /s My /tr ' + (Get-LxTimestampUrl) + ' /td SHA256 $f'
        $isccBase += '/DSign'
        $isccBase += "/Slxsign=$signCommand"
    }

    if ($SkipInstaller) { Write-Host 'Installer skipped.' }
    elseif ($iscc) {
        & $iscc @isccBase installer\LinuXperience.iss
        if ($LASTEXITCODE -ne 0) { throw 'Installer build failed.' }
        if ($SelfContained) {
            Remove-Item artifacts/stage -Recurse -Force
            Stage-Layout 'artifacts/publish-sc' 'artifacts/stage'
            & $iscc @isccBase /DSelfContained installer\LinuXperience.iss
            if ($LASTEXITCODE -ne 0) { throw 'Self-contained installer build failed.' }
        }
        $installers = @(Get-ChildItem artifacts/installer -Filter *.exe -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName })
        if ($installers.Count -gt 0) {
            if ($Release) { $report = Get-LxSignatureReport -Path $installers -ExpectedThumbprint $expectedThumb }
            else { $report = Get-LxSignatureReport -Path $installers -ExpectedThumbprint $expectedThumb -FirstPartyOnly }
            Write-LxSignatureReport -Report $report -Title 'installer(s)'
            if ($Release -and -not $report.Passed) { throw 'Release verification failed for the installer(s).' }
            $script:signReports += , $report
        }
    }
    else { Write-Host 'Inno Setup 6.3+ not found: skipping the installer (https://jrsoftware.org/isinfo.php). The portable and source zips were still created.' -ForegroundColor Yellow }
}
finally { Remove-LxSigningCertificate -Imported $script:imported }

$allSigned = ($script:signReports.Count -gt 0) -and (@($script:signReports | Where-Object { $_.Passed }).Count -eq $script:signReports.Count)
$overall = 'unsigned'
if ($script:signReports.Count -gt 0) { $overall = (@($script:signReports | ForEach-Object { $_.Overall }) | Select-Object -Unique) -join '+' }

# ---------------------------------------------------------------- 6. checksums and status
Write-Host '== 6/6 Checksums and status ==' -ForegroundColor Cyan
$artifactFiles = @(Get-ChildItem artifacts -Recurse -File | Where-Object { $_.Name -like "LinuXperience-v$version-*" -and $_.Extension -in '.zip', '.exe' })
foreach ($f in $artifactFiles) { if ($f.Length -le 0) { throw "$($f.Name) is empty." } }
$artifactFiles | ForEach-Object { $h = (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLower(); "$h  $($_.Name)" } | Set-Content artifacts/SHA256SUMS.txt -Encoding ascii
Get-Content artifacts/SHA256SUMS.txt

if ($allSigned) {
    $signingNote = "SIGNED, and every signature was verified after signing (certificate $($script:imported.Subject), thumbprint $($script:imported.Thumbprint), timestamped, RSA). Signature check: $overall. A valid signature is necessary for Smart App Control but does not guarantee it will allow the software; see documentation/SMART_APP_CONTROL.md."
}
else {
    $signingNote = "UNSIGNED DEVELOPMENT BUILD: the files were not all validly signed (signature check: $overall). Windows Smart App Control and other application-control policies may block them. The checksums only prove the files were not changed after this build."
}
Set-Content artifacts/SIGNING_STATUS.txt $signingNote -Encoding ascii

$testsLine = "{0}: discovered {1}, passed {2}, failed {3}, skipped {4}" -f $testOutcome.Status, $testOutcome.Discovered, $testOutcome.Passed, $testOutcome.Failed, $testOutcome.Skipped
$statusText = @(
    "LinuXperience $version",
    "Build channel: $channel",
    "Signed (all signatures verified): $allSigned   (signature check: $overall)",
    "Tests: $testsLine",
    "Source commit: $commit",
    ("Built (UTC): " + [DateTime]::UtcNow.ToString('yyyy-MM-dd HH:mm:ss')),
    ".NET SDK: $((& dotnet --version))"
)
Set-Content artifacts/BUILD_STATUS.txt $statusText -Encoding ascii
([ordered]@{
    version = $version; channel = $channel; signed = $allSigned; signatureCheck = $overall
    tests = [ordered]@{ status = $testOutcome.Status; discovered = $testOutcome.Discovered; passed = $testOutcome.Passed; failed = $testOutcome.Failed; skipped = $testOutcome.Skipped }
    commit = $commit; builtUtc = [DateTime]::UtcNow.ToString('o')
} | ConvertTo-Json -Depth 5) | Set-Content artifacts/BUILD_STATUS.json -Encoding UTF8

Write-Host ''
$artifactFiles | ForEach-Object { Write-Host ("{0,-60} {1,8:N1} MB" -f $_.Name, ($_.Length / 1MB)) -ForegroundColor Green }
if ($allSigned) { Write-Host 'SIGNED and verified. (Not a promise that Smart App Control will accept it: see documentation/SMART_APP_CONTROL.md.)' -ForegroundColor Green }
else { Write-Host 'UNSIGNED DEVELOPMENT BUILD. Not trusted by Smart App Control; do not distribute it as a release.' -ForegroundColor Yellow }
if ($testOutcome.Status -eq 'not-run') { Write-Host 'TESTS WERE NOT RUN for this build.' -ForegroundColor Yellow }
Write-Host "Undo anything:  artifacts\publish\LinuXperience.exe --restore" -ForegroundColor Green
Write-Host "Battery tool:   artifacts\publish\LinuXperience.BatteryBench.exe help" -ForegroundColor Green
