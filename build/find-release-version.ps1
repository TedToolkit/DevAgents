#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $Repository,
    [Parameter(Mandatory)]
    [ValidatePattern('^[0-9a-f]{40}$')]
    [string] $Revision
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$revisionTags = @(git tag --points-at $Revision)
if ($LASTEXITCODE -ne 0) { throw 'Could not inspect tags for the candidate revision.' }
$allTags = @(git tag --list)
if ($LASTEXITCODE -ne 0) { throw 'Could not inspect repository tags.' }

# Include unpublished drafts so retries resume their previously selected version.
$response = gh api --paginate --slurp "repos/$Repository/releases?per_page=100"
if ($LASTEXITCODE -ne 0) { throw 'Could not read repository releases.' }
$pages = ConvertFrom-Json -InputObject ($response -join "`n") -NoEnumerate
if ($pages -isnot [array]) { throw 'Invalid paginated release response.' }

$matchingVersions = @(
    foreach ($page in $pages) {
        if ($page -isnot [array]) { throw 'Invalid paginated release response.' }
        foreach ($release in $page) {
            if ($release.tag_name -isnot [string] -or [string]::IsNullOrWhiteSpace($release.tag_name) -or
                $release.draft -isnot [bool] -or $release.target_commitish -isnot [string] -or
                [string]::IsNullOrWhiteSpace($release.target_commitish)) {
                throw 'Invalid release record in paginated response.'
            }
            $tag = [string]$release.tag_name
            if ($release.prerelease -eq $true -or $tag -cmatch '-') { continue }
            if ($tag -cnotin $revisionTags) {
                if (-not $release.draft -or $release.target_commitish -cne $Revision) { continue }
                if ($tag -cin $allTags) { throw "Draft release tag '$tag' targets a different revision." }
            }
            $tag
        }
    }
)

if ($matchingVersions.Count -gt 1) {
    throw 'Multiple releases refer to the candidate revision.'
}
if ($matchingVersions.Count -eq 1 -and $matchingVersions[0] -cnotmatch '^\d{4}\.\d{1,2}\.\d{1,2}\.\d+$') {
    throw "Existing release '$($matchingVersions[0])' does not use the daily version convention."
}
$matchingVersions
