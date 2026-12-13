param([string]$GodotPath = '', [switch]$SkipBuild)
$ErrorActionPreference = 'Stop'
$rewardEditorProject = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
if (!$GodotPath) {
    $GodotPath = Join-Path (Split-Path $rewardEditorProject -Parent) 'godot-editor-windows-mono/godot-4.2-4.5.1-stable-mono.exe'
}
if (!(Test-Path -LiteralPath $GodotPath)) { throw 'Specify the Godot executable using -GodotPath.' }
$rewardEditorReview = Join-Path $rewardEditorProject '.godot/challenge-check'
$rewardEditorOldAppData = $env:APPDATA
$rewardEditorOldLocalData = $env:LOCALAPPDATA
try {
    New-Item -ItemType Directory -Path $rewardEditorReview -Force | Out-Null
    if (!$SkipBuild) {
        dotnet build (Join-Path $rewardEditorProject 'Kuros.csproj') --no-restore --verbosity quiet -clp:ErrorsOnly
        if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
    }
    $env:APPDATA = Join-Path $rewardEditorReview 'roaming'
    $env:LOCALAPPDATA = Join-Path $rewardEditorReview 'local'
    New-Item -ItemType Directory -Path $env:APPDATA,$env:LOCALAPPDATA -Force | Out-Null
    $rewardEditorOutput = Join-Path $rewardEditorReview 'editor-stdout.log'
    $rewardEditorErrors = Join-Path $rewardEditorReview 'editor-stderr.log'
    $rewardEditorArgs = @('--headless','--editor','--path',('"'+$rewardEditorProject+'"'),'--audio-driver','Dummy',
        '--script','res://scripts/tests/RewardEditorSerializationProbe.gd')
    $rewardEditorProcess = Start-Process -FilePath $GodotPath -ArgumentList $rewardEditorArgs -WorkingDirectory $rewardEditorProject -WindowStyle Hidden -RedirectStandardOutput $rewardEditorOutput -RedirectStandardError $rewardEditorErrors -PassThru
    $rewardEditorHandle = $rewardEditorProcess.Handle
    if (!$rewardEditorProcess.WaitForExit(45000)) { $rewardEditorProcess.Kill(); throw 'Editor resource probe timed out.' }
    $rewardEditorProcess.Refresh()
    Write-Output ('Editor process exit code: '+$rewardEditorProcess.ExitCode)
    Get-Content -LiteralPath $rewardEditorOutput | Select-String '\[RewardEditorProbe\]' | ForEach-Object { $_.Line }
    if ($rewardEditorProcess.ExitCode -ne 0 -or !(Select-String -LiteralPath $rewardEditorOutput -Pattern '\[RewardEditorProbe\] COMPLETE' -Quiet)) {
        Get-Content -LiteralPath $rewardEditorErrors -Tail 30
        throw 'Editor resource probe failed.'
    }
    $rewardEditorUnexpected = Get-Content -LiteralPath $rewardEditorErrors | Select-String '^ERROR:|^SCRIPT ERROR' | Where-Object { $_.Line -notmatch 'custom_samplers' }
    if ($rewardEditorUnexpected) { $rewardEditorUnexpected | ForEach-Object { $_.Line }; throw 'Unexpected editor resource errors.' }
} finally {
    $env:APPDATA = $rewardEditorOldAppData
    $env:LOCALAPPDATA = $rewardEditorOldLocalData
}
