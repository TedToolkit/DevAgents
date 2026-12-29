#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $Repository,

    [Parameter(Mandatory)]
    [string] $BaseBranch,

    [string] $Title = '',
    [string] $Body = '',
    [string] $PrMilestone = '',
    [switch] $IsDraft,
    [switch] $AsJson
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$script:SemVerPattern = '^v?(?<version>(?<major>0|[1-9]\d*)\.(?<minor>0|[1-9]\d*)\.(?<patch>0|[1-9]\d*)(?:-(?<pre>(?:0|[1-9]\d*|\d*[A-Za-z-][0-9A-Za-z-]*)(?:\.(?:0|[1-9]\d*|\d*[A-Za-z-][0-9A-Za-z-]*))*))?)$'

function Parse-SemVer {
    param([string] $Value)

    if ([string]::IsNullOrWhiteSpace($Value)) {
        return $null
    }

    $trimmed = $Value.Trim()
    if ($trimmed -cnotmatch $script:SemVerPattern) {
        return $null
    }

    $pre = if ($Matches['pre']) { [string]$Matches['pre'] } else { '' }
    return [PSCustomObject]@{
        Major = [int]$Matches['major']
        Minor = [int]$Matches['minor']
        Patch = [int]$Matches['patch']
        IsStable = [string]::IsNullOrEmpty($pre)
        Pre = $pre
        Normalized = [string]$Matches['version']
    }
}

function Compare-SemVer {
    param(
        [Parameter(Mandatory)] $Left,
        [Parameter(Mandatory)] $Right
    )

    if ($Left.Major -ne $Right.Major) { return $Left.Major.CompareTo($Right.Major) }
    if ($Left.Minor -ne $Right.Minor) { return $Left.Minor.CompareTo($Right.Minor) }
    if ($Left.Patch -ne $Right.Patch) { return $Left.Patch.CompareTo($Right.Patch) }
    if ($Left.IsStable -ne $Right.IsStable) { return $Left.IsStable.CompareTo($Right.IsStable) }
    return [string]::CompareOrdinal($Left.Pre, $Right.Pre)
}

function Get-LowestOpenSemVerMilestone {
    param([object[]] $MilestoneList)

    $candidates = foreach ($item in $MilestoneList) {
        if ($item.state -ceq 'open') {
            $parsed = Parse-SemVer -Value $item.title
            if ($null -ne $parsed) {
                [PSCustomObject]@{
                    Item = $item
                    Major = $parsed.Major
                    Minor = $parsed.Minor
                    Patch = $parsed.Patch
                    IsStable = $parsed.IsStable
                    Pre = $parsed.Pre
                }
            }
        }
    }

    $sorted = @($candidates | Sort-Object Major, Minor, Patch, IsStable, Pre)
    if ($sorted.Count -gt 0) {
        return $sorted[0].Item
    }

    return $null
}

function Get-LinkedIssueNumbers {
    param(
        [string] $PrBody,
        [string] $RepoName
    )

    if ([string]::IsNullOrWhiteSpace($PrBody)) {
        return [PSCustomObject]@{
            Closing = @()
            Referenced = @()
        }
    }

    $sanitized = [regex]::Replace($PrBody, '<!--[\s\S]*?-->', '')
    $sanitized = [regex]::Replace($sanitized, '```[\s\S]*?```', '')
    $sanitized = [regex]::Replace($sanitized, '`[^`\r\n]+`', '')

    $pattern = '(?i)(?<![A-Za-z0-9_])(?<kw>close[sd]?|fix(?:e[sd])?|resolve[sd]?|refs?)\s*:?\s*(?:(?<repo>[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+)?#|https://github\.com/(?<urlrepo>[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+)/issues/)(?<num>[1-9]\d*)\b'
    $matches = [regex]::Matches($sanitized, $pattern)

    $closingSeen = [System.Collections.Generic.HashSet[int]]::new()
    $closingNumbers = [System.Collections.Generic.List[int]]::new()
    $refSeen = [System.Collections.Generic.HashSet[int]]::new()
    $refNumbers = [System.Collections.Generic.List[int]]::new()

    foreach ($match in $matches) {
        $refRepo = if ($match.Groups['repo'].Success -and -not [string]::IsNullOrWhiteSpace($match.Groups['repo'].Value)) {
            $match.Groups['repo'].Value
        }
        elseif ($match.Groups['urlrepo'].Success -and -not [string]::IsNullOrWhiteSpace($match.Groups['urlrepo'].Value)) {
            $match.Groups['urlrepo'].Value
        }
        else {
            ''
        }

        if (-not [string]::IsNullOrWhiteSpace($refRepo) -and -not [string]::Equals($refRepo, $RepoName, [System.StringComparison]::OrdinalIgnoreCase)) {
            continue
        }

        $num = [int]$match.Groups['num'].Value
        $kw = $match.Groups['kw'].Value
        if ($kw -imatch '^refs?$') {
            if (-not $closingSeen.Contains($num) -and $refSeen.Add($num)) {
                $refNumbers.Add($num)
            }
        }
        else {
            if ($closingSeen.Add($num)) {
                $closingNumbers.Add($num)
            }
            if ($refSeen.Remove($num)) {
                $null = $refNumbers.Remove($num)
            }
        }
    }

    return [PSCustomObject]@{
        Closing = $closingNumbers.ToArray()
        Referenced = $refNumbers.ToArray()
    }
}

