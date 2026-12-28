#Requires -Version 7.0
[CmdletBinding()]
param(
    [string] $Milestone = '',
    [string] $Repository,
    [ValidatePattern('^[0-9a-f]{40}$')]
    [string] $Revision,
    [string] $TargetBranch = 'main',
    [switch] $ExistingOnly,
    [switch] $AllowOpenIssues,
    [switch] $Nightly,
    [string] $DateUtc = '',
    [switch] $AsJson
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

if ($ExistingOnly -and (-not $Revision -or -not $Repository)) {
    throw '-ExistingOnly requires both -Revision and -Repository.'
}

if ($Nightly -and $ExistingOnly) {
    throw '-Nightly cannot be combined with -ExistingOnly.'
}

if ($Nightly -and -not $Repository) {
    throw '-Nightly requires -Repository.'
}

if (-not $Nightly -and [string]::IsNullOrWhiteSpace($Milestone) -and (-not $Repository -or -not $Revision)) {
    throw '-Milestone is required unless both -Repository and -Revision are provided.'
}

$semVerPattern = '^v?(?<version>(?:0|[1-9]\d*)\.(?:0|[1-9]\d*)\.(?:0|[1-9]\d*)(?:-(?:0|[1-9]\d*|\d*[A-Za-z-][0-9A-Za-z-]*)(?:\.(?:0|[1-9]\d*|\d*[A-Za-z-][0-9A-Za-z-]*))*)?)$'

function Get-LowestOpenSemVerMilestone {
    param([object[]] $MilestoneList)

    $sortPattern = '^v?(?<major>0|[1-9]\d*)\.(?<minor>0|[1-9]\d*)\.(?<patch>0|[1-9]\d*)(?:-(?<pre>.+))?$'
    $candidates = foreach ($item in $MilestoneList) {
        if ($item.state -ceq 'open' -and $item.title.Trim() -cmatch $sortPattern) {
            [PSCustomObject]@{
                Item = $item
                Major = [int]$Matches['major']
                Minor = [int]$Matches['minor']
                Patch = [int]$Matches['patch']
                IsStable = [string]::IsNullOrEmpty($Matches['pre'])
                Pre = if ($Matches['pre']) { $Matches['pre'] } else { '' }
            }
        }
    }

    $sorted = @($candidates | Sort-Object Major, Minor, Patch, IsStable, Pre)
    if ($sorted.Count -gt 0) {
        return $sorted[0].Item
    }

    return $null
}

$milestones = @()
$releases = @()
$tagsOnRevision = @()
$repoAllTags = @()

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

    $tagsOnRevision = if ($Revision) {
        $tags = @(git tag --points-at $Revision)
        if ($LASTEXITCODE -ne 0) { throw 'Could not inspect tags for the candidate revision.' }
        $tags
    }
    else { @() }

    $repoAllTags = @(git tag --list)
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
}

