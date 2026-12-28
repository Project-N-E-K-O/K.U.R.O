param([string]$GodotPath = '', [switch]$SkipBuild, [switch]$Rendered, [switch]$Catalog, [string]$Model = '',
      [switch]$Distant, [switch]$Overlap, [switch]$Skills, [int]$Seed = 2037,
      [ValidateRange(10, 1800)][int]$TimeoutSeconds = 180)
$ErrorActionPreference = 'Stop'
$project = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
if (!$GodotPath) {
    $GodotPath = Join-Path (Split-Path $project -Parent) 'godot-editor-windows-mono/godot-4.2-4.5.1-stable-mono.exe'
}
if (!$SkipBuild) {
    dotnet build (Join-Path $project 'Kuros.csproj') --no-restore --verbosity quiet -clp:ErrorsOnly
    if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
}
$run = Join-Path $project ('.godot/console-ally-check/' + [Guid]::NewGuid().ToString('N'))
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
        $arguments += @('--rendering-method','gl_compatibility','--windowed','--position','-32000,-32000','--resolution','1920x1080')
    } else { $arguments += '--headless' }
    [IO.File]::WriteAllText((Join-Path $run 'probe.tscn'), @'
[gd_scene load_steps=2 format=3]
[ext_resource type="Script" path="res://scripts/tests/ConsoleAllyProbe.cs" id="probe"]
[node name="ConsoleAllyProbe" type="Node2D"]
script = ExtResource("probe")
'@)
    $arguments += 'res://.godot/console-ally-check/' + (Split-Path $run -Leaf) + '/probe.tscn'
    if ($Skills) {
        $arguments += @('--','--skills',"--seed=$Seed")
        if ($Model) { $arguments += "--model=$Model" }
    } elseif ($Catalog -or $Model -or $Distant -or $Overlap) {
        $arguments += @('--','--catalog',"--seed=$Seed")
        if ($Distant) { $arguments += '--distant' }
        if ($Overlap) { $arguments += '--overlap' }
        if ($Model) { $arguments += "--model=$Model" }
    } elseif ($Rendered) { $arguments += @('--','--capture') }
    Write-Host "Logs $run"
    $game = Start-Process -FilePath $GodotPath -WorkingDirectory $project -ArgumentList $arguments -WindowStyle Hidden -RedirectStandardOutput $outLog -RedirectStandardError $errLog -PassThru
    if (!$game.WaitForExit($TimeoutSeconds * 1000)) { throw 'Godot timed out' }
    $game.Refresh()
    $log = Get-Content -LiteralPath $outLog -Encoding UTF8 -Raw
    $log -split '\r?\n' | Where-Object { $_ -match '^\[ConsoleAlly\]' }
    $errorsFound = Get-Content -LiteralPath $errLog -Encoding UTF8 | Where-Object {
        $_ -match '^(SCRIPT ERROR|ERROR):|Unhandled exception' -and ($Rendered -or $_ -notmatch 'actions\.custom_samplers\.has')
    }
    if ($game.ExitCode -ne 0 -or $log -notmatch '\[ConsoleAlly\] COMPLETE' -or $errorsFound) {
        $errorsFound | Select-Object -First 6
        Get-Content -LiteralPath $errLog -Encoding UTF8 -Tail 40
        throw 'Console ally checks failed'
    }
    if ($Rendered -and !$Skills -and !$Catalog -and !$Model -and !$Distant -and !$Overlap) {
        foreach ($name in 'friendly.png','unsupported.png','battle.png') {
            $image = Get-Item -LiteralPath (Join-Path $run $name)
            Write-Host "Screenshot $($image.FullName)"
        }
    }
} finally {
    if ($game -and !$game.HasExited) { $game.Kill(); $game.WaitForExit() }
    $env:APPDATA,$env:LOCALAPPDATA = $saved
}
