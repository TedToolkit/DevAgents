#Requires -Version 7.0
$ErrorActionPreference = 'Stop'

$revision = '1111111111111111111111111111111111111111'
$otherRevision = '2222222222222222222222222222222222222222'
$scriptUnderTest = Join-Path $PSScriptRoot 'resolve-release-version.ps1'

function git {
    $global:LASTEXITCODE = $GitExitCode
    if ($args[1] -eq '--points-at') { $RevisionTags }
    elseif ($args[1] -eq '--list') { $AllTags }
    else { throw "Unexpected git arguments: $args" }
}

function gh {
    $global:LASTEXITCODE = $ApiExitCode
    if ($args[0] -eq 'api' -and $args[3] -like '*/milestones*') {
        if ($MilestoneApiExitCode -ne 0) {
            $global:LASTEXITCODE = $MilestoneApiExitCode
        }
        return $MilestonesResponse
    }
    if ($args[0] -eq 'api' -and $args[3] -like '*/releases*') {
        if ($ReleaseApiExitCode -ne 0) {
            $global:LASTEXITCODE = $ReleaseApiExitCode
        }
        return $ReleasesResponse
    }
    if ($args[0] -eq 'api' -and $args[3] -like '*/commits/*/pulls*') {
        if ($PullsApiExitCode -ne 0) {
            $global:LASTEXITCODE = $PullsApiExitCode
        }
        return $PullsResponse
    }
    if ($args[0] -eq 'api' -and $args[3] -like '*/issues?milestone=*') {
        if ($OpenIssuesApiExitCode -ne 0) {
            $global:LASTEXITCODE = $OpenIssuesApiExitCode
        }
        return $OpenIssuesResponse
    }
    throw "Unexpected gh arguments: $args"
}

function Assert-Version {
    param(
        [string] $Milestone = '',
        [string] $Repository = '',
        [string] $TargetRevision = '',
        [string] $TargetBranch = 'main',
        [switch] $ExistingOnly,
        [switch] $AllowOpenIssues,
        [switch] $Nightly,
        [string] $DateUtc = '',
        [switch] $AsJson,
        [string] $MilestonesResponse = '[[]]',
        [string] $ReleasesResponse = '[[]]',
        [string] $PullsResponse = '[[]]',
        [string] $OpenIssuesResponse = '[[]]',
        [string[]] $RevisionTags = @(),
        [string[]] $AllTags = @(),
        [int] $GitExitCode = 0,
        [int] $ApiExitCode = 0,
        [int] $MilestoneApiExitCode = 0,
        [int] $ReleaseApiExitCode = 0,
        [int] $PullsApiExitCode = 0,
        [int] $OpenIssuesApiExitCode = 0,
        [string] $Expected = '',
        [string] $Failure = ''
    )

    $params = @{ TargetBranch = $TargetBranch }
    if ($Milestone) { $params['Milestone'] = $Milestone }
    if ($Repository) { $params['Repository'] = $Repository }
    if ($TargetRevision) { $params['Revision'] = $TargetRevision }
    if ($ExistingOnly) { $params['ExistingOnly'] = $true }
    if ($AllowOpenIssues) { $params['AllowOpenIssues'] = $true }
    if ($Nightly) { $params['Nightly'] = $true }
    if ($DateUtc) { $params['DateUtc'] = $DateUtc }
    if ($AsJson) { $params['AsJson'] = $true }

    try {
        $actual = @(& $scriptUnderTest @params)
    }
    catch {
        if ($Failure -and $_.Exception.Message.Contains($Failure)) { return }
        throw
    }
    finally {
        $global:LASTEXITCODE = 0
    }

    if ($Failure) { throw "Expected failure containing '$Failure', but succeeded with '$($actual -join ',')'." }
    if (($actual -join '') -cne $Expected -or $actual.Count -gt 1) {
        throw "Expected '$Expected', got '$($actual -join ',')'."
    }
}

