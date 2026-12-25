#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string[]] $Arguments,
    [ValidateRange(1, 20)]
    [int] $MaxAttempts = 5,
    [ValidateRange(0, 60000)]
    [int] $InitialDelayMilliseconds = 2000,
    [string] $CleanupPath = ''
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

for ($attempt = 1; $attempt -le $MaxAttempts; $attempt++) {
    if ($attempt -gt 1 -and $CleanupPath -and [IO.File]::Exists($CleanupPath)) {
        Remove-Item -LiteralPath $CleanupPath -Force
    }

    $global:LASTEXITCODE = 0
    $output = (& hdiutil @Arguments 2>&1 | ForEach-Object { $_.ToString() } | Where-Object { $_.Trim() }) -join "`n"
    $exitCode = [int]$LASTEXITCODE
    if ($exitCode -eq 0) {
        if ($output) { Write-Host $output }
        return
    }

    if ($attempt -lt $MaxAttempts -and $output -match '(?i)resource busy|temporarily unavailable|device not configured') {
        $delayMs = $InitialDelayMilliseconds * $attempt
        Write-Warning "hdiutil $($Arguments[0]) failed ($attempt/$MaxAttempts, exit $exitCode): $output. Retrying in ${delayMs}ms..."
        if ($delayMs -gt 0) { Start-Sleep -Milliseconds $delayMs }
        continue
    }

    throw "hdiutil $($Arguments[0]) failed with exit code $exitCode after $attempt attempt(s)$(if ($output) { ": $output" })"
}
