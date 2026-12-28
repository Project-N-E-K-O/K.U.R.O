extends SceneTree
## --fixed-fps 60 --script res://scripts/tests/RogueAIPart2Probe.gd
## 默认保留原有选招池。指定技能时只将本次要观察的普攻权重设为非零。房间、轨道、角色、状态机与 Spine 事件照常运行。
## 多次换场仅释放实例，保留房间和角色资源，与正式关卡资源生命周期一致。
const CORE = preload("res://scenes/levels/F_boss_core.tscn")
const PLAYER = preload("res://scenes/actors/characters/main_character.tscn")
const RAIL = preload("res://scenes/actors/etc/SlideRail.tscn")
const PART2 = preload("res://scenes/actors/characters/Enemy_F1_rogueAI_part2.tscn")
var failures := 0
var room
var player
var boss
var controller
var rail
var shots: Array[int] = []
var trajectory: Array[Vector2] = []
var waves: Array[int] = []
var pit

func _initialize() -> void:
	run.call_deferred()

func check(ok: bool, label: String) -> void:
	print("[RoguePart2] ", "PASS " if ok else "FAIL ", label)
	if not ok:
		failures += 1

func frames(count: int) -> void:
	for i in count:
		await physics_frame

func capture(label: String) -> void:
	if DisplayServer.get_name() == "headless" or not "--capture" in OS.get_cmdline_user_args():
		return
	await RenderingServer.frame_post_draw
	var file := "user://part2_" + label + ".png"
	var frame := root.get_texture().get_image()
	check(frame.save_png(file) == OK, ProjectSettings.globalize_path(file))
	if label in ["warning", "open"] and is_instance_valid(pit):
		# 跳过角色与下坠替身，在右下边线或坑内确认实际黑色墨迹没有被房间地板遮挡。
		var y: float = pit.PitSize.y / 2 if label == "warning" else 0.0
		var ink := 0
		for dy in range(-36, 37, 2):
			var point: Vector2 = pit.get_global_transform_with_canvas() * Vector2(pit.PitSize.x * .3, y + dy)
			if frame.get_pixelv(Vector2i(point)).v < .08:
				ink += 1
		check(ink > 3, "visible ink " + label)
		if label == "open":
			var actor_pixels := 0
			for x in range(-160, 161, 20):
				for height in range(-200, 201, 20):
					var sample: Vector2 = pit.get_global_transform_with_canvas() * Vector2(x, height)
					if frame.get_pixelv(Vector2i(sample)).v > .15:
						actor_pixels += 1
			check(actor_pixels > 5, "visible player fall animation")

func watch(node: Node) -> void:
	if node.scene_file_path.ends_with("/laser_beam_ultimate.tscn"):
		shots.append(Engine.get_physics_frames())
		if shots.size() == 3:
			track_dodge(node)
	if node.scene_file_path.ends_with("/RingShockwave.tscn"):
		waves.append(Engine.get_physics_frames())
	if node.scene_file_path.ends_with("/InkTrapdoor.tscn"):
		pit = node

func track_dodge(missile: Node2D) -> void:
	# 短追踪期内和结束后各改向一次，检查真实弹道。
	for tick in 25:
		await physics_frame
		if not is_instance_valid(missile):
			return
		if tick == 4:
			player.position.y += 460
		if tick == 15:
			player.position.y -= 720
		trajectory.append(missile.global_position)

func heading(tick: int) -> Vector2:
	return trajectory[tick] - trajectory[tick - 1]

func setup(skill: String, offset: Vector2, down: bool, obstacle := "") -> void:
	room = CORE.instantiate()
	room.name = "TestArena"
	room.position = Vector2(420, 270)
	for node in room.get_children():
		if node.name.begins_with("CutsceneTrigger") or node.name == "CameraZone":
			node.free()
	root.add_child(room)
	for animation in [room.get_node("LiftingPlatform/AnimationPlayer"), room.get_node("AnimationPlayer")]:
		animation.play("open" if animation.has_animation("open") else "up_to_top_event")
		animation.advance(animation.current_animation_length)
	var camera := Camera2D.new()
	camera.position = Vector2(0, 470)
	camera.zoom = Vector2(.5,.5)
	room.add_child(camera)
	player = PLAYER.instantiate()
	player.position = Vector2(0, 600) + offset
	if not obstacle.is_empty():
		var blocked = load("res://scenes/environments/" + obstacle + ".tscn").instantiate()
		# 只覆盖预计坑面的边缘，玩家脚下仍然是安全地面。
		blocked.position = player.position + Vector2.RIGHT * (1470 if obstacle == "FallRegion" else 625)
		room.add_child(blocked)
	room.add_child(player)
	rail = RAIL.instantiate()
	rail.position = Vector2(0, 600)
	rail.CarriageNearOffset = 2100
	rail.CarriageFarOffset = -2100
	room.add_child(rail)
	boss = PART2.instantiate()
	controller = boss.find_child("AttackController", true, false)
	controller.HealthThresholds = PackedFloat32Array()
	if not skill.is_empty():
		for child in controller.get_children():
			child.set_meta("attack_weight", 100.0 if child.name == skill else 0.0)
	rail.get_node("Mount").add_child(boss)
	if down:
		boss.RestoreHealth(10, 40)
	await frames(6)

