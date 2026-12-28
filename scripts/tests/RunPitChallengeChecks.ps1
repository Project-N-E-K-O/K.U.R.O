param([string]$GodotPath = '', [switch]$SkipBuild, [switch]$Rendered, [switch]$CrossingOnly, [switch]$CrossingGridOnly, [switch]$GaugeOnly, [switch]$PlatesOnly, [switch]$RailOnly,
    [ValidateRange(10, 1800)][int]$TimeoutSeconds = 300, [switch]$RotorOnly, [switch]$MovingHoldOnly, [switch]$ZoomOnly,
    [switch]$MusicOnly, [switch]$CodeLockOnly, [switch]$RotorDesk, [switch]$PlateGridOnly, [switch]$LobbyLeversOnly, [switch]$LuggageOnly)
$ErrorActionPreference = 'Stop'
$project = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
if (!$GodotPath) {
    $GodotPath = Join-Path (Split-Path $project -Parent) 'godot-editor-windows-mono/godot-4.2-4.5.1-stable-mono.exe'
}
if (!$SkipBuild) {
    dotnet build (Join-Path $project 'Kuros.csproj') --no-restore --verbosity quiet -clp:ErrorsOnly
    if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
}
$folder = Join-Path $project '.godot/pit-challenge-check'
$run = Join-Path $folder ([Guid]::NewGuid().ToString('N'))
$saved = @($env:APPDATA,$env:LOCALAPPDATA)
$game = $null
try {
    $env:APPDATA = Join-Path $run 'roaming'
    $env:LOCALAPPDATA = Join-Path $run 'local'
    New-Item -ItemType Directory -Path $env:APPDATA,$env:LOCALAPPDATA -Force | Out-Null
    $outLog = Join-Path $run 'stdout.log'
    $errLog = Join-Path $run 'stderr.log'
    $arguments = @('--path',('"'+$project+'"'),'--audio-driver','Dummy')
    $arguments += @('--fixed-fps','60')
    if ($Rendered) { $arguments += @('--rendering-method','gl_compatibility','--resolution','1280x720','--position','-32000,-32000') }
    else { $arguments += '--headless' }
    $arguments += @('res://scenes/tests/ChallengeRoomPreview.tscn','--','--check-pit')
    if ($MusicOnly) { $arguments += "--music-only" }
    if ($CodeLockOnly) { $arguments += "--code-lock-only" }
    if ($GaugeOnly) { $arguments += "--gauge-only" }
    if ($ZoomOnly) { $arguments += "--zoom-only" }
    if ($CrossingGridOnly) { $arguments += "--crossing-grid-only" }
    if ($CrossingOnly) { $arguments += "--crossing-only" }
    if ($PlatesOnly) { $arguments += "--plates-only" }
    if ($PlateGridOnly) { $arguments += "--plate-grid-only" }
    if ($LobbyLeversOnly) { $arguments += "--lobby-levers-only" }
    if ($LuggageOnly) { $arguments += "--luggage-only" }
    if ($RailOnly) { $arguments += "--rail-only" }
    if ($RotorOnly -or $RotorDesk) { $arguments += "--rotor-only" }
    if ($RotorDesk) { $arguments += "--rotor-desk" }
    if ($MovingHoldOnly) { $arguments += "--moving-hold-only" }
    Write-Host "Logs $run"
    $game = Start-Process -FilePath $GodotPath -WorkingDirectory $project -ArgumentList $arguments -WindowStyle Hidden -RedirectStandardOutput $outLog -RedirectStandardError $errLog -PassThru
    if (!$game.WaitForExit($TimeoutSeconds * 1000)) { throw 'Godot timed out' }
    $game.Refresh()
    $log = Get-Content -LiteralPath $outLog -Encoding UTF8 -Raw
    $diagnostics = Get-Content -LiteralPath $errLog -Encoding UTF8 -Raw
    $log -split '\r?\n' | Where-Object { $_ -match '^\[PitChallenge\]' }
    Write-Host "Godot exit $($game.ExitCode)"
    $errorsFound = $diagnostics -split '\r?\n' | Where-Object { $_ -match '^(SCRIPT ERROR|ERROR):|Unhandled exception' }
    if (!$Rendered) {
        # Headless dummy renderer reports the same shader sampler diagnostic as RunP2Checks.
        $samplers = @($errorsFound | Where-Object { $_ -match 'actions\.custom_samplers\.has' })
        if ($samplers.Count) { Write-Warning "Headless shader diagnostics: $($samplers.Count) (see stderr.log)" }
        $errorsFound = $errorsFound | Where-Object { $_ -notmatch 'actions\.custom_samplers\.has' }
    }
    if ($game.ExitCode -ne 0 -or $log -notmatch '\[PitChallenge\] COMPLETE' -or $errorsFound) {
        $errorsFound | Select-Object -First 6
        Get-Content -LiteralPath $errLog -Encoding UTF8 -Tail 40
        throw 'PitChallenge checks failed'
    }
} finally {
    if ($game -and !$game.HasExited) { $game.Kill(); $game.WaitForExit() }
    $env:APPDATA,$env:LOCALAPPDATA = $saved
}
