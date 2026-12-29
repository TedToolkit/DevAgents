#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Destination,
    [Parameter(Mandatory)] [string] $Scratch
)

$ErrorActionPreference = 'Stop'
$repository = Split-Path -Parent $PSScriptRoot
$rid = [Runtime.InteropServices.RuntimeInformation]::RuntimeIdentifier
$stage = Join-Path $Scratch 'DevAgents-Debug'
$target = Join-Path $Destination 'DevAgents-Debug'
[void][IO.Directory]::CreateDirectory($Destination)

function Get-CleanRevision {
    $revision = git -C $repository rev-parse HEAD
    if ($LASTEXITCODE -ne 0 -or !$revision) { throw 'Cannot identify the candidate.' }
    $changes = git -C $repository status --porcelain --untracked-files=normal
    if ($LASTEXITCODE -ne 0 -or $changes) { throw 'Candidate contains uncommitted changes.' }
    return $revision
}

$revision = Get-CleanRevision
dotnet publish "$repository/src/DevAgents/DevAgents.csproj" -c Debug -r $rid --self-contained false -o $stage
if ($LASTEXITCODE -ne 0) { throw 'Debug publish failed.' }
if ($revision -ne (Get-CleanRevision)) { throw 'Candidate changed during publish.' }

foreach ($folder in 'samples/desktop', 'samples/workspace') {
    foreach ($sample in Get-ChildItem -LiteralPath "$repository/$folder" -File -Recurse) {
        if ($folder -eq 'samples/desktop' -and $sample.Extension -ne '.json') { continue }
        $relative = [IO.Path]::GetRelativePath($repository, $sample.FullName)
        if (!(Test-Path -LiteralPath "$stage/$relative" -PathType Leaf)) { throw "Missing sample $relative" }
    }
}

# Only expose a complete publish. Delivery compares the inventory to its own staged digests.
$inventory = foreach ($file in Get-ChildItem -LiteralPath $stage -File -Recurse -Force) {
    $path = [IO.Path]::GetRelativePath($stage, $file.FullName).Replace('\', '/')
    "$((Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash) $path"
}
@($revision, $rid) + $inventory | Set-Content -LiteralPath "$stage/preview.txt" -Encoding utf8NoBOM
[IO.Directory]::Move($stage, $target)