param([string]$GodotPath = '', [switch]$SkipBuild, [ValidateRange(10, 1800)][int]$TimeoutSeconds = 150)
$ErrorActionPreference = 'Stop'
$project = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
if (!$GodotPath) {
    $GodotPath = Join-Path (Split-Path $project -Parent) 'godot-editor-windows-mono/godot-4.2-4.5.1-stable-mono.exe'
}
if (!$SkipBuild) {
    dotnet build (Join-Path $project 'Kuros.csproj') --no-restore --verbosity quiet -clp:ErrorsOnly
    if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
}
$run = Join-Path $project ('.godot/guard3-check/' + [Guid]::NewGuid().ToString('N'))
$saved = @($env:APPDATA,$env:LOCALAPPDATA)
$game = $null
try {
    $env:APPDATA = Join-Path $run 'roaming'
    $env:LOCALAPPDATA = Join-Path $run 'local'
    New-Item -ItemType Directory -Path $env:APPDATA,$env:LOCALAPPDATA -Force | Out-Null
    $outLog = Join-Path $run 'stdout.log'
    $errLog = Join-Path $run 'stderr.log'
    # 仅供本次隔离测试启动，不依赖手动维护的测试场景。
    [IO.File]::WriteAllText((Join-Path $run 'probe.tscn'), @'
[gd_scene load_steps=2 format=3]
[ext_resource type="Script" path="res://scripts/tests/Guard3AttackProbe.cs" id="probe"]
[node name="Guard3AttackProbe" type="Node2D"]
script = ExtResource("probe")
'@)
    $scene = 'res://.godot/guard3-check/' + (Split-Path $run -Leaf) + '/probe.tscn'
    $arguments = @('--path',('"'+$project+'"'),'--headless','--audio-driver','Dummy','--fixed-fps','60',$scene)
    Write-Host "Logs $run"
    $game = Start-Process -FilePath $GodotPath -WorkingDirectory $project -ArgumentList $arguments -WindowStyle Hidden -RedirectStandardOutput $outLog -RedirectStandardError $errLog -PassThru
    if (!$game.WaitForExit($TimeoutSeconds * 1000)) { throw 'Godot timed out' }
    $game.Refresh()
    $log = Get-Content -LiteralPath $outLog -Encoding UTF8 -Raw
    $log -split '\r?\n' | Where-Object { $_ -match '^\[Guard3\]' }
    $count = @($log -split '\r?\n' | Where-Object { $_ -match '^\[Guard3\] PASS ' }).Count
    # Same known headless dummy-renderer shader diagnostic as RunSearchlightChecks.
    $errorsFound = Get-Content -LiteralPath $errLog -Encoding UTF8 | Where-Object {
        $_ -match '^(SCRIPT ERROR|ERROR):|Unhandled exception' -and $_ -notmatch 'actions\.custom_samplers\.has'
    }
    if ($game.ExitCode -ne 0 -or $log -notmatch '\[Guard3\] COMPLETE' -or $errorsFound) {
        $errorsFound | Select-Object -First 6
        Get-Content -LiteralPath $errLog -Encoding UTF8 -Tail 40
        throw 'Guard3 checks failed'
    }
    Write-Host "Guard3 passed $count checks (Godot exit $($game.ExitCode))"
} finally {
    if ($game -and !$game.HasExited) { $game.Kill(); $game.WaitForExit() }
    $env:APPDATA,$env:LOCALAPPDATA = $saved
}
