param(
    [ValidateSet('Export','Validate','Import')][string]$Mode = 'Export',
    [string]$DataDirectory = 'res://data',
    [string]$GodotPath = '',
    [switch]$SkipBuild
)
$ErrorActionPreference = 'Stop'
$rewardProject = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
if (!$GodotPath) { $GodotPath = Join-Path (Split-Path $rewardProject -Parent) 'godot-editor-windows-mono/godot-4.2-4.5.1-stable-mono.exe' }
if (!(Test-Path -LiteralPath $GodotPath)) { throw 'Specify the Godot executable using -GodotPath.' }
$rewardRun = Join-Path $rewardProject '.godot/reward-csv-run'
$rewardOldAppData = $env:APPDATA
$rewardOldLocalData = $env:LOCALAPPDATA
try {
    if (!$SkipBuild) {
        dotnet build (Join-Path $rewardProject 'Kuros.csproj') --no-restore --verbosity quiet -clp:ErrorsOnly
        if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
    }
    $env:APPDATA = Join-Path $rewardRun 'roaming'
    $env:LOCALAPPDATA = Join-Path $rewardRun 'local'
    New-Item -ItemType Directory -Path $rewardRun,$env:APPDATA,$env:LOCALAPPDATA -Force | Out-Null
    $rewardOutput = Join-Path $rewardRun 'stdout.log'
    $rewardErrors = Join-Path $rewardRun 'stderr.log'
    $rewardAction = '--' + $Mode.ToLowerInvariant() + '-rewards'
    $rewardArguments = @('--headless','--path',('"'+$rewardProject+'"'),'-s','res://scripts/tools/RunRewardCatalogCsv.gd','--',$rewardAction,('--data-dir="'+$DataDirectory+'"'))
    $rewardProcess = Start-Process -FilePath $GodotPath -ArgumentList $rewardArguments -WorkingDirectory $rewardProject -WindowStyle Hidden -PassThru -RedirectStandardOutput $rewardOutput -RedirectStandardError $rewardErrors
    $rewardHandle = $rewardProcess.Handle
    if (!$rewardProcess.WaitForExit(60000)) { $rewardProcess.Kill(); throw 'Reward CSV command timed out.' }
    $rewardProcess.Refresh()
    Get-Content -LiteralPath $rewardOutput | Select-String '\[RewardCatalogCsv\]' | ForEach-Object { $_.Line }
    if ($rewardProcess.ExitCode -ne 0) { Get-Content -LiteralPath $rewardErrors -Tail 20; throw "Reward CSV command failed: $($rewardProcess.ExitCode)" }
    $rewardUnexpected = Get-Content -LiteralPath $rewardErrors | Select-String '^ERROR:|^SCRIPT ERROR' | Where-Object { $_.Line -notmatch 'custom_samplers' }
    if ($rewardUnexpected) { $rewardUnexpected | ForEach-Object { $_.Line }; throw 'Unexpected runtime errors.' }
} finally {
    $env:APPDATA = $rewardOldAppData
    $env:LOCALAPPDATA = $rewardOldLocalData
}
