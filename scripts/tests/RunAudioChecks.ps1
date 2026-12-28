param([string]$GodotPath = '', [switch]$SkipBuild, [ValidateRange(5, 600)][int]$TimeoutSeconds = 90)
$ErrorActionPreference = 'Stop'
$project = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
if (!$GodotPath) {
    $GodotPath = Join-Path (Split-Path $project -Parent) 'godot-editor-windows-mono/godot-4.2-4.5.1-stable-mono.exe'
}
if (!$SkipBuild) {
    dotnet build (Join-Path $project 'Kuros.csproj') --no-restore --verbosity quiet -clp:ErrorsOnly
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
}

$review = Join-Path $project '.godot/audio-check'
$oldRoaming = $env:APPDATA
$oldLocal = $env:LOCALAPPDATA
try {
    $env:APPDATA = Join-Path $review 'roaming'
    $env:LOCALAPPDATA = Join-Path $review 'local'
    New-Item -ItemType Directory -Path $env:APPDATA,$env:LOCALAPPDATA -Force | Out-Null
    $arguments = @('--path',('"'+$project+'"'),'--audio-driver','Dummy','--rendering-method','gl_compatibility',
        '--position','-32000,-32000','--resolution','1280x720','--max-fps','60','--fixed-fps','60',
        'res://scenes/tests/ChallengeRoomPreview.tscn','--','--check-audio')
    foreach ($pass in 'first','reload') {
        if ($pass -eq 'reload') { $arguments += '--audio-reload' }
        $stdout = Join-Path $review "$pass-stdout.log"
        $stderr = Join-Path $review "$pass-stderr.log"
        $runner = Start-Process -FilePath $GodotPath -ArgumentList $arguments -WorkingDirectory $project -WindowStyle Hidden -PassThru -RedirectStandardOutput $stdout -RedirectStandardError $stderr
        $handle = $runner.Handle
        if (!$runner.WaitForExit($TimeoutSeconds * 1000)) { $runner.Kill(); throw 'Audio probe timed out.' }
        $runner.Refresh()
        Get-Content -LiteralPath $stdout -Encoding UTF8 | Select-String '^\[AudioProbe\]' | ForEach-Object { $_.Line }
        $errors = Get-Content -LiteralPath $stderr -Encoding UTF8 | Select-String '^ERROR:|^SCRIPT ERROR|^Unhandled exception|\[AudioProbe\] FAIL'
        if ($runner.ExitCode -ne 0 -or $errors -or !(Select-String -LiteralPath $stdout -Pattern '^\[AudioProbe\] COMPLETE' -Quiet)) {
            Get-Content -LiteralPath $stderr -Encoding UTF8 -Tail 28
            throw "Audio probe failed (exit $($runner.ExitCode)). See $stdout and $stderr"
        }
    }
} finally {
    $env:APPDATA = $oldRoaming
    $env:LOCALAPPDATA = $oldLocal
}
