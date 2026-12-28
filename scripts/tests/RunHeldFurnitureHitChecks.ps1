param([string]$GodotPath = '', [switch]$SkipBuild, [switch]$Rendered, [switch]$ShowCollisions)
$ErrorActionPreference = 'Stop'
$project = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
if (!$GodotPath) {
    $GodotPath = Join-Path (Split-Path $project -Parent) 'godot-editor-windows-mono/godot-4.2-4.5.1-stable-mono.exe'
}
if (!$SkipBuild) {
    dotnet build (Join-Path $project 'Kuros.csproj') --no-restore --verbosity quiet -clp:ErrorsOnly
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
}
$run = Join-Path $project ('.godot/held-hit-check/' + [Guid]::NewGuid().ToString('N'))
$saved = @($env:APPDATA,$env:LOCALAPPDATA)
$game = $null
try {
    $env:APPDATA = Join-Path $run 'roaming'
    $env:LOCALAPPDATA = Join-Path $run 'local'
    New-Item -ItemType Directory -Path $env:APPDATA,$env:LOCALAPPDATA -Force | Out-Null
    $outLog = Join-Path $run 'stdout.log'
    $errLog = Join-Path $run 'stderr.log'
    $arguments = @('--path',('"'+$project+'"'),'--audio-driver','Dummy','--fixed-fps','60')
    if ($Rendered) {
        $arguments += @('--windowed','--position','-32000,-32000','--resolution','1280x720')
        if ($ShowCollisions) { $arguments += '--debug-collisions' }
    } else { $arguments += '--headless' }
    $arguments += 'res://scenes/tests/HeldFurnitureHitProbe.tscn'
    Write-Host "Logs $run"
    $game = Start-Process -FilePath $GodotPath -WorkingDirectory $project -ArgumentList $arguments -WindowStyle Hidden -RedirectStandardOutput $outLog -RedirectStandardError $errLog -PassThru
    if (!$game.WaitForExit(90000)) { throw 'Held furniture checks timed out.' }
    $game.Refresh()
    $log = Get-Content -LiteralPath $outLog -Encoding UTF8 -Raw
    $log -split '\r?\n' | Where-Object { $_ -match '^\[HeldHit\]' }
    $errorsFound = Get-Content -LiteralPath $errLog -Encoding UTF8 | Where-Object {
        $_ -match '^(SCRIPT ERROR|ERROR):|Unhandled exception' -and ($Rendered -or $_ -notmatch 'actions\.custom_samplers\.has')
    }
    if ($game.ExitCode -ne 0 -or $log -notmatch '\[HeldHit\] COMPLETE' -or $errorsFound) {
        $errorsFound | Select-Object -First 12
        Get-Content -LiteralPath $errLog -Encoding UTF8 -Tail 18
        throw 'Held furniture checks failed.'
    }
} finally {
    if ($game -and !$game.HasExited) { $game.Kill(); $game.WaitForExit() }
    $env:APPDATA,$env:LOCALAPPDATA = $saved
}
