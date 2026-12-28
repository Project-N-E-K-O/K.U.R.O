extends SceneTree
## --fixed-fps 60 --script res://scripts/tests/TransBeltIntakeProbe.gd
## 追加 -- --switch-only 单独检查机器口随拉杆切换。

const FRONT = preload("res://scenes/environments/trans_belt_machine.tscn")
const BACK = preload("res://scenes/environments/trans_belt_machine_bwd.tscn")
const SIDE = preload("res://scenes/environments/trans_belt_machine_fwd.tscn")
const BELT = preload("res://scenes/environments/trans_belt_fwd.tscn")
const VERTICAL = preload("res://scenes/environments/trans_belt.tscn")
const CHAIR = preload("res://scenes/items/Furniture_B_chairA_fwd.tscn")
const BIN = preload("res://resources/items/Furniture_B_GarbageCanA.tres")
const WEAPON = preload("res://scenes/weapons/Weapon_Stab_umbrella.tscn")
const LEVER = preload("res://scenes/environments/rebound_lever.tscn")
const HERO = preload("res://scenes/actors/characters/main_character.tscn")
const SCOPE = preload("res://scripts/scenes/RoomScope2D.cs")
const DISPENSE := 0
const INTAKE := 1
const IDLE := 2

var failures := 0

func _initialize() -> void:
	run.call_deferred()

func check(ok: bool, label: String) -> void:
	if ok:
		print("[Intake] PASS ", label)
	else:
		push_error("[Intake] " + label)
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

func spawn(scene: PackedScene, parent: Node2D, at: Vector2):
	var node = scene.instantiate()
	node.position = at
	parent.add_child(node)
	return node

func goods() -> Array:
	return get_nodes_in_group("stage_world_items")

func capture(label: String) -> Image:
	if DisplayServer.get_name() == "headless":
		return null
	paused = true
	await RenderingServer.frame_post_draw
	var shot := root.get_texture().get_image()
	shot.save_png("user://machine_" + label + ".png")
	await physics_frame
	paused = false
	return shot

# 从实际画面取样。用原图比例定位，允许张开的嘴角超出 Sprite2D 的矩形。
func sample_body(shot: Image, sprite: Sprite2D, u: float, v: float) -> Color:
	var rect := sprite.get_rect()
	var pixel := sprite.get_global_transform_with_canvas() * (rect.position + rect.size * Vector2(u, v))
	return shot.get_pixelv(Vector2i(pixel))

func corner_open(shot: Image, sprite: Sprite2D, u: float, top: float, bottom: float) -> bool:
	for i in 24:
		if sample_body(shot, sprite, u, lerpf(top, bottom, i / 23.0)).v > .5:
			return true
	return false

func curtain_bulges(shot: Image, sprite: Sprite2D) -> bool:
	# 出货时门帘中央的黑色下沿会越过原本的底边，蓄力阶段还没有货物遮挡。
	for i in 24:
		if sample_body(shot, sprite, .5, .91 + i * .003).v < .08:
			return true
	return false

func run() -> void:
	var world := Node2D.new()
	root.add_child(world)
	current_scene = world
	var camera := Camera2D.new()
	camera.zoom = Vector2(.46, .46)
	world.add_child(camera)
	await physics_frame
	if not OS.get_cmdline_user_args().has("--switch-only"):
		await side_overrides()
		await visual()
		camera.zoom = Vector2(.54, .54)
		await conveyor()
		await vertical()
		await double_ports()
		await safety()
	await lever_control()
	await switched_ports()
	print("[Intake] failures=", failures)
	quit(failures)