if ($Nightly) {
    $milestoneNumber = $null
    $milestoneTitle = $null
    $coreVersion = $null

    $trimmedInput = $Milestone.Trim()
    if (-not [string]::IsNullOrWhiteSpace($trimmedInput)) {
        if ($trimmedInput -cnotmatch $semVerPattern) {
            throw "Milestone '$trimmedInput' does not use a valid SemVer X.Y.Z version."
        }
        $coreVersion = ($Matches['version'].Split('-', 2))[0]

        $matchedMilestones = @($milestones | Where-Object { $_.title.Trim() -ceq $trimmedInput })
        if ($matchedMilestones.Count -eq 0) {
            throw "Milestone '$trimmedInput' was not found in repository '$Repository'."
        }
        if ($matchedMilestones.Count -gt 1) {
            throw "Multiple milestones matched '$trimmedInput' in repository '$Repository'."
        }

        $milestoneNumber = [int]$matchedMilestones[0].number
        $milestoneTitle = [string]$matchedMilestones[0].title
    }
    else {
        $lowestOpen = Get-LowestOpenSemVerMilestone -MilestoneList $milestones
        if ($null -ne $lowestOpen) {
            $milestoneNumber = [int]$lowestOpen.number
            $milestoneTitle = [string]$lowestOpen.title
            $null = $milestoneTitle.Trim() -cmatch $semVerPattern
            $coreVersion = ($Matches['version'].Split('-', 2))[0]
        }
        else {
            $repoRoot = [IO.Directory]::GetParent($PSScriptRoot).FullName
            $propsPath = Join-Path $repoRoot 'Directory.Build.props'
            if (-not (Test-Path -LiteralPath $propsPath)) {
                throw 'No open SemVer Milestone was found and Directory.Build.props does not exist.'
            }
            $props = [xml](Get-Content -LiteralPath $propsPath -Raw)
            $propsVersion = ([string]$props.Project.PropertyGroup.Version).Trim()
            if ($propsVersion -cnotmatch $semVerPattern) {
                throw "Directory.Build.props Version '$propsVersion' does not use a valid SemVer X.Y.Z version."
            }
            $coreVersion = ($Matches['version'].Split('-', 2))[0]
        }
    }

    $effectiveDate = [DateTimeOffset]::UtcNow
    if (-not [string]::IsNullOrWhiteSpace($DateUtc)) {
        $parsedDate = [DateTimeOffset]::MinValue
        [string[]] $formats = @('yyyy-MM-dd', 'yyyyMMdd')
        if (-not [DateTimeOffset]::TryParseExact(
                $DateUtc.Trim(),
                $formats,
                [Globalization.CultureInfo]::InvariantCulture,
                [Globalization.DateTimeStyles]::AssumeUniversal -bor [Globalization.DateTimeStyles]::AdjustToUniversal,
                [ref]$parsedDate)) {
            throw "Invalid -DateUtc value '$DateUtc'. Expected yyyy-MM-dd or yyyyMMdd."
        }
        $effectiveDate = $parsedDate
    }

    $dateStamp = $effectiveDate.ToString('yyyyMMdd', [Globalization.CultureInfo]::InvariantCulture)
    $nightlyTagPattern = "^$([regex]::Escape($coreVersion))-nightly\.$dateStamp\.(?<seq>[1-9]\d*)$"
    $maxSeq = 0
    $existingTagNames = @($repoAllTags) + @($releases | ForEach-Object { $_.tag_name })
    foreach ($existingName in $existingTagNames) {
        if ($existingName -cmatch $nightlyTagPattern) {
            $seq = [int]$Matches['seq']
            if ($seq -gt $maxSeq) {
                $maxSeq = $seq
            }
        }
    }

    $version = "$coreVersion-nightly.$dateStamp.$($maxSeq + 1)"
    if ($AsJson) {
        return ([ordered]@{
            version = $version
            tag = $version
            milestoneNumber = $milestoneNumber
            milestoneTitle = $milestoneTitle
            prerelease = $true
            pullRequestNumber = $null
        } | ConvertTo-Json -Compress)
    }

    return $version
}

$trimmedMilestone = $Milestone.Trim()
$pullRequestNumber = $null

if ($Repository -and $Revision -and ([string]::IsNullOrWhiteSpace($trimmedMilestone) -or $AsJson)) {
    $pullsResponse = gh api --paginate --slurp "repos/$Repository/commits/$Revision/pulls?per_page=100"
    if ($LASTEXITCODE -ne 0) { throw 'Could not read pull requests associated with the candidate revision.' }
    $pullPages = ConvertFrom-Json -InputObject ($pullsResponse -join "`n") -NoEnumerate
    if ($pullPages -isnot [array]) { throw 'Invalid paginated pull requests response.' }

    $pulls = @(
        foreach ($page in $pullPages) {
            if ($page -isnot [array]) { throw 'Invalid paginated pull requests response.' }
            foreach ($pr in $page) {
                $pr
            }
        }
    )

    $mergedTargetPrs = @(
        $pulls | Where-Object {
            $null -ne $_.base -and
            $_.base.ref -ceq $TargetBranch -and
            $null -ne $_.merged_at
        }
    )

    $exactMergePrs = @($mergedTargetPrs | Where-Object { $_.merge_commit_sha -ceq $Revision })
    $candidatePrs = if ($exactMergePrs.Count -gt 0) { $exactMergePrs } else { $mergedTargetPrs }

    if ($candidatePrs.Count -ge 1) {
        $pullRequestNumber = [int]$candidatePrs[0].number
    }

    if ([string]::IsNullOrWhiteSpace($trimmedMilestone)) {
        $prMilestoneTitles = @(
            $candidatePrs |
                Where-Object { $null -ne $_.milestone -and $_.milestone.title -is [string] -and -not [string]::IsNullOrWhiteSpace($_.milestone.title) } |
                ForEach-Object { $_.milestone.title.Trim() } |
                Select-Object -Unique
        )

        if ($prMilestoneTitles.Count -gt 1) {
            throw "Multiple merged pull requests targeting '$TargetBranch' specify conflicting milestones: $($prMilestoneTitles -join ', ')."
        }
        elseif ($prMilestoneTitles.Count -eq 1) {
            $trimmedMilestone = $prMilestoneTitles[0]
        }
        else {
            # Fallback to an existing SemVer tag pointing at Revision (idempotent retry).
            $semVerRevisionTags = @($tagsOnRevision | Where-Object { $_ -cmatch $semVerPattern })
            if ($semVerRevisionTags.Count -eq 1 -and $semVerRevisionTags[0] -cmatch $semVerPattern) {
                $tagSemVer = $Matches['version']
                $tagMatchedMilestones = @(
                    $milestones | Where-Object { ($_.title.Trim() -replace '^v', '') -ceq $tagSemVer }
                )
                if ($tagMatchedMilestones.Count -eq 1) {
                    $trimmedMilestone = $tagMatchedMilestones[0].title.Trim()
                }
            }

            # Fallback when there is exactly one open SemVer Milestone in the repository.
            if ([string]::IsNullOrWhiteSpace($trimmedMilestone)) {
                $openSemVerMilestones = @(
                    $milestones | Where-Object { $_.state -ceq 'open' -and $_.title.Trim() -cmatch $semVerPattern }
                )
                if ($openSemVerMilestones.Count -eq 1) {
                    $trimmedMilestone = $openSemVerMilestones[0].title.Trim()
                }
            }
        }

        if ([string]::IsNullOrWhiteSpace($trimmedMilestone)) {
            throw "Could not infer a SemVer Milestone for revision '$Revision'. Assign a SemVer Milestone (e.g. 0.1.0) to the pull request merged into '$TargetBranch', or re-run the release workflow with an explicit milestone input."
        }
    }
}

