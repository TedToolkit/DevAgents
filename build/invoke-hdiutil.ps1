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
$subcommand = $Arguments[0]

for ($attempt = 1; $attempt -le $MaxAttempts; $attempt++) {
    if ($attempt -gt 1 -and -not [string]::IsNullOrWhiteSpace($CleanupPath) -and [IO.File]::Exists($CleanupPath)) {
        Remove-Item -LiteralPath $CleanupPath -Force
    }

    $global:LASTEXITCODE = 0
    $previousErrorActionPreference = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $outputLines = @(& hdiutil @Arguments 2>&1 | ForEach-Object { $_.ToString() })
        $exitCode = if ($null -eq $LASTEXITCODE) { 0 } else { [int]$LASTEXITCODE }
    }
    finally {
        $ErrorActionPreference = $previousErrorActionPreference
    }

    if ($exitCode -eq 0) {
        foreach ($line in $outputLines) {
            if (-not [string]::IsNullOrWhiteSpace($line)) {
                Write-Host $line
            }
        }
        return
    }

    $combinedOutput = ($outputLines -join [Environment]::NewLine).Trim()
    $isTransient = $combinedOutput -match '(?i)(resource busy|temporarily unavailable|device not configured)'
    if ($isTransient -and $attempt -lt $MaxAttempts) {
        $delayMs = $InitialDelayMilliseconds * $attempt
        Write-Warning "hdiutil $subcommand failed on attempt $attempt/$MaxAttempts (exit code $exitCode): $combinedOutput. Retrying in ${delayMs}ms..."
        if ($delayMs -gt 0) {
            Start-Sleep -Milliseconds $delayMs
        }
        continue
    }

    $detail = if ($combinedOutput) { ": $combinedOutput" } else { '' }
    throw "hdiutil $subcommand failed with exit code $exitCode after $attempt attempt(s)$detail"
}
