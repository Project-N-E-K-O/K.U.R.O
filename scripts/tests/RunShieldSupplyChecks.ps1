param([string]$GodotPath = '', [switch]$Rendered)
$ErrorActionPreference = 'Stop'
$project = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
if (!$GodotPath) {
    $GodotPath = Join-Path (Split-Path $project -Parent) 'godot-editor-windows-mono/godot-4.2-4.5.1-stable-mono.exe'
}
$run = Join-Path ([IO.Path]::GetTempPath()) ('KuroShieldSupplyChecks/' + [Guid]::NewGuid().ToString('N'))
$saved = @($env:APPDATA, $env:LOCALAPPDATA)
$game = $null
try {
    $env:APPDATA = Join-Path $run 'roaming'
    $env:LOCALAPPDATA = Join-Path $run 'local'
    New-Item -ItemType Directory -Force -Path $env:APPDATA,$env:LOCALAPPDATA | Out-Null
    $arguments = @('--fixed-fps','60','--audio-driver','Dummy','--quit-after','1850')
    if ($Rendered) { $arguments += @('--windowed','--position','-32000,-32000','--resolution','1280x720') }
    else { $arguments += '--headless' }
    $arguments += 'res://scenes/tests/ShieldSupplyProbe.tscn'
    $out = Join-Path $run 'out.txt'
    $err = Join-Path $run 'err.txt'
    Write-Output "Shield supply logs and captures in $run"
    $game = Start-Process -FilePath $GodotPath -WorkingDirectory $project -ArgumentList $arguments -WindowStyle Hidden -PassThru -RedirectStandardOutput $out -RedirectStandardError $err
    if (!$game.WaitForExit(120000)) { throw 'Shield supply checks timed out.' }
    $game.Refresh()
    $checks = Get-Content -LiteralPath $out -Encoding UTF8 | Where-Object { $_ -match '^\[ShieldSupply\]' }
    $checks
    $errorsFound = Get-Content -LiteralPath $err -Encoding UTF8 | Where-Object {
        $_ -match '^(SCRIPT ERROR|ERROR):|Unhandled exception' -and ($Rendered -or $_ -notmatch 'actions\.custom_samplers\.has')
    }
    if ($game.ExitCode -ne 0 -or $checks -notcontains '[ShieldSupply] COMPLETE' -or $errorsFound) {
        $errorsFound | Select-Object -First 15
        throw 'Shield supply checks failed.'
    }
} finally {
    if ($game -and !$game.HasExited) { $game.Kill(); $game.WaitForExit() }
    $env:APPDATA,$env:LOCALAPPDATA = $saved
}
