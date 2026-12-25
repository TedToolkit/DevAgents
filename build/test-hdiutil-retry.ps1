#Requires -Version 7.0
$ErrorActionPreference = 'Stop'

$scriptUnderTest = Join-Path $PSScriptRoot 'invoke-hdiutil.ps1'
$tempRoot = Join-Path ([IO.Path]::GetTempPath()) "devagents-hdiutil-test-$([guid]::NewGuid().ToString('N'))"
[void][IO.Directory]::CreateDirectory($tempRoot)

function hdiutil {
    $s = $global:HdiutilMock
    $s.Calls++
    $s.LastArgs = @($args)
    $o = $s.Outcomes[[Math]::Min($s.Calls - 1, $s.Outcomes.Count - 1)]
    if ($o.CreateFile) { [IO.File]::WriteAllText($o.CreateFile, 'partial') }
    if ($o.ExpectDeleted -and [IO.File]::Exists($o.ExpectDeleted)) { throw "Partial file not deleted: $($o.ExpectDeleted)" }
    if ($o.Error) { Write-Error $o.Error -ErrorAction Continue }
    if ($o.Out) { Write-Output $o.Out }
    $global:LASTEXITCODE = $o.Code
}

function Assert-Hdiutil {
    param(
        [string[]] $Arguments,
        [hashtable[]] $Outcomes,
        [int] $MaxAttempts = 3,
        [string] $CleanupPath = '',
        [int] $ExpectedCalls = 1,
        [string] $Failure = ''
    )
    $global:HdiutilMock = @{ Calls = 0; LastArgs = @(); Outcomes = $Outcomes }
    try {
        $pipe = @(& $scriptUnderTest -Arguments $Arguments -MaxAttempts $MaxAttempts -InitialDelayMilliseconds 0 -CleanupPath $CleanupPath 3>$null)
        if ($Failure) { throw "Expected failure containing '$Failure'." }
        if ($pipe.Count -ne 0) { throw "Expected no pipeline output, got $($pipe.Count)." }
    }
    catch {
        if (-not $Failure -or -not $_.Exception.Message.Contains($Failure)) { throw }
    }
    if ($global:HdiutilMock.Calls -ne $ExpectedCalls) {
        throw "Expected $ExpectedCalls call(s), got $($global:HdiutilMock.Calls)."
    }
    if (($global:HdiutilMock.LastArgs -join '|') -cne ($Arguments -join '|')) {
        throw "Arguments mismatch: $($global:HdiutilMock.LastArgs -join ' ')"
    }
}

try {
    $dmg = Join-Path $tempRoot 'out.dmg'
    Assert-Hdiutil -Arguments @('create', '-volname', 'DevAgents 1.0', '-ov', $dmg) -Outcomes @(@{ Code = 0; Out = 'created' })
    Assert-Hdiutil -Arguments @('create', '-ov', $dmg) -CleanupPath $dmg -ExpectedCalls 2 -Outcomes @(
        @{ Code = 1; Error = 'hdiutil: create failed - Resource busy'; CreateFile = $dmg },
        @{ Code = 0; ExpectDeleted = $dmg }
    )
    Assert-Hdiutil -Arguments @('attach', $dmg) -ExpectedCalls 2 -Outcomes @(
        @{ Code = 1; Error = 'hdiutil: attach failed - Resource TEMPORARILY UNAVAILABLE' }, @{ Code = 0 }
    )
    Assert-Hdiutil -Arguments @('detach', '/tmp/m', '-force', '-quiet') -ExpectedCalls 2 -Outcomes @(
        @{ Code = 1; Error = 'hdiutil: detach failed - Device not configured' }, @{ Code = 0 }
    )
    Assert-Hdiutil -Arguments @('create', '-ov', $dmg) -MaxAttempts 5 -ExpectedCalls 1 -Failure 'No such file or directory' -Outcomes @(
        @{ Code = 1; Error = 'hdiutil: create failed - No such file or directory' }, @{ Code = 0 }
    )
    Assert-Hdiutil -Arguments @('create', '-ov', $dmg) -MaxAttempts 3 -ExpectedCalls 3 -Failure 'after 3 attempt(s)' -Outcomes @(
        @{ Code = 75; Error = 'hdiutil: create failed - Resource busy' }
    )
    Assert-Hdiutil -Arguments @('verify', '-quiet', $dmg) -CleanupPath (Join-Path $tempRoot 'missing.dmg') -ExpectedCalls 2 -Outcomes @(
        @{ Code = 1; Error = 'hdiutil: verify failed - Resource busy' }, @{ Code = 0 }
    )
    Write-Host 'hdiutil retry helper passed all 7 scenarios.'
}
finally {
    Remove-Variable -Scope Global -Name HdiutilMock -ErrorAction SilentlyContinue
    if (Test-Path -LiteralPath $tempRoot) { Remove-Item -LiteralPath $tempRoot -Recurse -Force }
}
