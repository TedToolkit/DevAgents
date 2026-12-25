#Requires -Version 7.0
$ErrorActionPreference = 'Stop'

$revision = '1111111111111111111111111111111111111111'
$findScript = Join-Path $PSScriptRoot 'find-release-version.ps1'
$resolveScript = Join-Path $PSScriptRoot 'resolve-release-version.ps1'
$GitExitCode = 0

function git {
    $global:LASTEXITCODE = $GitExitCode
    if ($args[1] -eq '--points-at') { $RevisionTags }
    elseif ($args[1] -eq '--list') { $AllTags }
    else { throw "Unexpected git arguments: $args" }
}

function gh {
    $global:LASTEXITCODE = $ApiExitCode
    $Response
}

function Assert-Version {
    param(
        [string] $Response = '[[]]',
        [string[]] $RevisionTags = @(),
        [string[]] $AllTags = @(),
        [int] $GitExitCode = 0,
        [int] $ApiExitCode = 0,
        [string] $Expected = '',
        [string] $Failure = ''
    )
    try {
        $actual = @(& $findScript -Repository 'test/devagents' -Revision $revision)
    }
    catch {
        if ($Failure -and $_.Exception.Message.Contains($Failure)) { return }
        throw
    }
    if ($Failure) { throw "Expected failure: $Failure" }
    if (($actual -join '') -cne $Expected -or $actual.Count -gt 1) {
        throw "Expected version '$Expected', got '$actual'."
    }
}

function Assert-ResolvedVersion {
    param(
        [string] $Response = '[[]]',
        [string[]] $AllTags = @(),
        [DateTime] $DateUtc = ([DateTime]::new(2026, 12, 26, 12, 0, 0, [DateTimeKind]::Utc)),
        [int] $GitExitCode = 0,
        [int] $ApiExitCode = 0,
        [string] $Expected = '',
        [string] $Failure = ''
    )
    try {
        $actual = @(& $resolveScript -Repository 'test/devagents' -DateUtc $DateUtc)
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

$published = '{"tag_name":"2026.12.21.40","draft":false,"target_commitish":"main"}'
$other = '{"tag_name":"2026.12.22.0","draft":false,"target_commitish":"1111111111111111111111111111111111111111"}'
$draft = '{"tag_name":"2026.12.22.1","draft":true,"target_commitish":"1111111111111111111111111111111111111111"}'
$nightly = '{"tag_name":"2026.12.25.0-nightly","draft":false,"prerelease":true,"target_commitish":"1111111111111111111111111111111111111111"}'

Assert-Version
Assert-Version -Response "[[$other],[$published]]" -RevisionTags '2026.12.21.40' -Expected '2026.12.21.40'
Assert-Version -Response "[[$other],[$published]]"
Assert-Version -Response "[[$draft]]" -Expected '2026.12.22.1'
Assert-Version -Response "[[$nightly]]" -RevisionTags '2026.12.25.0-nightly' -Expected ''
Assert-Version -Response "[[$draft]]" -AllTags '2026.12.22.1' -Failure 'targets a different revision'
Assert-Version -Response "[[$other,$draft]]" -RevisionTags '2026.12.22.0' -Failure 'Multiple releases'
Assert-Version -ApiExitCode 1 -Failure 'Could not read repository releases'
Assert-Version -Response '[{"error":"unexpected"}]' -Failure 'Invalid paginated release response'
Assert-Version -Response '[[{}]]' -Failure 'Invalid release record'

$dec21 = [DateTime]::new(2026, 12, 21, 15, 0, 0, [DateTimeKind]::Utc)
$dec22 = [DateTime]::new(2026, 12, 22, 0, 5, 0, [DateTimeKind]::Utc)
$dec26 = [DateTime]::new(2026, 12, 26, 12, 0, 0, [DateTimeKind]::Utc)
$nightlySameDayZero = '{"tag_name":"2026.12.26.0-nightly","draft":false,"prerelease":true}'
$stableSameDayZero = '{"tag_name":"2026.12.26.0","draft":false,"prerelease":false}'
$nightlySameDayOne = '{"tag_name":"2026.12.26.1-nightly","draft":false,"prerelease":true}'
$stableSameDayOne = '{"tag_name":"2026.12.26.1","draft":false,"prerelease":false}'
$draftSameDayZero = '{"tag_name":"2026.12.26.0","draft":true,"prerelease":false}'
$prereleaseNoHyphen = '{"tag_name":"2026.12.26.0","draft":false,"prerelease":true}'

Assert-ResolvedVersion -DateUtc $dec26 -Expected '2026.12.26.0'
Assert-ResolvedVersion -DateUtc $dec26 -Response "[[$nightlySameDayZero]]" -AllTags @('2026.12.26.0-nightly') -Expected '2026.12.26.0'
Assert-ResolvedVersion -DateUtc $dec26 -Response "[[$nightlySameDayOne,$stableSameDayZero]]" -AllTags @('2026.12.26.0', '2026.12.26.1-nightly') -Expected '2026.12.26.1'
Assert-ResolvedVersion -DateUtc $dec26 -Response "[[$stableSameDayOne],[$stableSameDayZero]]" -Expected '2026.12.26.2'
Assert-ResolvedVersion -DateUtc $dec21 -Response "[[$published]]" -AllTags @('2026.12.21.40') -Expected '2026.12.21.41'
Assert-ResolvedVersion -DateUtc $dec22 -Response "[[$published]]" -AllTags @('2026.12.21.40') -Expected '2026.12.22.0'
Assert-ResolvedVersion -DateUtc $dec26 -Response "[[$draftSameDayZero]]" -Expected '2026.12.26.1'
Assert-ResolvedVersion -DateUtc $dec26 -AllTags @('2026.12.26.2') -Expected '2026.12.26.3'
Assert-ResolvedVersion -DateUtc $dec26 -Response "[[$prereleaseNoHyphen]]" -Expected '2026.12.26.0'
Assert-ResolvedVersion -DateUtc $dec26 -GitExitCode 1 -Failure 'Could not inspect repository tags'
Assert-ResolvedVersion -DateUtc $dec26 -ApiExitCode 1 -Failure 'Could not read repository releases'
Assert-ResolvedVersion -DateUtc $dec26 -Response '[{"error":"unexpected"}]' -Failure 'Invalid paginated release response'
Assert-ResolvedVersion -DateUtc $dec26 -Response '[[{}]]' -Failure 'Invalid release record'

Write-Host 'Release version scripts passed all 23 scenarios.'