func side_overrides() -> void:
	# 只给外层场景保存机器根节点。两个口都不可编辑，模拟关卡内的普通实例。
	var host := Node2D.new()
	host.name = "Host"
	var a = spawn(SIDE, host, Vector2(-1350, 0))
	var b = spawn(SIDE, host, Vector2(1350, 0))
	var lever = spawn(LEVER, host, Vector2(0, 1000))
	a.name = "Reverse"
	b.name = "Controlled"
	lever.name = "Switch"
	for node in [a, b, lever]:
		node.owner = host
	var fields := []
	for prop in a.get_property_list():
		if prop.usage & PROPERTY_USAGE_EDITOR and prop.usage & PROPERTY_USAGE_STORAGE:
			fields.append(prop.name)
	for side in ["Left", "Right"]:
		for key in ["Mode", "InactiveMode", "Enabled", "ControlSource", "IntervalSeconds", "FurniturePool",
				"IntakeSeconds", "ObstacleMask", "ClearanceShape", "SpawnPoint", "IntakeShape"]:
			if not fields.has(side + key):
				check(false, "missing side root Inspector property " + side + key)
				host.free()
				return
	check(a.LeftInactiveMode == IDLE and a.RightInactiveMode == IDLE,
		"unconfigured side ports default to idle while the switch is open")
	a.LeftMode = DISPENSE
	a.LeftInactiveMode = INTAKE
	a.LeftIntervalSeconds = .2
	a.LeftFurniturePool.assign([BIN])
	a.RightMode = INTAKE
	a.RightInactiveMode = DISPENSE
	a.RightIntakeSeconds = .15
	b.LeftEnabled = false
	b.RightMode = IDLE
	b.RightControlSource = lever
	b.RightIntervalSeconds = .1
	b.RightFurniturePool.clear()
	check(a.RightFurniturePool.size() == 11 and b.LeftFurniturePool.size() == 11,
		"changing one pool leaves other ports and instances alone")
	var packed := PackedScene.new()
	var path := "user://side-override-check.tscn"
	var saved := packed.pack(host) == OK and ResourceSaver.save(packed, path) == OK
	host.free()
	check(saved, "save parent with two nested machine instances")
	if not saved:
		return
	var restored = ResourceLoader.load(path, "", ResourceLoader.CACHE_MODE_IGNORE).instantiate()
	var room := add_room()
	room.rotation = .1
	room.add_child(restored)
	a = restored.get_node("Reverse")
	b = restored.get_node("Controlled")
	check(a.LeftInactiveMode == INTAKE and a.RightInactiveMode == DISPENSE
		and b.LeftInactiveMode == IDLE and b.RightInactiveMode == IDLE,
		"inactive overrides survive parent reload without changing another machine")
	check(a.LeftMode == DISPENSE and a.RightMode == INTAKE and a.LeftFurniturePool.size() == 1
		and a.LeftFurniturePool[0] == BIN and is_equal_approx(a.RightIntakeSeconds, .15)
		and not b.LeftEnabled and b.RightMode == IDLE and b.RightControlSource == restored.get_node("Switch")
		and b.RightFurniturePool.is_empty() and b.LeftFurniturePool.size() == 11,
		"opposite modes, timing, pools, switch and disabled port survive parent reload")
	var chair = spawn(CHAIR, room, room.to_local(a.RightIntakeShape.global_position))
	await frames(11)
	check(not is_instance_valid(chair) and goods().is_empty(), "restored right intake finishes before left output")
	await frames(1)
	check(goods().size() == 1 and goods()[0].ItemDefinition == BIN
		and goods()[0].global_position.is_equal_approx(a.LeftSpawnPoint.global_position),
		"restored left port dispenses the selected item on its own interval")
	b.RightFurniturePool.assign([BIN])
	b.RightMode = DISPENSE
	await frames(8)
	check(goods().size() == 1, "restored switch holds only its own port closed")
	b.RightControlSource = null
	await frames(6)
	check(goods().size() == 2 and goods()[1].global_position.is_equal_approx(b.RightSpawnPoint.global_position),
		"clearing root control resumes only the selected port")
	a.LeftMode = IDLE
	a.RightMode = IDLE
	b.RightMode = IDLE
	chair = spawn(CHAIR, room, room.to_local(a.RightIntakeShape.global_position))
	a.LeftObstacleMask = 0
	await frames(24)
	check(is_instance_valid(chair) and chair.modulate == Color.WHITE and goods().size() == 2
		and drive(a).y == 0 and drive(a).z == 0 and drive(a).w == 0, "both idle ports leave cargo and motor still")
	await capture("ports_idle")
	a.RightMode = INTAKE
	await frames(12)
	check(not is_instance_valid(chair) and goods().size() == 2 and drive(a).y == 1 and drive(a).z == 0,
		"active intake works beside idle port")
	# 出货蓄力中途切到待机，恢复后要等满一个间隔。
	a.RightMode = IDLE
	a.LeftMode = DISPENSE
	await frames(8)
	a.LeftMode = IDLE
	await frames(6)
	check(goods().size() == 2 and drive(a).z == 0 and drive(a).y == 0, "idle cancels a pending dispense")
	a.LeftMode = DISPENSE
	await frames(11)
	check(goods().size() == 2, "leaving idle does not reuse a partial interval")
	await frames(1)
	check(goods().size() == 3 and drive(a).z == 1 and drive(a).w == 0, "only the restarted port dispenses")
	await capture("left_only")
	room.queue_free()
	await frames(2)

