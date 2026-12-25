#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $Repository,
    [ValidatePattern('^[0-9a-f]{40}$')]
    [string] $Revision,
    [switch] $ExistingOnly,
    [switch] $Nightly,
    [DateTime] $DateUtc = ([DateTimeOffset]::UtcNow.UtcDateTime)
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

if ($ExistingOnly -and -not $Revision) { throw '-ExistingOnly requires -Revision.' }
if ($Nightly -and ($Revision -or $ExistingOnly)) { throw '-Nightly cannot be combined with -Revision or -ExistingOnly.' }

$revisionTags = if ($Revision) {
    $tags = @(git tag --points-at $Revision)
    if ($LASTEXITCODE -ne 0) { throw 'Could not inspect tags for the candidate revision.' }
    $tags
} else { @() }

$allTags = @(git tag --list)
if ($LASTEXITCODE -ne 0) { throw 'Could not inspect repository tags.' }

# Include unpublished drafts so retries reuse their version and queued releases do not collide.
$response = gh api --paginate --slurp "repos/$Repository/releases?per_page=100"
if ($LASTEXITCODE -ne 0) { throw 'Could not read repository releases.' }
$pages = ConvertFrom-Json -InputObject ($response -join "`n") -NoEnumerate
if ($pages -isnot [array]) { throw 'Invalid paginated release response.' }

$releases = @(
    foreach ($page in $pages) {
        if ($page -isnot [array]) { throw 'Invalid paginated release response.' }
        foreach ($release in $page) {
            if ($release.tag_name -isnot [string] -or [string]::IsNullOrWhiteSpace($release.tag_name) -or
                ($Revision -and ($release.draft -isnot [bool] -or $release.target_commitish -isnot [string] -or
                [string]::IsNullOrWhiteSpace($release.target_commitish)))) {
                throw 'Invalid release record in paginated response.'
            }
            $release
        }
    }
)

if ($Revision) {
    $matching = @(
        foreach ($release in $releases) {
            $tag = [string]$release.tag_name
            if ($release.prerelease -eq $true -or $tag -cmatch '-') { continue }
            if ($tag -cnotin $revisionTags) {
                if (-not $release.draft -or $release.target_commitish -cne $Revision) { continue }
                if ($tag -cin $allTags) { throw "Draft release tag '$tag' targets a different revision." }
            }
            $tag
        }
    )
    if ($matching.Count -gt 1) { throw 'Multiple releases refer to the candidate revision.' }
    if ($matching.Count -eq 1) {
        if ($matching[0] -cnotmatch '^\d{4}\.\d{1,2}\.\d{1,2}\.\d+$') {
            throw "Existing release '$($matching[0])' does not use the daily version convention."
        }
        return $matching[0]
    }
    if ($ExistingOnly) { return }
}

$prefix = $DateUtc.ToString('yyyy.M.d', [Globalization.CultureInfo]::InvariantCulture)
$pattern = if ($Nightly) {
    "^$([regex]::Escape($prefix))\.(?<rev>\d+)(?:-.+)?$"
} else {
    "^$([regex]::Escape($prefix))\.(?<rev>\d+)$"
}

$candidateTags = @(
    $allTags
    foreach ($release in $releases) {
        if ($Nightly -or $release.prerelease -ne $true) { [string]$release.tag_name }
    }
)

$maxRevision = -1
foreach ($tag in $candidateTags) {
    if ($tag -is [string] -and $tag -cmatch $pattern) {
        $maxRevision = [Math]::Max($maxRevision, [int]$Matches['rev'])
    }
}

"$prefix.$($maxRevision + 1)$(if ($Nightly) { '-nightly' } else { '' })"
