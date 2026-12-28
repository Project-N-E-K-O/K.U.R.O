param([string]$GodotPath = '', [switch]$Rendered, [switch]$SkipBuild)
$ErrorActionPreference = 'Stop'
$project = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
if (!$GodotPath) {
    $GodotPath = Join-Path (Split-Path $project -Parent) 'godot-editor-windows-mono/godot-4.2-4.5.1-stable-mono.exe'
}
if (!$SkipBuild) {
    dotnet build (Join-Path $project 'Kuros.csproj') --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
}

$run = Join-Path ([IO.Path]::GetTempPath()) ('KuroRogueChecks/' + [Guid]::NewGuid().ToString('N'))
$saved = @($env:APPDATA, $env:LOCALAPPDATA)
$game = $null
try {
    $env:APPDATA = Join-Path $run 'roaming'
    $env:LOCALAPPDATA = Join-Path $run 'local'
    New-Item -ItemType Directory -Force -Path $env:APPDATA,$env:LOCALAPPDATA | Out-Null
    Write-Output "Rogue AI logs and captures in $run"
    foreach ($test in 'RogueEncounterChecks','RogueTurretChecks','RogueCannonChecks',
        'CannonAssistChecks','GroundWarningChecks','CannonBaseChecks','CannonBounceChecks','CannonChargeChecks',
        'CannonMeleeChecks','CannonFloodChecks','RogueAIPart2Probe') {
        $arguments = @('--fixed-fps','60','--audio-driver','Dummy','--quit-after','8500')
        if ($Rendered) { $arguments += @('--windowed','--position','-32000,-32000','--resolution','1280x720') }
        else { $arguments += '--headless' }
        $arguments += @('--script',"res://scripts/tests/$test.gd")
        if ($Rendered) { $arguments += @('--','--capture',"--capture=`"$run`"") }
        $out = Join-Path $run "$test.log"
        $err = Join-Path $run "$test.err"
        $game = Start-Process -FilePath $GodotPath -WorkingDirectory $project -ArgumentList $arguments -WindowStyle Hidden -PassThru -RedirectStandardOutput $out -RedirectStandardError $err
        if (!$game.WaitForExit(240000)) { throw "$test timed out" }
        $game.Refresh()
        $checks = Get-Content -LiteralPath $out -Encoding UTF8 | Where-Object { $_ -match '^\[(FCheck|Turret|Cannon|Indicator|RoguePart2)\]' }
        $checks
        $errorsFound = Get-Content -LiteralPath $err -Encoding UTF8 | Where-Object {
            $_ -match '^(SCRIPT ERROR|ERROR):|Unhandled exception' -and ($Rendered -or $_ -notmatch 'actions\.custom_samplers\.has')
        }
        if ($game.ExitCode -ne 0 -or !($checks -match 'COMPLETE (errors|failures)=0$') -or $errorsFound) {
            $errorsFound | Select-Object -First 15
            throw "$test failed"
        }
    }
} finally {
    if ($game -and !$game.HasExited) { $game.Kill(); $game.WaitForExit() }
    $env:APPDATA,$env:LOCALAPPDATA = $saved
}
& (Join-Path $PSScriptRoot 'RunShieldSupplyChecks.ps1') -GodotPath $GodotPath -Rendered:$Rendered
