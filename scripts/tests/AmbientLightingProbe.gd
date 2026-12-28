extends SceneTree
## Godot Mono --headless --fixed-fps 60 --script res://scripts/tests/AmbientLightingProbe.gd
## 用户目录放在独立的 .godot/ambient-check/ 下，避免实际拾取、开箱写入玩家数据。

var checks := 0
var failures := 0

func _initialize() -> void:
	_run.call_deferred()

func _check(ok: bool, label: String) -> void:
	checks += 1
	if not ok:
		failures += 1
		push_error("[Ambient] " + label)

func _frames(count: int) -> void:
	for i in count:
		await process_frame

func _layer(lighting: Node, point: Vector2) -> Polygon2D:
	var result: Polygon2D
	for mask in lighting.get_children():
		if Geometry2D.is_point_in_polygon(mask.to_local(point), mask.polygon):
			_check(result == null, "一个坐标不应叠加两张环境暗幕")
			result = mask
	return result

func _press(action: StringName) -> void:
	Input.action_press(action)
	await _frames(2)
	Input.action_release(action)

func _check_lamp(world: Node2D, player: Node2D, mask: Polygon2D) -> void:
	var material := mask.material as ShaderMaterial
	var previous: int = material.get_shader_parameter("light_count")
	var desk := load("res://scenes/items/Furniture_E_tableBedsideB.tscn").instantiate() as Node2D
	desk.name = "TestCarry"
	desk.position = world.to_local(player.global_position + Vector2(212, -112))
	world.add_child(desk)
	await _frames(8)
	var lamp := desk.find_child("LampLight", true, false) as Node2D
	var scale := lamp.global_scale.abs()
	_check(material.get_shader_parameter("light_count") == previous + 1, "床头灯入场")
	desk.hide()
	await _frames(2)
	_check(material.get_shader_parameter("light_count") == previous, "隐藏时原地不能残留光斑")
	desk.show()
	await _frames(3)
	await _press(&"take_up")
	await _frames(30)
	var held := player.find_child("LampLight", true, false) as Node2D
	_check(not is_instance_valid(desk) and held != null, "按拾取键后接到持物挂点")
	_check(held != null and held.global_scale.abs().is_equal_approx(scale), "持物与地面灯具同尺寸")
	_check(material.get_shader_parameter("light_count") == previous + 1, "持有期间只有一盏灯")
	await _press(&"throw")
	var flight := false
	var duplicate := false
	for i in 75:
		await process_frame
		var count: int = material.get_shader_parameter("light_count")
		duplicate = duplicate or count > previous + 1
		for item in get_nodes_in_group("stage_world_items"):
			var moving := item.find_child("LampLight", true, false) as Node2D
			if moving and moving.is_visible_in_tree() and not is_instance_valid(held) and count == previous + 1:
				var positions: PackedVector2Array = material.get_shader_parameter("light_positions")
				if mask.to_global(positions[count - 1]).distance_to(moving.global_position) < 1:
					flight = true
	_check(flight and not duplicate, "投掷中灯心跟随家具且不重复发光")
	_check(material.get_shader_parameter("light_count") == previous, "家具落地销毁后灯光消失")

func _check_alarm(stage: Node2D, player: Node2D, lighting: Node) -> void:
	var cover := get_first_node_in_group("searchlight_covers")
	var scope: Node2D = cover.Alarm.Scope
	var center := scope.to_global(scope.Bounds.get_center())
	var mask := _layer(lighting, center)
	var camera := Camera2D.new()
	stage.add_child(camera)
	camera.global_position = center
	camera.zoom = Vector2.ONE * 0.1
	camera.make_current()
	camera.force_update_scroll()
	await _frames(4)
	_check(mask.visible and not cover.visible, "入场前大房间显示环境光")
	var start := player.global_position
	for point in [center, start, center]:
		player.global_position = point
		await _frames(6)
		_check(cover.visible == (point == center) and mask.visible != cover.visible, "进出和再次进入红灯房只能有一层暗幕")
	_check(cover.Alarm.Chest.TryUnlockAndOpen(player), "实际开箱")
	var mixed := false
	var overdark := false
	for i in 200:
		await process_frame
		if not cover.visible:
			break
		if not mask.visible:
			continue
		mixed = true
		var a: float = cover.material.get_shader_parameter("cover_opacity") * cover.DarkColor.a
		var b: float = mask.material.get_shader_parameter("cover_opacity") * mask.material.get_shader_parameter("dark_color").a
		overdark = overdark or (a + b * (1.0 - a) > cover.DarkColor.a + 0.001)
	_check(mixed and not overdark, "开箱淡出时亮度平滑交接")
	_check(not cover.visible and mask.visible and is_equal_approx(mask.material.get_shader_parameter("cover_opacity"), 1.0), "完成后恢复整层环境光")

func _run() -> void:
	if not OS.get_user_data_dir().replace("\\", "/").contains("/.godot/ambient-check/"):
		push_error("[Ambient] 请先隔离用户数据目录")
		quit(1)
		return
	var stage := load("res://scenes/tests/Stage_E_test.tscn").instantiate() as Node2D
	stage.get_node("World/P2/AI_Dialogue").EnableHints = false
	root.add_child(stage)
	current_scene = stage
	await _frames(180)
	var world := stage.get_node("World") as Node2D
	var player := world.get_node("MainCharacter") as Node2D
	var lighting := world.get_node("AmbientLighting")
	var masks := lighting.get_children()
	_check(masks.size() == get_nodes_in_group("room_scopes").size() and masks.size() > 1, "每个实际房间只装配一层环境光")
	_check(masks.any(func(m): return not m.visible), "画面外的房间跳过绘制")
	var start := _layer(lighting, player.global_position)
	_check(start.visible and start.material.get_shader_parameter("ambient_map") != null, "出生房灯具合并成光图")
	await _check_lamp(world, player, start)
	await _check_alarm(stage, player, lighting)
	unload_current_scene()
	await _frames(5)
	for group in ["ambient_lighting", "ambient_light_emitters", "searchlight_covers"]:
		_check(not has_group(group), "换层后应释放 " + group)
	print("[Ambient] checks=", checks, " failures=", failures)
	quit(1 if failures else 0)
