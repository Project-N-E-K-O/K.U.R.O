extends SceneTree
## --fixed-fps 60 --script res://scripts/tests/TransBeltProbe.gd

const VERTICAL = preload("res://scenes/environments/trans_belt.tscn")
const HORIZONTAL = preload("res://scenes/environments/trans_belt_fwd.tscn")
const HERO = preload("res://scenes/actors/characters/main_character.tscn")
const GUARD = preload("res://scenes/actors/characters/Enemy_Normal_guard1.tscn")
const DRONE = preload("res://scenes/actors/characters/Enemy_D1_drone.tscn")
const CHAIR = preload("res://scenes/items/Furniture_B_chairA_fwd.tscn")
const WEAPON = preload("res://scenes/weapons/Weapon_Stab_umbrella.tscn")
const SPIKE = preload("res://scenes/weapons/Weapon_Throw_metalSpike.tscn")
const SPIKE_FX = preload("res://resources/effects/SpikeAttackEffect.tscn")
const CORE_FX = preload("res://resources/effects/ECoreAttackEffect.tscn")
const SMOKE = preload("res://shaders/smoke.tscn")
const STUN = preload("res://resources/effects/WeaponStunEffect.tscn")
const GRAVITY = preload("res://resources/effects/GravityGrenadeEffect.tscn")
const BARRIER = preload("res://resources/effects/FireWallA.tscn")
const LOOT_TABLE = preload("res://scripts/systems/loot/LootDropTable.cs")
const LOOT_ENTRY = preload("res://scripts/systems/loot/LootDropEntry.cs")
const PRESENTATION = preload("res://scripts/systems/loot/LootDropPresentation.cs")
const SCOPE = preload("res://scripts/scenes/RoomScope2D.cs")
const PLATFORM = preload("res://scenes/environments/FallMovingPlatform.tscn")
const PIT = preload("res://scenes/environments/FallRegion.tscn")

var failures := 0

func _initialize() -> void:
	run.call_deferred()

func check(ok: bool, label: String) -> void:
	if ok:
		print("[TransBelt] PASS ", label)
	else:
		push_error("[TransBelt] " + label)
		failures += 1

func spawn(scene: PackedScene, parent: Node2D, at: Vector2):
	var node = scene.instantiate()
	# 固定测试输入，场景中的美术配置和默认运行速度可以独立调整。
	if scene == HORIZONTAL or scene == VERTICAL:
		node.Speed = 180.0
	node.position = at
	parent.add_child(node)
	return node

func frames(count: int) -> void:
	for i in count:
		await physics_frame

func capture(label: String) -> void:
	if DisplayServer.get_name() == "headless":
		return
	# 窗口被遮挡时可能跳过绘制，等待截图期间暂停物理模拟。
	paused = true
	await RenderingServer.frame_post_draw
	root.get_texture().get_image().save_png("user://belt_" + label + ".png")
	await physics_frame
	paused = false

func run() -> void:
	var room := Node2D.new()
	root.add_child(room)
	current_scene = room
	var belt = spawn(HORIZONTAL, room, Vector2(1230, 600))
	var vertical = spawn(VERTICAL, room, Vector2(380, 570))
	var player = spawn(HERO, room, belt.position)
	await frames(6)
	var start: Vector2 = player.position
	await frames(12)
	check(player.position.is_equal_approx(start + Vector2(36, 0)) and belt.position == Vector2(1230, 600),
		"standing player travels right at 180 px/s on a stationary surface")
	Input.action_press("move_left")
	await frames(6)
	start = player.position
	await frames(12)
	check(player.position.x < start.x and absf((player.position.x - start.x) - (180 - player.Speed) * .2) < 1,
		"walking against belt adds input and transport")
	Input.action_release("move_left")
	await frames(4)
	var zone = belt.BeltArea.get_child(0)
	var exit_edge: Vector2 = zone.to_global(Vector2(zone.shape.size.x * .5, 0))
	player.global_position = exit_edge - Vector2(1, 0)
	await frames(6)
	start = player.global_position
	await frames(6)
	check(start.x > exit_edge.x and start == player.global_position, "exiting stops carry despite body overlap")
	player.position = vertical.position
	await frames(12)
	check(player.position.is_equal_approx(vertical.position + Vector2(0, 36)), "second scene transports down")
	var guard = spawn(GUARD, room, belt.position - Vector2(360, 0))
	guard.StateMachine.process_mode = Node.PROCESS_MODE_DISABLED
	guard.Speed = 0
	var chair = spawn(CHAIR, room, belt.position + Vector2(80, -60))
	await frames(5)
	await capture("start")
	var chair_start: Vector2 = chair.position
	start = guard.position
	await frames(12)
	check(guard.position.is_equal_approx(start + Vector2(36, 0)), "ground enemy rides")
	check(chair.position.is_equal_approx(chair_start + Vector2(36, 0))
		and chair.get_node("RigidBody2D").position.is_zero_approx(), "chair and its rigid body travel together")
	await capture("moving")
	guard.add_to_group("platform_carry_excluded")
	chair.PlatformCarryEnabled = false
	start = guard.position
	chair_start = chair.position
	await frames(4)
	check(guard.position == start and chair.position == chair_start,
		"exclusion group and item opt-out, displacement %s, %s" % [guard.position - start, chair.position - chair_start])
	guard.remove_from_group("platform_carry_excluded")
	guard.get_node("CollisionShape2D").disabled = true
	chair.PlatformCarryEnabled = true
	var ground = chair.get_node("GroundObjectController")
	ground.Grounded = false
	await frames(6)
	check(guard.position == start and chair.position == chair_start, "disabled enemy body and airborne furniture stay off belt")
	ground.Grounded = true
	guard.queue_free()
	player.queue_free()
	await frames(2)
	await furniture(room, belt, chair)
	await weapons(room, belt, vertical)
	await loot(room, belt)
	await ground_effects(room, belt)
	await edges(room, belt)
	print("[TransBelt] failures=", failures)
	quit(failures)

