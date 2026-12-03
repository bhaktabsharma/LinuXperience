#Requires -Version 5.1
<#
  Self-test of the release scripts. Runs on any platform with PowerShell, needs no module (no Pester) and changes nothing.
    1. Every script parses without errors.
    2. No script uses syntax that only PowerShell 7 understands (the scripts target Windows PowerShell 5.1).
    3. The functions that decide "is this signed?" and "did the tests really run?" behave correctly on made-up inputs.
  Reading REAL signatures, signing and installing need Windows and are NOT covered here (CI does that: see release-checks.ps1).
  Exit code 0 = every check passed.
#>
$ErrorActionPreference = 'Stop'
. (Join-Path (Join-Path $PSScriptRoot 'lib') 'signing.ps1')

$script:Passed = 0
$script:Failed = 0
function Check {
    param([string]$Name, [scriptblock]$Body)
    try { & $Body; $script:Passed++; Write-Host "PASS  $Name" }
    catch { $script:Failed++; Write-Host "FAIL  $Name`n      -> $($_.Exception.Message)" }
}
function Assert-True {
    param([bool]$Condition, [string]$Message = 'assertion failed')
    if (-not $Condition) { throw $Message }
}
function Assert-Equal {
    param($Expected, $Actual, [string]$Message = 'values differ')
    if ($Expected -ne $Actual) { throw "$Message : expected <$Expected> but was <$Actual>" }
}

function New-Rec {
    param([string]$Path, [string]$Origin = 'first-party', [string]$Status = 'Valid', [string]$Thumb = 'AABBCC', [string]$Alg = 'RSA', [bool]$Time = $true)
    [pscustomobject]@{ Path = $Path; Origin = $Origin; Status = $Status; StatusMessage = 'msg'; Thumbprint = $Thumb; KeyAlgorithm = $Alg; HasTimestamp = $Time }
}

$scripts = @(Get-ChildItem -LiteralPath $PSScriptRoot -Recurse -File -Filter '*.ps1')

Check 'There are release scripts to check' { Assert-True ($scripts.Count -ge 6) "found only $($scripts.Count)" }

foreach ($s in $scripts) {
    Check ("Parses: " + $s.Name) {
        $tokens = $null; $errors = $null
        [void][System.Management.Automation.Language.Parser]::ParseFile($s.FullName, [ref]$tokens, [ref]$errors)
        Assert-True (@($errors).Count -eq 0) (($errors | ForEach-Object { "line $($_.Extent.StartLineNumber): $($_.Message)" }) -join '; ')
    }
    Check ("Windows PowerShell 5.1 syntax only: " + $s.Name) {
        $tokens = $null; $errors = $null
        [void][System.Management.Automation.Language.Parser]::ParseFile($s.FullName, [ref]$tokens, [ref]$errors)
        $only7 = 'AndAnd', 'OrOr', 'QuestionQuestion', 'QuestionQuestionEquals', 'QuestionDot', 'QuestionLBracket', 'QuestionMark'
        $bad = @($tokens | Where-Object { $only7 -contains $_.Kind.ToString() } | ForEach-Object { "line $($_.Extent.StartLineNumber) ($($_.Kind))" })
        Assert-True ($bad.Count -eq 0) ("PowerShell 7-only syntax: " + ($bad -join ', '))
    }
}

# ---------------------------------------------------------------- file origin
Check 'File origin: our files are first-party, the runtime is not' {
    Assert-Equal 'first-party' (Get-LxFileOrigin 'C:\x\LinuXperience.exe')
    Assert-Equal 'first-party' (Get-LxFileOrigin 'C:\x\LinuXperience.Core.dll')
    Assert-Equal 'first-party' (Get-LxFileOrigin 'D:\out\LinuXperience-v0.8.0-Setup.exe')
    Assert-Equal 'first-party' (Get-LxFileOrigin 'C:\x\unins000.exe')
    Assert-Equal 'other' (Get-LxFileOrigin 'C:\x\System.Private.CoreLib.dll')
    Assert-Equal 'other' (Get-LxFileOrigin 'C:\x\PresentationNative_cor3.dll')
}

