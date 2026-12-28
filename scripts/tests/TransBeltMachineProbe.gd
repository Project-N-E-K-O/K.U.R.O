extends SceneTree
## --fixed-fps 60 --script res://scripts/tests/TransBeltMachineProbe.gd

const FRONT = preload("res://scenes/environments/trans_belt_machine.tscn")
const BACK = preload("res://scenes/environments/trans_belt_machine_bwd.tscn")
const BELT = preload("res://scenes/environments/trans_belt.tscn")
const HORIZONTAL = preload("res://scenes/environments/trans_belt_fwd.tscn")
const SEAT = preload("res://scenes/items/Furniture_B_chairA_fwd.tscn")
const PAUSE_WHILE_ACTIVE := 1
const REVERSE_WHILE_ACTIVE := 2
const LEVER = preload("res://scenes/environments/rebound_lever.tscn")
const HERO = preload("res://scenes/actors/characters/main_character.tscn")
const SCOPE = preload("res://scripts/scenes/RoomScope2D.cs")
const CHAIR = preload("res://resources/items/Furniture_B_ChairA_fwd.tres")
const WEAPON = preload("res://resources/items/Weapon_Throw_Briefcase.tres")

var failures := 0

func _initialize() -> void:
	run.call_deferred()

func check(ok: bool, label: String) -> void:
	if ok:
		print("[Machine] PASS ", label)
	else:
		push_error("[Machine] " + label)
		failures += 1

func frames(count: int) -> void:
	for i in count:
		await physics_frame

func add_room() -> Node2D:
	var room := Node2D.new()
	room.y_sort_enabled = true
	current_scene.add_child(room)
	var scope = SCOPE.new()
	scope.Bounds = Rect2(-3000, -3000, 6000, 6000)
	room.add_child(scope)
	return room

func spawn(scene: PackedScene, room: Node2D, at: Vector2):
	var node = scene.instantiate()
	node.position = at
	room.add_child(node)
	return node

func goods() -> Array:
	return get_nodes_in_group("stage_world_items")

func capture(label: String) -> void:
	if DisplayServer.get_name() == "headless":
		return
	paused = true
	await RenderingServer.frame_post_draw
	root.get_texture().get_image().save_png("user://machine_" + label + ".png")
	await physics_frame
	paused = false

func run() -> void:
	var world := Node2D.new()
	root.add_child(world)
	current_scene = world
	var camera := Camera2D.new()
	camera.zoom = Vector2(.48, .48)
	world.add_child(camera)
	await physics_frame
	await automatic()
	await furniture_pool()
	await outlet()
	await independent()
	await controlled()
	await direction_control()
	print("[Machine] failures=", failures)
	quit(failures)

func automatic() -> void:
	var room := add_room()
	var front = spawn(FRONT, room, Vector2(-850, -150))
	var back = spawn(BACK, room, Vector2(850, 850))
	check(front.SpawnPoint.position.y > 0 and back.SpawnPoint.position.y < 0
		and back.ClearanceShape != front.ClearanceShape, "opposite outlets and per-instance clearance")
	for machine in [front, back]:
		# 固定双出货测试条件，不依赖场景当前的吞货模式和出货周期。
		machine.Mode = 0
		machine.IntervalSeconds = 3.0
		var direction := Vector2.DOWN if machine == front else Vector2.UP
		for distance in [80, 576]:
			var belt = spawn(BELT, room, machine.SpawnPoint.global_position + direction * distance)
			belt.Direction = direction
	await frames(179)
	check(goods().is_empty(), "no output before the first three seconds")
	await frames(1)
	check(goods().size() == 2, "two independent automatic machines on schedule")
	if goods().size() == 2:
		var items := goods()
		items.sort_custom(func(a, b): return a.position.x < b.position.x)
		for i in 2:
			var machine = [front, back][i]
			var item = items[i]
			check(item.global_position.is_equal_approx(machine.SpawnPoint.global_position)
				and item.get_parent() == room and machine.FurniturePool.has(item.ItemDefinition)
				and item.is_in_group("pickables") and item.is_in_group("world_items"),
				"real pickup at outlet %d in the owning room" % i)
		await capture("start")
		await frames(90)
		check(items[0].position.y > front.SpawnPoint.global_position.y + 600
			and items[1].position.y < back.SpawnPoint.global_position.y - 600,
			"both default outputs ride consecutive belts in opposite directions")
		await capture("moving")
	room.queue_free()
	await frames(2)
	check(goods().is_empty(), "unloading the room removes its output")

