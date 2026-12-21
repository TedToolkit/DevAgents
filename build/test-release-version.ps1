#Requires -Version 7.0
$ErrorActionPreference = 'Stop'

$revision = '1111111111111111111111111111111111111111'
$scriptUnderTest = Join-Path $PSScriptRoot 'find-release-version.ps1'

function git {
    $global:LASTEXITCODE = 0
    if ($args[1] -eq '--points-at') { $fixture.RevisionTags }
    elseif ($args[1] -eq '--list') { $fixture.AllTags }
    else { throw "Unexpected git arguments: $args" }
}

function gh {
    $global:LASTEXITCODE = $fixture.ApiExitCode
    $fixture.ReleaseJson
}

function Assert-Version($Fixture, [string] $Expected, [string] $Failure = '') {
    try {
        $actual = @(& $scriptUnderTest -Repository 'test/devagents' -Revision $revision)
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

$empty = @{ RevisionTags = @(); AllTags = @(); ApiExitCode = 0; ReleaseJson = '[[]]' }
Assert-Version $empty ''

$published = @{
    RevisionTags = @('2026.12.21.40')
    AllTags = @('2026.12.21.40', '2026.12.22.0')
    ApiExitCode = 0
    ReleaseJson = "[[{`"tag_name`":`"2026.12.22.0`",`"draft`":false,`"target_commitish`":`"$revision`"}],[{`"tag_name`":`"2026.12.21.40`",`"draft`":false,`"target_commitish`":`"main`"}]]"
}
Assert-Version $published '2026.12.21.40'

$unrelated = $published.Clone()
$unrelated.RevisionTags = @()
Assert-Version $unrelated ''

$draft = @{
    RevisionTags = @()
    AllTags = @('2026.12.22.0')
    ApiExitCode = 0
    ReleaseJson = "[[{`"tag_name`":`"2026.12.22.1`",`"draft`":true,`"target_commitish`":`"$revision`"}]]"
}
Assert-Version $draft '2026.12.22.1'

$collision = $draft.Clone()
$collision.AllTags = @('2026.12.22.1')
Assert-Version $collision '' 'targets a different revision'

$duplicate = $draft.Clone()
$duplicate.RevisionTags = @('2026.12.22.0')
$duplicate.ReleaseJson = "[[{`"tag_name`":`"2026.12.22.0`",`"draft`":false,`"target_commitish`":`"$revision`"},{`"tag_name`":`"2026.12.22.1`",`"draft`":true,`"target_commitish`":`"$revision`"}]]"
Assert-Version $duplicate '' 'Multiple releases'

$unavailable = $empty.Clone()
$unavailable.ApiExitCode = 1
Assert-Version $unavailable '' 'Could not read repository releases'

$malformedPage = $empty.Clone()
$malformedPage.ReleaseJson = '[{"error":"unexpected"}]'
Assert-Version $malformedPage '' 'Invalid paginated release response'

$malformedRecord = $empty.Clone()
$malformedRecord.ReleaseJson = '[[{}]]'
Assert-Version $malformedRecord '' 'Invalid release record'

Write-Host 'Release version lookup passed all nine scenarios.'
