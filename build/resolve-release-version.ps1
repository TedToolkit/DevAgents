#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $Repository,
    [DateTime] $DateUtc = ([DateTimeOffset]::UtcNow.UtcDateTime)
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$prefix = $DateUtc.ToString('yyyy.M.d', [Globalization.CultureInfo]::InvariantCulture)
$pattern = "^$([regex]::Escape($prefix))\.(?<rev>\d+)$"

$allTags = @(git tag --list)
if ($LASTEXITCODE -ne 0) { throw 'Could not inspect repository tags.' }

# Include unpublished drafts so queued or retried releases do not collide on a daily ordinal.
$response = gh api --paginate --slurp "repos/$Repository/releases?per_page=100"
if ($LASTEXITCODE -ne 0) { throw 'Could not read repository releases.' }
$pages = ConvertFrom-Json -InputObject ($response -join "`n") -NoEnumerate
if ($pages -isnot [array]) { throw 'Invalid paginated release response.' }

$maxRevision = -1
foreach ($tag in $allTags) {
    if ($tag -is [string] -and $tag -cmatch $pattern) {
        $rev = [int]$Matches['rev']
        if ($rev -gt $maxRevision) {
            $maxRevision = $rev
        }
    }
}

foreach ($page in $pages) {
    if ($page -isnot [array]) { throw 'Invalid paginated release response.' }
    foreach ($release in $page) {
        if ($release.tag_name -isnot [string] -or [string]::IsNullOrWhiteSpace($release.tag_name)) {
            throw 'Invalid release record in paginated response.'
        }
        if ($release.prerelease -eq $true) { continue }
        $tag = [string]$release.tag_name
        if ($tag -cmatch $pattern) {
            $rev = [int]$Matches['rev']
            if ($rev -gt $maxRevision) {
                $maxRevision = $rev
            }
        }
    }
}

$nextRevision = $maxRevision + 1
"$prefix.$nextRevision"
