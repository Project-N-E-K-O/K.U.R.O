param([string]$GodotPath = '', [switch]$SkipBuild, [switch]$Rendered, [switch]$Editor, [switch]$SkipHudHomeOnly)
$ErrorActionPreference = 'Stop'
$hintProject = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
if (!$GodotPath) { $GodotPath = Join-Path (Split-Path $hintProject -Parent) 'godot-editor-windows-mono/godot-4.2-4.5.1-stable-mono.exe' }
$hintReview = Join-Path $hintProject '.godot/key-hint-check'
$hintOldRoaming = $env:APPDATA
$hintOldLocal = $env:LOCALAPPDATA
try {
    if (!$SkipBuild) {
        dotnet build (Join-Path $hintProject 'Kuros.csproj') --no-restore --verbosity quiet -clp:ErrorsOnly
        if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
    }
    $hintDataPrefix = if ($Editor) { 'editor-' } else { '' }
    $env:APPDATA = Join-Path $hintReview ($hintDataPrefix+'roaming'); $env:LOCALAPPDATA = Join-Path $hintReview ($hintDataPrefix+'local')
    New-Item -ItemType Directory -Path $hintReview,$env:APPDATA,$env:LOCALAPPDATA -Force | Out-Null
    $hintEngineProject = $hintProject
    if ($Editor) {
        # 最小编辑器工程复用已编译程序集及正式组件源码，避免扫描游戏内其他资源或启动自动加载节点。
        $hintFixtureRoot = [IO.Path]::Combine($hintReview, 'editor-project')
        $hintFiles = @('scripts/ui/InteractionKeyHint.cs','scripts/ui/KeyHintBadge.cs','scripts/ui/KeyHintGlyph.cs',
            'scripts/tests/KeyHintEditorProbe.gd','scenes/ui/components/InteractionKeyHint.tscn',
            'shaders/ui/key_badge_shape.gdshader','shaders/ui/key_badge_cutout.gdshader',
            'shaders/ui/key_badge_shape.gdshaderinc','assets/fonts/NotoSansSC-VF.ttf')
        foreach ($hintFile in $hintFiles) {
            $hintTarget = [IO.Path]::Combine($hintFixtureRoot, $hintFile)
            if ([IO.Path]::GetFullPath($hintTarget) -eq [IO.Path]::GetFullPath((Join-Path $hintProject $hintFile))) {
                throw "Editor fixture must differ from source: project=$hintProject; review=$hintReview; target=$hintTarget"
            }
            New-Item -ItemType Directory -Path (Split-Path $hintTarget -Parent) -Force | Out-Null
            Copy-Item -LiteralPath (Join-Path $hintProject $hintFile) -Destination $hintTarget -Force
        }
        $hintAssemblyTarget = [IO.Path]::Combine($hintFixtureRoot, '.godot/mono/temp/bin/Debug')
        New-Item -ItemType Directory -Path $hintAssemblyTarget,([IO.Path]::Combine($hintFixtureRoot, '.godot/key-hint-check')) -Force | Out-Null
        Get-ChildItem -LiteralPath (Join-Path $hintProject '.godot/mono/temp/bin/Debug') -File | ForEach-Object {
            Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $hintAssemblyTarget $_.Name) -Force
        }
        $hintEditorProjectText = @'
config_version=5
[application]
config/name="KeyHint editor check"
config/features=PackedStringArray("4.5", "C#")
[dotnet]
project/assembly_name="Kuros"
[gui]
theme/default_font="res://assets/fonts/NotoSansSC-VF.ttf"
'@
        [IO.File]::WriteAllText(([IO.Path]::Combine($hintFixtureRoot, 'project.godot')), $hintEditorProjectText)
        $hintEngineProject = $hintFixtureRoot
    }
    $hintArguments = @('--path',('"'+$hintEngineProject+'"'),'--audio-driver','Dummy')
    if ($Editor) { $hintArguments += @('--headless','--editor','--script','res://scripts/tests/KeyHintEditorProbe.gd') }
    elseif ($Rendered) { $hintArguments += @('--rendering-method','gl_compatibility','--position','-32000,-32000','--resolution','960x640') }
    else { $hintArguments += '--headless' }
    if (!$Editor) { $hintArguments += 'res://scenes/tests/KeyHintProbe.tscn' }
    if (!$Editor -and ($Rendered -or $SkipHudHomeOnly)) {
        $hintArguments += '--'
        if ($Rendered) { $hintArguments += '--render' }
        if ($SkipHudHomeOnly) { $hintArguments += '--skip-hud-home-only' }
    }
    $hintLogPrefix = if ($Editor) { 'editor-' } else { '' }
    $hintOutput = Join-Path $hintReview ($hintLogPrefix+'stdout.log'); $hintErrors = Join-Path $hintReview ($hintLogPrefix+'stderr.log')
    $hintProcess = Start-Process -FilePath $GodotPath -ArgumentList $hintArguments -WorkingDirectory $hintProject -WindowStyle Hidden -RedirectStandardOutput $hintOutput -RedirectStandardError $hintErrors -PassThru
    $hintHandle = $hintProcess.Handle
    if (!$hintProcess.WaitForExit(45000)) { $hintProcess.Kill(); throw 'Key hint probe timed out.' }
    $hintProcess.Refresh()
    Get-Content $hintOutput | Select-String '\[KeyHint(?:Editor)?Probe\] (COMPLETE|FAIL)' | ForEach-Object { $_.Line }
    if ($hintProcess.ExitCode -ne 0 -or !(Select-String -LiteralPath $hintOutput -Pattern '\[KeyHint(?:Editor)?Probe\] COMPLETE' -Quiet)) {
        Get-Content $hintErrors -Tail 18; throw "Key hint probe failed: $($hintProcess.ExitCode)"
    }
    # Godot 的 --editor + 自定义 SceneTree 在空基线也报告退出清理残留；保留完整日志，只排除明确的退出诊断。
    $hintEditorCleanupPattern = '^ERROR: \d+ RID allocations .* leaked at exit\.$|^ERROR: \d+ resources still in use at exit'
    $hintUnexpected = @(Get-Content $hintErrors | Select-String '^ERROR:|^SCRIPT ERROR' | Where-Object { !$Editor -or $_.Line -notmatch $hintEditorCleanupPattern })
    if ($hintUnexpected.Count) { $hintUnexpected | ForEach-Object { $_.Line }; throw 'Runtime errors.' }
    if ($Editor -and (Select-String -LiteralPath $hintErrors -Pattern $hintEditorCleanupPattern -Quiet)) {
        Write-Output 'Editor shutdown cleanup diagnostics are retained in editor-stderr.log (also reproduced without a component).'
    }
} finally { $env:APPDATA = $hintOldRoaming; $env:LOCALAPPDATA = $hintOldLocal }
