param([string]$GodotPath = '', [switch]$SkipBuild, [ValidateRange(10, 600)][int]$TimeoutSeconds = 120)
$ErrorActionPreference = 'Stop'
$project = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
if (!$GodotPath) {
    $GodotPath = Join-Path (Split-Path $project -Parent) 'godot-editor-windows-mono/godot-4.2-4.5.1-stable-mono.exe'
}
if (!(Test-Path -LiteralPath $GodotPath)) { throw 'Specify the Godot executable using -GodotPath.' }
if (!$SkipBuild) {
    dotnet build (Join-Path $project 'Kuros.csproj') --no-restore --verbosity quiet -clp:ErrorsOnly
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
}
$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$session = 'Kuros-BlackCards-' + [guid]::NewGuid().ToString('N')
$run = Join-Path $tempRoot $session
$saved = @($env:APPDATA, $env:LOCALAPPDATA)
$game = $null
try {
    New-Item -ItemType Directory -Path $run | Out-Null
    foreach ($probe in 'BlackCard', 'BlackCardHotel') {
        $env:APPDATA = Join-Path $run "$probe/roaming"
        $env:LOCALAPPDATA = Join-Path $run "$probe/local"
        New-Item -ItemType Directory -Path $env:APPDATA,$env:LOCALAPPDATA -Force | Out-Null
        $stdout = Join-Path $run "$probe-out.log"
        $stderr = Join-Path $run "$probe-err.log"
        $arguments = @('--headless','--path',('"'+$project+'"'),'--fixed-fps','60',
            ('res://scenes/tests/' + $probe + 'Probe.tscn'))
        $game = Start-Process -FilePath $GodotPath -ArgumentList $arguments -WorkingDirectory $project -WindowStyle Hidden -PassThru -RedirectStandardOutput $stdout -RedirectStandardError $stderr
        $handle = $game.Handle
        if (!$game.WaitForExit($TimeoutSeconds * 1000)) { throw "$probe timed out." }
        $game.Refresh()
        $lines = Get-Content -LiteralPath $stdout -Encoding UTF8 | Where-Object { $_.StartsWith("[$probe]") }
        $lines
        $errorsFound = Get-Content -LiteralPath $stderr -Encoding UTF8 | Where-Object {
            $_ -match '^(SCRIPT ERROR|ERROR):|Unhandled exception' -and $_ -notmatch 'actions\.custom_samplers\.has'
        }
        if ($game.ExitCode -ne 0 -or !($lines -like '* COMPLETE *') -or $errorsFound) {
            $errorsFound | Select-Object -First 6
            Get-Content -LiteralPath $stderr -Encoding UTF8 -Tail 24
            throw "$probe failed with exit code $($game.ExitCode)."
        }
    }
} finally {
    if ($game -and !$game.HasExited) { $game.Kill(); $game.WaitForExit() }
    $env:APPDATA,$env:LOCALAPPDATA = $saved
    if (Test-Path -LiteralPath $run) {
        $resolved = (Resolve-Path -LiteralPath $run).Path
        if ([IO.Path]::GetDirectoryName($resolved) -eq $tempRoot.TrimEnd('\','/') -and [IO.Path]::GetFileName($resolved) -eq $session) {
            Remove-Item -LiteralPath $resolved -Recurse -Force
        }
    }
}
