@tool
extends SceneTree

var _checks := 0

func _initialize() -> void:
	if not OS.get_environment("APPDATA").replace("\\", "/").contains("/.godot/challenge-check/"):
		push_error("Run through RunRewardEditorChecks.ps1 to isolate editor settings.")
		quit(1)
		return
	# 仅修改本测试进程的内存设置，避免启动与资源序列化无关的编辑器插件。
	ProjectSettings.set_setting("editor_plugins/enabled", PackedStringArray())
	var settings := EditorInterface.get_editor_settings()
	settings.set_setting("interface/scene_tabs/restore_scenes_on_load", false)
	settings.set_setting("text_editor/behavior/files/restore_scripts_on_load", false)
	_run.call_deferred()

func _check(condition: bool, message: String) -> bool:
	if not condition:
		push_error("[RewardEditorProbe] FAIL " + message)
		quit(1)
		return false
	_checks += 1
	return true

func _run() -> void:
	if not _check(Engine.is_editor_hint(), "must run with --editor to exercise editor resource instances"):
		return
	# 等文件系统启动完成再检查/退出，避免在编辑器初始化中途打断扫描。
	await process_frame
	while EditorInterface.get_resource_filesystem().is_scanning():
		await process_frame
	await process_frame
	var args := OS.get_cmdline_user_args()
	var source := "res://resources/rewards/challenge_chest_profile.tres"
	for arg in args:
		if arg.begins_with("--profile="):
			source = arg.trim_prefix("--profile=")
	var observe := args.has("--observe")
	var profile: Resource = ResourceLoader.load(source, "", ResourceLoader.CACHE_MODE_IGNORE)
	if not _check(profile != null, "profile loads in editor mode"):
		return
	var entries: Array = profile.get("Entries")
	var before := 0
	for entry: Resource in entries:
		if entry.get("Reward") != null:
			before += 1
	print("[RewardEditorProbe] editor entries with reward BEFORE save: %d/%d" % [before, entries.size()])
	var target := "res://.godot/challenge-check/editor-profile-roundtrip.tres"
	if not _check(ResourceSaver.save(profile, target) == OK, "editor saves an isolated copy"):
		return
	var reloaded: Resource = ResourceLoader.load(target, "", ResourceLoader.CACHE_MODE_IGNORE)
	if not _check(reloaded != null, "saved profile reloads"):
		return
	var after := 0
	for entry: Resource in reloaded.get("Entries"):
		var reward: Resource = entry.get("Reward")
		if reward != null:
			after += 1
			if not observe and not _check(not str(reward.get("RewardId")).is_empty(), "reward identity survives editor roundtrip"):
				return
	print("[RewardEditorProbe] editor entries with reward AFTER save: %d/%d" % [after, entries.size()])
	if not observe:
		if not _check(entries.size() == 15 and before == 15 and after == 15, "all fifteen rewards survive real editor serialization"):
			return
		var catalog: Resource = reloaded.get("Catalog")
		var rewards: Array = catalog.get("Rewards")
		if not _check(rewards.size() == 22, "shared catalog retains all definitions"):
			return
		for reward: Resource in rewards:
			if not _check(reward != null and not str(reward.get("RewardId")).is_empty(), "catalog reward remains available in editor"):
				return
			var kind: String = reward.get_script().resource_path.get_file()
			if kind == "ItemRewardDefinition.cs":
				var item: Resource = reward.get("Item")
				if not _check(item != null and not str(item.get("ItemId")).is_empty(), "item reward retains its item definition"):
					return
				for attribute: Resource in item.get("AttributeEntries"):
					if not _check(attribute != null, "item attribute is not lost through tool-resource dependencies"):
						return
				for effect: Resource in item.get("EffectEntries"):
					if not _check(effect != null, "item effect is not lost through tool-resource dependencies"):
						return
			elif kind == "RandomItemRewardDefinition.cs":
				var candidates: Array = reward.get("Candidates")
				if not _check(not candidates.is_empty(), "random weapon reward retains its candidates"):
					return
				for item: Resource in candidates:
					if not _check(item != null and not str(item.get("ItemId")).is_empty(), "random weapon candidate retains its item definition"):
						return
		if not _check(reloaded.get("Presentation") != null, "chest drop presentation survives editor serialization"):
			return
		var presentation: Resource = reloaded.get("Presentation")
		var effects: Array = presentation.get("SpawnEffects")
		if not _check(not effects.is_empty() and effects.all(func(effect): return effect != null and effect.get("Scene") != null), "drop effects survive nested editor serialization"):
			return
	print("[RewardEditorProbe] COMPLETE %d checks" % _checks)
	_finish.call_deferred()

func _finish() -> void:
	# 释放检查函数持有的资源后，让编辑器完成剩余通知再退出。
	await process_frame
	await process_frame
	quit()
