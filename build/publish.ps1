#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateSet('win-x64', 'win-arm64', 'linux-x64', 'linux-arm64', 'osx-arm64', 'osx-x64')]
    [string] $RuntimeIdentifier,
    [ValidatePattern('^(?:0|[1-9]\d*)\.(?:0|[1-9]\d*)\.(?:0|[1-9]\d*)(?:-[0-9A-Za-z.-]+)?$')]
    [string] $Version = '0.1.0',
    [Parameter(Mandatory)]
    [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$platform = if ($IsWindows) { 'win' } elseif ($IsLinux) { 'linux' } elseif ($IsMacOS) { 'osx' }
$architecture = [Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString().ToLowerInvariant()
if ($RuntimeIdentifier -ne "$platform-$architecture" -and -not ($IsMacOS -and $RuntimeIdentifier -eq 'osx-x64')) {
    throw "Publishing and smoke-testing $RuntimeIdentifier requires a matching native runner."
}

$repository = [IO.Directory]::GetParent($PSScriptRoot).FullName
$output = [IO.Path]::GetFullPath($OutputDirectory, $repository)
[void][IO.Directory]::CreateDirectory($output)
if (@([IO.Directory]::EnumerateFileSystemEntries($output)).Count -ne 0) {
    throw "Publish output directory is not empty: $output"
}

$project = Join-Path $repository 'src/DevAgents/DevAgents.csproj'
$stage = Join-Path $output '.stage'
$publish = Join-Path $stage 'publish'
$smoke = Join-Path $stage 'smoke'
$licenses = @((Join-Path $repository 'LICENSE'))
$archSuffix = $RuntimeIdentifier.Split('-', 2)[1]
$versionSplit = $Version.Split('-', 2)
$coreVersion = $versionSplit[0]
$assemblyVersion = "$coreVersion.0"
$prereleaseSuffix = if ($versionSplit.Length -gt 1) { '-' + $versionSplit[1] } else { '' }

function Test-ApplicationVersion([string] $Executable) {
    $previousExtractionDirectory = $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR
    $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR = Join-Path $stage ([guid]::NewGuid().ToString('N'))
    try {
        $psi = [System.Diagnostics.ProcessStartInfo]::new($Executable)
        $psi.ArgumentList.Add('--version')
        $psi.UseShellExecute = $false
        $psi.RedirectStandardOutput = $true
        $psi.RedirectStandardError = $true
        $process = [System.Diagnostics.Process]::Start($psi)
        $stdout = $process.StandardOutput.ReadToEnd().Trim()
        $null = $process.StandardError.ReadToEnd()
        $process.WaitForExit()
        if ($process.ExitCode -ne 0) {
            throw "Published executable failed with exit code $($process.ExitCode)."
        }
        if ($stdout -and $stdout -ne $assemblyVersion -and $stdout -ne $coreVersion) {
            throw "Published executable reported '$stdout', expected '$assemblyVersion' or '$coreVersion'."
        }
    }
    finally {
        $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR = $previousExtractionDirectory
    }
}

[void][IO.Directory]::CreateDirectory($smoke)
try {
    Push-Location -LiteralPath $repository
    try {
        $singleFile = if ($IsMacOS) { 'true' } else { 'false' }
        $includeNative = if ($IsMacOS) { 'true' } else { 'false' }
        # The composite image reduces first-use JIT work on the measured desktop target.
        $composite = if ($RuntimeIdentifier -eq 'win-x64') { 'true' } else { 'false' }
        dotnet publish $project -c Release -r $RuntimeIdentifier --self-contained true `
            -p:PublishSingleFile=$singleFile -p:IncludeNativeLibrariesForSelfExtract=$includeNative `
            -p:PublishReadyToRun=true -p:PublishReadyToRunComposite=$composite -p:PublishTrimmed=false -p:DebugType=None -p:DebugSymbols=false `
            "-p:Version=$Version" "-p:AssemblyVersion=$assemblyVersion" "-p:FileVersion=$assemblyVersion" -o $publish
        if ($LASTEXITCODE -ne 0) {
            throw "dotnet publish failed with exit code $LASTEXITCODE."
        }
    }
    finally {
        Pop-Location
    }

    Copy-Item -LiteralPath $licenses -Destination $output

    if ($IsWindows) {
        $velopack = Join-Path $stage 'velopack'
        $icon = Join-Path $repository 'assets/icon.ico'
        $packVersion = $Version
        Push-Location -LiteralPath $repository
        try {
            dotnet tool restore
            $vpkArgs = @(
                'vpk', '[win]', 'pack', '--skip-updates',
                '--packId', 'DevAgentsApp',
                '--packVersion', $packVersion,
                '--packTitle', 'DevAgents',
                '--packAuthors', 'TedToolkit',
                '--packDir', $publish,
                '--mainExe', 'DevAgents.exe',
                '--icon', $icon,
                '--runtime', $RuntimeIdentifier,
                '--channel', $RuntimeIdentifier,
                '--shortcuts', 'StartMenuRoot',
                '--noPortable',
                # VelopackApp.Build().Run() is invoked through DevAgents.Infrastructure.Updates.WindowsInstallationHooks.RunStartupHooks.
                '--skipVeloAppCheck',
                '--outputDir', $velopack
            )
            if ($env:DEVAGENTS_SIGNTOOL_PARAMS) {
                $vpkArgs += @('--signParams', $env:DEVAGENTS_SIGNTOOL_PARAMS)
            }
            elseif ($env:DEVAGENTS_ARTIFACT_SIGNING_METADATA) {
                $vpkArgs += @('--azureTrustedSignFile', $env:DEVAGENTS_ARTIFACT_SIGNING_METADATA)
            }

            dotnet @vpkArgs
            if ($LASTEXITCODE -ne 0) {
                throw "vpk pack failed with exit code $LASTEXITCODE."
            }
        }
        finally {
            Pop-Location
        }

        $setup = @(Get-ChildItem -LiteralPath $velopack -Filter '*-Setup.exe')
        if ($setup.Count -ne 1) {
            throw "Expected one Setup.exe in $velopack, found $($setup.Count)."
        }

        $installerOut = Join-Path $output "DevAgents-windows-$archSuffix.exe"
        Copy-Item -LiteralPath $setup[0].FullName -Destination $installerOut

        $feedName = "releases.$RuntimeIdentifier.json"
        $feedPath = Join-Path $velopack $feedName
        if (-not [IO.File]::Exists($feedPath)) {
            throw "Velopack feed $feedName was not generated."
        }

        $feed = Get-Content -LiteralPath $feedPath -Raw | ConvertFrom-Json
        $fullAssets = @($feed.Assets | Where-Object { $_.Type -eq 'Full' })
        if ($fullAssets.Count -ne 1 -or $fullAssets[0].Version -ne $packVersion -or [string]::IsNullOrWhiteSpace($fullAssets[0].SHA256) -or $fullAssets[0].SHA256 -notmatch '^[0-9A-Fa-f]{64}$') {
            throw "Feed $feedName must contain exactly one Full asset for version $packVersion with a valid SHA-256."
        }

        $nupkgName = [string]$fullAssets[0].FileName
        $nupkgPath = Join-Path $velopack $nupkgName
        if (-not [IO.File]::Exists($nupkgPath)) {
            throw "Velopack full package $nupkgName was not generated."
        }

        Copy-Item -LiteralPath $feedPath -Destination (Join-Path $output $feedName)
        Copy-Item -LiteralPath $nupkgPath -Destination (Join-Path $output $nupkgName)

        Expand-Archive -LiteralPath $nupkgPath -DestinationPath $smoke
        Test-ApplicationVersion (Join-Path $smoke 'lib/app/DevAgents.exe')
        Write-Host "Verified Windows installer ($installerOut) and Velopack package ($nupkgName)."
    }
    elseif ($IsMacOS) {
        $bundleStage = Join-Path $stage 'bundle'
        $app = Join-Path $bundleStage 'DevAgents.app'
        $contents = Join-Path $app 'Contents'
        $macOsDir = Join-Path $contents 'MacOS'
        $resourcesDir = Join-Path $contents 'Resources'
        [void][IO.Directory]::CreateDirectory($macOsDir)
        [void][IO.Directory]::CreateDirectory($resourcesDir)

        Copy-Item -LiteralPath (Join-Path $publish 'DevAgents') -Destination (Join-Path $macOsDir 'DevAgents')
        Copy-Item -LiteralPath $licenses -Destination $resourcesDir
        Copy-Item -LiteralPath (Join-Path $publish 'licenses') -Destination $resourcesDir -Recurse
        $executable = Join-Path $macOsDir 'DevAgents'
        chmod +x $executable

        $iconSource = Join-Path $repository 'assets/icon.png'
        $iconset = Join-Path $stage 'DevAgents.iconset'
        if ([IO.File]::Exists($iconSource) -and (Get-Command sips -ErrorAction SilentlyContinue) -and (Get-Command iconutil -ErrorAction SilentlyContinue)) {
            [void][IO.Directory]::CreateDirectory($iconset)
            foreach ($pair in @(@(16, 'icon_16x16.png'), @(32, 'icon_16x16@2x.png'), @(32, 'icon_32x32.png'), @(64, 'icon_32x32@2x.png'), @(128, 'icon_128x128.png'), @(256, 'icon_128x128@2x.png'), @(256, 'icon_256x256.png'), @(512, 'icon_256x256@2x.png'))) {
                & sips -z $pair[0] $pair[0] $iconSource --out (Join-Path $iconset $pair[1]) | Out-Null
            }
            & iconutil -c icns $iconset -o (Join-Path $resourcesDir 'DevAgents.icns')
        }

        @"
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleIdentifier</key><string>com.tedtoolkit.devagents</string>
    <key>CFBundleName</key><string>DevAgents</string>
    <key>CFBundleDisplayName</key><string>DevAgents</string>
    <key>CFBundleExecutable</key><string>DevAgents</string>
    <key>CFBundleIconFile</key><string>DevAgents</string>
    <key>CFBundlePackageType</key><string>APPL</string>
    <key>CFBundleShortVersionString</key><string>$Version</string>
    <key>CFBundleVersion</key><string>$Version</string>
    <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
"@ | Set-Content -LiteralPath (Join-Path $contents 'Info.plist') -Encoding utf8NoBOM

        $entitlements = Join-Path $stage 'entitlements.plist'
        @"
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>com.apple.security.cs.allow-jit</key><true/>
    <key>com.apple.security.cs.allow-unsigned-executable-memory</key><true/>
    <key>com.apple.security.cs.disable-library-validation</key><true/>
    <key>com.apple.security.cs.allow-dyld-environment-variables</key><true/>
</dict>
</plist>
"@ | Set-Content -LiteralPath $entitlements -Encoding utf8NoBOM

        $signIdentity = if ($env:DEVAGENTS_SIGN_IDENTITY) { $env:DEVAGENTS_SIGN_IDENTITY } else { '-' }
        $machOFiles = @(Get-ChildItem -LiteralPath $macOsDir -Recurse -File | Where-Object { $_.FullName -ne $executable })
        foreach ($file in $machOFiles) {
            $kind = & file -b $file.FullName
            if ($kind -like 'Mach-O*executable*') {
                & codesign --force --options runtime --entitlements $entitlements --sign $signIdentity $file.FullName
            }
            elseif ($kind -like 'Mach-O*') {
                & codesign --force --options runtime --sign $signIdentity $file.FullName
            }
        }
        & codesign --force --options runtime --entitlements $entitlements --sign $signIdentity $app
        & codesign --verify --deep --strict $app

        $dmgStage = Join-Path $stage 'dmg-stage'
        [void][IO.Directory]::CreateDirectory($dmgStage)
        & ditto $app (Join-Path $dmgStage 'DevAgents.app')
        & ln -s /Applications (Join-Path $dmgStage 'Applications')
        $dmgOut = Join-Path $output "DevAgents-macos-$archSuffix.dmg"
        $invokeHdiutil = Join-Path $PSScriptRoot 'invoke-hdiutil.ps1'
        & $invokeHdiutil -Arguments @('create', '-volname', "DevAgents $Version", '-srcfolder', $dmgStage, '-fs', 'HFS+', '-format', 'ULMO', '-ov', $dmgOut) -CleanupPath $dmgOut
        & $invokeHdiutil -Arguments @('verify', '-quiet', $dmgOut)

        $mountPoint = Join-Path $stage 'dmg-mount'
        [void][IO.Directory]::CreateDirectory($mountPoint)
        & $invokeHdiutil -Arguments @('attach', $dmgOut, '-readonly', '-nobrowse', '-noautoopen', '-mountpoint', $mountPoint, '-quiet')
        try {
            & codesign --verify --deep --strict (Join-Path $mountPoint 'DevAgents.app')
            if ($RuntimeIdentifier -eq "$platform-$architecture") {
                Test-ApplicationVersion (Join-Path $mountPoint 'DevAgents.app/Contents/MacOS/DevAgents')
            }
        }
        finally {
            & $invokeHdiutil -Arguments @('detach', $mountPoint, '-force', '-quiet')
        }

        Write-Host "Verified macOS disk image ($dmgOut)."
    }
    else {
        $linuxStage = Join-Path $stage 'linux-stage'
        $folder = Join-Path $linuxStage 'devagents'
        [void][IO.Directory]::CreateDirectory($folder)
        Copy-Item -Path (Join-Path $publish '*') -Destination $folder -Recurse
        Copy-Item -LiteralPath $licenses -Destination $folder

        & chmod 755 (Join-Path $folder 'DevAgents')
        $archiveOut = Join-Path $output "DevAgents-linux-$archSuffix.tar.gz"
        & tar -C $linuxStage -czf $archiveOut devagents
        & tar -C $smoke -xzf $archiveOut
        Test-ApplicationVersion (Join-Path $smoke 'devagents/DevAgents')
        Write-Host "Verified Linux archive ($archiveOut)."
    }
}
finally {
    if ([IO.Path]::GetFullPath($stage) -eq (Join-Path $output '.stage')) {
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
