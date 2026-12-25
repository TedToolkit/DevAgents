#Requires -Version 7.0
$ErrorActionPreference = 'Stop'

$scriptUnderTest = Join-Path $PSScriptRoot 'invoke-hdiutil.ps1'
$tempRoot = Join-Path ([IO.Path]::GetTempPath()) ("devagents-hdiutil-test-" + [guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($tempRoot)

$global:DevAgentsHdiutilMockState = @{}

function hdiutil {
    $state = $global:DevAgentsHdiutilMockState
    $state.Calls++
    $state.RecordedArgs.Add(@($args)) | Out-Null
    $attemptIndex = $state.Calls - 1
    $outcome = if ($attemptIndex -lt $state.Outcomes.Count) {
        $state.Outcomes[$attemptIndex]
    }
    else {
        $state.Outcomes[-1]
    }

    if ($outcome.CreatePartialFile) {
        [IO.File]::WriteAllText($outcome.CreatePartialFile, 'partial')
    }
    if ($outcome.ExpectMissingPath -and [IO.File]::Exists($outcome.ExpectMissingPath)) {
        throw "Expected partial file '$($outcome.ExpectMissingPath)' to be removed before retry."
    }
    if ($outcome.Stderr) {
        Write-Error $outcome.Stderr -ErrorAction Continue
    }
    if ($outcome.Stdout) {
        Write-Output $outcome.Stdout
    }
    $global:LASTEXITCODE = $outcome.ExitCode
}

function Reset-MockState([object[]] $Outcomes) {
    $global:DevAgentsHdiutilMockState = @{
        Calls        = 0
        RecordedArgs = [System.Collections.Generic.List[object]]::new()
        Outcomes     = $Outcomes
    }
}

try {
    # 1. Succeeds on first attempt and forwards arguments accurately.
    $expectedArgs = @('create', '-volname', 'DevAgents 1.0.0.0', '-srcfolder', '/tmp/stage', '-fs', 'HFS+', '-format', 'ULMO', '-ov', '/tmp/out.dmg')
    Reset-MockState @(@{ ExitCode = 0; Stdout = 'created: /tmp/out.dmg' })
    $result = @(& $scriptUnderTest -Arguments $expectedArgs -InitialDelayMilliseconds 0 3>$null)
    if ($result.Count -ne 0) {
        throw "Expected no pipeline output, got $($result.Count) item(s)."
    }
    if ($global:DevAgentsHdiutilMockState.Calls -ne 1) {
        throw "Expected 1 call, got $($global:DevAgentsHdiutilMockState.Calls)."
    }
    $actualArgs = @($global:DevAgentsHdiutilMockState.RecordedArgs[0])
    if (($actualArgs -join '|') -cne ($expectedArgs -join '|')) {
        throw "Arguments mismatch: $($actualArgs -join ' ')"
    }

    # 2. Retries transient 'Resource busy' and removes partial CleanupPath before attempt 2.
    $partialDmg = Join-Path $tempRoot 'partial.dmg'
    Reset-MockState @(
        @{ ExitCode = 1; Stderr = 'hdiutil: create failed - Resource busy'; CreatePartialFile = $partialDmg },
        @{ ExitCode = 0; ExpectMissingPath = $partialDmg }
    )
    & $scriptUnderTest -Arguments @('create', '-ov', $partialDmg) -MaxAttempts 3 -InitialDelayMilliseconds 0 -CleanupPath $partialDmg 3>$null
    if ($global:DevAgentsHdiutilMockState.Calls -ne 2) {
        throw "Expected 2 calls for Resource busy retry, got $($global:DevAgentsHdiutilMockState.Calls)."
    }

    # 3. Retries transient 'temporarily unavailable' (case-insensitive).
    Reset-MockState @(
        @{ ExitCode = 1; Stderr = 'hdiutil: attach failed - Resource TEMPORARILY UNAVAILABLE' },
        @{ ExitCode = 0 }
    )
    & $scriptUnderTest -Arguments @('attach', '/tmp/out.dmg') -MaxAttempts 3 -InitialDelayMilliseconds 0 3>$null
    if ($global:DevAgentsHdiutilMockState.Calls -ne 2) {
        throw "Expected 2 calls for temporarily unavailable retry, got $($global:DevAgentsHdiutilMockState.Calls)."
    }

    # 4. Retries transient 'device not configured'.
    Reset-MockState @(
        @{ ExitCode = 1; Stderr = 'hdiutil: detach failed - Device not configured' },
        @{ ExitCode = 0 }
    )
    & $scriptUnderTest -Arguments @('detach', '/tmp/mount', '-force', '-quiet') -MaxAttempts 3 -InitialDelayMilliseconds 0 3>$null
    if ($global:DevAgentsHdiutilMockState.Calls -ne 2) {
        throw "Expected 2 calls for device not configured retry, got $($global:DevAgentsHdiutilMockState.Calls)."
    }

    # 5. Fails immediately without retrying on non-transient errors.
    Reset-MockState @(
        @{ ExitCode = 1; Stderr = 'hdiutil: create failed - No such file or directory' },
        @{ ExitCode = 0 }
    )
    $nonTransientThrew = $false
    try {
        & $scriptUnderTest -Arguments @('create', '-ov', '/tmp/missing.dmg') -MaxAttempts 5 -InitialDelayMilliseconds 0 3>$null
    }
    catch {
        $nonTransientThrew = $true
        if (-not $_.Exception.Message.Contains('No such file or directory') -or -not $_.Exception.Message.Contains('after 1 attempt(s)')) {
            throw "Unexpected error message for non-transient failure: $($_.Exception.Message)"
        }
    }
    if (-not $nonTransientThrew -or $global:DevAgentsHdiutilMockState.Calls -ne 1) {
        throw "Expected immediate failure after 1 attempt, calls=$($global:DevAgentsHdiutilMockState.Calls)."
    }

    # 6. Exhausts all attempts on persistent 'Resource busy' and includes attempt count + output.
    Reset-MockState @(
        @{ ExitCode = 75; Stderr = 'hdiutil: create failed - Resource busy' }
    )
    $exhaustedThrew = $false
    try {
        & $scriptUnderTest -Arguments @('create', '-ov', '/tmp/busy.dmg') -MaxAttempts 3 -InitialDelayMilliseconds 0 3>$null
    }
    catch {
        $exhaustedThrew = $true
        if (-not $_.Exception.Message.Contains('exit code 75') -or -not $_.Exception.Message.Contains('after 3 attempt(s)') -or -not $_.Exception.Message.Contains('Resource busy')) {
            throw "Unexpected error message for exhausted retries: $($_.Exception.Message)"
        }
    }
    if (-not $exhaustedThrew -or $global:DevAgentsHdiutilMockState.Calls -ne 3) {
        throw "Expected 3 attempts before failing, calls=$($global:DevAgentsHdiutilMockState.Calls)."
    }

    # 7. Retrying without CleanupPath (or when CleanupPath is absent) does not touch unrelated files.
    $unrelatedFile = Join-Path $tempRoot 'keep.txt'
    [IO.File]::WriteAllText($unrelatedFile, 'keep')
    Reset-MockState @(
        @{ ExitCode = 1; Stderr = 'hdiutil: verify failed - Resource busy' },
        @{ ExitCode = 0 }
    )
    & $scriptUnderTest -Arguments @('verify', '-quiet', (Join-Path $tempRoot 'absent.dmg')) -MaxAttempts 2 -InitialDelayMilliseconds 0 -CleanupPath (Join-Path $tempRoot 'nonexistent.dmg') 3>$null
    if ($global:DevAgentsHdiutilMockState.Calls -ne 2 -or -not [IO.File]::Exists($unrelatedFile)) {
        throw "Expected 2 calls and unrelated file preserved."
    }

    Write-Host 'hdiutil retry helper passed all 7 scenarios.'
}
finally {
    Remove-Variable -Scope Global -Name DevAgentsHdiutilMockState -ErrorAction SilentlyContinue
    if (Test-Path -LiteralPath $tempRoot) {
        Remove-Item -LiteralPath $tempRoot -Recurse -Force
    }
}