func drive(machine) -> Vector4:
	return machine.get_node("Sprite2D").material.get_shader_parameter("drive")

func visual() -> void:
	var room := add_room()
	# 为左右口的出货占位范围留空，避免相邻机身挡住测试出口。
	var front = spawn(FRONT, room, Vector2(-1430, 120))
	var back = spawn(BACK, room, Vector2(1430, 120))
	var side = spawn(SIDE, room, Vector2(0, 320))
	var left = side.get_node("LeftPort")
	var right = side.get_node("RightPort")
	for port in [front, back, left, right]:
		port.Mode = DISPENSE
		port.IntervalSeconds = 1
		port.FurniturePool.assign([BIN])
	var point: Vector2 = front.SpawnPoint.global_position
	var shape: Transform2D = left.IntakeShape.global_transform
	var shadow: Transform2D = side.get_node("Shadow").global_transform
	var sprite: Transform2D = side.get_node("Sprite2D").global_transform
	await frames(12)
	var idle := drive(front)
	await frames(10)
	check(idle.y == 1 and drive(front).x > idle.x and drive(front).z == 0, "idle motor advances without anticipation")
	await capture("idle")
	await frames(35)
	check(goods().is_empty() and drive(front).z > .5 and drive(back).z > .5
		and drive(side).z > .5 and drive(side).w > .5, "all ports deform before dispensing")
	check(front.get_node("Sprite2D").material != back.get_node("Sprite2D").material
		and front.get_node("Sprite2D").material.get_shader_parameter("mouth_a").w == 1
		and back.get_node("Sprite2D").material.get_shader_parameter("mouth_a").w == -1,
		"front and back have independent materials and opposite mouths")
	await frames(2)
	var doorway: Sprite2D = front.get_node("Sprite2D")
	var rear: Sprite2D = back.get_node("Sprite2D")
	var wings: Sprite2D = side.get_node("Sprite2D")
	# 固定轮廓取样时的振幅，避免关卡调小材质参数后，原本要检查的嘴角达不到取样点。
	for body in [doorway, wings, rear]:
		body.material.set_shader_parameter("bulge_px", 100.0 if body == rear else 180.0)
		body.material.set_shader_parameter("dispense_bulge_px", 100.0)
	var output := await capture("anticipation")
	if output != null:
		check(curtain_bulges(output, doorway) and not corner_open(output, doorway, -.035, .2, .42),
			"front output bows the bottom of the curtain without opening the shoulders")
		check(sample_body(output, rear, .5, -.02).v > .5,
			"back output bulges upward")
		check(sample_body(output, rear, .5, .38).v < .1, "rear output leaves the lower cover seam in place")
		check(sample_body(output, wings, -.015, .8).v > .5 and sample_body(output, wings, 1.015, .8).v > .5
			and not corner_open(output, wings, -.035, .3, .55) and not corner_open(output, wings, 1.035, .3, .55),
			"both side outputs bulge at cargo height without flaring corners")
	await frames(1)
	check(goods().size() == 4 and drive(side).z == 1 and drive(side).w == 1, "peak coincides with both real outputs")
	await frames(7)
	check(drive(front).z < 0 and drive(side).w < 0, "elastic recoil follows output")
	await capture("recoil")
	await frames(48)
	check(drive(front).z == 0 and drive(side).z == 0 and drive(side).w == 0,
		"blocked outlets stay at idle")
	check(point == front.SpawnPoint.global_position and shape == left.IntakeShape.global_transform
		and shadow == side.get_node("Shadow").global_transform and sprite == side.get_node("Sprite2D").global_transform,
		"shader leaves transforms, anchors, shadow and collision intact")
	# 让四个口吞回各自的货物，检查同一批机器切换模式后的实际轮廓。
	for port in [front, back, left, right]:
		port.Mode = INTAKE
	await frames(1)
	check(drive(front).z == 1 and drive(back).z == 1 and drive(side).z == 1 and drive(side).w == 1,
		"all occupied ports switch from output to intake")
	var peak := await capture("intake")
	if peak != null:
		# 背面机张开的是顶边。两角越过原图上缘，中央略低，细横缝两端不再向外突出。
		check(corner_open(peak, rear, .055, -.07, 0) and corner_open(peak, rear, .945, -.07, 0),
			"rear intake raises both outer corners above the top edge")
		check(sample_body(peak, rear, .5, .025).v > .5 and not corner_open(peak, rear, .5, -.07, -.01),
			"rear intake lifts the middle less than the two tips")
		check(not corner_open(peak, rear, .04, .08, .23) and not corner_open(peak, rear, .96, .08, .23),
			"rear intake curves inward at the thin seam")
		check(not corner_open(peak, rear, .04, .30, .43) and not corner_open(peak, rear, .96, .30, .43)
			and sample_body(peak, rear, .5, .38).v < .1, "rear intake keeps the lower cover seam and shoulders still")
		check(corner_open(peak, doorway, -.035, .2, .42) and corner_open(peak, doorway, 1.035, .2, .42),
			"front shoulder corners flare beyond the casing")
		check(sample_body(peak, doorway, .2, .76).v > .45 and sample_body(peak, doorway, .8, .76).v > .45,
			"door jambs curve inward around the curtain")
		check(corner_open(peak, wings, -.035, .3, .55) and corner_open(peak, wings, 1.035, .3, .55),
			"both side mouths open at their shoulder seams")
		check(sample_body(peak, wings, .01, .68).v < .5 and sample_body(peak, wings, .99, .68).v < .5,
			"side panels draw inward below the open corners")
	right.Mode = DISPENSE
	right.IntervalSeconds = .6
	await frames(1)
	check(drive(side).z > 0 and drive(side).w == 0, "changing mode clears only that port's previous recoil")
	left.Enabled = false
	spawn(CHAIR, room, left.SpawnPoint.global_position)
	await frames(34)
	left.Enabled = true
	await frames(1)
	check(drive(side).z == 1 and drive(side).w == 1, "left intake and right output peak on the same frame")
	var mixed := await capture("mixed")
	if mixed != null:
		check(corner_open(mixed, wings, -.035, .3, .55) and not corner_open(mixed, wings, 1.035, .3, .55)
			and sample_body(mixed, wings, 1.015, .8).v > .5, "only the intake flares during simultaneous output")
	left.Enabled = false
	await frames(2)
	check(drive(side).y == 1, "one operating port keeps its motor running")
	right.Enabled = false
	await frames(2)
	check(drive(side).y == 0 and drive(back).y == 1, "shutdown affects only this machine")
	room.queue_free()
	await frames(2)

