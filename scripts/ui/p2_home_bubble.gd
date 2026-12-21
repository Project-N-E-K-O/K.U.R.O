extends "res://addons/dialogic/Modules/DefaultLayoutParts/Layer_Textbubble/text_bubble.gd"

# 复用 Dialogic 的纸面、定位与尾巴，不接管剧情时间线。
const BubbleLayer := preload("res://addons/dialogic/Modules/DefaultLayoutParts/Layer_Textbubble/text_bubble_layer.tscn")
@export_range(0.0, 8.0, 0.1) var minimum_width_in_lines := 3.0

func _ready() -> void:
	hide()
	text.enabled = false
	text.remove_from_group("dialogic_dialog_text")
	name_label.remove_from_group("dialogic_name_label")
	name_label_box.hide()
	name_label_holder.set_anchors_preset(Control.PRESET_TOP_LEFT)
	change_mouse_filter(Control.MOUSE_FILTER_IGNORE)
	bubble.material = bubble.material.duplicate()
	visibility_changed.connect(_sync_visibility)
	_sync_visibility()

func configure_hint(style_name: String, character_path: String) -> void:
	var style := DialogicStylesUtil.get_style(style_name)
	if not character_path.is_empty() and ResourceLoader.exists(character_path):
		current_character = load(character_path) as DialogicCharacter
	var layer := BubbleLayer.instantiate()
	for id in style.get_layer_inherited_list():
		var info := style.get_layer_inherited_info(id)
		if info.path == BubbleLayer.resource_path:
			DialogicUtil.apply_scene_export_overrides(layer, info.overrides)
			break
	# 只借用样式层，禁止生成可交互的选项或接管输入。
	layer.maximum_choices = 0
	layer.bubble_apply_overrides(self)
	layer.free()
	choice_container.free()
	choice_container = null
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	change_mouse_filter(mouse_filter)
	set_message("[center]...[/center]")

var _message_id := 0

func set_message(message: String) -> void:
	_message_id += 1
	var version := _message_id
	text.text = message
	modulate.a = 0.0
	var content_size := await get_base_content_size()
	if version != _message_id or not is_inside_tree():
		return
	content_size.x = maxf(content_size.x, content_size.y * minimum_width_in_lines)
	_resize_bubble(content_size)
	modulate.a = 1.0
	_sync_visibility()

func _sync_visibility() -> void:
	set_process(is_visible_in_tree())
	if is_visible_in_tree():
		position = get_speaker_canvas_position() + base_direction * safe_zone
		_process(0.0) # 首次显示时同步更新尾巴，清除上一次的位置。
