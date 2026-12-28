param([string]$GodotPath = '', [switch]$SkipBuild, [switch]$Rendered, [switch]$Socket, [switch]$Sdk,
      [ValidateRange(10, 1800)][int]$TimeoutSeconds = 150)
$ErrorActionPreference = 'Stop'
if ($Sdk) { $Socket = $true }
$project = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
if (!$GodotPath) {
    $GodotPath = Join-Path (Split-Path $project -Parent) 'godot-editor-windows-mono/godot-4.2-4.5.1-stable-mono.exe'
}
if (!$SkipBuild) {
    dotnet build (Join-Path $project 'Kuros.csproj') --no-restore --verbosity quiet -clp:ErrorsOnly
    if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
}
$folder = Join-Path $project '.godot/searchlight-check'
$run = Join-Path $folder ([Guid]::NewGuid().ToString('N'))
$saved = @($env:APPDATA,$env:LOCALAPPDATA,$env:PYTHONPATH,$env:NEKO_STORAGE_SELECTED_ROOT)
$game = $null
try {
    $env:APPDATA = Join-Path $run 'roaming'
    $env:LOCALAPPDATA = Join-Path $run 'local'
    New-Item -ItemType Directory -Path $env:APPDATA,$env:LOCALAPPDATA -Force | Out-Null
    $outLog = Join-Path $run 'stdout.log'
    $errLog = Join-Path $run 'stderr.log'
    $arguments = @('--path',('"'+$project+'"'),'--audio-driver','Dummy')
    if (!$Socket) { $arguments += @('--fixed-fps','60') } else { $arguments += @('--max-fps','60') }
    if ($Rendered) { $arguments += @('--rendering-method','gl_compatibility','--resolution','1280x720','--position','-32000,-32000') }
    else { $arguments += '--headless' }
    $arguments += @('res://scenes/tests/ChallengeRoomPreview.tscn','--','--check-searchlight')
    if ($Socket) { $arguments += '--socket' }
    Write-Host "Logs $run"
    $game = Start-Process -FilePath $GodotPath -WorkingDirectory $project -ArgumentList $arguments -WindowStyle Hidden -RedirectStandardOutput $outLog -RedirectStandardError $errLog -PassThru
    if ($Socket) {
        $deps = Join-Path $folder 'deps'
        if (Test-Path -LiteralPath $deps) { $env:PYTHONPATH = $deps + [IO.Path]::PathSeparator + $env:PYTHONPATH }
        $clientArgs = @('--probe','--pair-file',(Join-Path $env:APPDATA 'pair.txt'))
        if ($Sdk) {
            $clientArgs += '--sdk'
            $env:NEKO_STORAGE_SELECTED_ROOT = Join-Path $run 'neko'
        }
        python -B (Join-Path $project 'integrations/neko/smoke_test.py') @clientArgs
        if ($LASTEXITCODE -ne 0) { throw 'External client checks failed' }
    }
    if (!$game.WaitForExit($TimeoutSeconds * 1000)) { throw 'Godot timed out' }
    $game.Refresh()
    $log = Get-Content -LiteralPath $outLog -Encoding UTF8 -Raw
    $diagnostics = Get-Content -LiteralPath $errLog -Encoding UTF8 -Raw
    $log -split '\r?\n' | Where-Object { $_ -match '^\[Searchlight\]' }
    Write-Host "Godot exit $($game.ExitCode)"
    $errorsFound = $diagnostics -split '\r?\n' | Where-Object { $_ -match '^(SCRIPT ERROR|ERROR):|Unhandled exception' }
    if (!$Rendered) {
        # Headless dummy renderer reports the same shader sampler diagnostic as RunP2Checks.
        $samplers = @($errorsFound | Where-Object { $_ -match 'actions\.custom_samplers\.has' })
        if ($samplers.Count) { Write-Warning "Headless shader diagnostics: $($samplers.Count) (see stderr.log)" }
        $errorsFound = $errorsFound | Where-Object { $_ -notmatch 'actions\.custom_samplers\.has' }
    }
    if ($game.ExitCode -ne 0 -or $log -notmatch '\[Searchlight\] COMPLETE' -or $errorsFound) {
        $errorsFound | Select-Object -First 6
        Get-Content -LiteralPath $errLog -Encoding UTF8 -Tail 40
        throw 'Searchlight checks failed'
    }
} finally {
    if ($game -and !$game.HasExited) { $game.Kill(); $game.WaitForExit() }
    $env:APPDATA,$env:LOCALAPPDATA,$env:PYTHONPATH,$env:NEKO_STORAGE_SELECTED_ROOT = $saved
}
