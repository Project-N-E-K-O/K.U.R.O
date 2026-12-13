param([string]$GodotPath = '')
$ErrorActionPreference = 'Stop'
$csvCheckProject = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
if (!$GodotPath) { $GodotPath = Join-Path (Split-Path $csvCheckProject -Parent) 'godot-editor-windows-mono/godot-4.2-4.5.1-stable-mono.exe' }
$csvCheckRoot = Join-Path $csvCheckProject ('.godot/csv-check/project-' + [Guid]::NewGuid().ToString('N'))
$csvCheckCount = 0
function Check-Csv([bool]$Condition, [string]$Message) {
    if (!$Condition) { throw $Message }
    $script:csvCheckCount++
    Write-Output ('[CsvChecks] PASS ' + $Message)
}
function Get-CsvResourceHash([string]$Root) {
    $records = Get-ChildItem -LiteralPath (Join-Path $Root 'resources'),(Join-Path $Root 'scenes') -Recurse -File | Sort-Object FullName
    return (($records | ForEach-Object { $_.FullName + ':' + (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash }) -join "`n")
}
function Write-CsvFixture([string]$Path, [object[]]$Rows) {
    $lines = $Rows | ConvertTo-Csv -NoTypeInformation -WarningAction SilentlyContinue
    [IO.File]::WriteAllText($Path,($lines -join "`r`n")+"`r`n",[Text.UTF8Encoding]::new($true))
}
function Invoke-CsvCheck([string]$Script, [string[]]$Arguments = @(), [int]$ExpectedExit = 0, [switch]$Rendered, [switch]$AllowRoomValidationErrors) {
    $sequence = [Guid]::NewGuid().ToString('N')
    $stdout = Join-Path $csvCheckRoot ($sequence + '-stdout.log')
    $stderr = Join-Path $csvCheckRoot ($sequence + '-stderr.log')
    $engineArguments = @('--path',('"'+$csvCheckRoot+'"'),'-s',$Script)
    if ($Rendered) { $engineArguments += @('--rendering-method','gl_compatibility','--position','-32000,-32000','--resolution','960x640') }
    else { $engineArguments += '--headless' }
    if ($Arguments.Count) { $engineArguments += '--'; $engineArguments += $Arguments }
    $process = Start-Process -FilePath $GodotPath -ArgumentList $engineArguments -WindowStyle Hidden -PassThru -RedirectStandardOutput $stdout -RedirectStandardError $stderr
    $handle = $process.Handle
    if (!$process.WaitForExit(60000)) { $process.Kill(); throw ('CSV check timed out: ' + $Script) }
    $process.Refresh()
    $output = Get-Content -LiteralPath $stdout -Raw
    $errors = Get-Content -LiteralPath $stderr -Raw
    $unexpectedErrors = $errors
    if ($AllowRoomValidationErrors) { $unexpectedErrors = $errors -replace '(?m)^ERROR: \[HotelRoomCatalogCsv\][^\r\n]*', '' }
    if ($process.ExitCode -ne $ExpectedExit -or ($ExpectedExit -eq 0 -and $unexpectedErrors -match '(?m)^(ERROR:|SCRIPT ERROR)')) {
        Write-Host (($output -split "`n" | Where-Object { $_ -match '^\[(Csv|Export|Import|Hotel|Reward)' }) -join "`n")
        Write-Host (($errors -split "`n" | Select-Object -Last 35) -join "`n")
        throw ('Unexpected result: ' + $Script + ', exit ' + $process.ExitCode)
    }
    return @{ Output = $output; Errors = $errors }
}
dotnet build (Join-Path $csvCheckProject 'Kuros.csproj') --no-restore --verbosity quiet -clp:ErrorsOnly
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
New-Item -ItemType Directory -Path $csvCheckRoot -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $csvCheckProject 'scripts') -Destination (Join-Path $csvCheckRoot 'scripts') -Recurse
$csvCheckBin = Join-Path $csvCheckRoot '.godot/mono/temp/bin'
New-Item -ItemType Directory -Path $csvCheckBin -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $csvCheckProject '.godot/mono/temp/bin/Debug') -Destination (Join-Path $csvCheckBin 'Debug') -Recurse
[IO.File]::WriteAllText((Join-Path $csvCheckRoot 'project.godot'), @'
config_version=5
[application]
config/name="KurosCsvCheck"
config/features=PackedStringArray("4.5", "C#")
[dotnet]
project/assembly_name="Kuros"
[rendering]
renderer/rendering_method="gl_compatibility"
'@)
$csvOldAppData = $env:APPDATA
$csvOldLocalData = $env:LOCALAPPDATA
try {
    $env:APPDATA = Join-Path $csvCheckRoot 'roaming'
    $env:LOCALAPPDATA = Join-Path $csvCheckRoot 'local'
    New-Item -ItemType Directory -Path $env:APPDATA,$env:LOCALAPPDATA -Force | Out-Null
    $result = Invoke-CsvCheck 'res://scripts/tests/CsvToolDriver.gd'
    Check-Csv ($result.Output.Contains('Driver completed')) 'fixtures created inside an isolated project'
    $initial = Get-CsvResourceHash $csvCheckRoot
    foreach ($scope in @('base','rooms','rewards','all')) {
        $result = Invoke-CsvCheck 'res://scripts/tools/RunCsv.gd' @('--mode=export',('--scope='+$scope),('--data-dir=res://export-'+$scope))
        $expected = @{ base=4; rooms=1; rewards=4; all=9 }[$scope]
        Check-Csv (@(Get-ChildItem -LiteralPath (Join-Path $csvCheckRoot ('export-'+$scope)) -Filter '*.csv').Count -eq $expected) ('export scope writes exactly its own tables: ' + $scope)
    }
    Check-Csv ((Get-CsvResourceHash $csvCheckRoot) -eq $initial) 'exports leave source resources unchanged'
    Copy-Item -Path (Join-Path $csvCheckRoot 'export-all/*.csv') -Destination (Join-Path $csvCheckRoot 'data')
    $result = Invoke-CsvCheck 'res://scripts/tools/RunCsv.gd' @('--mode=validate','--scope=rewards')
    Check-Csv ((Get-CsvResourceHash $csvCheckRoot) -eq $initial) 'reward validation never saves resources'
    $result = Invoke-CsvCheck 'res://scripts/tools/RunCsv.gd'
    Check-Csv ($result.Output.Contains('--mode=export|import|validate')) 'bare CLI prints usage without executing an export'
    $result = Invoke-CsvCheck 'res://scripts/tools/RunCsv.gd' @('--mode=validate','--scope=all') 1
    Check-Csv ($result.Errors.Contains('supports --scope=rewards only')) 'unsupported validation scope fails explicitly'
    $result = Invoke-CsvCheck 'res://scripts/tools/RunCsv.gd' @('--mode=export','--scope=typo') 1
    Check-Csv ($result.Errors.Contains('Invalid mode, scope')) 'unknown scope cannot accidentally become all'
    $result = Invoke-CsvCheck 'res://scripts/tools/RunCsv.gd' @('--mode=export','--mode=import') 2
    Check-Csv ($result.Errors.Contains('Invalid/duplicate argument')) 'duplicate CLI options are rejected'
    $edits = @{
        'items.csv' = @{ DisplayName='更新物品' }
        'skills.csv' = @{ DisplayName='更新技能' }
        'loot.csv' = @{ DropChance='0.25' }
        'characters.csv' = @{ Speed='0' }
        'hotel_room_catalog.csv' = @{ ElevatorPreviewName='更新房间' }
        'rewards.csv' = @{ Amount='750' }
        'shop_offers.csv' = @{ BasePrice='17' }
        'chest_rewards.csv' = @{ WeightWithinRarity='3' }
        'chest_profiles.csv' = @{ CommonChancePercent='40'; RareChancePercent='60' }
    }
    foreach ($name in $edits.Keys) {
        $path = Join-Path $csvCheckRoot ('data/'+$name)
        $rows = @(Import-Csv -LiteralPath $path -Encoding UTF8)
        foreach ($row in $rows) { foreach ($field in $edits[$name].Keys) { $row.$field = $edits[$name][$field] } }
        Write-CsvFixture $path $rows
    }
    $characterPath = Join-Path $csvCheckRoot 'data/characters.csv'
    Move-Item -LiteralPath $characterPath -Destination ($characterPath+'.absent')
    $result = Invoke-CsvCheck 'res://scripts/tools/RunCsv.gd' @('--mode=import','--scope=all') 1
    Check-Csv ((Get-CsvResourceHash $csvCheckRoot) -eq $initial -and $result.Errors.Contains('[ImportCsv]')) 'missing table fails before all import writes any resources'
    Move-Item -LiteralPath ($characterPath+'.absent') -Destination $characterPath
    $roomCsv = Join-Path $csvCheckRoot 'data/hotel_room_catalog.csv'
    $roomBytes = [IO.File]::ReadAllBytes($roomCsv)
    $rooms = @(Import-Csv -LiteralPath $roomCsv -Encoding UTF8)
    Write-CsvFixture $roomCsv ($rooms+$rooms)
    $result = Invoke-CsvCheck 'res://scripts/tools/RunCsv.gd' @('--mode=import','--scope=all') 1
    Check-Csv ((Get-CsvResourceHash $csvCheckRoot) -eq $initial -and $result.Errors.Contains('[HotelRoomCatalogCsv]')) 'invalid room catalog is detected before earlier modules write'
    [IO.File]::WriteAllBytes($roomCsv,$roomBytes)
    $result = Invoke-CsvCheck 'res://scripts/tools/RunCsv.gd' @('--mode=import','--scope=all')
    Check-Csv ($result.Output.Contains('COMPLETE import all')) 'all import reports success only after all nine tables finish'
    $result = Invoke-CsvCheck 'res://scripts/tests/CsvToolDriver.gd' @('--verify')
    Check-Csv ($result.Output.Contains('COMPLETE 9 checks')) 'all nine resource results and untouched direct-read texts verified'
    $result = Invoke-CsvCheck 'res://scripts/tests/CsvRoomImportProbe.gd' -AllowRoomValidationErrors
    $roomProbeMatch = [regex]::Match($result.Output,'\[CsvRoomImport\] COMPLETE (\d+) checks')
    Check-Csv ($roomProbeMatch.Success -and $result.Output -notmatch '\[CsvRoomImport\] FAIL') 'room additions, validation, partial updates and export verified in isolation'
    $roomImportChecks = [int]$roomProbeMatch.Groups[1].Value
    $beforeEditor = Get-CsvResourceHash $csvCheckRoot
    $result = Invoke-CsvCheck 'res://scripts/tests/CsvEditorProbe.gd' @() 0 -Rendered
    Check-Csv ($result.Output.Contains('COMPLETE 7 checks') -and (Get-CsvResourceHash $csvCheckRoot) -eq $beforeEditor) 'editor window selection, cancellation, exports and validation share CLI behavior'
    Write-Output ('[CsvChecks] COMPLETE ' + $csvCheckCount + ' orchestration checks + 9 resource checks + 7 window checks + ' + $roomImportChecks + ' room import checks')
    Write-Output ('[CsvChecks] Logs: ' + $csvCheckRoot)
} finally {
    $env:APPDATA = $csvOldAppData
    $env:LOCALAPPDATA = $csvOldLocalData
}