func furniture(room, belt, chair) -> void:
	var zone = belt.BeltArea.get_child(0)
	chair.global_position = zone.to_global(Vector2(-300, -zone.shape.size.y * .5 - 28))
	var start: Vector2 = chair.position
	await frames(6)
	check(chair.position.is_equal_approx(start + Vector2(18, 0)), "foot on belt with chair root outside")
	var wall := StaticBody2D.new()
	var shape := CollisionShape2D.new()
	shape.shape = RectangleShape2D.new()
	shape.shape.size = Vector2(20, 300)
	wall.add_child(shape)
	wall.position = belt.position
	room.add_child(wall)
	await frames(60)
	check(absf(chair.position.x - (wall.position.x - 160)) < 1, "300px chair stops at the wall without penetration")
	# 先同步移除墙体。queue_free 会使墙在重挂后的第一帧仍然挡住椅子。
	wall.free()
	var holder := Node2D.new()
	room.add_child(holder)
	chair.reparent(holder)
	start = chair.global_position
	await frames(6)
	check(chair.global_position.is_equal_approx(start + Vector2(18, 0)), "reparented furniture resumes on belt")
	chair.position = belt.position
	start = chair.position
	chair.ApplyThrowImpulse(Vector2(900, 0))
	await frames(5)
	check(chair.position == start and not chair.get_node("RigidBody2D").freeze, "throw uses its own motion")
	holder.queue_free()
	await frames(2)
	var drone = spawn(DRONE, room, belt.position - Vector2(320, 0))
	drone.StateMachine.process_mode = Node.PROCESS_MODE_DISABLED
	drone.Speed = 0
	start = drone.position
	await frames(10)
	check(drone.position == start, "airborne enemy stays off belt")
	drone.queue_free()
	await frames(2)
	var pit = spawn(PIT, room, belt.position)
	var falling = spawn(CHAIR, room, belt.position)
	falling.get_node("GroundObjectController").FallEffectScene = null
	falling.reparent(belt)
	await frames(8)
	check(not is_instance_valid(falling), "re-entered ground sensor still detects pits under belt")
	pit.queue_free()
	await frames(2)