$closedV010 = '{"number":1,"title":"v0.1.0","state":"closed","open_issues":0}'
$openV010 = '{"number":1,"title":"v0.1.0","state":"open","open_issues":2}'
$openPlain010 = '{"number":1,"title":"0.1.0","state":"open","open_issues":0}'
$openPlain010WithOneOpenItem = '{"number":1,"title":"0.1.0","state":"open","open_issues":1}'
$openPlain011 = '{"number":2,"title":"0.1.1","state":"open","open_issues":0}'
$openPlain020 = '{"number":3,"title":"0.2.0","state":"open","open_issues":0}'
$openPlain020Rc1 = '{"number":4,"title":"0.2.0-rc.1","state":"open","open_issues":0}'
$closedV020Rc1 = '{"number":2,"title":"v0.2.0-rc.1","state":"closed","open_issues":0}'

$twoOpenIssuesJson = '[[{"number":101,"title":"Fix A"},{"number":102,"title":"Fix B"}]]'
$onlyOpenPrJson = '[[{"number":200,"title":"Release 0.1.0","pull_request":{"url":"https://api.github.com/repos/test/devagents/pulls/200"}}]]'

$mergedPr010 = '{"number":200,"base":{"ref":"main"},"merged_at":"2026-12-28T12:00:00Z","merge_commit_sha":"1111111111111111111111111111111111111111","milestone":{"title":"0.1.0"}}'
$mergedPr011 = '{"number":201,"base":{"ref":"main"},"merged_at":"2026-12-28T12:05:00Z","merge_commit_sha":"1111111111111111111111111111111111111111","milestone":{"title":"0.1.1"}}'
$mergedPrOtherBranch = '{"number":199,"base":{"ref":"development"},"merged_at":"2026-12-28T11:00:00Z","merge_commit_sha":"2222222222222222222222222222222222222222","milestone":{"title":"0.2.0"}}'

$draftV010 = '{"tag_name":"v0.1.0","draft":true,"prerelease":false,"target_commitish":"1111111111111111111111111111111111111111"}'
$draftOtherV010 = '{"tag_name":"v0.1.0","draft":true,"prerelease":false,"target_commitish":"2222222222222222222222222222222222222222"}'
$publishedV010 = '{"tag_name":"v0.1.0","draft":false,"prerelease":false,"target_commitish":"1111111111111111111111111111111111111111"}'
$publishedOtherV010 = '{"tag_name":"v0.1.0","draft":false,"prerelease":false,"target_commitish":"2222222222222222222222222222222222222222"}'
$nightly010Seq1 = '{"tag_name":"0.1.0-nightly.20261228.1","draft":false,"prerelease":true,"target_commitish":"2222222222222222222222222222222222222222"}'

# Pure SemVer parsing without repository lookup
Assert-Version -Milestone 'v0.1.0' -Expected '0.1.0'
Assert-Version -Milestone '0.1.0' -Expected '0.1.0'
Assert-Version -Milestone ' v0.2.0-rc.1 ' -Expected '0.2.0-rc.1'
Assert-Version -Milestone 'v1.2.3-beta.10' -AsJson -Expected '{"version":"1.2.3-beta.10","tag":"v1.2.3-beta.10","milestoneNumber":null,"milestoneTitle":"v1.2.3-beta.10","prerelease":true,"pullRequestNumber":null}'
Assert-Version -Milestone 'v0.1.0' -AsJson -Expected '{"version":"0.1.0","tag":"v0.1.0","milestoneNumber":null,"milestoneTitle":"v0.1.0","prerelease":false,"pullRequestNumber":null}'
Assert-Version -Failure '-Milestone is required unless both -Repository and -Revision are provided'

# Invalid SemVer milestones
Assert-Version -Milestone '2026.12.21.40' -Failure 'does not use a valid SemVer'
Assert-Version -Milestone 'v01.0.0' -Failure 'does not use a valid SemVer'
Assert-Version -Milestone 'Backlog' -Failure 'does not use a valid SemVer'
Assert-Version -Milestone 'v0.1.0+build1' -Failure 'does not use a valid SemVer'

