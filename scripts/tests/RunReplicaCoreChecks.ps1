param([switch]$Rendered, [string]$GodotPath = '', [switch]$SkipBuild, [ValidateRange(10, 1800)][int]$TimeoutSeconds = $(if ($Rendered) { 360 } else { 90 }),
    [switch]$Skills, [switch]$Body, [switch]$Feedback, [switch]$Visual, [switch]$Cards, [switch]$PlayerCards,
    [switch]$Giant, [switch]$GiantBody, [switch]$Burst, [switch]$Damage, [switch]$Policy, [switch]$Overdrive, [switch]$Pursuit, [switch]$EnemyCards, [switch]$EnemyBody, [switch]$GeishaBody)
$ErrorActionPreference = 'Stop'
$probes = @('Skills','Body','Feedback','Visual','Cards','PlayerCards','Giant','GiantBody','Burst','Damage','Policy','Overdrive','Pursuit','EnemyCards','EnemyBody','GeishaBody' | Where-Object { $PSBoundParameters[$_] })
if ($probes.Count -gt 1) { throw 'Select only one ReplicaCore probe per run.' }
$project = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
if (!$GodotPath) {
    $GodotPath = Join-Path (Split-Path $project -Parent) 'godot-editor-windows-mono/godot-4.2-4.5.1-stable-mono.exe'
}
if (!(Test-Path -LiteralPath $GodotPath)) { throw 'Specify the Godot executable using -GodotPath.' }
if (!$SkipBuild) {
    dotnet build (Join-Path $project 'Kuros.csproj') --no-restore --verbosity quiet -clp:ErrorsOnly
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
}
$run = Join-Path ([IO.Path]::GetTempPath()) ('Kuros/.godot/replica-check/' + [Guid]::NewGuid().ToString('N'))
$saved = @($env:APPDATA,$env:LOCALAPPDATA)
$game = $null
try {
    $env:APPDATA = Join-Path $run 'roaming'
    $env:LOCALAPPDATA = Join-Path $run 'local'
    New-Item -ItemType Directory -Path $env:APPDATA,$env:LOCALAPPDATA -Force | Out-Null
    $outLog = Join-Path $run 'stdout.log'
    $errLog = Join-Path $run 'stderr.log'
    $arguments = @('--path',('"'+$project+'"'),'--audio-driver','Dummy','--fixed-fps','60')
    if ($Rendered) { $arguments += @('--rendering-method','gl_compatibility','--windowed','--position','-32000,-32000','--resolution','1280x720') }
    else { $arguments += '--headless' }
    $arguments += 'res://scenes/tests/ReplicaCoreProbe.tscn'
    if ($probes.Count) { $arguments += @('--', ('--' + $probes[0].ToLowerInvariant())) }
    Write-Host "Logs $run"
    $game = Start-Process -FilePath $GodotPath -WorkingDirectory $project -ArgumentList $arguments -WindowStyle Hidden -RedirectStandardOutput $outLog -RedirectStandardError $errLog -PassThru
    if (!$game.WaitForExit($TimeoutSeconds * 1000)) { throw 'Replica core probe timed out.' }
    $game.Refresh()
    $log = Get-Content -LiteralPath $outLog -Encoding UTF8 -Raw
    $log -split '\r?\n' | Where-Object { $_ -match '^\[ReplicaCoreProbe\]' }
    $errorsFound = Get-Content -LiteralPath $errLog -Encoding UTF8 | Where-Object {
        $_ -match '^(SCRIPT ERROR|ERROR):|Unhandled exception' -and $_ -notmatch 'actions\.custom_samplers\.has'
    }
    if ($game.ExitCode -ne 0 -or $log -notmatch '\[ReplicaCoreProbe\] COMPLETE' -or $errorsFound) {
        $errorsFound | Select-Object -First 6
        Get-Content -LiteralPath $errLog -Encoding UTF8 -Tail 40
        throw 'Replica core checks failed.'
    }
} finally {
    if ($game -and !$game.HasExited) { $game.Kill(); $game.WaitForExit() }
    $env:APPDATA,$env:LOCALAPPDATA = $saved
}
