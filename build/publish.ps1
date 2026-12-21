#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateSet('win-x64', 'linux-x64', 'osx-arm64', 'osx-x64')]
    [string] $RuntimeIdentifier,
    [ValidatePattern('^\d+\.\d+\.\d+\.\d+$')]
    [string] $Version = '0.1.0.0',
    [Parameter(Mandatory)]
    [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$platform = if ($IsWindows) { 'win' } elseif ($IsLinux) { 'linux' } elseif ($IsMacOS) { 'osx' }
$architecture = [Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString().ToLowerInvariant()
if ($RuntimeIdentifier -ne "$platform-$architecture") {
    throw "Publishing and smoke-testing $RuntimeIdentifier requires a matching native runner."
}

$repository = [IO.Directory]::GetParent($PSScriptRoot).FullName
$output = [IO.Path]::GetFullPath($OutputDirectory, $repository)
[void][IO.Directory]::CreateDirectory($output)
if (@([IO.Directory]::EnumerateFileSystemEntries($output)).Count -ne 0) {
    throw "Publish output directory is not empty: $output"
}

$project = Join-Path $repository 'src/TedToolkit.DevAgents/TedToolkit.DevAgents.csproj'
$stage = Join-Path $output '.stage'
$publish = Join-Path $stage 'publish'
$package = Join-Path $stage 'package'
$smoke = Join-Path $stage 'smoke'
$assetName = "DevAgents-$Version-$RuntimeIdentifier"
$licenses = @((Join-Path $repository 'COPYING'), (Join-Path $repository 'COPYING.LESSER'))

function Test-ApplicationVersion([string] $Executable) {
    $previousExtractionDirectory = $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR
    $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR = Join-Path $stage ([guid]::NewGuid().ToString('N'))
    try {
        $actualVersion = & $Executable --version
        if ($LASTEXITCODE -ne 0 -or $actualVersion -ne $Version) {
            throw "Published executable reported '$actualVersion', expected '$Version'."
        }
    }
    finally {
        $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR = $previousExtractionDirectory
    }
}

[void][IO.Directory]::CreateDirectory($package)
[void][IO.Directory]::CreateDirectory($smoke)
try {
    Push-Location -LiteralPath $repository
    try {
        dotnet publish $project -c Release -r $RuntimeIdentifier --self-contained true `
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

    $publishedFile = if ($IsWindows) { 'TedToolkit.DevAgents.exe' } else { 'TedToolkit.DevAgents' }
    $executable = Join-Path $publish $publishedFile
    $files = @(Get-ChildItem -LiteralPath $publish -Force)
    $runtimeFiles = @($files | Where-Object { $_.PSIsContainer -or $_.Extension -ne '.pdb' })
    if ($runtimeFiles.Count -ne 1 -or -not [IO.File]::Exists($executable)) {
        throw "Expected a single executable in the publish directory. Found: $($files.Name -join ', ')"
    }

    Copy-Item -LiteralPath $licenses -Destination $package
    if ($IsWindows) {
        $relativeExecutable = 'DevAgents.exe'
        $asset = Join-Path $output "$assetName.exe"
        Copy-Item -LiteralPath $executable -Destination $asset
        Copy-Item -LiteralPath $licenses -Destination $output
        Test-ApplicationVersion $asset
    }
    elseif ($IsMacOS) {
        $app = Join-Path $package 'DevAgents.app'
        $contents = Join-Path $app 'Contents'
        $relativeExecutable = 'DevAgents.app/Contents/MacOS/DevAgents'
        [void][IO.Directory]::CreateDirectory((Join-Path $contents 'MacOS'))
        $shortVersion = ([version]$Version).ToString(3)
        $buildVersion = [Math]::Max(1, ([version]$Version).Revision)
        @"
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleIdentifier</key><string>com.tedtoolkit.devagents</string>
    <key>CFBundleName</key><string>DevAgents</string>
    <key>CFBundleDisplayName</key><string>DevAgents</string>
    <key>CFBundleExecutable</key><string>DevAgents</string>
    <key>CFBundlePackageType</key><string>APPL</string>
    <key>CFBundleShortVersionString</key><string>$shortVersion</string>
    <key>CFBundleVersion</key><string>$buildVersion</string>
    <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
"@ | Set-Content -LiteralPath (Join-Path $contents 'Info.plist') -Encoding utf8NoBOM
    }
    else {
        $relativeExecutable = 'DevAgents'
    }

    $packagedExecutable = Join-Path $package $relativeExecutable
    Move-Item -LiteralPath $executable -Destination $packagedExecutable
    if (-not $IsWindows) {
        chmod +x $packagedExecutable
        if ($LASTEXITCODE -ne 0) { throw 'Could not set executable permissions.' }
    }
    if ($IsMacOS) {
        codesign --force --sign - $app
        if ($LASTEXITCODE -ne 0) { throw 'Could not ad-hoc sign the macOS app bundle.' }
    }

    if ($IsWindows) {
        $archive = Join-Path $output "$assetName.zip"
        Compress-Archive -Path (Join-Path $package '*') -DestinationPath $archive
        Expand-Archive -LiteralPath $archive -DestinationPath $smoke
    }
    else {
        $archive = Join-Path $output "$assetName.tar.gz"
        tar -czf $archive -C $package .
        if ($LASTEXITCODE -ne 0) { throw 'Could not create archive.' }
        tar -xzf $archive -C $smoke
        if ($LASTEXITCODE -ne 0) { throw 'Could not extract archive.' }
    }

    if ($IsMacOS) {
        codesign --verify --strict (Join-Path $smoke 'DevAgents.app')
        if ($LASTEXITCODE -ne 0) { throw 'Extracted macOS app bundle has an invalid signature.' }
    }
    Test-ApplicationVersion (Join-Path $smoke $relativeExecutable)
    foreach ($license in $licenses) {
        $extracted = Join-Path $smoke ([IO.Path]::GetFileName($license))
        if (-not [IO.File]::Exists($extracted)) { throw "Archive is missing $extracted." }
    }
    Write-Host "Verified release archive: $archive"
}
finally {
    # The stage was created inside the new output directory above.
    if ([IO.Path]::GetFullPath($stage) -eq (Join-Path $output '.stage')) {
        # Windows can retain a short-lived executable handle after the smoke process exits.
        for ($attempt = 1; $attempt -le 10; $attempt++) {
            try {
                if (Test-Path -LiteralPath $stage) {
                    Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction Stop
                }
                break
            }
            catch [IO.IOException], [UnauthorizedAccessException] {
                if (-not $IsWindows -or $attempt -eq 10) {
                    throw
                }
                Start-Sleep -Milliseconds 500
            }
        }
    }
}