function Get-RepositoryMilestones {
    param([string] $RepoName)

    $response = gh api --paginate --slurp "repos/$RepoName/milestones?state=all&per_page=100"
    if ($LASTEXITCODE -ne 0) {
        throw 'Could not read repository milestones.'
    }

    $pages = ConvertFrom-Json -InputObject ($response -join "`n") -NoEnumerate
    if ($pages -isnot [array]) {
        throw 'Invalid paginated milestone response.'
    }

    $items = @(
        foreach ($page in $pages) {
            if ($page -isnot [array]) {
                throw 'Invalid paginated milestone response.'
            }

            foreach ($item in $page) {
                if ($null -eq $item.number -or $item.title -isnot [string] -or [string]::IsNullOrWhiteSpace($item.title) -or $item.state -isnot [string]) {
                    throw 'Invalid milestone record in paginated response.'
                }

                $item
            }
        }
    )

    return $items
}

function Format-Result {
    param(
        [string] $Status,
        [string] $ExpectedMilestone,
        [int[]] $LinkedIssues,
        [string[]] $Warnings
    )

    if ($AsJson) {
        return ([ordered]@{
            baseBranch = $BaseBranch
            expectedMilestone = if ([string]::IsNullOrWhiteSpace($ExpectedMilestone)) { $null } else { $ExpectedMilestone }
            linkedIssues = @($LinkedIssues)
            warnings = @($Warnings)
            status = $Status
        } | ConvertTo-Json -Compress)
    }

    return $Status
}

$warnings = [System.Collections.Generic.List[string]]::new()
$errors = [System.Collections.Generic.List[string]]::new()

if ($BaseBranch -ceq 'main') {
    $trimmedPrMilestone = $PrMilestone.Trim()
    if ([string]::IsNullOrWhiteSpace($trimmedPrMilestone)) {
        throw "Release PRs targeting 'main' must set a SemVer Milestone (e.g. 0.1.0) in the PR Milestone field."
    }

    $parsedPrMilestone = Parse-SemVer -Value $trimmedPrMilestone
    if ($null -eq $parsedPrMilestone) {
        throw "Release PR Milestone '$trimmedPrMilestone' does not use a valid SemVer X.Y.Z version."
    }

    $milestones = Get-RepositoryMilestones -RepoName $Repository
    $matched = @($milestones | Where-Object { $_.title.Trim() -ceq $trimmedPrMilestone })
    if ($matched.Count -eq 0) {
        throw "Milestone '$trimmedPrMilestone' was not found in repository '$Repository'."
    }
    if ($matched.Count -gt 1) {
        throw "Multiple milestones matched '$trimmedPrMilestone' in repository '$Repository'."
    }

    $targetMilestone = $matched[0]
    if ($targetMilestone.state -cne 'open') {
        throw "Release PR Milestone '$($targetMilestone.title)' is '$($targetMilestone.state)', expected 'open'."
    }

    $openItemsResponse = gh api --paginate --slurp "repos/$Repository/issues?milestone=$($targetMilestone.number)&state=open&per_page=100"
    if ($LASTEXITCODE -ne 0) {
        throw 'Could not read open issues for milestone.'
    }

    $openItemPages = ConvertFrom-Json -InputObject ($openItemsResponse -join "`n") -NoEnumerate
    if ($openItemPages -isnot [array]) {
        throw 'Invalid paginated open issues response.'
    }

    $openIssues = @(
        foreach ($page in $openItemPages) {
            if ($page -isnot [array]) {
                throw 'Invalid paginated open issues response.'
            }

            foreach ($item in $page) {
                if ($null -eq $item.PSObject.Properties['pull_request'] -or $null -eq $item.pull_request) {
                    $item
                }
            }
        }
    )

    if ($openIssues.Count -gt 0) {
        $issueRefs = ($openIssues | ForEach-Object { "#$($_.number)" }) -join ', '
        $msg = "Milestone '$($targetMilestone.title)' still has $($openIssues.Count) open issue(s) ($issueRefs). Close them or move them to a later Milestone before marking Ready or merging."
        if ($IsDraft) {
            Write-Host "::warning::$msg"
            $warnings.Add($msg)
            return (Format-Result -Status 'warned' -ExpectedMilestone $targetMilestone.title -LinkedIssues @() -Warnings $warnings.ToArray())
        }

        throw $msg
    }

    return (Format-Result -Status 'passed' -ExpectedMilestone $targetMilestone.title -LinkedIssues @() -Warnings $warnings.ToArray())
}

