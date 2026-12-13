@tool
extends SceneTree

func _initialize() -> void:
	_run.call_deferred()

func _check(value: bool, message: String) -> bool:
	if value: print("[CsvEditorProbe] PASS " + message)
	else:
		push_error("[CsvEditorProbe] FAIL " + message)
		quit(1)
	return value

func _run() -> void:
	if ProjectSettings.get_setting("application/config/name") != "KurosCsvCheck":
		quit(1)
		return
	root.gui_embed_subwindows = true
	var entry: Script = load("res://scripts/tools/RunCsvEditor.gd")
	var dialog: ConfirmationDialog = entry.create_dialog()
	root.add_child(dialog)
	dialog.popup_centered(Vector2i(480, 300))
	if not _check(dialog != null and dialog.visible, "single editor entry opens the operation/scope dialog"): return
	await process_frame
	await RenderingServer.frame_post_draw
	root.get_texture().get_image().save_png("res://csv-window.png")
	var options := dialog.find_children("*", "OptionButton", true, false)
	if not _check(options.size() == 2 and options[1].item_count == 4, "editor offers the same four scopes as CLI"): return
	options[0].select(2)
	options[0].item_selected.emit(2)
	if not _check(options[1].selected == 3 and options[1].disabled, "validate selects rewards and disables unsupported scopes"): return
	dialog.canceled.emit()
	await process_frame
	if not _check(not is_instance_valid(dialog), "cancel disposes the dialog without invoking data operations"): return
	dialog = entry.create_dialog()
	root.add_child(dialog)
	dialog.popup_centered(Vector2i(480, 300))
	options = dialog.find_children("*", "OptionButton", true, false)
	options[1].select(2)
	dialog.confirmed.emit()
	await process_frame
	if not _check(FileAccess.file_exists("res://data/hotel_room_catalog.csv") and not is_instance_valid(dialog),
		"confirm routes a room export through the shared implementation and closes"): return
	dialog = entry.create_dialog()
	root.add_child(dialog)
	dialog.popup_centered(Vector2i(480, 300))
	DirAccess.remove_absolute(ProjectSettings.globalize_path("res://data/items.csv"))
	dialog.confirmed.emit()
	await process_frame
	if not _check(FileAccess.file_exists("res://data/items.csv") and not is_instance_valid(dialog),
		"default all export recreates the selected base table through the same dialog"): return
	dialog = entry.create_dialog()
	root.add_child(dialog)
	dialog.popup_centered(Vector2i(480, 300))
	options = dialog.find_children("*", "OptionButton", true, false)
	options[0].select(2)
	options[0].item_selected.emit(2)
	dialog.confirmed.emit()
	await process_frame
	if not _check(not is_instance_valid(dialog), "reward validation can also execute from the editor dialog"): return
	entry = null
	options.clear()
	for frame in range(10): await process_frame
	print("[CsvEditorProbe] COMPLETE 7 checks")
	quit()