func conveyor() -> void:
	var room := add_room()
	var machine = spawn(SIDE, room, Vector2(0, 300))
	var left = machine.get_node("LeftPort")
	var right = machine.get_node("RightPort")
	check(left.Mode == INTAKE and right.Mode == DISPENSE, "side defaults to left intake, right dispense")
	left.IntervalSeconds = .1
	left.IntakeSeconds = .5
	right.IntervalSeconds = .8
	right.FurniturePool.assign([BIN])
	check(left.FurniturePool.size() == 11 and left.IntakeShape.shape != right.IntakeShape.shape,
		"ports have independent pools and areas")
	for side in [-1, 1]:
		var belt = spawn(BELT, room, machine.position + Vector2(side * 1150, 0))
		belt.Speed = 500.0
	var chair = spawn(CHAIR, room, machine.position - Vector2(1460, 0))
	var body = chair.get_node("RigidBody2D/StaticBody2D")
	await frames(54)
	check(drive(machine).z > 0 and drive(machine).w < 0, "intake anticipates a moving chair during independent output recoil")
	check(chair.position.x > -1200 and chair.modulate == Color.WHITE and goods().size() == 1,
		"chair rides up to the port while the other side dispenses")
	await capture("approach")
	for i in 20:
		if chair.modulate.r == 0:
			break
		await frames(1)
	var edge: float = left.IntakeShape.global_position.x - left.IntakeShape.shape.size.x / 2
	check(chair.modulate.r == 0 and chair.modulate.g == 0 and chair.modulate.b == 0
		and chair.modulate.a > .95 and chair.global_position.x < edge
		and absf(chair.global_position.x + 150 - edge) < 30,
		"body edge contact immediately turns the furniture black")
	check(not chair.CanRidePlatform and not chair.Destructible and body.collision_layer == 0
		and chair.get_node("RigidBody2D/CollisionArea").collision_layer == 0,
		"collision, damage, pickup and transport stop together")
	await capture("black")
	check(drive(machine).z == 1, "intake peaks on the first contact frame")
	var contact: Vector2 = chair.position
	await frames(12)
	check(chair.scale.x < .75 and chair.scale.x > .4 and chair.modulate.a < .95 and chair.modulate.a > .6
		and chair.position.x > contact.x and chair.position.x < left.IntakeShape.global_position.x, "shrinks and fades toward the port")
	check(goods().size() == 1 and goods()[0].ItemDefinition == BIN and goods()[0].position.x > right.global_position.x,
		"right output rides the outgoing belt")
	await capture("shrinking")
	left.Enabled = false
	await frames(12)
	await capture("fading")
	await frames(9)
	check(not is_instance_valid(chair) and goods().size() == 2, "accepted cargo disappears once even after shutdown")
	await capture("gone")
	room.queue_free()
	await frames(2)

