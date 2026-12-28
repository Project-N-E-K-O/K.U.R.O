extends Control

@onready var tail: Line2D = ($Group/Tail as Line2D)
@onready var bubble: Control = ($Group/Background as Control)
@onready var text: DialogicNode_DialogText = (%DialogText as DialogicNode_DialogText)
# The choice container is added by the TextBubble layer
@onready var choice_container: Container = null
@onready var name_label: Label = (%NameLabel as Label)
@onready var name_label_box: PanelContainer = (%NameLabelPanel as PanelContainer)
@onready var name_label_holder: HBoxContainer = $DialogText/NameLabelPositioner

var node_to_point_at: Node = null:
	set(val):
		node_to_point_at = val
		base_position = get_speaker_canvas_position() + base_direction * safe_zone
		position = base_position

var current_character: DialogicCharacter = null

var max_width := 300

var bubble_rect: Rect2 = Rect2(0.0, 0.0, 2.0, 2.0)
var base_position := Vector2.ZERO

var base_direction := Vector2(1.0, -1.0).normalized()
var safe_zone := 50.0
var padding := Vector2()

var name_label_alignment := HBoxContainer.ALIGNMENT_BEGIN
var name_label_offset := Vector2()
var force_choices_on_separate_lines := false

# Sets the padding shader paramter.
# It's the amount of spacing around the background to allow some wobbeling.
var bg_padding := 30
var _measuring_choices := false
var _visibility_tween: Tween


func _ready() -> void:
	reset()
	DialogicUtil.autoload().Choices.question_shown.connect(_on_question_shown)


func reset() -> void:
	_cancel_measurement()
	_stop_visibility_tween()
	set_process(false)
	scale = Vector2.ZERO
	modulate.a = 0.0

	tail.points = []
	bubble_rect = Rect2(0,0,2,2)

	base_position = get_speaker_canvas_position() + base_direction * safe_zone
	position = base_position


func _process(delta:float) -> void:
	base_position = get_speaker_canvas_position()

	var center := get_viewport_rect().size / 2.0

	var dist_x := absf(base_position.x - center.x)
	var dist_y := absf(base_position.y - center.y)
	var x_e := center.x - bubble_rect.size.x
	var y_e := center.y - bubble_rect.size.y
	var influence_x := remap(clamp(dist_x, x_e, center.x), x_e, center.x * 0.8, 0.0, 1.0)
	var influence_y := remap(clamp(dist_y, y_e, center.y), y_e, center.y * 0.8, 0.0, 1.0)
	if base_position.x > center.x: influence_x = -influence_x
	if base_position.y > center.y: influence_y = -influence_y
	var edge_influence := Vector2(influence_x, influence_y)

	var direction := (base_direction + edge_influence).normalized()

	var p: Vector2 = base_position + direction * (
		safe_zone + lerp(bubble_rect.size.y, bubble_rect.size.x, abs(direction.x)) * 0.4
		)
	p = p.clamp(bubble_rect.size / 2.0, get_viewport_rect().size - bubble_rect.size / 2.0)

	position = position.lerp(p, 5 * delta)

	var point_a: Vector2 = Vector2.ZERO
	var point_b: Vector2 = (base_position - position) * 0.75

	var offset: Vector2 = Vector2.from_angle(point_a.angle_to_point(point_b)) * bubble_rect.size * abs(direction.x) * 0.4

	point_a += offset
	point_b += offset * 0.5

	var curve := Curve2D.new()
	var direction_point := Vector2(0, (point_b.y - point_a.y))
	curve.add_point(point_a, Vector2.ZERO, direction_point * 0.5)
	curve.add_point(point_b)
	tail.points = curve.tessellate(5)
	tail.width = bubble_rect.size.x * 0.15


func open() -> void:
	_stop_visibility_tween()
	set_process(true)
	show()
	text.enabled = true
	_visibility_tween = create_tween().set_parallel(true)
	_visibility_tween.tween_property(self, "scale", Vector2.ONE, 0.1).from(Vector2.ZERO)
	_visibility_tween.tween_property(self, "modulate:a", 1.0, 0.1).from(0.0)


func close() -> void:
	_cancel_measurement()
	_stop_visibility_tween()
	text.enabled = false
	_visibility_tween = create_tween().set_parallel(true)
	_visibility_tween.tween_property(self, "scale", Vector2.ONE * 0.8, 0.2)
	_visibility_tween.tween_property(self, "modulate:a", 0.0, 0.2)
	_visibility_tween.finished.connect(_finish_close, CONNECT_ONE_SHOT)


func _finish_close() -> void:
	hide()
	set_process(false)


func _on_dialog_text_started_revealing_text() -> void:
	_measure_content(false)


func _resize_bubble(content_size:Vector2, popup:=false) -> void:
	var bubble_size: Vector2 = content_size+(padding*2)+Vector2.ONE*bg_padding
	var half_size: Vector2= (bubble_size / 2.0)
	bubble.pivot_offset = half_size
	bubble_rect = Rect2(position, bubble_size * Vector2(1.1, 1.1))
	bubble.position = -half_size
	bubble.size = bubble_size

	text.size = content_size
	text.position = -(content_size/2.0)

	if popup:
		var t := create_tween().set_ease(Tween.EASE_OUT).set_trans(Tween.TRANS_BACK)
		t.tween_property(bubble, "scale", Vector2.ONE, 0.2).from(Vector2.ZERO)
	else:
		bubble.scale = Vector2.ONE

	bubble.material.set(&"shader_parameter/box_size", bubble_size)
	name_label_holder.position = Vector2(0, bubble.position.y - text.position.y - name_label_holder.size.y/2.0)
	name_label_holder.position += name_label_offset
	name_label_holder.alignment = name_label_alignment
	name_label_holder.size.x = text.size.x


