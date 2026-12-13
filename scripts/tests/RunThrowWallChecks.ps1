param([string]$GodotPath = '', [switch]$SkipBuild)
$ErrorActionPreference = 'Stop'
$wallProject = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
if (!$GodotPath) { $GodotPath = Join-Path (Split-Path $wallProject -Parent) 'godot-editor-windows-mono/godot-4.2-4.5.1-stable-mono.exe' }
if (!(Test-Path -LiteralPath $GodotPath)) { throw 'Specify the Godot executable using -GodotPath.' }
$wallReview = Join-Path $wallProject '.godot/throw-wall-check'
$wallOldRoaming = $env:APPDATA
$wallOldLocal = $env:LOCALAPPDATA
try {
    New-Item -ItemType Directory -Path $wallReview -Force | Out-Null
    if (!$SkipBuild) {
        dotnet build (Join-Path $wallProject 'Kuros.csproj') --no-restore --verbosity quiet -clp:ErrorsOnly
        if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
    }
    $env:APPDATA = Join-Path $wallReview 'roaming'
    $env:LOCALAPPDATA = Join-Path $wallReview 'local'
    New-Item -ItemType Directory -Path $env:APPDATA,$env:LOCALAPPDATA -Force | Out-Null
    $wallOutput = Join-Path $wallReview 'stdout.log'
    $wallErrors = Join-Path $wallReview 'stderr.log'
    $wallProcess = Start-Process -FilePath $GodotPath -ArgumentList @('--headless','--path',('"'+$wallProject+'"'),'--audio-driver','Dummy','res://scenes/tests/ThrowWallProbe.tscn') -WorkingDirectory $wallProject -WindowStyle Hidden -RedirectStandardOutput $wallOutput -RedirectStandardError $wallErrors -PassThru
    $wallHandle = $wallProcess.Handle
    if (!$wallProcess.WaitForExit(45000)) { $wallProcess.Kill(); throw 'Throw wall probe timed out.' }
    $wallProcess.Refresh()
    Write-Output ('Throw wall process exit code: ' + $wallProcess.ExitCode)
    Get-Content -LiteralPath $wallOutput | Select-String '\[ThrowWallProbe\] (COMPLETE|FAIL)' | ForEach-Object { $_.Line }
    if ($wallProcess.ExitCode -ne 0 -or !(Select-String -LiteralPath $wallOutput -Pattern '\[ThrowWallProbe\] COMPLETE' -Quiet)) {
        Get-Content -LiteralPath $wallErrors -Tail 35
        throw 'Throw wall probe failed.'
    }
    $wallUnexpected = @(Get-Content -LiteralPath $wallErrors | Select-String '^ERROR:|^SCRIPT ERROR' | Where-Object { $_.Line -notmatch 'custom_samplers' })
    if ($wallUnexpected.Count) { $wallUnexpected | ForEach-Object { $_.Line }; throw 'Unexpected runtime errors.' }
} finally {
    $env:APPDATA = $wallOldRoaming
    $env:LOCALAPPDATA = $wallOldLocal
}
