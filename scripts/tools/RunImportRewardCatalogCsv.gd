@tool
extends EditorScript

## 保存资源并编辑奖励四表后，在 Godot 脚本编辑器运行此脚本。
func _run() -> void:
	var tool: RefCounted = load("res://scripts/tools/RewardCatalogCsv.cs").new()
	if not tool.ImportData("res://data", false):
		push_error("Reward CSV import failed; see the preceding validation message.")
