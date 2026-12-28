#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $RunDirectory
)

$ErrorActionPreference = 'Stop'
$source = Join-Path $RunDirectory 'samples.csv'
$samples = Import-Csv -LiteralPath $source
if (!$samples -or ($samples | Where-Object outcome -ne 'ok')) {
    throw 'Expected successful native samples. Inspect the process logs and partial runs first.'
}
$processes = @($samples | Select-Object -ExpandProperty process -Unique)
$actions = $samples | Group-Object interaction
$series = foreach ($action in $actions) {
    $expected = $null
    foreach ($build in 'baseline', 'candidate') {
        foreach ($id in $processes) {
            $group = @($action.Group.Where({ $_.build -eq $build -and $_.process -eq $id }))
            $passes = $group | Group-Object iteration
            $counts = ($passes | ForEach-Object { "$($_.Name)=$($_.Count)" }) -join ','
            if (!$group.Count -or ($expected -and $counts -ne $expected)) {
                throw "Unmatched samples for $($action.Name) in $build process $id."
            }
            $expected = $counts
            [pscustomobject]@{
                interaction = $action.Name
                build = $build
                process = $id
                actionsPerPass = $passes[0].Count
                elapsedMs = $group.elapsedMs -join ' '
                dispatchMs = $group.dispatchMs -join ' '
            }
        }
    }
}

$summary = foreach ($action in $actions) {
    foreach ($build in 'baseline', 'candidate') {
        foreach ($phase in 'first', 'repeat') {
            $rows = $action.Group.Where({ $_.build -eq $build -and (($_.iteration -eq '1') -eq ($phase -eq 'first')) })
            if (!$rows.Count) { continue }
            $times = @($rows | ForEach-Object { [double]::Parse($_.elapsedMs, [cultureinfo]::InvariantCulture) } | Sort-Object)
            $middle = [int][Math]::Floor($times.Count / 2)
            $median = ($times[$middle] + $times[$times.Count - 1 - $middle]) / 2
            [pscustomobject]@{
                interaction = $action.Name
                build = $build
                phase = $phase
                count = $times.Count
                medianMs = $median.ToString('0.####', [cultureinfo]::InvariantCulture)
                minMs = $times[0].ToString([cultureinfo]::InvariantCulture)
                maxMs = $times[-1].ToString([cultureinfo]::InvariantCulture)
                over50Ms = $times.Where({ $_ -gt 50 }).Count
            }
        }
    }
}

$series | Export-Csv (Join-Path $RunDirectory 'series.csv') -UseQuotes AsNeeded
$summary | Export-Csv (Join-Path $RunDirectory 'summary.csv') -UseQuotes AsNeeded