func vertical() -> void:
	var room := add_room()
	var front = spawn(FRONT, room, Vector2(-800, -120))
	var back = spawn(BACK, room, Vector2(800, 520))
	var chairs := []
	for port in [front, back]:
		port.Mode = INTAKE
		var toward := Vector2.UP if port == front else Vector2.DOWN
		var mouth: Vector2 = port.IntakeShape.global_position
		var belt = spawn(VERTICAL, room, mouth - toward * 310)
		belt.Direction = toward
		belt.Speed = 500.0
		chairs.append(spawn(CHAIR, room, mouth - toward * 430))
	await frames(12)
	check(chairs[0].modulate == Color.WHITE and chairs[1].modulate == Color.WHITE,
		"approaching furniture stays visible until actual contact")
	await frames(60)
	check(not is_instance_valid(chairs[0]) and not is_instance_valid(chairs[1]),
		"both vertical belts reach the intake before the machine body blocks them")
	room.queue_free()
	await frames(2)

func double_ports() -> void:
	var room := add_room()
	room.rotation = .12
	var machine = spawn(SIDE, room, Vector2(40, -100))
	var left = machine.get_node("LeftPort")
	var right = machine.get_node("RightPort")
	left.Mode = DISPENSE
	left.IntervalSeconds = .2
	right.IntervalSeconds = .4
	await frames(12)
	check(goods().size() == 1 and goods()[0].global_position.is_equal_approx(left.SpawnPoint.global_position),
		"left timer independent under transformed parent")
	await frames(12)
	var items := goods()
	check(items.size() == 2 and items[1].global_position.is_equal_approx(right.SpawnPoint.global_position),
		"double dispense with separate clearance")
	for port in [left, right]:
		port.Mode = INTAKE
		port.IntakeSeconds = .15
	await frames(14)
	check(items.size() == 2 and not is_instance_valid(items[0]) and not is_instance_valid(items[1])
		and goods().is_empty(), "both sides can consume goods already at their ports")
	left.Mode = DISPENSE
	await frames(11)
	check(goods().is_empty(), "intake time does not accumulate output")
	await frames(1)
	check(goods().size() == 1 and goods()[0].global_position.is_equal_approx(left.SpawnPoint.global_position),
		"reversed mode only dispenses on left")
	room.queue_free()
	await frames(2)

func safety() -> void:
	var room := add_room()
	var other := add_room()
	var front = spawn(FRONT, room, Vector2(-900, 0))
	var back = spawn(BACK, room, Vector2(900, 900))
	for port in [front, back]:
		port.Mode = INTAKE
		port.IntakeSeconds = .2
		port.IntervalSeconds = .1
		port.FurniturePool.clear()
		port.IntakeShape.name = "Sensor"
	var a: Vector2 = front.IntakeShape.global_position
	var b: Vector2 = back.IntakeShape.global_position
	var weapon = spawn(WEAPON, room, a)
	var foreign = spawn(CHAIR, other, a)
	var airborne = spawn(CHAIR, room, a)
	var held = spawn(CHAIR, room, b)
	airborne.get_node("GroundObjectController").Grounded = false
	held.IsBeingCarried = true
	await frames(18)
	check(is_instance_valid(foreign) and is_instance_valid(weapon) and is_instance_valid(airborne)
		and is_instance_valid(held), "wrong room, weapon, airborne and held furniture are safe")
	airborne.get_node("GroundObjectController").Grounded = true
	held.IsBeingCarried = false
	await frames(4)
	check(airborne.modulate.r == 0 and held.modulate.r == 0, "both vertical ports accept newly settled cargo")
	var frozen: Vector2 = held.scale
	paused = true
	await frames(5)
	paused = false
	check(held.scale == frozen, "global pause freezes the intake effect")
	back.queue_free()
	await frames(14)
	check(not is_instance_valid(airborne) and not is_instance_valid(held)
		and is_instance_valid(foreign) and is_instance_valid(weapon) and goods().is_empty(),
		"machine unload completes accepted items only, without spawning drops")
	room.queue_free()
	other.queue_free()
	await frames(2)