func weapons(room, belt, vertical) -> void:
	var umbrella = spawn(WEAPON, room, belt.position + Vector2(215, 0))
	var spike = spawn(SPIKE, room, belt.position - Vector2(335, 0))
	var core = spawn(CORE_FX, room, vertical.position)
	core.Speed = 60.0
	await frames(4)
	var start: Vector2 = umbrella.position
	var metal: Vector2 = spike.position
	var roll: Vector2 = core.position
	var pickup: Vector2 = umbrella.get_node("CollisionArea").global_position
	await frames(10)
	check(umbrella.position.is_equal_approx(start + Vector2(30, 0))
		and umbrella.get_node("CollisionArea").global_position.is_equal_approx(pickup + Vector2(30, 0)),
		"dropped weapon and pickup area ride the belt")
	check(spike.position.is_equal_approx(metal + Vector2(30, 0))
		and spike.get_node("RigidBody2D").position.is_zero_approx(), "grounded throw weapon and body ride together")
	check(core.position.is_equal_approx(roll + Vector2(10, 30)), "rolling core keeps its travel and vertical belt motion")
	core.queue_free()
	umbrella.queue_free()
	metal = spike.position
	spike.ApplyThrowImpulse(Vector2(900, 0))
	await frames(5)
	check(spike.position == metal and not spike.CanRidePlatform, "throw weapon in flight ignores the belt")
	var field: Node2D
	for i in 90:
		for child in room.get_children():
			if child.scene_file_path == SPIKE_FX.resource_path:
				field = child
				break
		if field != null:
			break
		await frames(1)
	check(field != null, "throw creates the landed spike effect")
	if field != null:
		start = field.global_position
		var hit: Vector2 = field.get_node("SlowHitArea").global_position
		await frames(10)
		check(field.global_position.is_equal_approx(start + Vector2(30, 0))
			and field.get_node("SlowHitArea").global_position.is_equal_approx(hit + Vector2(30, 0)),
			"landed spike and damage area travel together")
		var sensor = field.get_node("GroundObjectController")
		sensor.name = "CustomGround"
		start = field.position
		sensor.Grounded = false
		await frames(3)
		sensor.FollowPlatformEnabled = false
		sensor.Grounded = true
		await frames(3)
		check(field.position == start, "airborne or opted-out effects do not ride")
		sensor.FollowPlatformEnabled = true
		field.add_to_group("platform_carry_excluded")
		await frames(3)
		check(field.position == start, "effect exclusion applies to the target")
		field.remove_from_group("platform_carry_excluded")
		var edge = belt.BeltArea.get_child(0)
		field.global_position = edge.to_global(Vector2(edge.shape.size.x * .5 + 70, 0))
		var anchor := Marker2D.new()
		anchor.position.x = -80
		field.add_child(anchor)
		sensor.GroundAnchor = anchor
		start = field.global_position
		await frames(8)
		check(field.global_position.is_equal_approx(start + Vector2(12, 0)), "effect exits by its anchor, not its root")
		field.queue_free()
	if is_instance_valid(spike):
		spike.queue_free()
	await frames(2)

func loot(room, belt) -> void:
	var player = spawn(HERO, room, belt.position)
	belt.CarryPlayers = false
	var bar = load("res://scripts/systems/inventory/InventoryContainer.cs").new()
	bar.SlotCount = player.InventoryComponent.GetUnlockedWeaponSlots()
	room.add_child(bar)
	player.InventoryComponent.SetQuickBar(bar)
	player.ConnectQuickBarSignals()
	var entry = LOOT_ENTRY.new()
	entry.Item = load("res://resources/items/Weapon_Stab_umbrella.tres")
	var presentation = PRESENTATION.new()
	presentation.DurationRange = Vector2(.4, .4)
	presentation.StartDelayRange = Vector2.ZERO
	presentation.LandingXRange = Vector2.ZERO
	presentation.LandingYRange = Vector2.ZERO
	var table = LOOT_TABLE.new()
	table.Presentation = presentation
	table.Entries = [entry]
	player.LootTable = table
	player.HandleLootDrops()
	await frames(10)
	var drops := get_nodes_in_group("stage_world_items")
	check(drops.size() == 1 and drops[0].has_node("LootDropMotion") and drops[0].position == belt.position,
		"weapon drop follows only its loot animation until landing")
	if drops.size() == 1:
		var drop = drops[0]
		await frames(20)
		var start: Vector2 = drop.position
		await frames(6)
		check(start.x > belt.position.x and drop.position.is_equal_approx(start + Vector2(18, 0)),
			"landed loot automatically joins the belt")
		drop.ApplyScatterImpulse(Vector2(0, 100))
		start = drop.position
		await frames(5)
		check(drop.position.x == start.x and drop.position.y > start.y, "sliding weapon keeps its own motion")
		await frames(14)
		check(drop.position.x > start.x, "weapon resumes transport when sliding ends")
		check(drop.TryPickupByActor(player), "moving weapon can still be picked up")
		await frames(2)
		check(not is_instance_valid(drop), "picked-up weapon leaves the belt")
	player.queue_free()
	bar.queue_free()
	belt.CarryPlayers = true
	await frames(2)

