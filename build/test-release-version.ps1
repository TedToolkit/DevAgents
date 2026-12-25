#Requires -Version 7.0
$ErrorActionPreference = 'Stop'

$revision = '1111111111111111111111111111111111111111'
$scriptUnderTest = Join-Path $PSScriptRoot 'resolve-release-version.ps1'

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
        [string] $TargetRevision = '',
        [switch] $ExistingOnly,
        [switch] $Nightly,
        [DateTime] $DateUtc = ([DateTime]::new(2026, 12, 26, 12, 0, 0, [DateTimeKind]::Utc)),
        [int] $GitExitCode = 0,
        [int] $ApiExitCode = 0,
        [string] $Expected = '',
        [string] $Failure = ''
    )
    $params = @{ Repository = 'test/devagents'; DateUtc = $DateUtc }
    if ($TargetRevision) { $params['Revision'] = $TargetRevision }
    if ($ExistingOnly) { $params['ExistingOnly'] = $true }
    if ($Nightly) { $params['Nightly'] = $true }
    try {
        $actual = @(& $scriptUnderTest @params)
    }
    catch {
        if ($Failure -and $_.Exception.Message.Contains($Failure)) { return }
        throw
    }
    if ($Failure) { throw "Expected failure: $Failure" }
    if (($actual -join '') -cne $Expected -or $actual.Count -gt 1) {
        throw "Expected version '$Expected', got '$($actual -join ',')'."
    }
}

$dec21 = [DateTime]::new(2026, 12, 21, 15, 0, 0, [DateTimeKind]::Utc)
$dec22 = [DateTime]::new(2026, 12, 22, 0, 5, 0, [DateTimeKind]::Utc)
$dec25 = [DateTime]::new(2026, 12, 25, 20, 0, 0, [DateTimeKind]::Utc)
$dec26 = [DateTime]::new(2026, 12, 26, 12, 0, 0, [DateTimeKind]::Utc)

$published = '{"tag_name":"2026.12.21.40","draft":false,"target_commitish":"main"}'
$other = '{"tag_name":"2026.12.22.0","draft":false,"target_commitish":"1111111111111111111111111111111111111111"}'
$draft = '{"tag_name":"2026.12.22.1","draft":true,"target_commitish":"1111111111111111111111111111111111111111"}'
$nightly = '{"tag_name":"2026.12.25.0-nightly","draft":false,"prerelease":true,"target_commitish":"1111111111111111111111111111111111111111"}'
$nonDaily = '{"tag_name":"0.1.0","draft":false,"prerelease":false,"target_commitish":"1111111111111111111111111111111111111111"}'

# Existing-only lookup
Assert-Version -TargetRevision $revision -ExistingOnly
Assert-Version -TargetRevision $revision -ExistingOnly -Response "[[$other],[$published]]" -RevisionTags '2026.12.21.40' -Expected '2026.12.21.40'
Assert-Version -TargetRevision $revision -ExistingOnly -Response "[[$other],[$published]]"
Assert-Version -TargetRevision $revision -ExistingOnly -Response "[[$draft]]" -Expected '2026.12.22.1'
Assert-Version -TargetRevision $revision -ExistingOnly -Response "[[$nightly]]" -RevisionTags '2026.12.25.0-nightly' -Expected ''
Assert-Version -TargetRevision $revision -ExistingOnly -Response "[[$draft]]" -AllTags '2026.12.22.1' -Failure 'targets a different revision'
Assert-Version -TargetRevision $revision -ExistingOnly -Response "[[$other,$draft]]" -RevisionTags '2026.12.22.0' -Failure 'Multiple releases'
Assert-Version -TargetRevision $revision -ExistingOnly -Response "[[$nonDaily]]" -RevisionTags '0.1.0' -Failure 'does not use the daily version convention'

# Official lookup + daily allocation
Assert-Version -TargetRevision $revision -Response "[[$published]]" -RevisionTags '2026.12.21.40' -DateUtc $dec26 -Expected '2026.12.21.40'
Assert-Version -TargetRevision $revision -Response "[[$draft]]" -DateUtc $dec26 -Expected '2026.12.22.1'
Assert-Version -TargetRevision $revision -DateUtc $dec26 -Expected '2026.12.26.0'
Assert-Version -TargetRevision $revision -DateUtc $dec26 -Response '[[{"tag_name":"2026.12.26.0-nightly","draft":false,"prerelease":true,"target_commitish":"main"}]]' -AllTags '2026.12.26.0-nightly' -Expected '2026.12.26.0'
Assert-Version -TargetRevision $revision -DateUtc $dec26 -Response '[[{"tag_name":"2026.12.26.1-nightly","draft":false,"prerelease":true,"target_commitish":"main"},{"tag_name":"2026.12.26.0","draft":false,"prerelease":false,"target_commitish":"main"}]]' -AllTags @('2026.12.26.0', '2026.12.26.1-nightly') -Expected '2026.12.26.1'
Assert-Version -DateUtc $dec26 -Response '[[{"tag_name":"2026.12.26.1","draft":false,"prerelease":false}],[{"tag_name":"2026.12.26.0","draft":false,"prerelease":false}]]' -Expected '2026.12.26.2'
Assert-Version -DateUtc $dec21 -Response "[[$published]]" -AllTags '2026.12.21.40' -Expected '2026.12.21.41'
Assert-Version -DateUtc $dec22 -Response "[[$published]]" -AllTags '2026.12.21.40' -Expected '2026.12.22.0'
Assert-Version -DateUtc $dec26 -Response '[[{"tag_name":"2026.12.26.0","draft":true,"prerelease":false}]]' -Expected '2026.12.26.1'
Assert-Version -DateUtc $dec26 -AllTags '2026.12.26.2' -Expected '2026.12.26.3'
Assert-Version -DateUtc $dec26 -Response '[[{"tag_name":"2026.12.26.0","draft":false,"prerelease":true}]]' -Expected '2026.12.26.0'

# Nightly allocation
Assert-Version -Nightly -DateUtc $dec25 -Expected '2026.12.25.0-nightly'
Assert-Version -Nightly -DateUtc $dec25 -Response '[[{"tag_name":"2026.12.25.0-nightly"}]]' -Expected '2026.12.25.1-nightly'
Assert-Version -Nightly -DateUtc $dec25 -Response '[[{"tag_name":"2026.12.25.0"}]]' -Expected '2026.12.25.1-nightly'
Assert-Version -Nightly -DateUtc $dec25 -Response '[[{"tag_name":"2026.12.25.1-nightly"}]]' -AllTags '2026.12.25.3' -Expected '2026.12.25.4-nightly'
Assert-Version -Nightly -DateUtc $dec25 -Response '[[{"tag_name":"2026.12.24.9-nightly"}]]' -AllTags '2026.12.24.10' -Expected '2026.12.25.0-nightly'

# Validation & error handling
Assert-Version -ExistingOnly -Failure '-ExistingOnly requires -Revision'
Assert-Version -Nightly -TargetRevision $revision -Failure '-Nightly cannot be combined'
Assert-Version -GitExitCode 1 -Failure 'Could not inspect repository tags'
Assert-Version -ApiExitCode 1 -Failure 'Could not read repository releases'
Assert-Version -Response '[{"error":"unexpected"}]' -Failure 'Invalid paginated release response'
Assert-Version -Response '[[{}]]' -Failure 'Invalid release record'

Write-Host 'Release version resolution passed all 30 scenarios.'
