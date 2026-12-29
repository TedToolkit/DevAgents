$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../src/Items.ps1')
$items = @(
    [pscustomobject]@{ Title = 'First note' }
    [pscustomobject]@{ Title = 'Another note' }
)
$titles = @(Get-ItemTitles -Items $items)
if ($titles.Count -ne 2 -or $titles[0] -cne 'First note' -or $titles[1] -cne 'Another note') {
    throw 'Expected all titles in their original order.'
}
if (@(Get-ItemTitles -Items @()).Count -ne 0) {
    throw 'An empty collection must have no titles.'
}
Write-Output 'Item checks passed.'
