#Requires -Version 7.0
$ErrorActionPreference = 'Stop'

$scriptUnderTest = Join-Path $PSScriptRoot 'resolve-nightly-version.ps1'
$dateUtc = [DateTime]::new(2026, 12, 25, 20, 0, 0, [DateTimeKind]::Utc)

function git {
    $global:LASTEXITCODE = $GitExitCode
    $AllTags
}

function gh {
    $global:LASTEXITCODE = $ApiExitCode
    $Response
}

function Assert-NightlyVersion {
    param(
        [string] $Response = '[[]]',
        [string[]] $AllTags = @(),
        [int] $GitExitCode = 0,
        [int] $ApiExitCode = 0,
        [string] $Expected = '',
        [string] $Failure = ''
    )
    try {
        $actual = @(& $scriptUnderTest -Repository 'test/devagents' -DateUtc $dateUtc)
    }
    catch {
        if ($Failure -and $_.Exception.Message.Contains($Failure)) { return }
        throw
    }
    if ($Failure) { throw "Expected failure: $Failure" }
    if ($actual.Count -ne 1 -or $actual[0] -cne $Expected) {
        throw "Expected version '$Expected', got '$($actual -join ',')'."
    }
}

Assert-NightlyVersion -Expected '2026.12.25.0-nightly'
Assert-NightlyVersion -Response '[[{"tag_name":"2026.12.25.0-nightly"}]]' -Expected '2026.12.25.1-nightly'
Assert-NightlyVersion -Response '[[{"tag_name":"2026.12.25.0"}]]' -Expected '2026.12.25.1-nightly'
Assert-NightlyVersion -Response '[[{"tag_name":"2026.12.25.1-nightly"}]]' -AllTags @('2026.12.25.3') -Expected '2026.12.25.4-nightly'
Assert-NightlyVersion -Response '[[{"tag_name":"2026.12.24.9-nightly"}]]' -AllTags @('2026.12.24.10') -Expected '2026.12.25.0-nightly'
Assert-NightlyVersion -GitExitCode 1 -Failure 'Could not inspect repository tags'
Assert-NightlyVersion -ApiExitCode 1 -Failure 'Could not read repository releases'
Assert-NightlyVersion -Response '[{"error":"unexpected"}]' -Failure 'Invalid paginated release response'
Assert-NightlyVersion -Response '[[{}]]' -Failure 'Invalid release record'

Write-Host 'Nightly version resolution passed all nine scenarios.'