# ---------------------------------------------------------------- judging signatures
Check 'Signatures: everything valid, timestamped, RSA, expected certificate => signed and passed' {
    $r = Test-LxSignatureRecords -Records @((New-Rec 'a.exe'), (New-Rec 'a.dll'), (New-Rec 'System.dll' 'other' 'Valid' 'MS')) -ExpectedThumbprint 'aa:bb:cc'
    Assert-Equal 'signed' $r.Overall; Assert-True $r.Passed; Assert-Equal 0 $r.Problems.Count
}
Check 'Signatures: nothing signed => unsigned, and never passed' {
    $r = Test-LxSignatureRecords -Records @((New-Rec 'a.exe' 'first-party' 'NotSigned' '' ''), (New-Rec 'a.dll' 'first-party' 'NotSigned' '' ''))
    Assert-Equal 'unsigned' $r.Overall; Assert-True (-not $r.Passed); Assert-True ($r.Problems.Count -eq 2)
}
Check 'Signatures: one unsigned library among signed files => partial (a loaded unsigned DLL is still blocked)' {
    $r = Test-LxSignatureRecords -Records @((New-Rec 'a.exe'), (New-Rec 'b.dll' 'first-party' 'NotSigned' '' ''))
    Assert-Equal 'partial' $r.Overall; Assert-True (-not $r.Passed)
}
Check 'Signatures: tampered or untrusted is invalid' {
    Assert-Equal 'invalid' (Test-LxSignatureRecords -Records @((New-Rec 'a.exe' 'first-party' 'HashMismatch'))).Overall
    Assert-Equal 'invalid' (Test-LxSignatureRecords -Records @((New-Rec 'a.exe' 'first-party' 'NotTrusted'))).Overall
    Assert-Equal 'invalid' (Test-LxSignatureRecords -Records @((New-Rec 'a.exe' 'first-party' 'UnknownError'))).Overall
}
Check 'Signatures: wrong certificate, missing timestamp and ECC keys are problems' {
    $wrong = Test-LxSignatureRecords -Records @((New-Rec 'a.exe' 'first-party' 'Valid' 'DDEEFF')) -ExpectedThumbprint 'AABBCC'
    Assert-True (-not $wrong.Passed -and $wrong.Overall -eq 'invalid')
    $noTime = Test-LxSignatureRecords -Records @((New-Rec 'a.exe' 'first-party' 'Valid' 'AABBCC' 'RSA' $false))
    Assert-True (-not $noTime.Passed -and ($noTime.Problems -join ' ') -match 'timestamp')
    $ecc = Test-LxSignatureRecords -Records @((New-Rec 'a.exe' 'first-party' 'Valid' 'AABBCC' 'ECDSA'))
    Assert-True (-not $ecc.Passed -and ($ecc.Problems -join ' ') -match 'ECC')
}
Check 'Signatures: an unsigned Microsoft runtime file is a warning, a tampered one is a problem' {
    $warn = Test-LxSignatureRecords -Records @((New-Rec 'a.exe'), (New-Rec 'x.dll' 'other' 'NotSigned' '' ''))
    Assert-True ($warn.Passed -and $warn.Warnings.Count -eq 1)
    $bad = Test-LxSignatureRecords -Records @((New-Rec 'a.exe'), (New-Rec 'x.dll' 'other' 'HashMismatch'))
    Assert-True (-not $bad.Passed)
}
Check 'Signatures: nothing to check is never a pass' {
    $r = Test-LxSignatureRecords -Records @()
    Assert-Equal 'none' $r.Overall; Assert-True (-not $r.Passed)
}

