param([string]$GodotPath = '')
$ErrorActionPreference = 'Stop'
$challengeProject = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
if (!$GodotPath) {
    $GodotPath = Join-Path (Split-Path $challengeProject -Parent) 'godot-editor-windows-mono/godot-4.2-4.5.1-stable-mono.exe'
}
if (!(Test-Path -LiteralPath $GodotPath)) { throw 'Specify the Godot executable using -GodotPath.' }
$challengeReview = Join-Path $challengeProject '.godot/challenge-check'
$challengeOldAppData = $env:APPDATA
$challengeOldLocalData = $env:LOCALAPPDATA
try {
    New-Item -ItemType Directory -Path $challengeReview -Force | Out-Null
    dotnet build (Join-Path $challengeProject 'Kuros.csproj') --no-restore --verbosity quiet -clp:ErrorsOnly
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
    $env:APPDATA = Join-Path $challengeReview 'roaming'
    $env:LOCALAPPDATA = Join-Path $challengeReview 'local'
    New-Item -ItemType Directory -Path $env:APPDATA,$env:LOCALAPPDATA -Force | Out-Null
    $challengeOutput = Join-Path $challengeReview 'runner-stdout.log'
    $challengeErrors = Join-Path $challengeReview 'runner-stderr.log'
    $challengeArgs = @('--headless','--path',('"'+$challengeProject+'"'),'--audio-driver','Dummy','res://scenes/tests/ChallengeRoomProbe.tscn')
    $challengeProcess = Start-Process -FilePath $GodotPath -ArgumentList $challengeArgs -WorkingDirectory $challengeProject -WindowStyle Hidden -RedirectStandardOutput $challengeOutput -RedirectStandardError $challengeErrors -PassThru
    $challengeProcessHandle = $challengeProcess.Handle # Retain the native handle before a short-lived process exits.
    if (!$challengeProcess.WaitForExit(90000)) { $challengeProcess.Kill(); throw 'Challenge probe timed out.' }
    $challengeProcess.Refresh()
    Write-Output ("Challenge process exit code: " + $challengeProcess.ExitCode)
    Get-Content -LiteralPath $challengeOutput | Select-String '\[ChallengeProbe\] (COMPLETE|FAIL)' | ForEach-Object { $_.Line }
    if ($challengeProcess.ExitCode -ne 0 -or !(Select-String -LiteralPath $challengeOutput -Pattern '\[ChallengeProbe\] COMPLETE' -Quiet)) {
        Get-Content -LiteralPath $challengeErrors -Tail 30
        throw "Challenge probe failed: $($challengeProcess.ExitCode)"
    }
    $challengeUnexpected = Get-Content -LiteralPath $challengeErrors | Select-String '^ERROR:|^SCRIPT ERROR' | Where-Object { $_.Line -notmatch 'custom_samplers' }
    if ($challengeUnexpected) { $challengeUnexpected | ForEach-Object { $_.Line }; throw 'Unexpected runtime errors.' }
} finally {
    $env:APPDATA = $challengeOldAppData
    $env:LOCALAPPDATA = $challengeOldLocalData
}
