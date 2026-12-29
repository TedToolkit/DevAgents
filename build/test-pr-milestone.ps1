#Requires -Version 7.0
$ErrorActionPreference = 'Stop'

$scriptUnderTest = Join-Path $PSScriptRoot 'validate-pr-milestone.ps1'

function gh {
    $global:LASTEXITCODE = $ApiExitCode
    if ($args[0] -eq 'api' -and $args -contains 'repos/test/devagents/milestones?state=all&per_page=100') {
        if ($MilestoneApiExitCode -ne 0) {
            $global:LASTEXITCODE = $MilestoneApiExitCode
        }
        return $MilestonesResponse
    }

    if ($args[0] -eq 'api' -and ($args | Where-Object { $_ -like 'repos/test/devagents/issues?milestone=*' })) {
        if ($OpenIssuesApiExitCode -ne 0) {
            $global:LASTEXITCODE = $OpenIssuesApiExitCode
        }
        return $OpenIssuesResponse
    }

    foreach ($arg in $args) {
        if ($arg -match '^repos/test/devagents/issues/(?<num>\d+)$') {
            $num = $Matches['num']
            if ($IssueMap.ContainsKey($num)) {
                return $IssueMap[$num]
            }
            $global:LASTEXITCODE = 1
            return ''
        }
    }

    throw "Unexpected gh arguments: $args"
}

function Assert-PrValidation {
    param(
        [string] $BaseBranch,
        [string] $Title = 'feat: sample change',
        [string] $Body = '',
        [string] $PrMilestone = '',
        [switch] $IsDraft,
        [switch] $AsJson,
        [string] $MilestonesResponse = '[[]]',
        [string] $OpenIssuesResponse = '[[]]',
        [hashtable] $IssueMap = @{},
        [int] $ApiExitCode = 0,
        [int] $MilestoneApiExitCode = 0,
        [int] $OpenIssuesApiExitCode = 0,
        [string] $ExpectedStatus = '',
        [string] $ExpectedWarning = '',
        [string] $Failure = ''
    )

    $params = @{
        Repository = 'test/devagents'
        BaseBranch = $BaseBranch
        Title = $Title
        Body = $Body
        PrMilestone = $PrMilestone
        AsJson = $true
    }
    if ($IsDraft) {
        $params['IsDraft'] = $true
    }

    try {
        $raw = & $scriptUnderTest @params
    }
    catch {
        if ($Failure -and $_.Exception.Message.Contains($Failure)) {
            return
        }
        throw
    }
    finally {
        $global:LASTEXITCODE = 0
    }

    if ($Failure) {
        throw "Expected failure containing '$Failure', but succeeded with '$raw'."
    }

    $parsed = $raw | ConvertFrom-Json
    if ($ExpectedStatus -and $parsed.status -cne $ExpectedStatus) {
        throw "Expected status '$ExpectedStatus', got '$($parsed.status)' ($raw)."
    }

    if ($ExpectedWarning) {
        $matchedWarning = @($parsed.warnings | Where-Object { $_.Contains($ExpectedWarning) })
        if ($matchedWarning.Count -eq 0) {
            throw "Expected warning containing '$ExpectedWarning', got '$($parsed.warnings -join ' | ')'."
        }
    }
}

$ms010 = '{"number":1,"title":"0.1.0","state":"open"}'
$msV010 = '{"number":1,"title":"v0.1.0","state":"open"}'
$ms011 = '{"number":2,"title":"0.1.1","state":"open"}'
$ms020 = '{"number":3,"title":"0.2.0","state":"open"}'
$msClosed009 = '{"number":4,"title":"0.0.9","state":"closed"}'
$msNonSemVer = '{"number":5,"title":"Backlog","state":"open"}'
$allOpenMilestones = "[[$ms020,$ms011,$ms010]]"

$onlyOpenPrJson = '[[{"number":200,"title":"Release 0.1.0","pull_request":{"url":"https://api.github.com/repos/test/devagents/pulls/200"}}]]'
$twoOpenIssuesJson = '[[{"number":114,"title":"Bug A"},{"number":118,"title":"Bug B"}]]'

