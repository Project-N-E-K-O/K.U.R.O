param(
    [string]$GodotPath = '',
    [switch]$SkipBuild,
    [switch]$MailOnly,
    [switch]$UiOnly,
    [switch]$SmallWindow,
    [switch]$Fullscreen,
    [ValidateRange(5, 600)][int]$TimeoutSeconds = 90,
    [string]$OutputDir = ''
)
$ErrorActionPreference = 'Stop'
if ($Fullscreen -and $SmallWindow) { throw 'Choose either -Fullscreen or -SmallWindow.' }
$project = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
if (!$GodotPath) {
    $GodotPath = Join-Path (Split-Path $project -Parent) 'godot-editor-windows-mono/godot-4.2-4.5.1-stable-mono.exe'
}
if (!$SkipBuild) {
    dotnet build (Join-Path $project 'Kuros.csproj') --no-restore --verbosity quiet -clp:ErrorsOnly
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
}

if ($OutputDir) {
    $root = Get-Item -LiteralPath $OutputDir
    if ($root -isnot [IO.DirectoryInfo]) { throw '-OutputDir must be an existing directory.' }
    $OutputDir = $root.FullName
} else {
    $OutputDir = Join-Path ([IO.Path]::GetTempPath()) 'Kuros-DesktopChecks'
}
$review = Join-Path $OutputDir ([guid]::NewGuid().ToString('N'))
if ($review.StartsWith($project + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Choose a test output directory outside the project.'
}
New-Item -ItemType Directory -Path $review | Out-Null
Write-Output "Desktop check output in $review"
$preset = if ($Fullscreen) { 'fullscreen_1080p' } elseif ($SmallWindow) { 'window_720p' } else { 'window_1080p' }
$resolution = if ($Fullscreen) { 'fullscreen' } elseif ($SmallWindow) { '1280x720' } else { '1920x1080' }
$stdout = Join-Path $review "$resolution-stdout.log"
$stderr = Join-Path $review "$resolution-stderr.log"
$oldRoaming = $env:APPDATA
$oldLocal = $env:LOCALAPPDATA
$oldReview = $env:KURO_DESKTOP_CHECK_DIR
try {
    $env:KURO_DESKTOP_CHECK_DIR = $review
    $env:APPDATA = Join-Path $review 'roaming'
    $env:LOCALAPPDATA = Join-Path $review 'local'
    $config = Join-Path $env:APPDATA 'Godot/app_userdata/Kuros/config'
    New-Item -ItemType Directory -Path $config,$env:LOCALAPPDATA -Force | Out-Null
    @('[Window]', ('Preset="' + $preset + '"'), 'CrtEnabled=false') |
        Set-Content -LiteralPath (Join-Path $config 'window_settings.cfg') -Encoding ASCII
    $arguments = @('--path',('"'+$project+'"'),'--audio-driver','Dummy','--rendering-method','gl_compatibility')
    if (!$Fullscreen) {
        $arguments += @('--position','-32000,-32000','--resolution',$resolution,'--max-fps','60','--fixed-fps','60')
    }
    $arguments += 'res://scenes/tests/DesktopWindowsProbe.tscn'
    $arguments += '--'
    if ($Fullscreen) { $arguments += '--fullscreen-check' }
    if ($SmallWindow) { $arguments += '--720p' }
    if ($MailOnly) { $arguments += '--mail-only' }
    if ($UiOnly) { $arguments += '--ui-only' }
    $runner = Start-Process -FilePath $GodotPath -ArgumentList $arguments -WorkingDirectory $project -WindowStyle Hidden -PassThru -RedirectStandardOutput $stdout -RedirectStandardError $stderr
    $handle = $runner.Handle
    if (!$runner.WaitForExit($TimeoutSeconds * 1000)) { $runner.Kill(); throw 'Desktop probe timed out.' }
    $runner.Refresh()
    $errors = Select-String -LiteralPath $stderr -Pattern '^ERROR:|^SCRIPT ERROR|^Unhandled exception' -Quiet
    if ($runner.ExitCode -ne 0 -or $errors -or !(Select-String -LiteralPath $stdout -Pattern '^\[DesktopWindowsProbe\] COMPLETE' -Quiet)) {
        Get-Content -LiteralPath $stderr -Encoding UTF8 -Tail 28
        throw "Desktop probe failed (exit $($runner.ExitCode)). See $stdout and $stderr"
    }
    Write-Output "Desktop checks passed at $resolution. Screenshots in $review"
} finally {
    $env:APPDATA = $oldRoaming
    $env:LOCALAPPDATA = $oldLocal
    $env:KURO_DESKTOP_CHECK_DIR = $oldReview
}