func furniture_pool() -> void:
	var room := add_room()
	var machine = spawn(FRONT, room, Vector2.ZERO)
	var pool = machine.FurniturePool.duplicate()
	var expected := []
	for file in DirAccess.get_files_at("res://resources/items"):
		if file.ends_with(".tres") and file.get_slice("_", 0) == "Furniture" and file.get_slice("_", 1) in ["B", "C", "D"]:
			var item = load("res://resources/items/" + file)
			if item.IsFurniture and item.ThrowTier == 1:
				expected.append(item)
	check(pool.size() == expected.size() and expected.all(func(item): return pool.has(item)),
		"default pool contains exactly the small B/C/D furniture")
	machine.IntervalSeconds = .2
	for item in pool:
		machine.FurniturePool.assign([item])
		await frames(12)
		check(goods().size() == 1 and goods()[0].ItemDefinition == item, "dispense " + item.ItemId)
		for node in goods():
			node.queue_free()
	room.queue_free()
	await frames(2)

func outlet() -> void:
	var room := add_room()
	room.position = Vector2(35, 80)
	room.rotation = .18
	var machine = spawn(FRONT, room, Vector2(-320, 200))
	machine.name = "Dispenser"
	machine.SpawnPoint.name = "Outlet"
	machine.SpawnPoint.position += Vector2(50, 40)
	machine.IntervalSeconds = .2
	machine.FurniturePool.assign([null, WEAPON, CHAIR])
	await frames(12)
	check(goods().size() == 1 and goods()[0].ItemDefinition == CHAIR
		and goods()[0].global_position.is_equal_approx(machine.SpawnPoint.global_position),
		"renamed marker under a transformed parent, only valid furniture selected")
	await frames(24)
	check(goods().size() == 1, "without a belt the occupied outlet skips cycles")
	if goods().size() > 0:
		goods()[0].queue_free()
	await frames(11)
	check(goods().is_empty(), "clearing a jam does not trigger catch-up")
	await frames(1)
	check(goods().size() == 1, "free outlet resumes on the next scheduled tick")
	machine.ClearanceShape = null
	await frames(12)
	check(goods().size() == 2, "optional clearance can be disabled")
	machine.FurniturePool.assign([WEAPON, null])
	await frames(12)
	machine.FurniturePool.clear()
	await frames(12)
	machine.FurniturePool.append(CHAIR)
	machine.SpawnPoint = null
	await frames(12)
	check(goods().size() == 2, "invalid pool, empty pool or missing marker never substitutes an item or location")
	room.queue_free()
	await frames(2)

func independent() -> void:
	# 未配置 RoomScope 的独立场景，控制源只接一台设备。
	var machine = spawn(FRONT, current_scene, Vector2(-800, -150))
	var belt = spawn(BELT, current_scene, machine.SpawnPoint.global_position)
	var lever = spawn(LEVER, current_scene, Vector2(700, 0))
	belt.ControlSource = lever
	machine.IntervalSeconds = .2
	await frames(18)
	check(goods().size() == 1 and goods()[0].global_position == machine.SpawnPoint.global_position,
		"unbound machine feeds a stopped belt without a room scope")
	belt.ControlSource = null
	machine.ControlSource = lever
	await frames(36)
	check(goods().size() == 1 and goods()[0].global_position.y > machine.SpawnPoint.global_position.y,
		"unbound belt moves while only the machine is controlled")
	machine.ControlSource = null
	machine.Enabled = false
	await frames(24)
	check(goods().size() == 1, "master switch overrides automatic mode")
	for node in goods() + [machine, belt, lever]:
		node.queue_free()
	await frames(2)

func controlled() -> void:
	var room := add_room()
	var machine = spawn(FRONT, room, Vector2(-800, -150))
	var belt = spawn(BELT, room, machine.position + Vector2(0, 450))
	var lever = spawn(LEVER, room, Vector2(700, 0))
	spawn(HERO, room, lever.position + Vector2(0, 210))
	lever.ReturnSeconds = .2
	machine.IntervalSeconds = .4
	# 0.4 秒内要能移出占位区，避免抽到长警戒带时触发正常的堵塞跳过。
	machine.FurniturePool.assign([CHAIR])
	machine.ControlSource = lever
	belt.ControlSource = lever
	var material = belt.Surface.material
	var idle = material.get_shader_parameter("flow")
	await frames(30)
	check(goods().is_empty() and material.get_shader_parameter("flow") == idle,
		"shared lever initially stops both output and scrolling")
	Input.action_press(lever.ActionName)
	await frames(32)
	check(lever.WindowOpen and lever.Held and goods().size() == 1
		and goods()[0].position.y > machine.SpawnPoint.global_position.y
		and material.get_shader_parameter("flow") != idle, "holding interact starts output, motion and scrolling")
	Input.action_release(lever.ActionName)
	await frames(5)
	check(lever.WindowOpen and not lever.Held, "release keeps the return window open")
	await frames(10)
	idle = material.get_shader_parameter("flow")
	var stopped: Vector2 = goods()[0].position if goods().size() == 1 else Vector2.ZERO
	await frames(30)
	check(not lever.WindowOpen and goods().size() == 1 and goods()[0].position == stopped
		and material.get_shader_parameter("flow") == idle, "timeout stops transport, scrolling and output")
	Input.action_press(lever.ActionName)
	await frames(12)
	check(goods().size() == 2 and goods()[0].position.y > stopped.y, "reopening resumes partial interval")
	Input.action_release(lever.ActionName)
	var other := add_room()
	lever.reparent(other)
	idle = material.get_shader_parameter("flow")
	await frames(4)
	check(lever.WindowOpen and material.get_shader_parameter("flow") == idle, "other room cannot activate a device")
	lever.reparent(room)
	lever.Retire()
	await frames(3)
	lever.queue_free()
	await frames(32)
	check(goods().size() == 2 and material.get_shader_parameter("flow") == idle, "removed source stays off")
	room.queue_free()
	other.queue_free()
	await frames(2)

