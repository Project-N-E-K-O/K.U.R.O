@tool
extends SceneTree

var checks := 0

func _initialize() -> void:
	if not OS.get_environment("APPDATA").replace("\\", "/").contains("/.godot/key-hint-check/"):
		push_error("Run through RunKeyHintChecks.ps1 -Editor to isolate editor settings.")
		quit(1)
		return
	ProjectSettings.set_setting("editor_plugins/enabled", PackedStringArray())
	var settings := EditorInterface.get_editor_settings()
	settings.set_setting("interface/scene_tabs/restore_scenes_on_load", false)
	settings.set_setting("text_editor/behavior/files/restore_scripts_on_load", false)
	run_checks.call_deferred()

func check(condition: bool, message: String) -> bool:
	if not condition:
		push_error("[KeyHintEditorProbe] FAIL " + message)
		quit(1)
		return false
	checks += 1
	print("[KeyHintEditorProbe] PASS " + message)
	return true

func frames(count: int) -> void:
	for i in range(count):
		await process_frame

func run_checks() -> void:
	if not check(Engine.is_editor_hint(), "real editor mode"):
		return
	await process_frame
	while EditorInterface.get_resource_filesystem().is_scanning():
		await process_frame
	if OS.get_cmdline_user_args().has("--baseline"):
		await frames(20)
		print("[KeyHintEditorProbe] BASELINE COMPLETE: no component instantiated")
		quit()
		return
	var template: PackedScene = load("res://scenes/ui/components/InteractionKeyHint.tscn")
	var host := Label.new()
	host.name = "HintLabel"
	host.text = "[{KEY}] 购买"
	host.size = Vector2(500, 180)
	host.add_theme_font_size_override("font_size", 24)
	var original_text := host.text
	var hint = template.instantiate()
	hint.name = "KeyHintDisplay"
	hint.set("KeySize", 96.0)
	hint.set("GlyphStrokeRatio", 0.2)
	hint.set("Roughness", 0.25)
	hint.set("GlyphFillAlpha", 64)
	hint.set("PlateColor", Color.GOLD)
	hint.set("PreviewKey", "R")
	hint.set("ActionName", "interact")
	host.add_child(hint)
	hint.owner = host
	root.add_child(host)
	await frames(8)
	var glyph = hint.find_child("Glyph", true, false)
	if not check(glyph != null and glyph.get("KeyText") == "R", "tool component renders configured preview key"):
		return
	if not check(is_equal_approx(glyph.size.y, 96.0), "editor applies independent key size"):
		return
	if not check(host.text == original_text and host.self_modulate == Color.WHITE and not host.has_theme_color_override("font_color"),
		"editor preview leaves authored parent text, tint and theme unchanged"):
		return
	if not check(hint.get("FontSize") == 32, "parent preview binding does not overwrite exported font configuration"):
		return
	if not check(host.get_node_or_null("KeyHintPresenter") == null, "editor does not start runtime input adapter"):
		return
	var builds: int = hint.get("RebuildCount")
	hint.set("Roughness", 0.7)
	hint.set("GlyphStrokeRatio", 0.3)
	hint.set("GlyphFillAlpha", 170)
	await frames(5)
	var plate = hint.find_child("Plate", true, false)
	if not check(is_equal_approx(plate.material.get_shader_parameter("roughness"), 0.7)
		and is_equal_approx(glyph.get("GlyphStrokeRatio"), 0.3)
		and is_equal_approx(glyph.get_parent().material.get_shader_parameter("glyph_fill_alpha"), 170.0 / 255.0),
		"editor material, cutout and fill alpha edits refresh live"):
		return
	if not check(hint.get("RebuildCount") == builds, "style-only editor edits do not rebuild text each frame"):
		return
	hint.set("KeySize", 120.0)
	await frames(5)
	if not check(is_equal_approx(hint.find_child("Glyph", true, false).size.y, 120.0), "editor resizes badge after parameter change"):
		return
	var packed := PackedScene.new()
	if not check(packed.pack(host) == OK and ResourceSaver.save(packed, "res://.godot/key-hint-check/editor-roundtrip.tscn") == OK,
		"editor saves a scene with a configured nested hint instance"):
		return
	var saved: PackedScene = ResourceLoader.load("res://.godot/key-hint-check/editor-roundtrip.tscn", "", ResourceLoader.CACHE_MODE_IGNORE)
	var restored = saved.instantiate()
	var restored_hint = restored.get_node("KeyHintDisplay")
	if not check(is_equal_approx(restored_hint.get("KeySize"), 120.0) and is_equal_approx(restored_hint.get("Roughness"), 0.7)
		and is_equal_approx(restored_hint.get("GlyphStrokeRatio"), 0.3) and restored_hint.get("PlateColor") == Color.GOLD
		and restored_hint.get("GlyphFillAlpha") == 170,
		"all nested instance appearance overrides survive editor save and reload"):
		return
	if not check(restored.text == original_text and restored.self_modulate == Color.WHITE
		and restored_hint.find_children("Glyph", "", true, false).is_empty(), "preview rendering nodes and temporary parent state are not serialized"):
		return
	restored.free()
	var compact := Label.new()
	compact.position = Vector2(-370, -575)
	compact.size = Vector2(56, 88)
	compact.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	compact.add_theme_font_size_override("font_size", 64)
	compact.add_theme_font_override("font", load("res://assets/fonts/NotoSansSC-VF.ttf"))
	var compact_hint = template.instantiate()
	compact_hint.name = "KeyHintDisplay"
	compact_hint.set("KeySize", 140.0)
	compact_hint.set("ActionName", "interact")
	compact.add_child(compact_hint)
	var compact_world := Node2D.new()
	compact_world.add_child(compact)
	root.add_child(compact_world)
	await frames(6)
	print("[KeyHintEditorProbe] compact world rect=", compact.get_rect())
	if not check(compact.get_rect().is_equal_approx(Rect2(-370, -575, 56, 88)), "editor keeps the small authored world label rectangle"):
		return
	var compact_badge = compact_hint.find_child("Glyph", true, false).get_parent().get_parent()
	if not check(compact_badge.get_global_rect().get_center().is_equal_approx(Vector2(-342, -531)),
		"editor world badge center matches runtime regression fixture"):
		return
	compact_world.queue_free()
	host.queue_free()
	await frames(3)
	print("[KeyHintEditorProbe] COMPLETE %d checks" % checks)
	quit()