if ($trimmedMilestone -cnotmatch $semVerPattern) {
    throw "Milestone '$trimmedMilestone' does not use a valid SemVer X.Y.Z version."
}

$version = $Matches['version']
$tag = "v$version"
$isPrerelease = $version.Contains('-')

$milestoneNumber = $null
$milestoneTitle = $trimmedMilestone

if ($Repository) {
    $matchedMilestones = @($milestones | Where-Object { $_.title.Trim() -ceq $trimmedMilestone })
    if ($matchedMilestones.Count -eq 0) {
        throw "Milestone '$trimmedMilestone' was not found in repository '$Repository'."
    }
    if ($matchedMilestones.Count -gt 1) {
        throw "Multiple milestones matched '$trimmedMilestone' in repository '$Repository'."
    }

    $matchedMilestone = $matchedMilestones[0]
    $milestoneNumber = [int]$matchedMilestone.number
    $milestoneTitle = [string]$matchedMilestone.title

    $matchingReleases = @($releases | Where-Object { $_.tag_name -ceq $tag })
    if ($matchingReleases.Count -gt 1) {
        throw "Multiple releases use the same tag '$tag'."
    }

    $tagExists = $tag -cin $repoAllTags
    $tagPointsAtRevision = [bool]($Revision -and ($tag -cin $tagsOnRevision))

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
        $openItemsResponse = gh api --paginate --slurp "repos/$Repository/issues?milestone=$milestoneNumber&state=open&per_page=100"
        if ($LASTEXITCODE -ne 0) { throw 'Could not read open issues for milestone.' }
        $openItemPages = ConvertFrom-Json -InputObject ($openItemsResponse -join "`n") -NoEnumerate
        if ($openItemPages -isnot [array]) { throw 'Invalid paginated open issues response.' }

        $openIssueCount = 0
        foreach ($page in $openItemPages) {
            if ($page -isnot [array]) { throw 'Invalid paginated open issues response.' }
            foreach ($item in $page) {
                if ($null -eq $item.PSObject.Properties['pull_request'] -or $null -eq $item.pull_request) {
                    $openIssueCount++
                }
            }
        }

        if ($openIssueCount -gt 0) {
            throw "Milestone '$trimmedMilestone' still has $openIssueCount open issue(s). Close them or re-run with -AllowOpenIssues."
        }
    }
}

if ($AsJson) {
    return ([ordered]@{
        version = $version
        tag = $tag
        milestoneNumber = $milestoneNumber
        milestoneTitle = $milestoneTitle
        prerelease = $isPrerelease
        pullRequestNumber = $pullRequestNumber
    } | ConvertTo-Json -Compress)
}

return $version
