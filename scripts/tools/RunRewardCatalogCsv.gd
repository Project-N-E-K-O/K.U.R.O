@tool
extends SceneTree

## godot --headless --path PROJECT -s res://scripts/tools/RunRewardCatalogCsv.gd -- --export-rewards
func _initialize() -> void:
	var tool: RefCounted = load("res://scripts/tools/RewardCatalogCsv.cs").new()
	var args := OS.get_cmdline_user_args()
	var directory := "res://data"
	for arg in args:
		if arg.begins_with("--data-dir="):
			directory = arg.trim_prefix("--data-dir=")
	var ok: bool
	if "--import-rewards" in args or "--validate-rewards" in args:
		ok = tool.ImportData(directory, "--validate-rewards" in args)
	else:
		ok = tool.ExportData(directory, "")
	quit(0 if ok else 1)