func direction_control() -> void:
	var room := add_room()
	var belt = spawn(HORIZONTAL, room, Vector2(-450, 280))
	var brake = spawn(BELT, room, Vector2(650, 180))
	var lever = spawn(LEVER, room, belt.position - Vector2(0, 210))
	lever.ReturnSeconds = .3
	belt.Speed = 180
	belt.ControlMode = REVERSE_WHILE_ACTIVE
	brake.Speed = 180
	brake.ControlMode = PAUSE_WHILE_ACTIVE
	var player = spawn(HERO, room, belt.position)
	var chair = spawn(SEAT, room, belt.position - Vector2(330, 60))
	var other = spawn(SEAT, room, brake.position)
	var material = belt.Surface.material
	await frames(4)
	check(player.position == belt.position + Vector2(12, 0) and other.position == brake.position + Vector2(0, 12),
		"unbound reverse and pause modes follow the configured direction")
	belt.ControlSource = lever
	brake.ControlSource = lever
	await frames(6)
	check(player.position == belt.position + Vector2(30, 0) and other.position == brake.position + Vector2(0, 30),
		"released lever lets both belts run normally")
	await capture("forward")
	Input.action_press(lever.ActionName)
	var seamless := true
	var wrapped := false
	for i in 20:
		var before: Vector4 = material.get_shader_parameter("flow")
		var start: Vector2 = player.position
		await frames(1)
		var after: Vector4 = material.get_shader_parameter("flow")
		var step: float = player.position.x - start.x
		wrapped = wrapped or after.z > before.z + belt.MarkSpacing * .5
		seamless = seamless and absf(step) == 3 and after.x == 1 and after.y == 0 \
			and is_equal_approx(after.z, fposmod(before.z + step, belt.MarkSpacing))
	check(lever.Held and wrapped and seamless and belt.Direction == Vector2.RIGHT,
		"reversal keeps seams aligned with displacement across phase zero")
	await capture("reverse")
	var pos: Vector2 = player.position
	var seat_pos: Vector2 = chair.position
	var brake_pos: Vector2 = other.position
	var stopped = brake.Surface.material.get_shader_parameter("flow")
	await frames(6)
	check(player.position == pos - Vector2(18, 0) and chair.position == seat_pos - Vector2(18, 0),
		"held lever reverses the player and furniture together")
	check(other.position == brake_pos and brake.Surface.material.get_shader_parameter("flow") == stopped,
		"same lever pauses the other belt and its shader")
	Input.action_release(lever.ActionName)
	pos = player.position
	await frames(5)
	check(not lever.Held and lever.WindowOpen and player.position == pos - Vector2(15, 0),
		"release countdown keeps reverse motion")
	Input.action_press(lever.ActionName)
	await frames(5)
	check(lever.Held and lever.Cycle == 1 and player.position == pos - Vector2(30, 0),
		"pressing again renews the window without a second reversal")
	Input.action_release(lever.ActionName)
	await frames(22)
	pos = player.position
	brake_pos = other.position
	await frames(6)
	check(not lever.WindowOpen and player.position == pos + Vector2(18, 0) and other.position == brake_pos + Vector2(0, 18),
		"both belts return to forward travel after rebound")
	lever.Retire()
	pos = player.position
	brake_pos = other.position
	await frames(4)
	lever.queue_free()
	await frames(4)
	check(player.position == pos and other.position == brake_pos, "invalid controls stop reverse and pause modes")
	room.queue_free()
	await frames(2)
