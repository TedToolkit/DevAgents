#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $BaselineDesktop,
    [Parameter(Mandatory)] [string] $OutputDirectory,
    [ValidateRange(1, 20)] [int] $Pairs = 3,
    [switch] $LargeLists,
    [switch] $ComplexLists,
    [switch] $IndependentInput
)

$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw 'Run in an interactive Windows desktop session.' }
if ($LargeLists -and $ComplexLists) { throw 'Select only one list scenario.' }
if ($IndependentInput -and !$ComplexLists) { throw 'Independent input requires -ComplexLists.' }
$method = if ($IndependentInput) { 'MeasureIndependentInputAsync' }
          elseif ($ComplexLists) { 'MeasureComplexListsAsync' }
          elseif ($LargeLists) { 'MeasureLargeListsAsync' }
          else { 'MeasureDesktopAsync' }
$source = Join-Path $PSScriptRoot '../tests/DevAgents.Tests/bin/Release/net11.0'
$baseline = Get-Item -LiteralPath $BaselineDesktop
if ($baseline.Name -ne 'DevAgents.Desktop.dll') { throw 'Supply a compatible baseline DevAgents.Desktop.dll.' }
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Use a fresh output directory for each comparison.' }
$root = (New-Item -ItemType Directory -Path $OutputDirectory).FullName
$builds = 'baseline', 'candidate'
foreach ($build in $builds) {
    $folder = New-Item -ItemType Directory -Path (Join-Path $root $build)
    Get-ChildItem -LiteralPath $source | Where-Object Name -ne TestResults |
        Copy-Item -Destination $folder.FullName -Recurse
    if ($build -eq 'baseline') { Copy-Item -LiteralPath $baseline.FullName -Destination $folder.FullName -Force }
    Get-FileHash -LiteralPath (Join-Path $folder.FullName 'DevAgents.Desktop.dll'), (Join-Path $folder.FullName 'DevAgents.Tests.dll') |
        Select-Object @{ n = 'build'; e = { $build } }, @{ n = 'file'; e = { Split-Path $_.Path -Leaf } }, Hash |
        Export-Csv (Join-Path $root 'builds.csv') -Append
}

for ($pair = 1; $pair -le $Pairs; $pair++) {
    $order = if ($pair % 2) { $builds } else { $builds[1, 0] }
    foreach ($build in $order) {
        $directory = Join-Path $root $build
        $log = Join-Path $root "$pair-$build.log"
        $test = Join-Path $directory 'DevAgents.Tests.dll'
        Write-Host "Running pair $pair ($build)"
        # An in-app timeout cannot resume on a blocked dispatcher. Bound the isolated test process externally.
        $probe = Start-Process dotnet -ArgumentList @(
            ('"{0}"' -f $test), '--treenode-filter', "/*/*/DesktopInteractionProbe/$method", '--minimum-expected-tests', '1'
        ) -RedirectStandardOutput $log -RedirectStandardError "$log.err" -WindowStyle Hidden -PassThru
        try {
            if (!$probe.WaitForExit(180000)) {
                $probe.Kill($true)
                throw "Native probe timed out. See $log, $log.err and partial samples under $directory/TestResults."
            }
            if ($probe.ExitCode) { throw "Probe failed. See $log, $log.err and partial samples under $directory/TestResults." }
        }
        finally {
            $probe.Dispose()
        }
        $run = Get-ChildItem (Join-Path $directory 'TestResults') -Directory -Filter 'desktop-*' |
            Sort-Object LastWriteTime -Descending | Select-Object -First 1
        if (!$run) { throw "Missing probe output. See $log." }
        Copy-Item -LiteralPath $run.FullName -Destination (Join-Path $root "$pair-$build") -Recurse
        $samples = Import-Csv (Join-Path $run.FullName 'samples.csv')
        if (!$samples -or ($samples | Where-Object outcome -ne 'ok')) { throw "Incomplete samples. See $log." }
        $samples | Select-Object @{ n = 'build'; e = { $build } }, @{ n = 'process'; e = { $pair } }, * |
            Export-Csv (Join-Path $root 'samples.csv') -Append -UseQuotes AsNeeded
    }
}
& (Join-Path $PSScriptRoot 'summarize-desktop.ps1') -RunDirectory $root
Write-Host "Saved samples, summaries, startup phases, row counts and captures under $root."
