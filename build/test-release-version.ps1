#Requires -Version 7.0
$ErrorActionPreference = 'Stop'

$revision = '1111111111111111111111111111111111111111'
$scriptUnderTest = Join-Path $PSScriptRoot 'find-release-version.ps1'

function git {
    $global:LASTEXITCODE = 0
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
        [int] $ApiExitCode = 0,
        [string] $Expected = '',
        [string] $Failure = ''
    )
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

Write-Host 'Release version lookup passed all nine scenarios.'
