# Regenerate the checked-in SDL atlas after changing Glyph or the desktop icons.
# Uses the packages already restored by DevAgents.Desktop. No Skia runtime is shipped.
$ErrorActionPreference = 'Stop'
$src = Join-Path $PSScriptRoot '../src'
$controls = Join-Path $src DevAgents.ImGui.Controls
$packages = $env:NUGET_PACKAGES ?? "$HOME/.nuget/packages"
$rid = [Runtime.InteropServices.RuntimeInformation]::RuntimeIdentifier
$native = if ($IsWindows) { 'win32' } elseif ($IsMacOS) { 'macos' } else { 'linux' }
$file = if ($IsWindows) { 'libSkiaSharp.dll' } elseif ($IsMacOS) { 'libSkiaSharp.dylib' } else { 'libSkiaSharp.so' }
if ($IsMacOS) { $rid = 'osx' }
[void][Reflection.Assembly]::LoadFrom("$packages/material.icons/3.0.2/lib/netstandard2.0/Material.Icons.dll")
[void][Reflection.Assembly]::LoadFrom("$packages/skiasharp/3.119.4/lib/netstandard2.0/SkiaSharp.dll")
[void][Runtime.InteropServices.NativeLibrary]::Load("$packages/skiasharp.nativeassets.$native/3.119.4/runtimes/$rid/native/$file")

# Material Design Icons (Pictogrammers, Apache-2.0), plus the desktop brand paths.
$icons = @{
    Menu = 'Menu'
    Back = 'ArrowLeft'
    Forward = 'ArrowRight'
    Search = 'Magnify'
    Folder = 'FolderOutline'
    Repository = 'Github'
    History = 'History'
    Activity = 'BugOutline'
    Settings = 'CogOutline'
    Chat = 'MessageTextOutline'
    Add = 'Plus'
    Close = 'Close'
    Expand = 'ArrowExpand'
    Collapse = 'ArrowCollapse'
    Refresh = 'Refresh'
    Clock = 'ClockOutline'
    Tasks = 'FormatListChecks'
    Plan = 'TextBoxOutline'
    Bolt = 'LightningBoltOutline'
    Send = 'ArrowUp'
    Microphone = 'MicrophoneOutline'
    Stop = 'Stop'
    Chevron = 'ChevronRight'
    Down = 'ChevronDown'
    Tag = 'TagOutline'
    Branch = 'SourceBranch'
    Calendar = 'CalendarMonthOutline'
    User = 'AccountCheckOutline'
    Check = 'Check'
    Alert = 'AlertOutline'
    Trash = 'DeleteOutline'
    Copy = 'ContentCopy'
    Minimize = 'WindowMinimize'
    Maximize = 'WindowMaximize'
    Restore = 'WindowRestore'
    Clipboard = 'ClipboardTextOutline'
    Review = 'SourcePull'
    Failure = 'AlertCircleOutline'
    Decision = 'ClipboardAlertOutline'
    Agent = 'RobotOutline'
    Speaker = 'VolumeHigh'
    Attention = 'AccountAlertOutline'
    Knot = 'CodexMark'
    Burst = 'ClaudeMark'
    Sparkle = 'GeminiMark'
    OpenFolder = 'FolderPlusOutline'
    NewFolder = 'FolderPlus'
    ChatActive = 'ChatProcessing'
    Lock = 'LockOutline'
    Star = 'StarOutline'
    StarFilled = 'Star'
    Filter = 'FilterPlusOutline'
    Category = 'ShapeOutline'
    Flag = 'FlagOutline'
    Account = 'AccountCircleOutline'
    GitLab = 'Gitlab'
    Project = 'SourceRepository'
    ChatInactive = 'ChatProcessingOutline'
    BranchCheck = 'SourceBranchCheck'
    Draft = 'PlusCircleOutline'
    Analyze = 'FileDocumentCheckOutline'
    FollowUp = 'SourceBranchPlus'
    Revise = 'PlaylistEdit'
    Question = 'CommentQuestionOutline'
    Findings = 'MagnifyScan'
    Setup = 'ShieldCheckOutline'
    Tune = 'TuneVariant'
    Audit = 'FileSearchOutline'
    Pulse = 'Pulse'
}
[xml]$brands = Get-Content "$src/DevAgents.Desktop/Controls/RuntimeBrandLogo.axaml" -Raw
$rows = Select-String -Path "$controls/Glyph.cs" -Pattern '^    (\w+) = (\d+),'
# Store exact pixel sizes 10..40 horizontally with a transparent gutter.
$bitmap = [SkiaSharp.SKBitmap]::new(837, 42 * $rows.Count)
$canvas = [SkiaSharp.SKCanvas]::new($bitmap)
$paint = [SkiaSharp.SKPaint]::new()
$paint.Color = [SkiaSharp.SKColors]::White
$paint.IsAntialias = $true
$canvas.Clear([SkiaSharp.SKColors]::Transparent)
foreach ($row in $rows) {
    $name = $row.Matches[0].Groups[1].Value
    $kind = $icons[$name]
    if (!$kind) { throw "Missing icon for $name" }
    $data = if ($kind.EndsWith('Mark')) {
        ($brands.UserControl.Grid.Path | Where-Object Name -eq $kind).Data
    } else {
        [Material.Icons.MaterialIconDataProvider]::GetData($kind)
    }
    $path = [SkiaSharp.SKPath]::ParseSvgPathData($data)
    if (!$path) { throw "Invalid path for $name" }
    $x = 1
    $y = 1 + 42 * [int]$row.Matches[0].Groups[2].Value
    foreach ($size in 10..40) {
        [void]$canvas.Save()
        $canvas.Translate($x, $y)
        $canvas.Scale($size / 24.0)
        $canvas.DrawPath($path, $paint)
        $canvas.Restore()
        $x += $size + 2
    }
    $path.Dispose()
}
$png = $bitmap.Encode([SkiaSharp.SKEncodedImageFormat]::Png, 100)
[IO.File]::WriteAllBytes("$controls/icons.png", $png.ToArray())
$png.Dispose()
$paint.Dispose()
$canvas.Dispose()
$bitmap.Dispose()
