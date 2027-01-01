#Requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet('Full', 'Targeted')]
    [string] $Mode = 'Full',
    [AllowEmptyString()]
    [string] $Filter,
    [string] $OutputDirectory,
    [ValidateRange(1, 128)]
    [int] $MaximumParallelTests = ([Math]::Clamp([Environment]::ProcessorCount, 4, 8))
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

if ($Mode -eq 'Targeted') {
    $Mode = 'Targeted'
    if ([string]::IsNullOrWhiteSpace($Filter)) {
        throw 'Targeted mode requires a nonblank Filter.'
    }
}
else {
    $Mode = 'Full'
    if ($PSBoundParameters.ContainsKey('Filter')) {
        throw 'Full mode does not accept a Filter.'
    }
    $Filter = $null
}

# Keep the Task's output directory out of nested verification scripts and test processes.
$deliveryDirectory = $env:DEVAGENTS_DELIVERY_ARTIFACTS_DIR
Remove-Item Env:DEVAGENTS_DELIVERY_ARTIFACTS_DIR -ErrorAction SilentlyContinue
$repository = [IO.Directory]::GetParent($PSScriptRoot).FullName
if ($PSBoundParameters.ContainsKey('OutputDirectory')) {
    if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
        throw 'OutputDirectory must not be blank.'
    }
    $runDirectory = [IO.Path]::GetFullPath($OutputDirectory, $repository)
}
else {
    $runDirectory = Join-Path $repository 'artifacts' 'verification' ([guid]::NewGuid().ToString('N'))
}