func lever_control() -> void:
	var room := add_room()
	var lever = spawn(LEVER, room, Vector2(850, 0))
	var player = spawn(HERO, room, lever.position + Vector2(0, 210))
	var port = spawn(FRONT, room, Vector2(-800, 0))
	port.Mode = INTAKE
	port.ControlSource = lever
	var chair = spawn(CHAIR, room, port.SpawnPoint.global_position)
	await frames(25)
	check(is_instance_valid(chair) and chair.modulate == Color.WHITE, "closed lever leaves existing cargo untouched")
	Input.action_press(lever.ActionName)
	await frames(6)
	Input.action_release(lever.ActionName)
	check(lever.WindowOpen and chair.modulate.r == 0, "lever opens on an already occupied intake")
	await frames(24)
	player.global_position = port.IntakeShape.global_position
	await frames(24)
	check(not is_instance_valid(chair) and is_instance_valid(player) and player.modulate == Color.WHITE,
		"intake consumes only furniture and leaves the player alone")
	room.queue_free()
	await frames(2)

func switched_ports() -> void:
	var room := add_room()
	var lever = spawn(LEVER, room, Vector2(1300, 900))
	lever.ReturnSeconds = .3
	var player = spawn(HERO, room, lever.position + Vector2(0, 210))
	var machine = spawn(SIDE, room, Vector2.ZERO)
	machine.LeftControlSource = lever
	machine.RightControlSource = lever
	machine.LeftMode = DISPENSE
	machine.LeftInactiveMode = INTAKE
	machine.RightMode = INTAKE
	machine.RightInactiveMode = DISPENSE
	for port in [machine.get_node("LeftPort"), machine.get_node("RightPort")]:
		port.IntervalSeconds = .5
		port.IntakeSeconds = .15
		port.FurniturePool.assign([BIN])
	var chair = spawn(CHAIR, room, machine.LeftIntakeShape.global_position)
	await frames(30)
	check(not lever.WindowOpen and not is_instance_valid(chair) and goods().size() == 1
		and goods()[0].global_position.is_equal_approx(machine.RightSpawnPoint.global_position),
		"released lever selects left intake and right dispense")
	# 通过角色交互压杆。右口吞入已生成的家具，左口从零累计完整出货间隔。
	Input.action_press(lever.ActionName)
	await frames(16)
	check(lever.Held and goods().is_empty(), "pressed lever swaps intake before the next dispense")
	await frames(19)
	Input.action_release(lever.ActionName)
	await frames(5)
	check(lever.WindowOpen and not lever.Held and goods().size() == 1
		and goods()[0].global_position.is_equal_approx(machine.LeftSpawnPoint.global_position),
		"release countdown keeps left dispense and right intake")
	await frames(30)
	check(not lever.WindowOpen and goods().is_empty(), "rebound consumes left cargo before right output resumes")
	await frames(20)
	check(goods().size() == 1 and goods()[0].global_position.is_equal_approx(machine.RightSpawnPoint.global_position),
		"rebound restores right output after one full interval")
	# 重叠坐标的异房拉杆和不实现 IRunControl 的同房节点都应该停机。关闭占位检测，防止堵口掩盖误出货。
	machine.LeftObstacleMask = 0
	machine.RightObstacleMask = 0
	var other := add_room()
	lever.reparent(other)
	chair = spawn(CHAIR, room, machine.LeftIntakeShape.global_position)
	for source in [lever, player]:
		machine.LeftControlSource = source
		machine.RightControlSource = source
		await frames(32)
		check(is_instance_valid(chair) and chair.modulate == Color.WHITE and goods().size() == 1
			and drive(machine).y == 0, "invalid source stops both modes: " + str(source.name))
	room.queue_free()
	other.queue_free()
	await frames(2)
