param(
    [string]$GodotPath = '',
    [switch]$SkipBuild,
    [ValidateSet('C','E')][string]$Floor = 'C',
    [ValidateRange(10, 600)][int]$TimeoutSeconds = 120,
    [string]$OutputDir = ''
)
$ErrorActionPreference = 'Stop'
$project = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
if (!$GodotPath) {
    $GodotPath = Join-Path (Split-Path $project -Parent) 'godot-editor-windows-mono/godot-4.2-4.5.1-stable-mono.exe'
}
if (!(Test-Path -LiteralPath $GodotPath -PathType Leaf)) { throw 'Set -GodotPath to the Godot .NET executable.' }
if ($OutputDir) {
    $OutputDir = [IO.Path]::GetFullPath($OutputDir).TrimEnd('\','/')
    if (!$OutputDir -or $OutputDir -eq $project -or $OutputDir.StartsWith(
        $project + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'Choose a preview folder outside the project.'
    }
    [IO.Directory]::CreateDirectory($OutputDir) | Out-Null
}
if (!$SkipBuild) {
    dotnet build (Join-Path $project 'Kuros.csproj') --no-restore --verbosity quiet -clp:ErrorsOnly
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
}

$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$session = [guid]::NewGuid().ToString('N')
$run = Join-Path $tempRoot $session
$saved = @($env:APPDATA, $env:LOCALAPPDATA, $env:KURO_BLACK_COMPUTER_ROOT, $env:KURO_BLACK_COMPUTER_OUTPUT)
$game = $null
try {
    New-Item -ItemType Directory -Path $run | Out-Null
    $env:KURO_BLACK_COMPUTER_ROOT = $run
    $env:KURO_BLACK_COMPUTER_OUTPUT = $OutputDir
    $env:APPDATA = Join-Path $run 'roaming'
    $env:LOCALAPPDATA = Join-Path $run 'local'
    $config = Join-Path $env:APPDATA 'Godot/app_userdata/Kuros/config'
    New-Item -ItemType Directory -Path $config,$env:LOCALAPPDATA -Force | Out-Null
    @('[Window]','Preset="window_1080p"','CrtEnabled=false') |
        Set-Content -LiteralPath (Join-Path $config 'window_settings.cfg') -Encoding ASCII
    $stdout = Join-Path $run 'stdout.log'
    $stderr = Join-Path $run 'stderr.log'
    $arguments = @('--path',('"'+$project+'"'),'--audio-driver','Dummy','--fixed-fps','60')
    if ($OutputDir) {
        $arguments += @('--rendering-method','gl_compatibility','--position','-32000,-32000','--resolution','1920x1080','--max-fps','60')
    } else {
        $arguments += '--headless'
    }
    $arguments += 'res://scenes/tests/BlackCardComputerProbe.tscn'
    if ($Floor -eq 'E') { $arguments += @('--','--floor-e') }
    $game = Start-Process -FilePath $GodotPath -ArgumentList $arguments -WorkingDirectory $project -WindowStyle Hidden -PassThru -RedirectStandardOutput $stdout -RedirectStandardError $stderr
    $handle = $game.Handle
    if (!$game.WaitForExit($TimeoutSeconds * 1000)) {
        Get-Content -LiteralPath $stdout -Encoding UTF8 -Tail 16
        throw 'Black card computer probe timed out.'
    }
    $game.Refresh()
    $lines = Get-Content -LiteralPath $stdout -Encoding UTF8 | Where-Object { $_.StartsWith('[BlackCardComputer]') }
    $lines
    $errorsFound = Get-Content -LiteralPath $stderr -Encoding UTF8 | Where-Object {
        $_ -match '^(SCRIPT ERROR|ERROR):|Unhandled exception' -and ($OutputDir -or $_ -notmatch 'actions\.custom_samplers\.has')
    }
    if ($game.ExitCode -ne 0 -or !($lines -like '* COMPLETE *') -or $errorsFound) {
        $errorsFound | Select-Object -First 8
        Get-Content -LiteralPath $stderr -Encoding UTF8 -Tail 30
        throw "Black card computer probe failed with exit code $($game.ExitCode)."
    }
    if ($OutputDir) { Write-Output "Screenshots saved in $OutputDir" }
} finally {
    if ($game -and !$game.HasExited) { $game.Kill(); $game.WaitForExit() }
    $env:APPDATA,$env:LOCALAPPDATA,$env:KURO_BLACK_COMPUTER_ROOT,$env:KURO_BLACK_COMPUTER_OUTPUT = $saved
    if (Test-Path -LiteralPath $run) {
        $resolved = (Resolve-Path -LiteralPath $run).Path
        if ([IO.Path]::GetDirectoryName($resolved) -eq $tempRoot.TrimEnd('\','/') -and [IO.Path]::GetFileName($resolved) -eq $session) {
            Remove-Item -LiteralPath $resolved -Recurse -Force
        }
    }
}