$isDevelopmentBase = $BaseBranch -ceq 'development'
$isScopedIntegrationBase = $BaseBranch -cmatch '^(?:milestone|hotfix)/(?<ver>.+)$'

if (-not $isDevelopmentBase -and -not $isScopedIntegrationBase) {
    return (Format-Result -Status 'skipped' -ExpectedMilestone '' -LinkedIssues @() -Warnings $warnings.ToArray())
}

$milestones = Get-RepositoryMilestones -RepoName $Repository
$expectedMilestone = $null

if ($isDevelopmentBase) {
    $expectedMilestone = Get-LowestOpenSemVerMilestone -MilestoneList $milestones
    if ($null -eq $expectedMilestone) {
        $msg = "No open SemVer Milestone exists in repository '$Repository'; skipping PR Milestone alignment check."
        Write-Host "::warning::$msg"
        $warnings.Add($msg)
        return (Format-Result -Status 'no-open-milestone' -ExpectedMilestone '' -LinkedIssues @() -Warnings $warnings.ToArray())
    }
}
else {
    $rawBranchVersion = $Matches['ver'].Trim()
    $parsedBranchVersion = Parse-SemVer -Value $rawBranchVersion
    if ($null -eq $parsedBranchVersion) {
        throw "Target branch '$BaseBranch' does not specify a valid SemVer version."
    }

    $matchingOpen = @(
        foreach ($m in $milestones) {
            if ($m.state -ceq 'open') {
                $parsed = Parse-SemVer -Value $m.title
                if ($null -ne $parsed -and $parsed.Normalized -ceq $parsedBranchVersion.Normalized) {
                    $m
                }
            }
        }
    )

    if ($matchingOpen.Count -eq 0) {
        throw "No open SemVer Milestone matching '$($parsedBranchVersion.Normalized)' was found for target branch '$BaseBranch'."
    }
    if ($matchingOpen.Count -gt 1) {
        throw "Multiple open SemVer Milestones matched '$($parsedBranchVersion.Normalized)' for target branch '$BaseBranch'."
    }

    $expectedMilestone = $matchingOpen[0]
}

if (-not [string]::IsNullOrWhiteSpace($PrMilestone)) {
    $prWarning = "Standard PRs targeting '$BaseBranch' should leave the PR Milestone unset and track release scope on the linked Issue(s) instead."
    Write-Host "::warning::$prWarning"
    $warnings.Add($prWarning)
}

$linked = Get-LinkedIssueNumbers -PrBody $Body -RepoName $Repository
$closingIssues = [System.Collections.Generic.List[object]]::new()
$referencedIssues = [System.Collections.Generic.List[object]]::new()

foreach ($num in $linked.Closing) {
    $issueResponse = gh api "repos/$Repository/issues/$num"
    if ($LASTEXITCODE -ne 0) {
        throw "Could not read issue #$num from repository '$Repository'."
    }

    $issueObj = $issueResponse | ConvertFrom-Json
    if ($null -ne $issueObj.PSObject.Properties['pull_request'] -and $null -ne $issueObj.pull_request) {
        continue
    }

    $closingIssues.Add($issueObj)
}

