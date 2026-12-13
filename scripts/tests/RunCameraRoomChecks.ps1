param([string]$GodotPath = '')
$ErrorActionPreference = 'Stop'
$cameraProject = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
if (!$GodotPath) { $GodotPath = Join-Path (Split-Path $cameraProject -Parent) 'godot-editor-windows-mono/godot-4.2-4.5.1-stable-mono.exe' }
$cameraReview = Join-Path $cameraProject ('.godot/camera-zone-check/project-' + [Guid]::NewGuid().ToString('N'))
dotnet build (Join-Path $cameraProject 'Kuros.csproj') --no-restore --verbosity quiet -clp:ErrorsOnly
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
New-Item -ItemType Directory -Path $cameraReview -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $cameraProject 'scripts') -Destination (Join-Path $cameraReview 'scripts') -Recurse
New-Item -ItemType Directory -Path (Join-Path $cameraReview '.godot/mono/temp/bin'),(Join-Path $cameraReview 'authored') -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $cameraProject '.godot/mono/temp/bin/Debug') -Destination (Join-Path $cameraReview '.godot/mono/temp/bin/Debug') -Recurse
Copy-Item -LiteralPath (Join-Path $cameraProject 'scenes/newlevels/B_begin_01.tscn'),(Join-Path $cameraProject 'scenes/loading/Loading_elevator.tscn') -Destination (Join-Path $cameraReview 'authored')
[IO.File]::WriteAllText((Join-Path $cameraReview 'project.godot'), @'
config_version=5
[application]
config/name="KurosCameraRoomCheck"
config/features=PackedStringArray("4.5", "C#")
[dotnet]
project/assembly_name="Kuros"
[rendering]
renderer/rendering_method="gl_compatibility"
'@)
[IO.File]::WriteAllText((Join-Path $cameraReview 'probe.tscn'), @'
[gd_scene load_steps=2 format=3]
[ext_resource type="Script" path="res://scripts/tests/CameraRoomZonesProbe.cs" id="1"]
[node name="CameraRoomZonesProbe" type="Node"]
script = ExtResource("1")
'@)
$cameraOldAppData = $env:APPDATA; $cameraOldLocalData = $env:LOCALAPPDATA
try {
    $env:APPDATA = Join-Path $cameraReview 'roaming'; $env:LOCALAPPDATA = Join-Path $cameraReview 'local'
    New-Item -ItemType Directory -Path $env:APPDATA,$env:LOCALAPPDATA -Force | Out-Null
    $cameraOut = Join-Path $cameraReview 'stdout.log'; $cameraErr = Join-Path $cameraReview 'stderr.log'
    $cameraProcess = Start-Process -FilePath $GodotPath -ArgumentList @('--headless','--path',('"'+$cameraReview+'"'),'res://probe.tscn') -WindowStyle Hidden -PassThru -RedirectStandardOutput $cameraOut -RedirectStandardError $cameraErr
    $cameraHandle = $cameraProcess.Handle
    if (!$cameraProcess.WaitForExit(45000)) { $cameraProcess.Kill(); throw 'Camera probe timed out.' }
    $cameraProcess.Refresh()
    Get-Content -LiteralPath $cameraOut | Select-String '^\[CameraRoomZones\]' | ForEach-Object { $_.Line }
    if ($cameraProcess.ExitCode -ne 0 -or !(Select-String -LiteralPath $cameraOut -Pattern '\[CameraRoomZones\] COMPLETE' -Quiet) -or (Select-String -LiteralPath $cameraErr -Pattern '^ERROR:|^SCRIPT ERROR' -Quiet)) {
        Get-Content -LiteralPath $cameraErr -Tail 25
        throw 'Camera room checks failed.'
    }
    Write-Output ('Camera room process exit code: ' + $cameraProcess.ExitCode)
    Write-Output ('Logs: ' + $cameraReview)
} finally { $env:APPDATA = $cameraOldAppData; $env:LOCALAPPDATA = $cameraOldLocalData }