func teardown() -> void:
	room.queue_free()
	await frames(4)
	pit = null
	shots.clear()
	trajectory.clear()
	waves.clear()

func run() -> void:
	node_added.connect(watch)
	await setup("RogueAIDownSlam", Vector2(1500, 250), false)
	check(not controller.get_node("RogueAIDownSlam").IsPlayerInDetectionRange(), "no distant ground slam")
	await teardown()
	for obstacle in ["", "FallMovingPlatform", "FallRegion"]:
		var offset := Vector2(0, -790) if obstacle.is_empty() else Vector2(0, 270)
		await setup("RogueAISlamA", offset, false, obstacle)
		await frames(12)
		check(not is_instance_valid(pit) and controller.QueuedAttackName != "RogueAISlamA"
			and not controller.get_node("RogueAISlamA").IsPlayerInDetectionRange(),
			"reject overlap with " + ("wall" if obstacle.is_empty() else obstacle))
		await teardown()
	await setup("", Vector2(870, 270), false, "FallRegion")
	await frames(20)
	check(controller.CurrentAttackName == "RogueAISlamB" and not is_instance_valid(pit),
		"normal selection uses marked field immediately when pit is unsafe")
	await teardown()
	await setup("RogueAISlamA", Vector2(720, 270), false)
	var platform = load("res://scenes/environments/FallMovingPlatform.tscn").instantiate()
	platform.position = player.position + Vector2.RIGHT * 800
	platform.TravelOffset = Vector2.LEFT * 250
	room.add_child(platform)
	await frames(62)
	check(not player.IsFalling and (not is_instance_valid(pit) or not pit.IsOpen), "platform entered during warning")
	await teardown()
	await setup("RogueAISlamA", Vector2(720, 270), false)
	await frames(18)
	var old_health: int = player.CurrentHealth
	check(is_instance_valid(pit) and pit.IsOpening and pit.ContainsPoint(player.global_position)
		and not player.IsFalling, "warn at target before opening a trapdoor")
	await capture("warning")
	await frames(57)
	check(is_instance_valid(pit) and pit.IsOpen and player.IsFalling, "stationary player falls")
	await capture("open")
	await frames(200)
	check(player.CurrentHealth == old_health - ceili(old_health * .1) and not player.IsFalling
		and not is_instance_valid(pit), "safe return and one fall charge even after attack ends")
	await teardown()
	await setup("RogueAISlamA", Vector2(-950, 300), false)
	await frames(18)
	var marked: Vector2 = player.global_position
	player.global_position += Vector2.DOWN * 420
	await frames(58)
	check(is_instance_valid(pit) and pit.IsOpen and pit.ContainsPoint(marked)
		and not pit.ContainsPoint(player.global_position) and not player.IsFalling, "marked position does not chase")
	var cancelled = pit
	player.global_position += Vector2.RIGHT * 5400
	await frames(36)
	check(not is_instance_valid(cancelled) and not is_instance_valid(pit), "leaving the room removes hazard and ink")
	await teardown()
	await setup("RogueAIEvade", Vector2(250, 200), true)
	var evade = controller.get_node("RogueAIEvade")
	await frames(60)
	check(not evade.IsRunning and shots.is_empty(), "do not flee on first contact")
	await frames(33)
	check(evade.IsRunning and shots.is_empty(), "warn before sliding")
	var start: Vector2 = boss.global_position
	await capture("evade")
	await frames(65)
	await capture("shots")
	await frames(12)
	var stop: Vector2 = boss.global_position
	check(absf(stop.x - start.x) > 650 and absf(stop.y - start.y) < 1, "short slide follows the rail")
	check(shots.size() == 2, "two shots during evasion %s" % [shots])
	await frames(50)
	check(boss.global_position.distance_to(stop) < 1 and waves.is_empty(), "stationary punish window")
	await frames(35)
	check(evade.IsOnCooldown and not evade.Driver.ExternalDrive, "independent cooldown and rail released")
	player.global_position = boss.global_position + Vector2(210, 180)
	await frames(290)
	check(not evade.IsRunning and shots.size() == 2, "cannot repeat before cooldown")
	await frames(218)
	check(shots.size() == 4 and waves.is_empty(), "second slide without an overload %s" % [shots])
	check(trajectory.size() == 25 and absf(heading(3).angle_to(heading(11))) > .03
		and absf(heading(15).angle_to(heading(24))) < .005 and heading(24).length() > 10,
		"missile turns early then flies straight")
	await teardown()
	await setup("RogueAIEvade", Vector2(-250, 200), true)
	evade = controller.get_node("RogueAIEvade")
	await frames(96)
	check(evade.IsRunning, "second evasion enters telegraph")
	boss.Armor.KillForced()
	await frames(96)
	check(not boss.CanEvade and not evade.IsRunning and shots.is_empty() and not evade.Driver.ExternalDrive,
		"armor break cancels evasion before launch")
	await teardown()
	await setup("RogueAIDownSlamPro", Vector2(250, 200), true)
	await frames(490)
	var spaced := waves.size() == 5
	for i in range(1, waves.size()):
		spaced = spaced and waves[i] - waves[i-1] >= 68 and waves[i] - waves[i-1] <= 76
	check(spaced, "five actual hit events 1.2 seconds apart %s" % [waves])
	await teardown()
	print("[RoguePart2] COMPLETE failures=", failures)
	quit(1 if failures else 0)