# Repository milestone lookup and open-issue guard (ignoring open PRs)
Assert-Version -Milestone 'v0.1.0' -Repository 'test/devagents' -TargetRevision $revision -MilestonesResponse "[[$closedV010]]" -Expected '0.1.0'
Assert-Version -Milestone '0.1.0' -Repository 'test/devagents' -TargetRevision $revision -MilestonesResponse "[[$openPlain010WithOneOpenItem]]" -OpenIssuesResponse $onlyOpenPrJson -Expected '0.1.0'
Assert-Version -Milestone 'v0.2.0-rc.1' -Repository 'test/devagents' -TargetRevision $revision -AsJson -MilestonesResponse "[[$closedV020Rc1]]" -Expected '{"version":"0.2.0-rc.1","tag":"v0.2.0-rc.1","milestoneNumber":2,"milestoneTitle":"v0.2.0-rc.1","prerelease":true,"pullRequestNumber":null}'
Assert-Version -Milestone '0.1.0' -Repository 'test/devagents' -TargetRevision $revision -AsJson -MilestonesResponse "[[$openPlain010]]" -PullsResponse "[[$mergedPr010]]" -Expected '{"version":"0.1.0","tag":"v0.1.0","milestoneNumber":1,"milestoneTitle":"0.1.0","prerelease":false,"pullRequestNumber":200}'
Assert-Version -Milestone 'v0.1.0' -Repository 'test/devagents' -TargetRevision $revision -MilestonesResponse "[[$openV010]]" -OpenIssuesResponse $twoOpenIssuesJson -Failure 'still has 2 open issue(s)'
Assert-Version -Milestone 'v0.1.0' -Repository 'test/devagents' -TargetRevision $revision -AllowOpenIssues -MilestonesResponse "[[$openV010]]" -Expected '0.1.0'
Assert-Version -Milestone 'v0.9.0' -Repository 'test/devagents' -MilestonesResponse "[[$closedV010]]" -Failure "was not found in repository 'test/devagents'"
Assert-Version -Milestone 'v0.1.0' -Repository 'test/devagents' -MilestonesResponse "[[$closedV010,$closedV010]]" -Failure 'Multiple milestones matched'

# Automatic Milestone inference on merge to main
Assert-Version -Repository 'test/devagents' -TargetRevision $revision -AsJson -MilestonesResponse "[[$openPlain010,$openPlain011,$openPlain020]]" -PullsResponse "[[$mergedPrOtherBranch,$mergedPr010]]" -Expected '{"version":"0.1.0","tag":"v0.1.0","milestoneNumber":1,"milestoneTitle":"0.1.0","prerelease":false,"pullRequestNumber":200}'
Assert-Version -Repository 'test/devagents' -TargetRevision $revision -MilestonesResponse "[[$openPlain010,$openPlain011]]" -PullsResponse "[[$mergedPr010,$mergedPr011]]" -Failure "specify conflicting milestones: 0.1.0, 0.1.1"
Assert-Version -Repository 'test/devagents' -TargetRevision $revision -MilestonesResponse "[[$openPlain010,$openPlain011]]" -RevisionTags 'v0.1.0' -AllTags 'v0.1.0' -Expected '0.1.0'
Assert-Version -Repository 'test/devagents' -TargetRevision $revision -MilestonesResponse "[[$openPlain010]]" -Expected '0.1.0'
Assert-Version -Repository 'test/devagents' -TargetRevision $revision -MilestonesResponse "[[$openPlain010,$openPlain011,$openPlain020]]" -Failure 'Could not infer a SemVer Milestone'

# SemVer Nightly pre-release allocation
Assert-Version -Nightly -DateUtc '2026-12-28' -Repository 'test/devagents' -AsJson -MilestonesResponse "[[$openPlain020,$openPlain011,$openPlain010]]" -Expected '{"version":"0.1.0-nightly.20261228.1","tag":"0.1.0-nightly.20261228.1","milestoneNumber":1,"milestoneTitle":"0.1.0","prerelease":true,"pullRequestNumber":null}'
Assert-Version -Nightly -DateUtc '2026-12-28' -Repository 'test/devagents' -MilestonesResponse "[[$openPlain010]]" -ReleasesResponse "[[$nightly010Seq1]]" -Expected '0.1.0-nightly.20261228.2'
Assert-Version -Nightly -DateUtc '2026-12-28' -Repository 'test/devagents' -MilestonesResponse "[[$openPlain010]]" -AllTags '0.1.0-nightly.20261228.1' -Expected '0.1.0-nightly.20261228.2'
Assert-Version -Nightly -DateUtc '2026-12-28' -Milestone '0.2.0-rc.1' -Repository 'test/devagents' -MilestonesResponse "[[$openPlain020Rc1]]" -Expected '0.2.0-nightly.20261228.1'
Assert-Version -Nightly -Failure '-Nightly requires -Repository'
Assert-Version -Nightly -ExistingOnly -Repository 'test/devagents' -TargetRevision $revision -Failure '-Nightly cannot be combined with -ExistingOnly'

