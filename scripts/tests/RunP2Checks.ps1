param([string]$GodotPath = '', [switch]$SkipBuild, [switch]$Rendered, [switch]$Progress, [switch]$Parcel, [switch]$MapConsole, [switch]$CombatReaction, [switch]$Healing,
    [ValidateRange(1, 3600)][int]$TimeoutSeconds = $(if ($Rendered) { 300 } else { 90 }))
$ErrorActionPreference = 'Stop'
if ($Healing -and ($Progress -or $Parcel -or $MapConsole -or $CombatReaction)) {
    throw 'Run -Healing separately from other probes.'
}
if ($CombatReaction -and ($Progress -or $Parcel -or $MapConsole)) {
    throw 'Run -CombatReaction separately from other probes.'
}
if ($MapConsole -and ($Progress -or $Parcel)) {
    throw 'Run -MapConsole separately from -Progress or -Parcel.'
}
$project = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
if (!$GodotPath) {
    $GodotPath = Join-Path (Split-Path $project -Parent) 'godot-editor-windows-mono/godot-4.2-4.5.1-stable-mono.exe'
}
$review = Join-Path $project '.godot/p2-check'
$oldCapture = $env:KURO_PARCEL_CAPTURE_DIR
if ($Parcel) {
    $review = Join-Path ([IO.Path]::GetTempPath()) ('Kuros/.godot/p2-check/' + [Guid]::NewGuid().ToString('N'))
    Write-Host "Logs $review"
}
$oldRoaming = $env:APPDATA
$oldLocal = $env:LOCALAPPDATA
try {
    if (!$SkipBuild) {
        dotnet build (Join-Path $project 'Kuros.csproj') --no-restore --verbosity quiet -clp:ErrorsOnly
        if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
    }
    if ($Parcel) {
        if (!$oldCapture) { $env:KURO_PARCEL_CAPTURE_DIR = $review }
        if ($Rendered) { Write-Host "Captures $env:KURO_PARCEL_CAPTURE_DIR" }
    }
    $env:APPDATA = Join-Path $review 'roaming'
    $env:LOCALAPPDATA = Join-Path $review 'local'
    New-Item -ItemType Directory -Path $env:APPDATA,$env:LOCALAPPDATA -Force | Out-Null
    $stdout = Join-Path $review 'stdout.log'
    $stderr = Join-Path $review 'stderr.log'
    $arguments = @('--path',('"'+$project+'"'),'--fixed-fps','60','--audio-driver','Dummy')
    if ($Rendered) { $arguments += @('--rendering-method','gl_compatibility','--position','-32000,-32000','--resolution','1280x720') }
    else { $arguments += '--headless' }
    $arguments += if ($Parcel) { 'res://scenes/tests/CoreParcelProbe.tscn' } elseif ($Progress) { 'res://scenes/tests/P2ProgressProbe.tscn' } else { 'res://scenes/tests/P2TaskProbe.tscn' }
    if ($MapConsole) { $arguments += @('--','--map-console') }
    if ($CombatReaction) { $arguments += @('--','--combat-reaction') }
    if ($Healing) { $arguments += @('--','--healing') }
    $tag = if ($Parcel) { '\[Parcel\]' } else { '\[P2Probe\]' }
    # 住宅管理在独立进程中读回驻点测试写入的存档。
    $passes = if ($Progress -and !$Parcel) { 2 } else { 1 }
    for ($pass = 0; $pass -lt $passes; $pass++) {
        if ($pass -eq 1) {
            $arguments += @('--','--reload-home')
            $stdout = Join-Path $review 'home-stdout.log'
            $stderr = Join-Path $review 'home-stderr.log'
        }
        $runner = Start-Process -FilePath $GodotPath -ArgumentList $arguments -WorkingDirectory $project -WindowStyle Hidden -PassThru -RedirectStandardOutput $stdout -RedirectStandardError $stderr
        $handle = $runner.Handle
        $timeoutMs = $TimeoutSeconds * 1000
        if (!$runner.WaitForExit($timeoutMs)) { $runner.Kill(); throw 'Companion probe timed out.' }
        $runner.Refresh()
        Get-Content -LiteralPath $stdout -Encoding UTF8 | Select-String $tag | ForEach-Object { $_.Line }
        $errors = Get-Content -LiteralPath $stderr -Encoding UTF8 | Select-String '^ERROR:|^SCRIPT ERROR|^Unhandled exception' | Where-Object { $_.Line -notmatch 'custom_samplers' }
        if ($runner.ExitCode -ne 0 -or $errors -or !(Select-String -LiteralPath $stdout -Pattern "$tag COMPLETE" -Quiet)) {
            Get-Content -LiteralPath $stderr -Encoding UTF8 -Tail 24
            throw "Companion probe failed (exit $($runner.ExitCode)). See $stdout and $stderr"
        }
    }
} finally {
    $env:APPDATA = $oldRoaming
    $env:LOCALAPPDATA = $oldLocal
    if ($Parcel) { $env:KURO_PARCEL_CAPTURE_DIR = $oldCapture }
}