foreach ($num in $linked.Referenced) {
    $issueResponse = gh api "repos/$Repository/issues/$num"
    if ($LASTEXITCODE -ne 0) {
        throw "Could not read issue #$num from repository '$Repository'."
    }

    $issueObj = $issueResponse | ConvertFrom-Json
    if ($null -ne $issueObj.PSObject.Properties['pull_request'] -and $null -ne $issueObj.pull_request) {
        continue
    }

    $referencedIssues.Add($issueObj)
}

$realIssues = if ($closingIssues.Count -gt 0) { $closingIssues } else { $referencedIssues }
$linkedIssueNumbers = @($realIssues | ForEach-Object { [int]$_.number })

if ($realIssues.Count -eq 0) {
    if ($Title -cmatch '^(?:chore|ci|docs|build|test)(?:\([^)]+\))?!?:\s') {
        return (Format-Result -Status 'exempt' -ExpectedMilestone $expectedMilestone.title -LinkedIssues @() -Warnings $warnings.ToArray())
    }

    $missingLinkMsg = "PR targeting '$BaseBranch' must link at least one Issue using 'Closes #N' or 'Refs #N' (only 'chore:', 'ci:', 'docs:', 'build:', and 'test:' PRs are exempt)."
    if ($IsDraft) {
        Write-Host "::warning::$missingLinkMsg"
        $warnings.Add($missingLinkMsg)
        return (Format-Result -Status 'warned' -ExpectedMilestone $expectedMilestone.title -LinkedIssues @() -Warnings $warnings.ToArray())
    }

    throw $missingLinkMsg
}

$expectedSemVer = Parse-SemVer -Value $expectedMilestone.title

foreach ($issue in $realIssues) {
    $hasMilestone = $null -ne $issue.milestone -and -not [string]::IsNullOrWhiteSpace([string]$issue.milestone.title)
    if (-not $hasMilestone) {
        $msg = "Linked Issue #$($issue.number) has no Milestone assigned. Triage the Issue and assign Milestone '$($expectedMilestone.title)' before marking this PR Ready for review."
        if ($IsDraft) {
            Write-Host "::warning::$msg"
            $warnings.Add($msg)
        }
        else {
            $errors.Add($msg)
        }
        continue
    }

    $msTitle = ([string]$issue.milestone.title).Trim()
    $msState = [string]$issue.milestone.state
    if ($msState -cne 'open') {
        $errors.Add("Linked Issue #$($issue.number) targets closed Milestone '$msTitle'. Move it to an open Milestone before proceeding.")
        continue
    }

    $issueSemVer = Parse-SemVer -Value $msTitle
    if ($null -eq $issueSemVer) {
        $msg = "Linked Issue #$($issue.number) has non-SemVer Milestone '$msTitle'. Expected '$($expectedMilestone.title)'."
        if ($IsDraft) {
            Write-Host "::warning::$msg"
            $warnings.Add($msg)
        }
        else {
            $errors.Add($msg)
        }
        continue
    }

    $cmp = Compare-SemVer -Left $issueSemVer -Right $expectedSemVer
    if ($cmp -gt 0) {
        $msg = "Linked Issue #$($issue.number) targets future Milestone '$msTitle', while '$BaseBranch' currently tracks '$($expectedMilestone.title)'. Keep this PR as Draft or target 'milestone/$($issueSemVer.Normalized)' until '$msTitle' becomes active."
        if ($IsDraft) {
            Write-Host "::warning::$msg"
            $warnings.Add($msg)
        }
        else {
            $errors.Add($msg)
        }
    }
    elseif ($cmp -lt 0 -or $issueSemVer.Normalized -cne $expectedSemVer.Normalized) {
        $msg = "Linked Issue #$($issue.number) targets Milestone '$msTitle', which does not match '$BaseBranch' ('$($expectedMilestone.title)')."
        if ($IsDraft) {
            Write-Host "::warning::$msg"
            $warnings.Add($msg)
        }
        else {
            $errors.Add($msg)
        }
    }
}

if ($errors.Count -gt 0) {
    throw ($errors -join "`n")
}

$status = if ($warnings.Count -gt 0) { 'warned' } else { 'passed' }
return (Format-Result -Status $status -ExpectedMilestone $expectedMilestone.title -LinkedIssues $linkedIssueNumbers -Warnings $warnings.ToArray())
