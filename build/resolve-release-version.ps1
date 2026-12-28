#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $Milestone,
    [string] $Repository,
    [ValidatePattern('^[0-9a-f]{40}$')]
    [string] $Revision,
    [switch] $ExistingOnly,
    [switch] $AllowOpenIssues,
    [switch] $AsJson
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

if ($ExistingOnly -and (-not $Revision -or -not $Repository)) {
    throw '-ExistingOnly requires both -Revision and -Repository.'
}

$trimmedMilestone = $Milestone.Trim()
$semVerPattern = '^v?(?<version>(?:0|[1-9]\d*)\.(?:0|[1-9]\d*)\.(?:0|[1-9]\d*)(?:-(?:0|[1-9]\d*|\d*[A-Za-z-][0-9A-Za-z-]*)(?:\.(?:0|[1-9]\d*|\d*[A-Za-z-][0-9A-Za-z-]*))*)?)$'
if ($trimmedMilestone -cnotmatch $semVerPattern) {
    throw "Milestone '$Milestone' does not use a valid SemVer X.Y.Z version."
}

$version = $Matches['version']
$tag = "v$version"
$isPrerelease = $version.Contains('-')

$milestoneNumber = $null
$milestoneTitle = $trimmedMilestone

if ($Repository) {
    $milestonesResponse = gh api --paginate --slurp "repos/$Repository/milestones?state=all&per_page=100"
    if ($LASTEXITCODE -ne 0) { throw 'Could not read repository milestones.' }
    $milestonePages = ConvertFrom-Json -InputObject ($milestonesResponse -join "`n") -NoEnumerate
    if ($milestonePages -isnot [array]) { throw 'Invalid paginated milestone response.' }

    $milestones = @(
        foreach ($page in $milestonePages) {
            if ($page -isnot [array]) { throw 'Invalid paginated milestone response.' }
            foreach ($item in $page) {
                if ($null -eq $item.number -or $item.title -isnot [string] -or [string]::IsNullOrWhiteSpace($item.title) -or $null -eq $item.open_issues) {
                    throw 'Invalid milestone record in paginated response.'
                }
                $item
            }
        }
    )

    $matchedMilestones = @($milestones | Where-Object { $_.title -ceq $trimmedMilestone })
    if ($matchedMilestones.Count -eq 0) {
        throw "Milestone '$trimmedMilestone' was not found in repository '$Repository'."
    }
    if ($matchedMilestones.Count -gt 1) {
        throw "Multiple milestones matched '$trimmedMilestone' in repository '$Repository'."
    }

    $matchedMilestone = $matchedMilestones[0]
    $milestoneNumber = [int]$matchedMilestone.number
    $milestoneTitle = [string]$matchedMilestone.title

    $revisionTags = if ($Revision) {
        $tags = @(git tag --points-at $Revision)
        if ($LASTEXITCODE -ne 0) { throw 'Could not inspect tags for the candidate revision.' }
        $tags
    }
    else { @() }

    $allTags = @(git tag --list)
    if ($LASTEXITCODE -ne 0) { throw 'Could not inspect repository tags.' }

    $releasesResponse = gh api --paginate --slurp "repos/$Repository/releases?per_page=100"
    if ($LASTEXITCODE -ne 0) { throw 'Could not read repository releases.' }
    $releasePages = ConvertFrom-Json -InputObject ($releasesResponse -join "`n") -NoEnumerate
    if ($releasePages -isnot [array]) { throw 'Invalid paginated release response.' }

    $releases = @(
        foreach ($page in $releasePages) {
            if ($page -isnot [array]) { throw 'Invalid paginated release response.' }
            foreach ($release in $page) {
                if ($release.tag_name -isnot [string] -or [string]::IsNullOrWhiteSpace($release.tag_name) -or
                    $release.draft -isnot [bool] -or
                    ($Revision -and ($release.target_commitish -isnot [string] -or [string]::IsNullOrWhiteSpace($release.target_commitish)))) {
                    throw 'Invalid release record in paginated response.'
                }
                $release
            }
        }
    )

    $matchingReleases = @($releases | Where-Object { $_.tag_name -ceq $tag })
    if ($matchingReleases.Count -gt 1) {
        throw "Multiple releases use the same tag '$tag'."
    }

    $tagExists = $tag -cin $allTags
    $tagPointsAtRevision = [bool]($Revision -and ($tag -cin $revisionTags))

    if ($tagExists -and -not $tagPointsAtRevision) {
        throw "Release tag '$tag' already exists on a different revision."
    }

    if ($matchingReleases.Count -eq 1) {
        $existingRelease = $matchingReleases[0]
        if ($existingRelease.draft -eq $true) {
            if ($Revision -and -not $tagPointsAtRevision -and $existingRelease.target_commitish -cne $Revision) {
                throw "Existing draft release '$tag' targets a different revision."
            }
        }
        elseif (-not $tagPointsAtRevision) {
            throw "Published release '$tag' already exists for a different revision."
        }
    }

    if ($ExistingOnly) {
        if ($matchingReleases.Count -eq 0 -and -not $tagPointsAtRevision) {
            return
        }
    }
    elseif (-not $AllowOpenIssues -and -not $tagPointsAtRevision -and $matchingReleases.Count -eq 0 -and [int]$matchedMilestone.open_issues -gt 0) {
        throw "Milestone '$trimmedMilestone' still has $($matchedMilestone.open_issues) open issue(s). Close them or re-run with -AllowOpenIssues."
    }
}

if ($AsJson) {
    return ([ordered]@{
        version = $version
        tag = $tag
        milestoneNumber = $milestoneNumber
        milestoneTitle = $milestoneTitle
        prerelease = $isPrerelease
    } | ConvertTo-Json -Compress)
}

return $version
