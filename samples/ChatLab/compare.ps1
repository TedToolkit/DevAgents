#Requires -Version 7.2
[CmdletBinding()]
param(
    [ValidateRange(1, 20)] [int] $Rounds = 5,
    [string] $Output = (Join-Path $PSScriptRoot "../../artifacts/chat-comparison-$([guid]::NewGuid().ToString('N'))")
)

$ErrorActionPreference = 'Stop'
$Output = [IO.Path]::GetFullPath($Output)
if (Test-Path -LiteralPath $Output) { throw "Choose an unused output directory." }
[void][IO.Directory]::CreateDirectory($Output)
Write-Host "Evidence in $Output"

$targets = @{
    Avalonia = @('AvaloniaChatProbe/AvaloniaChatProbe.dll', '--profile')
    SDL = @('ImGuiChat/DevAgents.ImGuiChat.dll', '--profile')
    Driver = @('ImGuiChat/DevAgents.ImGuiChat.dll', '--driver')
}

$sizes = foreach ($project in 'AvaloniaChatProbe','ImGuiChat') {
    $path = Join-Path $Output $project
    dotnet publish "$PSScriptRoot/../$project" -c Release -r win-x64 --self-contained false -p:DebugType=None -o $path | Out-Host
    if ($LASTEXITCODE) { throw "Publish failed for $project" }
    $files = Get-ChildItem $path -File -Recurse | Where-Object Extension -ne '.pdb'
    [pscustomobject]@{ Project = $project; Bytes = ($files | Measure-Object Length -Sum).Sum }
}
$sizes | Export-Csv "$Output/sizes.csv"
dotnet "$Output/ImGuiChat/DevAgents.ImGuiChat.dll" --measure | Tee-Object -FilePath "$Output/scopes.txt"
if ($LASTEXITCODE) { throw 'Scope probe failed.' }

$baseline = $null
$all = foreach ($round in 1..$Rounds) {
    $order = if ($round % 2) { 'Avalonia','SDL','Driver' } else { 'Driver','SDL','Avalonia' }
    foreach ($target in $order) {
        Write-Host "Round $round / $target"
        $destination = Join-Path $Output "$round-$target"
        $dll, $mode = $targets[$target]
        dotnet "$Output/$dll" $mode $destination
        if ($LASTEXITCODE) { throw "Profile failed for $target" }
        $records = Import-Csv "$destination/frames.csv"
        $sequence = ($records | ForEach-Object { "$($_.phase),$($_.step),$($_.messages),$($_.tail_chars)" }) -join '|'
        if ($null -eq $baseline) { $baseline = $sequence }
        if ($sequence -ne $baseline) { throw "Different message sequence for $target" }
        foreach ($row in $records) {
            $row | Select-Object @{n='target';e={$target}},@{n='round';e={$round}},*
        }
    }
}
$all | Export-Csv "$Output/all.csv"

function Get-Percentile([double[]]$Values, [double]$Fraction) {
    $ordered = $Values | Sort-Object
    $ordered[[math]::Ceiling($ordered.Count * $Fraction) - 1]
}

$summary = foreach ($group in ($all | Group-Object target,phase)) {
    $rows = $group.Group
    [pscustomobject]@{
        Target = $rows[0].target
        Phase = $rows[0].phase
        Count = $rows.Count
        PrepMedianUs = Get-Percentile $rows.prepare_us 0.5
        PrepP95Us = Get-Percentile $rows.prepare_us 0.95
        MedianUs = Get-Percentile $rows.elapsed_us 0.5
        P95Us = Get-Percentile $rows.elapsed_us 0.95
        MeanBytes = [math]::Round(($rows | Measure-Object thread_bytes -Average).Average)
    }
}
$summary | Export-Csv "$Output/summary.csv"
$summary | Format-Table
