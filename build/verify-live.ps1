# This explicit entry point uses the signed-in Codex account for two model turns.
# Do not invoke it from the default verification script or CI.
#Requires -Version 7.2
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$repository = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repository 'tests/DevAgents.LiveTests/DevAgents.LiveTests.csproj'
$results = Join-Path $repository "artifacts/live-tests/$([guid]::NewGuid().ToString('N'))"
$report = Join-Path $results 'live.trx'
Write-Host "Live Codex evidence at $results"
dotnet build $project -c Release
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$start = [Diagnostics.ProcessStartInfo]::new()
$start.FileName = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
$start.WorkingDirectory = $repository
$start.UseShellExecute = $false
$start.Environment['DEVAGENTS_RUN_LIVE_CODEX'] = '1'
foreach ($argument in @(
    'run', '--project', $project, '-c', 'Release', '--no-build', '--',
    '--treenode-filter', '/*/*/CodexLiveTests/*', '--maximum-parallel-tests', '1',
    '--minimum-expected-tests', '2', '--zero-tests-policy', 'strict',
    '--report-trx', '--report-trx-filename', 'live.trx', '--results-directory', $results
)) {
    $start.ArgumentList.Add($argument)
}

$process = [Diagnostics.Process]::Start($start)
try {
    $process.WaitForExit()
    if ($process.ExitCode -ne 0) { exit $process.ExitCode }
}
finally {
    $process.Dispose()
}

[xml]$trx = Get-Content -LiteralPath $report -Raw
$cases = @($trx.TestRun.Results.UnitTestResult)
if ($cases.Count -ne 2 -or @($cases | Where-Object outcome -ne 'Passed').Count -ne 0) {
    throw 'Both live Codex turns must execute and pass. Check live.trx for skipped or missing tests.'
}
Write-Host 'Passed both live Codex checks.'