func _on_question_shown(info:Dictionary) -> void:
	if !is_visible_in_tree() or not is_instance_valid(choice_container):
		return
	_measure_content(true)


func _exit_tree() -> void:
	_cancel_measurement()
	_stop_visibility_tween()


func _stop_visibility_tween() -> void:
	if _visibility_tween:
		_visibility_tween.kill()
		_visibility_tween = null


func _cancel_measurement() -> void:
	if is_inside_tree():
		var frame := get_tree().process_frame
		if frame.is_connected(_measure_height):
			frame.disconnect(_measure_height)
		if frame.is_connected(_apply_size):
			frame.disconnect(_apply_size)
	if _measuring_choices and is_instance_valid(choice_container):
		choice_container.modulate.a = 1
	_measuring_choices = false


# Keep the two layout passes cancellable. A suspended coroutine retaining the
# font can otherwise outlive the bubble when a timeline is interrupted.
func _measure_content(with_choices: bool) -> void:
	_cancel_measurement()
	if not is_inside_tree() or is_queued_for_deletion():
		return
	_measuring_choices = with_choices
	if with_choices:
		choice_container.modulate.a = 0
	var font: Font = text.get_theme_font(&"normal_font")
	var text_width = font.get_multiline_string_size(
		text.get_parsed_text(),
		HORIZONTAL_ALIGNMENT_LEFT,
		max_width,
		text.get_theme_font_size(&"normal_font_size")
		).x

	# Let text use content's width, and let text auto shrink height to its content.
	text.size = Vector2(text_width, 0)
	get_tree().process_frame.connect(_measure_height, CONNECT_ONE_SHOT)


func _measure_height() -> void:
	# Reflow after the width change before reading the final height.
	text.size.y = 0
	get_tree().process_frame.connect(_apply_size, CONNECT_ONE_SHOT)


func _apply_size() -> void:
	var content_size := text.size
	if _measuring_choices and is_instance_valid(choice_container):
		content_size.y += choice_container.size.y
		content_size.x = max(content_size.x, choice_container.size.x)
		choice_container.modulate.a = 1
	_resize_bubble(content_size, not _measuring_choices)
	_measuring_choices = false


func add_choice_container(node:Container, alignment:=FlowContainer.ALIGNMENT_BEGIN, choices_button_path:="", maximum_choices:=5) -> void:
	if choice_container:
		choice_container.get_parent().remove_child(choice_container)
		choice_container.queue_free()

	node.name = "ChoiceContainer"
	choice_container = node
	node.set_anchors_preset(LayoutPreset.PRESET_BOTTOM_WIDE)
	node.grow_vertical = Control.GROW_DIRECTION_BEGIN
	text.add_child(node)

	if node is HFlowContainer:
		(node as HFlowContainer).alignment = alignment

	var choices_button: PackedScene = null
	if not choices_button_path.is_empty():
		if ResourceLoader.exists(choices_button_path):
			choices_button = (load(choices_button_path) as PackedScene)
		else:
			printerr("[Dialogic] Unable to load custom choice button from ", choices_button_path)

	for i:int in range(maximum_choices):
		var new_button : DialogicNode_ChoiceButton
		if choices_button == null:
			new_button = DialogicNode_ChoiceButton.new()
		else:
			new_button = (choices_button.instantiate() as DialogicNode_ChoiceButton)
		choice_container.add_child(new_button)
		if node is HFlowContainer:
			continue
		match alignment:
			HBoxContainer.ALIGNMENT_BEGIN:
				(choice_container.get_child(-1) as Control).size_flags_horizontal = SIZE_SHRINK_BEGIN
			HBoxContainer.ALIGNMENT_CENTER:
				(choice_container.get_child(-1) as Control).size_flags_horizontal = SIZE_SHRINK_CENTER
			HBoxContainer.ALIGNMENT_END:
				(choice_container.get_child(-1) as Control).size_flags_horizontal = SIZE_SHRINK_END

	for child:Button in choice_container.get_children():
		var prev := child.get_parent().get_child(wrap(child.get_index()-1, 0, choice_container.get_child_count()-1)).get_path()
		var next := child.get_parent().get_child(wrap(child.get_index()+1, 0, choice_container.get_child_count()-1)).get_path()
		child.focus_next = next
		child.focus_previous = prev
		child.focus_neighbor_left = prev
		child.focus_neighbor_top = prev
		child.focus_neighbor_right = next
		child.focus_neighbor_bottom = next


func get_speaker_canvas_position() -> Vector2:
	if is_instance_valid(node_to_point_at):
		if node_to_point_at is Node3D:
			base_position = get_viewport().get_camera_3d().unproject_position(
				(node_to_point_at as Node3D).global_position)
		if node_to_point_at is CanvasItem:
			base_position = (node_to_point_at as CanvasItem).get_global_transform_with_canvas().origin
	return base_position


## Changes the property of mouse filter of the bubble and its children (text and label).
func change_mouse_filter(mouse_filter: Control.MouseFilter) -> void:
	mouse_filter = mouse_filter
	text.mouse_filter = mouse_filter
	name_label_box.mouse_filter = mouse_filter
	name_label_holder.mouse_filter = mouse_filter