# A claim is exclusive and retained with the evidence, including on interruption.
[void][IO.Directory]::CreateDirectory($runDirectory)
if (@([IO.Directory]::EnumerateFileSystemEntries($runDirectory)).Count -ne 0) {
    throw "Verification output directory is not empty: $runDirectory"
}
$claimPath = Join-Path $runDirectory '.verification-claim'
$claim = [IO.File]::Open($claimPath, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
$claim.Dispose()
if (@([IO.Directory]::EnumerateFileSystemEntries($runDirectory)).Count -ne 1) {
    throw "Verification output directory contains other evidence: $runDirectory"
}

Write-Host "Verification evidence: $runDirectory"

function Read-TestEvidence {
    param([string] $Path)

    $evidence = @{ Valid = $false; Passed = $false; Diagnostic = $null }
    try {
        $settings = [System.Xml.XmlReaderSettings]::new()
        $settings.DtdProcessing = [System.Xml.DtdProcessing]::Prohibit
        $reader = [System.Xml.XmlReader]::Create($Path, $settings)
        try {
            $document = [System.Xml.XmlDocument]::new()
            $document.XmlResolver = $null
            $document.Load($reader)
        }
        finally {
            $reader.Dispose()
        }

        $counters = $document.SelectSingleNode("/*[local-name()='TestRun']/*[local-name()='ResultSummary']/*[local-name()='Counters']")
        if ($null -eq $counters) {
            throw 'TRX is missing its run counters.'
        }

        $counts = @{}
        foreach ($name in @('total', 'executed', 'passed', 'failed', 'error', 'timeout', 'aborted')) {
            $count = 0L
            if (-not [long]::TryParse($counters.GetAttribute($name), [ref] $count) -or $count -lt 0) {
                throw "TRX has an invalid $name counter."
            }
            $counts[$name] = $count
        }
        $failure = $document.SelectSingleNode("//*[local-name()='UnitTestResult' and (@outcome='Failed' or @outcome='Error' or @outcome='Timeout' or @outcome='Aborted')]")
        $evidence.Valid = $true
        $evidence.Passed = $counts.executed -gt 0 -and $counts.passed -gt 0 -and
            $counts.passed -le $counts.executed -and $counts.executed -le $counts.total -and
            $counts.failed -eq 0 -and $counts.error -eq 0 -and $counts.timeout -eq 0 -and $counts.aborted -eq 0 -and
            $null -eq $failure

        if (-not $evidence.Passed) {
            $evidence.Diagnostic = 'TRX does not establish a successful nonempty test run.'
        }
    }
    catch {
        $evidence.Diagnostic = "Could not read test evidence: $($_.Exception.Message)"
    }
    return $evidence
}

$testProject = 'tests/DevAgents.Tests/DevAgents.Tests.csproj'
$buildTarget = if ($Mode -eq 'Full') { 'DevAgents.slnx' } else { $testProject }
$testCommand = @('dotnet', 'run', '--project', $testProject, '-c', 'Release', '--no-build', '--',
    '--minimum-expected-tests', '1', '--zero-tests-policy', 'strict',
    '--maximum-parallel-tests', $MaximumParallelTests.ToString([Globalization.CultureInfo]::InvariantCulture),
    '--report-trx', '--report-trx-filename', 'tests.trx', '--results-directory', $runDirectory)
if ($Mode -eq 'Targeted') {
    $testCommand += @('--treenode-filter', $Filter)
}

$steps = @(
    [ordered]@{ name = 'restore'; status = 'notRun'; exitCode = $null; command = @('dotnet', 'restore', $buildTarget) }
    [ordered]@{ name = 'build'; status = 'notRun'; exitCode = $null; command = @('dotnet', 'build', $buildTarget, '-c', 'Release', '--no-restore') }
    [ordered]@{ name = 'test'; status = 'notRun'; exitCode = $null; command = $testCommand }
)
$reports = @()
$result = 0

Push-Location -LiteralPath $repository
try {
    foreach ($step in $steps) {
        Write-Host "Verification step: $($step.name)"
        try {
            $executable = Get-Command dotnet -CommandType Application -ErrorAction Stop | Select-Object -First 1
            $arguments = $step.command[1..($step.command.Length - 1)]
            & $executable.Source @arguments
            $step.exitCode = $LASTEXITCODE
        }
        catch {
            $step.status = 'failed'
            $step.diagnostic = "Command launch failed: $($_.Exception.Message)"
            [Console]::Error.WriteLine($step.diagnostic)
            $result = 1
            break
        }

        $step.status = if ($step.exitCode -eq 0) { 'passed' } else { 'failed' }
        $result = $step.exitCode
        if ($step.name -eq 'test') {
            $reportPath = Join-Path $runDirectory 'tests.trx'
            if ([IO.File]::Exists($reportPath)) {
                $evidence = Read-TestEvidence -Path $reportPath
                $reports += [ordered]@{
                    kind = 'test-results'
                    format = 'trx'
                    path = 'tests.trx'
                    valid = $evidence.Valid
                }
                if ($step.exitCode -eq 0 -and -not $evidence.Passed) {
                    $step.status = 'failed'
                    $step.diagnostic = $evidence.Diagnostic
                    $result = 1
                }
            }
            elseif ($step.exitCode -eq 0) {
                $step.status = 'failed'
                $step.diagnostic = 'The test runner did not produce tests.trx.'
                $result = 1
            }
        }
        if ($result -ne 0) {
            if ($step.diagnostic) {
                [Console]::Error.WriteLine($step.diagnostic)
            }
            break
        }
    }
}
finally {
    Pop-Location
}

$summary = [ordered]@{
    schemaVersion = 1
    mode = $Mode
    filter = if ($Mode -eq 'Targeted') { $Filter } else { $null }
    status = if ($result -eq 0) { 'passed' } else { 'failed' }
    exitCode = $result
    steps = $steps
    reports = $reports
}

try {
    $temporarySummary = Join-Path $runDirectory 'verification.json.tmp'
    [IO.File]::WriteAllText($temporarySummary, ($summary | ConvertTo-Json -Depth 8))
    [IO.File]::Move($temporarySummary, (Join-Path $runDirectory 'verification.json'))
}
catch {
    [Console]::Error.WriteLine("Failed to publish verification.json: $($_.Exception.Message)")
    if ($result -eq 0) {
        $result = 1
    }
}

if ($result -eq 0 -and $Mode -eq 'Full' -and $deliveryDirectory) {
    try {
        & "$PSScriptRoot/publish-preview.ps1" -Destination $deliveryDirectory -Scratch $runDirectory
    }
    catch {
        # A missing trial must not turn a passing Release verification into a failure.
        Write-Warning "Debug preview unavailable: $($_.Exception.Message)"
    }
}

exit $result
