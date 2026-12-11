param([string]$GodotPath = '', [switch]$SkipBuild, [switch]$WithGrid, [switch]$ConfiguredPool, [switch]$ArrivalOnly)
$ErrorActionPreference = 'Stop'
if ($ConfiguredPool) { $WithGrid = $true }
$portalProject = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
if (!$GodotPath) { $GodotPath = Join-Path (Split-Path $portalProject -Parent) 'godot-editor-windows-mono/godot-4.2-4.5.1-stable-mono.exe' }
if (!(Test-Path -LiteralPath $GodotPath)) { throw 'Specify the Godot executable using -GodotPath.' }
$portalReview = Join-Path $portalProject '.godot/hidden-portal-check'
$portalOldRoaming = $env:APPDATA
$portalOldLocal = $env:LOCALAPPDATA
try {
    New-Item -ItemType Directory -Path $portalReview -Force | Out-Null
    if (!$SkipBuild) {
        dotnet build (Join-Path $portalProject 'Kuros.csproj') --no-restore --verbosity quiet -clp:ErrorsOnly
        if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
    }
    $env:APPDATA = Join-Path $portalReview 'roaming'
    $env:LOCALAPPDATA = Join-Path $portalReview 'local'
    New-Item -ItemType Directory -Path $env:APPDATA,$env:LOCALAPPDATA -Force | Out-Null
    $portalLogPrefix = if ($ArrivalOnly) { 'arrival-' } elseif ($ConfiguredPool) { 'configured-grid-' } elseif ($WithGrid) { 'grid-' } else { '' }
    $portalOutput = Join-Path $portalReview ($portalLogPrefix + 'stdout.log')
    $portalErrors = Join-Path $portalReview ($portalLogPrefix + 'stderr.log')
    $portalArguments = @('--path',('"'+$portalProject+'"'),'--audio-driver','Dummy')
    # 完整楼层使用后台真实渲染；基础状态/物理检查无界面运行。两种模式都检查进程退出码。
    if ($WithGrid) { $portalArguments += @('--rendering-method','gl_compatibility','--position','-32000,-32000','--resolution','1280x720') }
    else { $portalArguments += '--headless' }
    $portalArguments += 'res://scenes/tests/HiddenPortalProbe.tscn'
    if ($WithGrid) { $portalArguments += @('--','--grid') }
    if ($WithGrid -and $ConfiguredPool) { $portalArguments += '--configured-pool' }
    if ($ArrivalOnly) { if (!$WithGrid) { $portalArguments += '--' }; $portalArguments += '--arrival-only' }
    $portalProcess = Start-Process -FilePath $GodotPath -ArgumentList $portalArguments -WorkingDirectory $portalProject -WindowStyle Hidden -RedirectStandardOutput $portalOutput -RedirectStandardError $portalErrors -PassThru
    $portalHandle = $portalProcess.Handle
    if (!$portalProcess.WaitForExit(45000)) { $portalProcess.Kill(); throw 'Hidden portal probe timed out.' }
    $portalProcess.Refresh()
    Write-Output ('Hidden portal process exit code: ' + $portalProcess.ExitCode)
    Get-Content -LiteralPath $portalOutput | Select-String '\[HiddenPortalProbe\] (COMPLETE|FAIL)' | ForEach-Object { $_.Line }
    if ($portalProcess.ExitCode -ne 0 -or !(Select-String -LiteralPath $portalOutput -Pattern '\[HiddenPortalProbe\] COMPLETE' -Quiet)) {
        Get-Content -LiteralPath $portalErrors -Tail 35
        throw 'Hidden portal probe failed.'
    }
    $portalUnexpected = @(Get-Content -LiteralPath $portalErrors | Select-String '^ERROR:|^SCRIPT ERROR' | Where-Object { $_.Line -notmatch 'custom_samplers' })
    if ($portalUnexpected.Count) { $portalUnexpected | ForEach-Object { $_.Line }; throw 'Unexpected runtime errors.' }
} finally {
    $env:APPDATA = $portalOldRoaming
    $env:LOCALAPPDATA = $portalOldLocal
}