$issue100_010 = '{"number":100,"milestone":{"number":1,"title":"0.1.0","state":"open"}}'
$issue101_v010 = '{"number":101,"milestone":{"number":1,"title":"v0.1.0","state":"open"}}'
$issue102_020 = '{"number":102,"milestone":{"number":3,"title":"0.2.0","state":"open"}}'
$issue103_011 = '{"number":103,"milestone":{"number":2,"title":"0.1.1","state":"open"}}'
$issue104_none = '{"number":104,"milestone":null}'
$issue105_closed = '{"number":105,"milestone":{"number":4,"title":"0.0.9","state":"closed"}}'
$issue106_nonSemVer = '{"number":106,"milestone":{"number":5,"title":"Backlog","state":"open"}}'
$pr201_ref = '{"number":201,"milestone":null,"pull_request":{"url":"https://api.github.com/repos/test/devagents/pulls/201"}}'

$issues = @{
    '100' = $issue100_010
    '101' = $issue101_v010
    '102' = $issue102_020
    '103' = $issue103_011
    '104' = $issue104_none
    '105' = $issue105_closed
    '106' = $issue106_nonSemVer
    '201' = $pr201_ref
}

# 1-5: Release PRs targeting main
Assert-PrValidation -BaseBranch 'main' -MilestonesResponse $allOpenMilestones -Failure 'must set a SemVer Milestone'
Assert-PrValidation -BaseBranch 'main' -PrMilestone '0.1.0' -MilestonesResponse $allOpenMilestones -OpenIssuesResponse $onlyOpenPrJson -ExpectedStatus 'passed'
Assert-PrValidation -BaseBranch 'main' -PrMilestone '0.1.0' -IsDraft -MilestonesResponse $allOpenMilestones -OpenIssuesResponse $twoOpenIssuesJson -ExpectedStatus 'warned' -ExpectedWarning 'still has 2 open issue(s) (#114, #118)'
Assert-PrValidation -BaseBranch 'main' -PrMilestone '0.1.0' -MilestonesResponse $allOpenMilestones -OpenIssuesResponse $twoOpenIssuesJson -Failure 'still has 2 open issue(s) (#114, #118)'
Assert-PrValidation -BaseBranch 'main' -PrMilestone '0.0.9' -MilestonesResponse "[[$msClosed009]]" -Failure "expected 'open'"

# 6-10: Standard PRs targeting development with matching active milestone
Assert-PrValidation -BaseBranch 'development' -Body 'Closes #100' -MilestonesResponse $allOpenMilestones -IssueMap $issues -ExpectedStatus 'passed'
Assert-PrValidation -BaseBranch 'development' -Body 'Fixes #101' -MilestonesResponse "[[$msV010,$ms020]]" -IssueMap $issues -ExpectedStatus 'passed'
Assert-PrValidation -BaseBranch 'development' -Body 'Resolves https://github.com/test/devagents/issues/100' -MilestonesResponse $allOpenMilestones -IssueMap $issues -ExpectedStatus 'passed'
Assert-PrValidation -BaseBranch 'development' -Body "<!-- Closes #102 -->`n``````md`nRefs #104`n```````nRefs: #100`nCloses other/repo#102" -MilestonesResponse $allOpenMilestones -IssueMap $issues -ExpectedStatus 'passed'
Assert-PrValidation -BaseBranch 'development' -Body 'Closes #100' -PrMilestone '0.1.0' -MilestonesResponse $allOpenMilestones -IssueMap $issues -ExpectedStatus 'warned' -ExpectedWarning 'leave the PR Milestone unset'

# 11-16: Linked issue milestone mismatches & missing milestones
Assert-PrValidation -BaseBranch 'development' -Body 'Closes #104' -IsDraft -MilestonesResponse $allOpenMilestones -IssueMap $issues -ExpectedStatus 'warned' -ExpectedWarning 'has no Milestone assigned'
Assert-PrValidation -BaseBranch 'development' -Body 'Closes #104' -MilestonesResponse $allOpenMilestones -IssueMap $issues -Failure 'has no Milestone assigned'
Assert-PrValidation -BaseBranch 'development' -Body 'Closes #102' -IsDraft -MilestonesResponse $allOpenMilestones -IssueMap $issues -ExpectedStatus 'warned' -ExpectedWarning "targets future Milestone '0.2.0'"
Assert-PrValidation -BaseBranch 'development' -Body 'Closes #102' -MilestonesResponse $allOpenMilestones -IssueMap $issues -Failure "targets future Milestone '0.2.0'"
Assert-PrValidation -BaseBranch 'development' -Body 'Closes #105' -IsDraft -MilestonesResponse $allOpenMilestones -IssueMap $issues -Failure "targets closed Milestone '0.0.9'"
Assert-PrValidation -BaseBranch 'development' -Body "Closes #100`nCloses #103" -MilestonesResponse $allOpenMilestones -IssueMap $issues -Failure "future Milestone '0.1.1'"

