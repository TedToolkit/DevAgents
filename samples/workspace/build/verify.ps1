$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot '../tests/Items.Tests.ps1')
Write-Output 'Item checks passed.'