func ground_effects(room, belt) -> void:
	var weapon = spawn(WEAPON, room, belt.position)
	var smoke = spawn(SMOKE, room, belt.position)
	var stun = spawn(STUN, room, belt.position)
	var hole = spawn(GRAVITY, room, belt.position - Vector2(400, 0))
	var origin: Vector2 = hole.position
	belt.CarryWeapons = false
	belt.CarryFurniture = false
	await frames(8)
	check(weapon.position == belt.position and smoke.position == belt.position + Vector2(24, 0)
		and stun.get_node("Area2D").global_position == smoke.global_position,
		"smoke and stun area move together independently of weapon and furniture switches")
	check(hole.position == origin + Vector2(24, 0) and hole.get_node("Area2D").global_position == hole.global_position,
		"gravity grenade field follows the belt")
	belt.CarryWeapons = true
	belt.CarryGroundEffects = false
	belt.Direction = Vector2.LEFT
	await frames(6)
	check(weapon.position == belt.position - Vector2(18, 0) and smoke.position == belt.position + Vector2(24, 0),
		"reverse travel with only weapon transport enabled")
	belt.CarryGroundEffects = true
	belt.CarryFurniture = true
	belt.Direction = Vector2.RIGHT
	for node in [weapon, smoke, stun, hole]:
		node.queue_free()
	await frames(2)
	var barrier = spawn(BARRIER, room, belt.position)
	var ground = barrier.get_node("GroundObjectController")
	barrier.global_position += belt.global_position - ground.PlatformGroundPosition
	var body = barrier.get_node("StaticBody2D")
	var body_start: Vector2 = body.global_position
	await frames(6)
	check(body.global_position == body_start + Vector2(18, 0)
		and ground.PlatformGroundPosition == belt.global_position + Vector2(18, 0),
		"deployed barrier carries its solid body by the ground anchor")
	barrier.queue_free()
	await frames(2)
	var field = spawn(SPIKE_FX, room, belt.position)
	var other = spawn(HORIZONTAL, room, belt.position)
	await frames(6)
	check(field.position == belt.position + Vector2(18, 0), "overlapping belts carry an effect only once")
	other.queue_free()
	field.queue_free()
	await frames(2)
	var platform = spawn(PLATFORM, room, belt.position)
	platform.Speed = 0
	field = spawn(SPIKE_FX, room, belt.position)
	await frames(4)
	check(field.position == belt.position and field.get_node("GroundObjectController").BoundPlatform == platform,
		"parked platform retains its attached effect from the first frame")
	platform.TravelOffset = Vector2(0, 500)
	platform.Speed = 120
	await frames(6)
	check(field.position.is_equal_approx(belt.position + Vector2(0, 12)), "attached effect only follows moving platform")
	platform.queue_free()
	await frames(5)
	check(field.position.x > belt.position.x, "surviving effect rides belt after platform unload")
	field.queue_free()
	await frames(2)

func edges(room, belt) -> void:
	var player = spawn(HERO, room, belt.position)
	var other = spawn(HORIZONTAL, room, belt.position)
	other.BeltArea.name = "OtherZone"
	var start: Vector2 = player.position
	await frames(10)
	check(player.position.is_equal_approx(start + Vector2(30, 0)), "overlap carries once")
	check(other.Surface.material != belt.Surface.material and
		other.BeltArea.get_child(0).shape != belt.BeltArea.get_child(0).shape, "instances own their materials and shapes")
	belt.Enabled = false
	other.Direction = Vector2.LEFT
	other.Speed = 120
	await frames(10)
	check(player.position.is_equal_approx(start + Vector2(10, 0)), "renamed area, reversed belt and independent speed")
	other.queue_free()
	start = player.position
	await frames(4)
	check(player.position == start, "no motion after disable or unload")
	var platform = spawn(PLATFORM, room, start)
	platform.TravelOffset = Vector2(0, 500)
	platform.Speed = 120
	await frames(4)
	belt.Enabled = true
	start = player.position
	await frames(6)
	check(player.position.is_equal_approx(start + Vector2(0, 12)), "moving platform takes priority without stacking")
	platform.queue_free()
	belt.CarryPlayers = false
	start = player.position
	await frames(4)
	check(player.position == start, "player switch stops transport")
	belt.CarryPlayers = true
	var rig := Node2D.new()
	rig.position = belt.position
	rig.rotation = PI / 2
	rig.scale = Vector2(1.5, .8)
	room.add_child(rig)
	belt.reparent(rig, false)
	belt.position = Vector2.ZERO
	belt.Enabled = true
	await frames(10)
	check(player.position.is_equal_approx(start + Vector2(0, 45)), "rotated and scaled parent transforms motion")
	var other_room := Node2D.new()
	root.add_child(other_room)
	for node in [room, other_room]:
		var scope = SCOPE.new()
		scope.Bounds = Rect2(0, 0, 1920, 1080)
		node.add_child(scope)
	player.reparent(other_room)
	start = player.position
	var foreign_drop = spawn(WEAPON, other_room, start)
	var foreign_effect = spawn(SPIKE_FX, other_room, start)
	await frames(6)
	check(player.position == start, "overlapping rooms stay isolated")
	check(foreign_drop.position == start and foreign_effect.position == start, "weapon and field in another room stay put")
	other_room.queue_free()
	await frames(2)