# ---------------------------------------------------------------- did the tests really run?
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("lxselftest-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tmp | Out-Null
try {
    function New-Summary { param([string]$Name, [int]$Discovered, [int]$Passed, [int]$Failed, [int]$Skipped, [string]$Status)
        $p = Join-Path $tmp $Name
        ([pscustomobject]@{ discovered = $Discovered; passed = $Passed; failed = $Failed; skipped = $Skipped; status = $Status } | ConvertTo-Json) | Set-Content -LiteralPath $p -Encoding UTF8
        return $p
    }
    Check 'Test outcome: exit 0 with a summary of passing tests is the only pass' {
        $o = Resolve-LxTestOutcome -ExitCode 0 -SummaryPath (New-Summary 'ok.json' 10 9 0 1 'passed')
        Assert-Equal 'passed' $o.Status; Assert-Equal 10 $o.Discovered; Assert-Equal 9 $o.Passed; Assert-Equal 1 $o.Skipped
    }
    Check 'Test outcome: failures are failures' {
        $o = Resolve-LxTestOutcome -ExitCode 1 -SummaryPath (New-Summary 'bad.json' 10 8 2 0 'failed')
        Assert-Equal 'failed' $o.Status; Assert-Equal 2 $o.Failed
    }
    Check 'Test outcome: zero discovered tests, or exit 0 contradicting the summary, is not a pass' {
        Assert-Equal 'invalid-result' (Resolve-LxTestOutcome -ExitCode 2 -SummaryPath (New-Summary 'none.json' 0 0 0 0 'none-discovered')).Status
        Assert-Equal 'invalid-result' (Resolve-LxTestOutcome -ExitCode 0 -SummaryPath (New-Summary 'zero.json' 0 0 0 0 'passed')).Status
        Assert-Equal 'invalid-result' (Resolve-LxTestOutcome -ExitCode 5 -SummaryPath (New-Summary 'odd.json' 3 3 0 0 'passed')).Status
        Assert-Equal 'failed' (Resolve-LxTestOutcome -ExitCode 0 -SummaryPath (New-Summary 'lie.json' 3 2 1 0 'passed')).Status
    }
    Check 'Test outcome: a blocked executable (0x800711C7) is reported as NOT RUN, never as a pass' {
        $o = Resolve-LxTestOutcome -ExitCode -1 -OutputText 'Error: 0x800711C7 An Application Control policy has blocked this file.' -SummaryPath (Join-Path $tmp 'missing.json')
        Assert-Equal 'blocked' $o.Status; Assert-True ($o.Message -match 'NOT RUN')
    }
    Check 'Test outcome: a partial run where tests fail to load an unsigned DLL due to 0x800711C7 is reported as incomplete/blocked, not a code failure' {
        $p = Join-Path $tmp 'partial-blocked.json'
        ([pscustomobject]@{
            discovered = 185; passed = 47; failed = 2; skipped = 3; status = 'failed'
            failures = @(
                'Test A -> FileLoadException: An Application Control policy has blocked this file. (0x800711C7)',
                'Test B -> FileLoadException: Could not load file or assembly LinuXperience.Core.dll (0x800711C7)'
            )
        } | ConvertTo-Json) | Set-Content -LiteralPath $p -Encoding UTF8
        $o = Resolve-LxTestOutcome -ExitCode 1 -SummaryPath $p
        Assert-Equal 'blocked' $o.Status
        Assert-True ($o.Message -match 'INCOMPLETE / BLOCKED') 'reports incomplete/blocked'
        Assert-True ($o.Message -match '47 passed, 3 skipped, and 2 test\(s\) were blocked') 'reports accurate counts'
    }
    Check 'Test outcome: a mixed run with both a real failure and a 0x800711C7 block reports FAILED / INCOMPLETE with both counts' {
        $p = Join-Path $tmp 'mixed-blocked.json'
        ([pscustomobject]@{
            discovered = 10; passed = 7; failed = 3; skipped = 0; status = 'failed'
            failures = @(
                'Test A -> AssertionException: expected 1 but was 2',
                'Test B -> FileLoadException: An Application Control policy has blocked this file. (0x800711C7)',
                'Test C -> FileLoadException: Could not load file or assembly LinuXperience.Core.dll (0x800711C7)'
            )
        } | ConvertTo-Json) | Set-Content -LiteralPath $p -Encoding UTF8
        $o = Resolve-LxTestOutcome -ExitCode 1 -SummaryPath $p
        Assert-Equal 'failed' $o.Status
        Assert-True ($o.Message -match 'FAILED / INCOMPLETE') 'reports failed/incomplete'
        Assert-True ($o.Message -match '1 test\(s\) failed and 2 test\(s\) were blocked') 'reports both counts separately'
    }
    Check 'Test outcome: no result file and no known reason is "no-result", and a corrupt file is not trusted' {
        Assert-Equal 'no-result' (Resolve-LxTestOutcome -ExitCode 1 -OutputText 'something else' -SummaryPath (Join-Path $tmp 'missing.json')).Status
        $corrupt = Join-Path $tmp 'corrupt.json'; Set-Content -LiteralPath $corrupt -Value '{ not json'
        Assert-Equal 'no-result' (Resolve-LxTestOutcome -ExitCode 0 -SummaryPath $corrupt).Status
    }
    Check 'Test outcome: a finished run whose result file was lost is "no-result", never "blocked", even though test names mention Smart App Control' {
        $out = "PASS  Documentation: Smart App Control limits are stated`nPASS  Signing scripts: only RSA certificates are accepted (Smart App Control does not support ECC signatures)`n`n168 passed, 0 failed, 0 skipped (168 discovered)`nThe results file could not be written: access denied"
        $o = Resolve-LxTestOutcome -ExitCode 3 -OutputText $out -SummaryPath (Join-Path $tmp 'missing.json')
        Assert-Equal 'no-result' $o.Status 'a run that printed test lines was not blocked'
        Assert-True ($o.Message -match 'NOT RECORDED') 'the message says the result was not recorded'
        Assert-True ($o.Message -notmatch 'NOT RUN') 'and does not claim the tests were not run'
    }
    Check 'Test outcome: "none-passed" (all skipped) and "too-many-skipped" are never a pass' {
        Assert-Equal 'invalid-result' (Resolve-LxTestOutcome -ExitCode 4 -SummaryPath (New-Summary 'skipped.json' 3 0 0 3 'none-passed')).Status
        Assert-Equal 'invalid-result' (Resolve-LxTestOutcome -ExitCode 5 -SummaryPath (New-Summary 'toomany.json' 5 3 0 2 'too-many-skipped')).Status
    }

    # Result files that disagree with each other, or with a pass, are caught.
    function New-ResultFiles {
        param([string]$Name, [int]$Discovered, [int]$Passed, [int]$Failed, [int]$Skipped, [string]$Status = 'passed', [string]$ListedCount = '', [switch]$NoJUnit, [switch]$Duplicate)
        $dir = Join-Path $tmp $Name
        New-Item -ItemType Directory -Path $dir | Out-Null
        ([pscustomobject]@{ discovered = $Discovered; passed = $Passed; failed = $Failed; skipped = $Skipped; status = $Status } | ConvertTo-Json) | Set-Content -LiteralPath (Join-Path $dir 'summary.json') -Encoding UTF8
        $cases = New-Object System.Text.StringBuilder
        for ($i = 0; $i -lt $Discovered; $i++) {
            $inner = ''
            if ($i -lt $Failed) { $inner = '<failure message="x" type="T">x</failure>' }
            elseif ($i -lt ($Failed + $Skipped)) { $inner = '<skipped message="r" />' }
            $caseName = "t$i"
            if ($Duplicate -and $i -eq 1) { $caseName = 't0' }
            [void]$cases.Append("<testcase classname=`"S`" name=`"$caseName`" time=`"0.000`">$inner</testcase>")
        }
        if (-not $NoJUnit) {
            $xml = "<?xml version=`"1.0`" encoding=`"utf-8`"?><testsuites name=`"x`" tests=`"$Discovered`" failures=`"$Failed`" errors=`"0`" time=`"0.000`"><testsuite name=`"S`" tests=`"$Discovered`" failures=`"$Failed`" errors=`"0`" skipped=`"$Skipped`" time=`"0.000`">$($cases.ToString())</testsuite></testsuites>"
            Set-Content -LiteralPath (Join-Path $dir 'junit.xml') -Value $xml -Encoding UTF8
        }
        if ($ListedCount) { Set-Content -LiteralPath (Join-Path $dir 'list.txt') -Value "S | t0`n`n$ListedCount tests discovered (listed only; none were run)" -Encoding UTF8 }
        return $dir
    }
    function Get-Problems { param([string]$Dir, [int]$Max = -1)
        $list = ''; if (Test-Path -LiteralPath (Join-Path $Dir 'list.txt')) { $list = Join-Path $Dir 'list.txt' }
        return @(Get-LxTestResultProblems -SummaryPath (Join-Path $Dir 'summary.json') -JUnitPath (Join-Path $Dir 'junit.xml') -ListPath $list -MaxSkipped $Max)
    }
    Check 'Result files: agreeing files from a passing run have no problems' {
        Assert-Equal 0 @(Get-Problems (New-ResultFiles 'agree' 10 8 0 2 -ListedCount '10')).Count
        Assert-Equal 0 @(Get-Problems (New-ResultFiles 'agree2' 10 8 0 2 -ListedCount '10') -Max 2).Count 'skips equal to the limit are allowed'
    }
    Check 'Result files: more skips than allowed, a failure, nothing passed, or a non-passed status are problems' {
        Assert-True ((@(Get-Problems (New-ResultFiles 'skips' 10 8 0 2) -Max 1) -join ' ') -match 'skipped but at most 1') 'skip limit'
        Assert-True ((@(Get-Problems (New-ResultFiles 'fail' 10 8 2 0 -Status 'failed')) -join ' ') -match '2 test\(s\) failed') 'failures'
        Assert-True ((@(Get-Problems (New-ResultFiles 'nopass' 3 0 0 3 -Status 'none-passed')) -join ' ') -match 'No test passed') 'nothing passed'
        Assert-True ((@(Get-Problems (New-ResultFiles 'status' 3 3 0 0 -Status 'weird')) -join ' ') -match "status is 'weird'") 'status'
    }
    Check 'Result files: a JUnit file or --list output that disagrees with the summary is a problem' {
        $dir = New-ResultFiles 'mismatch' 10 8 0 2
        $junit = Join-Path $dir 'junit.xml'
        Set-Content -LiteralPath $junit -Value ((Get-Content -LiteralPath $junit -Raw) -replace '<testcase classname="S" name="t9"[^>]*>.*?</testcase>', '') -Encoding UTF8
        Assert-True ((@(Get-Problems $dir) -join ' ') -match '9 testcase') 'a missing testcase'
        Assert-True ((@(Get-Problems (New-ResultFiles 'listdiff' 10 8 0 2 -ListedCount '11')) -join ' ') -match 'discovery is inconsistent') '--list count differs'
        Assert-True ((@(Get-Problems (New-ResultFiles 'dup' 10 8 0 2 -Duplicate)) -join ' ') -match 'more than once') 'duplicate testcase'
    }
    Check 'Result files: a missing or malformed file is a problem, never a pass' {
        Assert-True ((@(Get-Problems (New-ResultFiles 'nojunit' 3 3 0 0 -NoJUnit)) -join ' ') -match 'JUnit file .* does not exist') 'no JUnit file'
        $dir = New-ResultFiles 'badxml' 3 3 0 0
        Set-Content -LiteralPath (Join-Path $dir 'junit.xml') -Value '<testsuites><oops' -Encoding UTF8
        Assert-True ((@(Get-Problems $dir) -join ' ') -match 'not well-formed') 'broken XML'
        Assert-True ((@(Get-LxTestResultProblems -SummaryPath (Join-Path $tmp 'nothing.json') -JUnitPath (Join-Path $tmp 'nothing.xml')) -join ' ') -match 'does not exist') 'no files at all'
        $dir2 = New-ResultFiles 'emptyjson' 3 3 0 0
        Set-Content -LiteralPath (Join-Path $dir2 'summary.json') -Value '{}' -Encoding UTF8
        Assert-True ((@(Get-Problems $dir2) -join ' ') -match 'lacks the field') 'a summary without its fields'
    }
}
finally { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }

Check 'Application Control detection recognises the blocking messages and nothing else' {
    Assert-True (Test-LxApplicationControlBlock 'Error 0x800711C7')
    Assert-True (Test-LxApplicationControlBlock 'An Application Control policy has blocked this file.')
    Assert-True (-not (Test-LxApplicationControlBlock 'Unhandled exception: NullReferenceException'))
    Assert-True (-not (Test-LxApplicationControlBlock 'PASS  Documentation: Smart App Control limits are stated')) 'the bare words are the name of a real test'
    Assert-True (-not (Test-LxApplicationControlBlock ''))
}

Check 'Thumbprints compare without spaces, colons or case' {
    Assert-Equal 'AABBCC' (ConvertTo-LxThumbprint 'aa bb:cc')
    Assert-Equal '' (ConvertTo-LxThumbprint $null)
}

Check 'Timestamp URL: default is used and anything that is not a plain http(s) address is refused' {
    $saved = $env:LX_SIGN_TIMESTAMP_URL
    try {
        $env:LX_SIGN_TIMESTAMP_URL = ''
        Assert-Equal 'http://timestamp.digicert.com' (Get-LxTimestampUrl)
        $env:LX_SIGN_TIMESTAMP_URL = 'https://tsa.example.org/ts'
        Assert-Equal 'https://tsa.example.org/ts' (Get-LxTimestampUrl)
        $env:LX_SIGN_TIMESTAMP_URL = 'http://x.example.org/ts" & calc'
        $threw = $false; try { [void](Get-LxTimestampUrl) } catch { $threw = $true }
        Assert-True $threw 'an address with quotes or spaces must be refused'
    }
    finally { $env:LX_SIGN_TIMESTAMP_URL = $saved }
}

Check 'Build info: unsigned and signed builds are labelled differently and say what they do not promise' {
    $dir = Join-Path ([IO.Path]::GetTempPath()) ("lxbi-" + [Guid]::NewGuid().ToString('N'))
    try {
        Write-LxBuildInfo -Directory $dir -Version '0.8.0' -Channel 'development' -Signing 'unsigned'
        $u = Get-Content -LiteralPath (Join-Path $dir 'BUILD-INFO.txt') -Raw
        Assert-True ($u -match 'UNSIGNED DEVELOPMENT BUILD' -and $u -match 'not trusted by Windows Smart App Control')
        Write-LxBuildInfo -Directory $dir -Version '0.8.0' -Channel 'release' -Signing 'signed' -Detail 'Certificate: CN=Test'
        $s = Get-Content -LiteralPath (Join-Path $dir 'BUILD-INFO.txt') -Raw
        Assert-True ($s -match 'SIGNED\.' -and $s -match 'not a guarantee' -and $s -notmatch 'UNSIGNED')
    }
    finally { Remove-Item -LiteralPath $dir -Recurse -Force -ErrorAction SilentlyContinue }
}

# ---------------------------------------------------------------- file discovery and report printing, on a real temporary folder
Check 'File discovery: finds exactly our executables and libraries (and the uninstaller), recursively, and every PE file when asked' {
    $dir = Join-Path ([IO.Path]::GetTempPath()) ("lxpe-" + [Guid]::NewGuid().ToString('N'))
    try {
        New-Item -ItemType Directory -Path (Join-Path $dir 'sub') -Force | Out-Null
        foreach ($n in 'LinuXperience.exe', 'LinuXperience.Core.dll', 'unins000.exe', 'System.Text.dll', 'notes.txt', 'sub\LinuXperience.Shell.dll', 'sub\data.json') {
            $path = Join-Path $dir ($n -replace '\\', [IO.Path]::DirectorySeparatorChar)
            Set-Content -LiteralPath $path -Value 'x'
        }
        $ours = @(Get-LxPeFiles -Path $dir -FirstPartyOnly | ForEach-Object { $_.Name } | Sort-Object)
        Assert-Equal 'LinuXperience.Core.dll,LinuXperience.exe,LinuXperience.Shell.dll,unins000.exe' ($ours -join ',')
        $all = @(Get-LxPeFiles -Path $dir | ForEach-Object { $_.Name })
        Assert-Equal 5 $all.Count 'every .exe and .dll'
        $threw = $false; try { [void](@(Get-LxPeFiles -Path (Join-Path $dir 'missing'))) } catch { $threw = $true }
        Assert-True $threw 'a path that does not exist must be an error, not an empty result'
    }
    finally { Remove-Item -LiteralPath $dir -Recurse -Force -ErrorAction SilentlyContinue }
}
Check 'Report printing: works on a judged report without throwing' {
    $report = Test-LxSignatureRecords -Records @((New-Rec 'a.exe'), (New-Rec 'b.dll' 'first-party' 'NotSigned' '' ''), (New-Rec 'x.dll' 'other' 'NotSigned' '' ''))
    Write-LxSignatureReport -Report $report -Title 'self-test' | Out-Null
}

# ---------------------------------------------------------------- the certificate gate, on real (throw-away, in-memory) X.509 certificates
function New-TestCertificate {
    param([string]$Algorithm = 'RSA', [int]$KeySize = 2048, [bool]$CodeSigning = $true, [int]$FromDays = -2, [int]$ToDays = 365)
    if ($Algorithm -eq 'RSA') {
        $key = [System.Security.Cryptography.RSA]::Create($KeySize)
        $request = New-Object System.Security.Cryptography.X509Certificates.CertificateRequest -ArgumentList 'CN=LxSelfTest', $key, ([System.Security.Cryptography.HashAlgorithmName]::SHA256), ([System.Security.Cryptography.RSASignaturePadding]::Pkcs1)
    }
    else {
        $key = [System.Security.Cryptography.ECDsa]::Create()
        $request = New-Object System.Security.Cryptography.X509Certificates.CertificateRequest -ArgumentList 'CN=LxSelfTest', $key, ([System.Security.Cryptography.HashAlgorithmName]::SHA256)
    }
    if ($CodeSigning) {
        $oids = New-Object System.Security.Cryptography.OidCollection
        [void]$oids.Add((New-Object System.Security.Cryptography.Oid -ArgumentList '1.3.6.1.5.5.7.3.3'))
        $request.CertificateExtensions.Add((New-Object System.Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension -ArgumentList $oids, $false))
    }
    return $request.CreateSelfSigned([DateTimeOffset]::UtcNow.AddDays($FromDays), [DateTimeOffset]::UtcNow.AddDays($ToDays))
}
function Assert-Refused {
    param([scriptblock]$Body, [string]$Pattern)
    $message = ''
    try { & $Body } catch { $message = $_.Exception.Message }
    if (-not $message) { throw 'the certificate was accepted but must be refused' }
    if ($message -notmatch $Pattern) { throw "refused for the wrong reason: $message" }
}

Check 'Certificate gate: a valid RSA 2048 code-signing certificate is accepted' {
    Assert-LxSigningCertificate -Certificate (New-TestCertificate)
}
Check 'Certificate gate: an ECC certificate is refused (Smart App Control does not support ECC signatures)' {
    Assert-Refused { Assert-LxSigningCertificate -Certificate (New-TestCertificate -Algorithm 'ECDSA') } 'not RSA'
}
Check 'Certificate gate: an RSA key shorter than 2048 bits is refused' {
    Assert-Refused { Assert-LxSigningCertificate -Certificate (New-TestCertificate -KeySize 1024) } '1024 bits'
}
Check 'Certificate gate: a certificate without the code-signing usage is refused' {
    Assert-Refused { Assert-LxSigningCertificate -Certificate (New-TestCertificate -CodeSigning $false) } 'not a code-signing certificate'
}
Check 'Certificate gate: an expired certificate is refused' {
    Assert-Refused { Assert-LxSigningCertificate -Certificate (New-TestCertificate -FromDays -20 -ToDays -1) } 'expired'
}
Check 'Certificate gate: a certificate that is not valid yet is refused' {
    Assert-Refused { Assert-LxSigningCertificate -Certificate (New-TestCertificate -FromDays 5 -ToDays 400) } 'not valid yet'
}
Check 'Certificate gate: a certificate that is not the pinned one is refused, the pinned one is accepted (any thumbprint spelling)' {
    $cert = New-TestCertificate
    Assert-Refused { Assert-LxSigningCertificate -Certificate $cert -ExpectedThumbprint 'AA11BB22' } 'not the expected one'
    $spelled = (($cert.Thumbprint.ToLowerInvariant().ToCharArray() | ForEach-Object { $_ }) -join ' ')
    Assert-LxSigningCertificate -Certificate $cert -ExpectedThumbprint $spelled
}
Check 'Signing configuration: both secrets are needed' {
    $savedPfx = $env:LX_SIGN_PFX_BASE64; $savedPassword = $env:LX_SIGN_PASSWORD
    try {
        $env:LX_SIGN_PFX_BASE64 = ''; $env:LX_SIGN_PASSWORD = ''
        Assert-True (-not (Test-LxSigningConfigured)) 'nothing set'
        $env:LX_SIGN_PFX_BASE64 = 'x'
        Assert-True (-not (Test-LxSigningConfigured)) 'only the certificate set'
        $env:LX_SIGN_PASSWORD = 'y'
        Assert-True (Test-LxSigningConfigured) 'both set'
        $env:LX_SIGN_PFX_BASE64 = '';
        $threw = $false; try { [void](Import-LxSigningCertificate) } catch { $threw = $true }
        Assert-True $threw 'importing without the secrets must fail'
    }
    finally { $env:LX_SIGN_PFX_BASE64 = $savedPfx; $env:LX_SIGN_PASSWORD = $savedPassword }
}

Write-Host ""
Write-Host ("{0} passed, {1} failed" -f $script:Passed, $script:Failed)
if ($script:Failed -gt 0 -or $script:Passed -eq 0) { exit 1 }
exit 0