# 17-22: Missing issue links & maintenance exemptions
Assert-PrValidation -BaseBranch 'development' -Title 'feat: add feature without issue' -MilestonesResponse $allOpenMilestones -IssueMap $issues -Failure 'must link at least one Issue'
Assert-PrValidation -BaseBranch 'development' -Title 'fix: bug without issue' -IsDraft -MilestonesResponse $allOpenMilestones -IssueMap $issues -ExpectedStatus 'warned' -ExpectedWarning 'must link at least one Issue'
Assert-PrValidation -BaseBranch 'development' -Title 'chore(ci): update workflow' -MilestonesResponse $allOpenMilestones -IssueMap $issues -ExpectedStatus 'exempt'
Assert-PrValidation -BaseBranch 'development' -Title 'docs: update governance' -Body 'Refs #201' -MilestonesResponse $allOpenMilestones -IssueMap $issues -ExpectedStatus 'exempt'
Assert-PrValidation -BaseBranch 'development' -Title 'ci: tweak cache' -MilestonesResponse $allOpenMilestones -IssueMap $issues -ExpectedStatus 'exempt'
Assert-PrValidation -BaseBranch 'development' -Title 'test(evals): add offline case' -MilestonesResponse $allOpenMilestones -IssueMap $issues -ExpectedStatus 'exempt'

# 23-26: Non-SemVer, no open milestones, milestone/* & hotfix/* branches, stacked base branch
Assert-PrValidation -BaseBranch 'development' -Body 'Closes #106' -MilestonesResponse $allOpenMilestones -IssueMap $issues -Failure "non-SemVer Milestone 'Backlog'"
Assert-PrValidation -BaseBranch 'development' -Body 'Closes #104' -MilestonesResponse "[[$msNonSemVer]]" -IssueMap $issues -ExpectedStatus 'no-open-milestone' -ExpectedWarning 'No open SemVer Milestone exists'
Assert-PrValidation -BaseBranch 'milestone/0.2.0' -Body 'Closes #102' -MilestonesResponse $allOpenMilestones -IssueMap $issues -ExpectedStatus 'passed'
Assert-PrValidation -BaseBranch 'hotfix/0.1.1' -Body 'Closes #103' -MilestonesResponse $allOpenMilestones -IssueMap $issues -ExpectedStatus 'passed'
Assert-PrValidation -BaseBranch 'milestone/0.2.0' -Body 'Closes #100' -MilestonesResponse $allOpenMilestones -IssueMap $issues -Failure "targets Milestone '0.1.0', which does not match 'milestone/0.2.0'"
Assert-PrValidation -BaseBranch 'milestone/9.9.9' -Body 'Closes #100' -MilestonesResponse $allOpenMilestones -IssueMap $issues -Failure "No open SemVer Milestone matching '9.9.9'"
Assert-PrValidation -BaseBranch 'feat/parent-branch' -Title 'feat: stacked PR' -MilestonesResponse $allOpenMilestones -ExpectedStatus 'skipped'

# 30-32: Closing sub-issue + parent tracking Refs, strict multiple Closes, inline code & word boundary safety
Assert-PrValidation -BaseBranch 'development' -Body "Closes #100`nRefs #102" -MilestonesResponse $allOpenMilestones -IssueMap $issues -ExpectedStatus 'passed'
Assert-PrValidation -BaseBranch 'development' -Body "Closes #100`nCloses #102" -MilestonesResponse $allOpenMilestones -IssueMap $issues -Failure "targets future Milestone '0.2.0'"
Assert-PrValidation -BaseBranch 'development' -Body "Closes #100`nIgnore ``Closes #102``, prefix #102, discloses #102" -MilestonesResponse $allOpenMilestones -IssueMap $issues -ExpectedStatus 'passed'

$global:LASTEXITCODE = 0
Write-Host 'PR milestone validation passed all 32 scenarios.'