# Same-revision retries vs conflicts
Assert-Version -Milestone 'v0.1.0' -Repository 'test/devagents' -TargetRevision $revision -MilestonesResponse "[[$closedV010]]" -ReleasesResponse "[[$draftV010]]" -Expected '0.1.0'
Assert-Version -Milestone 'v0.1.0' -Repository 'test/devagents' -TargetRevision $revision -MilestonesResponse "[[$closedV010]]" -ReleasesResponse "[[$publishedV010]]" -RevisionTags 'v0.1.0' -AllTags 'v0.1.0' -Expected '0.1.0'
Assert-Version -Milestone 'v0.1.0' -Repository 'test/devagents' -TargetRevision $revision -MilestonesResponse "[[$closedV010]]" -AllTags 'v0.1.0' -Failure 'already exists on a different revision'
Assert-Version -Milestone 'v0.1.0' -Repository 'test/devagents' -TargetRevision $revision -MilestonesResponse "[[$closedV010]]" -ReleasesResponse "[[$draftOtherV010]]" -Failure 'targets a different revision'
Assert-Version -Milestone 'v0.1.0' -Repository 'test/devagents' -TargetRevision $revision -MilestonesResponse "[[$closedV010]]" -ReleasesResponse "[[$publishedOtherV010]]" -Failure 'already exists for a different revision'
Assert-Version -Milestone 'v0.1.0' -Repository 'test/devagents' -TargetRevision $revision -MilestonesResponse "[[$closedV010]]" -ReleasesResponse "[[$draftV010,$publishedV010]]" -Failure 'Multiple releases use the same tag'

# ExistingOnly mode
Assert-Version -Milestone 'v0.1.0' -ExistingOnly -Failure '-ExistingOnly requires both -Revision and -Repository'
Assert-Version -Milestone 'v0.1.0' -Repository 'test/devagents' -TargetRevision $revision -ExistingOnly -MilestonesResponse "[[$closedV010]]" -Expected ''
Assert-Version -Milestone 'v0.1.0' -Repository 'test/devagents' -TargetRevision $revision -ExistingOnly -MilestonesResponse "[[$closedV010]]" -ReleasesResponse "[[$draftV010]]" -Expected '0.1.0'
Assert-Version -Milestone 'v0.1.0' -Repository 'test/devagents' -TargetRevision $revision -ExistingOnly -MilestonesResponse "[[$closedV010]]" -RevisionTags 'v0.1.0' -AllTags 'v0.1.0' -Expected '0.1.0'

# Error handling
Assert-Version -Milestone 'v0.1.0' -Repository 'test/devagents' -MilestoneApiExitCode 1 -Failure 'Could not read repository milestones'
Assert-Version -Milestone 'v0.1.0' -Repository 'test/devagents' -MilestonesResponse '[{"error":"unexpected"}]' -Failure 'Invalid paginated milestone response'
Assert-Version -Milestone 'v0.1.0' -Repository 'test/devagents' -MilestonesResponse "[[$closedV010]]" -GitExitCode 1 -Failure 'Could not inspect repository tags'
Assert-Version -Milestone 'v0.1.0' -Repository 'test/devagents' -MilestonesResponse "[[$closedV010]]" -ReleaseApiExitCode 1 -Failure 'Could not read repository releases'
Assert-Version -Milestone 'v0.1.0' -Repository 'test/devagents' -MilestonesResponse "[[$closedV010]]" -ReleasesResponse '[[{}]]' -Failure 'Invalid release record'
Assert-Version -Repository 'test/devagents' -TargetRevision $revision -MilestonesResponse "[[$openPlain010]]" -PullsApiExitCode 1 -Failure 'Could not read pull requests'
Assert-Version -Milestone '0.1.0' -Repository 'test/devagents' -TargetRevision $revision -MilestonesResponse "[[$openPlain010WithOneOpenItem]]" -OpenIssuesApiExitCode 1 -Failure 'Could not read open issues'

$global:LASTEXITCODE = 0
Write-Host 'Release version resolution passed all 43 scenarios.'
