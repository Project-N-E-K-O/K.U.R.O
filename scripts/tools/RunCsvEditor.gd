@tool
extends EditorScript

const CsvTool := preload("res://scripts/tools/RunCsv.gd")

## 在Godot脚本编辑器运行，选择操作和范围；取消不修改文件。
func _run() -> void:
	var dialog := create_dialog()
	EditorInterface.get_base_control().add_child(dialog)
	dialog.popup_centered(Vector2i(480, 300))

static func create_dialog() -> ConfirmationDialog:
	var dialog := ConfirmationDialog.new()
	dialog.title = "CSV 数据维护"
	dialog.ok_button_text = "执行"
	dialog.cancel_button_text = "取消"
	var content := VBoxContainer.new()
	content.add_theme_constant_override("separation", 12)
	dialog.add_child(content)
	var operation_label := Label.new()
	operation_label.text = "操作"
	content.add_child(operation_label)
	var operation := OptionButton.new()
	for label in ["导出：项目 → CSV", "回写：CSV → 项目", "只校验奖励表"]: operation.add_item(label)
	content.add_child(operation)
	var scope_label := Label.new()
	scope_label.text = "范围"
	content.add_child(scope_label)
	var scope := OptionButton.new()
	for label in ["全部（9张表）", "基础数据（4张表）", "房间目录（1张表）", "奖励系统（4张表）"]: scope.add_item(label)
	content.add_child(scope)
	var note := Label.new()
	note.text = "目录：res://data\n执行前保存 Inspector 中的资源修改。\n挑战文案表直接读取，不参与导出或回写。"
	content.add_child(note)
	operation.item_selected.connect(func(index: int):
		scope.disabled = index == 2
		if index == 2: scope.select(3))
	dialog.confirmed.connect(func():
		var mode: String = ["export", "import", "validate"][operation.selected]
		var target: String = ["all", "base", "rooms", "rewards"][scope.selected]
		CsvTool.execute(mode, target)
		dialog.hide()
		dialog.queue_free())
	dialog.canceled.connect(func():
		dialog.hide()
		dialog.queue_free())
	return dialog
