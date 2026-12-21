#Requires -Version 7.0
[CmdletBinding()]
param(
    [ValidatePattern('^\d+\.\d+\.\d+\.\d+$')]
    [string] $Version = '0.1.0.0',
    [Parameter(Mandatory)]
    [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

if (-not $IsWindows -or [Runtime.InteropServices.RuntimeInformation]::OSArchitecture -ne 'X64') {
    throw 'Publishing and smoke-testing the win-x64 executable requires Windows x64.'
}

$repository = [IO.Directory]::GetParent($PSScriptRoot).FullName
$output = [IO.Path]::GetFullPath($OutputDirectory, $repository)
[void][IO.Directory]::CreateDirectory($output)
if (@([IO.Directory]::EnumerateFileSystemEntries($output)).Count -ne 0) {
    throw "Publish output directory is not empty: $output"
}

$project = Join-Path $repository 'src/TedToolkit.DevAgents/TedToolkit.DevAgents.csproj'
$publish = Join-Path $output 'publish'

Push-Location -LiteralPath $repository
try {
    dotnet publish $project -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:PublishTrimmed=false -p:DebugType=None -p:DebugSymbols=false `
        "-p:Version=$Version" -o $publish
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed with exit code $LASTEXITCODE."
    }
}
finally {
    Pop-Location
}

$executable = Join-Path $publish 'TedToolkit.DevAgents.exe'
$files = @(Get-ChildItem -LiteralPath $publish -Force)
$runtimeFiles = @($files | Where-Object { $_.PSIsContainer -or $_.Extension -ne '.pdb' })
if ($runtimeFiles.Count -ne 1 -or -not [IO.File]::Exists($executable)) {
    throw "Expected a single executable in the publish directory. Found: $($files.Name -join ', ')"
}

$asset = Join-Path $output "DevAgents-$Version-win-x64.exe"
Move-Item -LiteralPath $executable -Destination $asset
foreach ($symbol in $files | Where-Object { -not $_.PSIsContainer -and $_.Extension -eq '.pdb' }) {
    Remove-Item -LiteralPath $symbol.FullName
}
Remove-Item -LiteralPath $publish

# Execute the distributed file in isolation and verify its embedded assembly version.
$actualVersion = & $asset --version
if ($LASTEXITCODE -ne 0 -or $actualVersion -ne $Version) {
    throw "Published executable reported '$actualVersion', expected '$Version'."
}

Copy-Item -LiteralPath (Join-Path $repository 'COPYING'), (Join-Path $repository 'COPYING.LESSER') -Destination $output
Write-Host "Verified Windows release executable: $asset"
