param([string]$GodotPath = '')
$ErrorActionPreference = 'Stop'
$throwProject = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
if (!$GodotPath) { $GodotPath = Join-Path (Split-Path $throwProject -Parent) 'godot-editor-windows-mono/godot-4.2-4.5.1-stable-mono.exe' }
if (!(Test-Path -LiteralPath $GodotPath)) { throw 'Specify the Godot executable using -GodotPath.' }
$throwReview = Join-Path $throwProject '.godot/throw-knockback-check'
$throwOldAppData = $env:APPDATA
$throwOldLocalData = $env:LOCALAPPDATA
try {
    New-Item -ItemType Directory -Path $throwReview -Force | Out-Null
    dotnet build (Join-Path $throwProject 'Kuros.csproj') --no-restore --verbosity quiet -clp:ErrorsOnly
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
    $env:APPDATA = Join-Path $throwReview 'roaming'
    $env:LOCALAPPDATA = Join-Path $throwReview 'local'
    New-Item -ItemType Directory -Path $env:APPDATA,$env:LOCALAPPDATA -Force | Out-Null
    $throwOutput = Join-Path $throwReview 'stdout.log'
    $throwErrors = Join-Path $throwReview 'stderr.log'
    $throwProcess = Start-Process -FilePath $GodotPath -ArgumentList @('--headless','--path',('"'+$throwProject+'"'),'--audio-driver','Dummy','res://scenes/tests/ThrowKnockbackProbe.tscn') -WorkingDirectory $throwProject -WindowStyle Hidden -RedirectStandardOutput $throwOutput -RedirectStandardError $throwErrors -PassThru
    $throwHandle = $throwProcess.Handle
    if (!$throwProcess.WaitForExit(45000)) { $throwProcess.Kill(); throw 'Throw knockback probe timed out.' }
    $throwProcess.Refresh()
    Write-Output ('Throw knockback process exit code: ' + $throwProcess.ExitCode)
    Get-Content -LiteralPath $throwOutput | Select-String '\[ThrowKnockbackProbe\] (COMPLETE|FAIL)' | ForEach-Object { $_.Line }
    if ($throwProcess.ExitCode -ne 0 -or !(Select-String -LiteralPath $throwOutput -Pattern '\[ThrowKnockbackProbe\] COMPLETE' -Quiet)) {
        Get-Content -LiteralPath $throwErrors -Tail 35
        throw 'Throw knockback probe failed.'
    }
    $throwUnexpected = @(Get-Content -LiteralPath $throwErrors | Select-String '^ERROR:|^SCRIPT ERROR' | Where-Object { $_.Line -notmatch 'custom_samplers' })
    if ($throwUnexpected.Count) { $throwUnexpected | ForEach-Object { $_.Line }; throw 'Unexpected runtime errors.' }
} finally {
    $env:APPDATA = $throwOldAppData
    $env:LOCALAPPDATA = $throwOldLocalData
}
