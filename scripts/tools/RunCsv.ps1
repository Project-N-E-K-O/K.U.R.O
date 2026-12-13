param(
    [ValidateSet('Export','Import','Validate')][string]$Mode = 'Export',
    [ValidateSet('Base','Rooms','Rewards','All')][string]$Scope = 'All',
    [string]$DataDirectory = 'res://data',
    [string]$GodotPath = '',
    [switch]$SkipBuild
)
$ErrorActionPreference = 'Stop'
if ($Mode -eq 'Validate' -and $Scope -ne 'Rewards') { throw 'Validate currently supports -Scope Rewards only.' }
$csvProject = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
if (!$GodotPath) { $GodotPath = Join-Path (Split-Path $csvProject -Parent) 'godot-editor-windows-mono/godot-4.2-4.5.1-stable-mono.exe' }
if (!(Test-Path -LiteralPath $GodotPath)) { throw 'Specify the Godot executable using -GodotPath.' }
if ($DataDirectory.Contains('"')) { throw 'DataDirectory cannot contain a double quote.' }
$csvRun = Join-Path $csvProject '.godot/csv-run'
$csvOldAppData = $env:APPDATA
$csvOldLocalData = $env:LOCALAPPDATA
try {
    if (!$SkipBuild) {
        dotnet build (Join-Path $csvProject 'Kuros.csproj') --no-restore --verbosity quiet -clp:ErrorsOnly
        if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
    }
    $env:APPDATA = Join-Path $csvRun 'roaming'
    $env:LOCALAPPDATA = Join-Path $csvRun 'local'
    New-Item -ItemType Directory -Path $csvRun,$env:APPDATA,$env:LOCALAPPDATA -Force | Out-Null
    $csvOutput = Join-Path $csvRun 'stdout.log'
    $csvErrors = Join-Path $csvRun 'stderr.log'
    $csvArguments = @('--headless','--path',('"'+$csvProject+'"'),'-s','res://scripts/tools/RunCsv.gd','--',
        ('--mode='+$Mode.ToLowerInvariant()),('--scope='+$Scope.ToLowerInvariant()),('--data-dir="'+$DataDirectory+'"'))
    $csvProcess = Start-Process -FilePath $GodotPath -ArgumentList $csvArguments -WorkingDirectory $csvProject -WindowStyle Hidden -PassThru -RedirectStandardOutput $csvOutput -RedirectStandardError $csvErrors
    $csvHandle = $csvProcess.Handle
    if (!$csvProcess.WaitForExit(60000)) { $csvProcess.Kill(); throw 'CSV command timed out.' }
    $csvProcess.Refresh()
    Get-Content -LiteralPath $csvOutput | Select-String '^\[(CsvTool|ExportCsv|ImportCsv|HotelRoomCatalogCsv|RewardCatalogCsv)\]' | ForEach-Object { $_.Line }
    if ($csvProcess.ExitCode -ne 0) { Get-Content -LiteralPath $csvErrors -Tail 25; throw "CSV command failed: $($csvProcess.ExitCode)" }
    $csvUnexpected = Get-Content -LiteralPath $csvErrors | Select-String '^ERROR:|^SCRIPT ERROR' | Where-Object { $_.Line -notmatch 'custom_samplers' }
    if ($csvUnexpected) { $csvUnexpected | ForEach-Object { $_.Line }; throw 'Unexpected runtime errors.' }
} finally {
    $env:APPDATA = $csvOldAppData
    $env:LOCALAPPDATA = $csvOldLocalData
}
