extends SceneTree
## 构建 Debug 程序集后，用项目的 Spine Godot 运行 --fixed-fps 60 --script res://scripts/tests/SpineVisualGroupProbe.gd。
## 加 --headless 只检查基础逻辑。图形模式还会读取实际轮廓并加载无人机、打印机与艺伎的特效资源。
const GUARD = "res://scenes/actors/characters/Enemy_Normal_guard1.tscn"
const PLAYER = "res://scenes/actors/characters/main_character.tscn"
var failures := 0
var hits := 0

func _initialize() -> void:
	_run.call_deferred()

func _check(ok: bool, label: String) -> void:
	if not ok:
		failures += 1
		push_error("[SpineProbe] FAIL " + label)
	else:
		print("[SpineProbe] PASS ", label)

func _frames(count: int) -> void:
	for i in count:
		await process_frame

func _animation(spine: SpineSprite) -> String:
	var track = spine.get_animation_state().get_current(0)
	return track.get_animation().get_name() if track else ""

func _run() -> void:
	var view := SubViewport.new()
	view.size = Vector2i(768, 768)
	view.world_2d = World2D.new()
	view.transparent_bg = true
	view.render_target_update_mode = SubViewport.UPDATE_ALWAYS
	root.add_child(view)
	var scene: PackedScene = load(GUARD)
	var guard = scene.instantiate()
	view.add_child(guard)
	await _frames(3)
	var group = guard.VisualGroup
	var spine = guard.ResolveSpineSprite()
	_check(guard.find_children("*", "SpineSprite").size() == 1 and spine == group.SpineSprite,
		"one configured skeleton")
	var shadow = guard.get_node("Shadow")
	var effect = guard.get_node("VisualEffectPosition")
	_check(shadow.get_node(shadow.TargetBone) == spine.get_node("SpineBoneNode")
		and effect.get_node(effect.TargetBone) == spine.get_node("SpineBoneNode2"),
		"shadow and effect bones")
	_check(spine.hit_received.get_connections().size() == 1, "single hit subscription")
	guard.FlipFacing(false)
	_check(spine.transform.x.x < 0, "facing left")
	guard.FlipFacing(true)
	_check(spine.transform.x.x > 0, "facing right")
	guard.StateMachine.ChangeState("Frozen")
	await _frames(2)
	_check(_animation(spine) == "stun", "stun")
	await _frames(10)
	if DisplayServer.get_name() != "headless":
		await _check_pixels(view, guard, group)
	# guard1 坠落替身仍采用旧描边，确认桥接脚本能驱动旧场景的全部骨架。
	var fall = guard.get_node("FallController")
	var visual = fall.FallEffectScene.instantiate()
	visual.ConfigureForKey(fall.FallAnimationName, null)
	guard.queue_free()
	view.add_child(visual)
	await _frames(3)
	var layers = visual.find_children("*", "SpineSprite")
	_check(layers.size() == 5 and layers.all(func(layer): return _animation(layer) == "stun"),
		"legacy fall animation")
	visual.queue_free()
	await _frames(2)
	await _check_instances(view, scene)
	await _check_regular_enemies(view)
	# 这批场景依赖的特效采样器需要实际的渲染后端。
	if DisplayServer.get_name() != "headless":
		await _check_machines_and_geishas(view)
	await _check_combat(view, scene)
	view.queue_free()
	await _frames(3)
	print("[SpineProbe] COMPLETE failures=", failures)
	quit(int(failures > 0))

func _visible_bounds(img: Image) -> Rect2i:
	# 忽略纹理最外沿几乎全透明的像素，避免双线性插值后低于 8 位 alpha 的量化精度。
	var mask := BitMap.new()
	mask.create_from_image_alpha(img, 0.15)
	var bounds := Rect2i()
	for polygon in mask.opaque_to_polygons(Rect2i(Vector2i.ZERO, img.get_size()), 0.0):
		if not bounds.has_area():
			bounds.position = Vector2i(polygon[0])
		for point in polygon:
			bounds = bounds.expand(Vector2i(point))
	return bounds

func _check_pixels(view: SubViewport, guard, group) -> void:
	# 暂停当前动作并隐藏阴影，测量开关描边前后轮廓向外扩展的实际像素。
	guard.get_node("Shadow").hide()
	group.SpineSprite.get_animation_state().get_current(0).set_time_scale(0.0)
	for follow in [true, false]:
		group.ScaleWithZoom = follow
		group.OutlineWidth = 20.0 if follow else 4.0
		for zoom in [0.65, 1.0]:
			await _check_rim_size(view, guard, zoom)

func _check_rim_size(view: SubViewport, actor, zoom: float) -> void:
	var group = actor.VisualGroup
	var origin: Vector2 = Vector2(384, 630) - actor.global_position * zoom
	view.canvas_transform = Transform2D(0, Vector2.ONE * zoom, 0, origin)
	group.OutlineEnabled = false
	await _frames(2)
	await RenderingServer.frame_post_draw
	var plain := _visible_bounds(view.get_texture().get_image())
	group.OutlineEnabled = true
	await _frames(2)
	await RenderingServer.frame_post_draw
	var rim := _visible_bounds(view.get_texture().get_image())
	var expected: float = group.OutlineWidth * (actor.scale.x * zoom if group.ScaleWithZoom else 1.0)
	var growth := [plain.position.x - rim.position.x, plain.position.y - rim.position.y,
		rim.end.x - plain.end.x, rim.end.y - plain.end.y]
	_check(plain.has_area() and growth.max() > 0 and growth.all(func(d): return absf(d - expected) <= 1.1),
		"%s follow=%s zoom=%s expected=%s px measured=%s" % [actor.name, group.ScaleWithZoom, zoom, expected, growth])
	view.canvas_transform = Transform2D.IDENTITY

func _check_instances(view: SubViewport, scene: PackedScene) -> void:
	var branch := Node2D.new()
	branch.transform = Transform2D(0.45, Vector2(1.2, 0.7), 0, Vector2(25, 37))
	view.add_child(branch)
	var first = scene.instantiate()
	var second = scene.instantiate()
	first.name = "OtherName"
	branch.add_child(first)
	view.add_child(second)
	var group = first.VisualGroup
	var spine = group.SpineSprite
	group.name = "Body"
	spine.name = "Rig"
	group.OutlineColor = Color.RED
	group.OutlineOpacity = 0.3
	group.OutlineQuality = 4
	second.VisualGroup.OutlineEnabled = false
	await _frames(2)
	var m: ShaderMaterial = group.material
	var t: Transform2D = branch.transform * first.transform
	_check(m != second.VisualGroup.material and m.get_shader_parameter("outline_color").is_equal_approx(Color(1, 0, 0, 0.3))
		and m.get_shader_parameter("outline_samples") == 4 and second.VisualGroup.material.get_shader_parameter("outline_size") == 0.0,
		"independent materials, opacity, quality and enable switch")
	_check(m.get_shader_parameter("outline_basis").is_equal_approx(Vector4(t.x.x, t.x.y, t.y.x, t.y.y)),
		"rotated nonuniform parent")
	first.FlipFacing(false)
	_check(first.ResolveSpineSprite() == spine and spine.transform.x.x < 0 and second.ResolveSpineSprite().transform.x.x > 0,
		"renamed nodes and independent facing")
	var other = second.ResolveSpineSprite()
	group.SpineSprite = other
	_check(first.ResolveSpineSprite() == null, "reject another actor's skeleton")
	group.SpineSprite = spine
	first.FlashDamageEffect()
	_check(spine.modulate == first.DamageFlashColor and other.modulate == Color.WHITE, "isolated damage flash")
	branch.queue_free()
	await _frames(10)
	_check(not is_instance_valid(first) and other.modulate == Color.WHITE, "unload during flash")
	second.queue_free()
	await _frames(2)

func _check_combat(view: SubViewport, scene: PackedScene) -> void:
	var hero = load(PLAYER).instantiate()
	var guard = scene.instantiate()
	# 只在测试实例排除随机蓄力拳，使近战必须等待 Spine hit 事件。
	guard.get_node("StateMachine/Attack/AttackController/OnePunchAttack").free()
	guard.position = Vector2(300, 550)
	view.add_child(guard)
	var contact = guard.AttackArea.get_node("CollisionShape2D")
	hero.position = contact.global_position + Vector2.RIGHT * 400
	view.add_child(hero)
	var origin = guard.position
	await _frames(8)
	_check(guard.position.x > origin.x and _animation(guard.ResolveSpineSprite()) == "walk",
		"chase and walk animation")
	var hp = hero.CurrentHealth
	var spine = guard.ResolveSpineSprite()
	spine.hit_received.connect(func(_step, anim):
		if anim == "attack":
			hits += 1)
	for i in 180:
		await process_frame
		if hero.CurrentHealth < hp:
			break
	_check(hero.CurrentHealth == hp - guard.AttackDamage and hits == 1,
		"one melee hit, HP %s -> %s" % [hp, hero.CurrentHealth])
	_check(hero.ResolveSpineSprite() == hero.get_node("SpineSprite") and hero.find_children("*", "SpineSprite").size() == 5,
		"legacy player skeleton and four outlines")
	# 近战生效帧有霸体，等它自然结束后再检查致死 Hit → Dying。
	for i in 60:
		if not guard.IgnoreHitStateOnDamage:
			break
		await process_frame
	guard.LootTable = null
	guard.KillForced()
	await _frames(3)
	_check(_animation(spine) == "hit", "lethal hit")
	await _frames(30)
	_check(_animation(spine) == "death" and spine.modulate == Color.WHITE,
		"flash recovery and death")
	await _frames(125)
	_check(not is_instance_valid(guard), "death finishes and actor unloads")
	hero.queue_free()

# 同一视口中加载整批正式场景，检查配置、命中订阅和实际受击。大盾警卫另放一个背对玩家的实例。
func _check_regular_enemies(view: SubViewport) -> void:
	var names := [
		"Normal_guard2", "Normal_guard3", "Normal_guard4", "Normal_guard5",
		"B1_fat", "B2_fat02", "C1_waiterA", "C2_waiterA02", "D1_corpDoneA", "D1_corpDoneB"
	]
	var world := Node2D.new()
	view.add_child(world)
	var hero = load(PLAYER).instantiate()
	# 保持玩家在右侧且位于所有敌人的索敌范围外，避免 B2 随机发动带霸体的冲刺。
	hero.position = Vector2(30000, 300)
	world.add_child(hero)
	var actors := []
	var markers := 0
	for id in names + ["Normal_guard5"]:
		var enemy = load("res://scenes/actors/characters/Enemy_%s.tscn" % id).instantiate()
		var rear := actors.size() == names.size()
		if rear:
			enemy.name = "Guard5Rear"
		enemy.position = Vector2(200, 300 + actors.size() * 450)
		enemy.InitialFacingRight = not rear
		world.add_child(enemy)
		actors.append(enemy)
		_check_enemy_rig(enemy, 20.0, true)
		if not rear:
			markers += _check_effect_markers(enemy)
	_check(markers == 21, "all 21 attack and assist marker references")
	# 等所有实例的初始动画就绪，再在同一帧通过 Debug 版正式入口施加伤害。
	await _frames(2)
	for enemy in actors:
		_check(enemy.TestQuarterHit(hero), "%s accepted damage" % enemy.name)
	await _frames(3)
	for enemy in actors:
		var spine = enemy.ResolveSpineSprite()
		var anim = enemy.get_node("AnimationController")
		var expected = anim.get("HitAnimation")
		if anim.get("Hit1Animation") != null:
			expected = anim.Hit1Animation if enemy.InitialFacingRight else anim.Hit2Animation
		_check(_animation(spine) == expected, "%s expected %s, played %s" % [enemy.name, expected, _animation(spine)])
		_check(spine.modulate == enemy.DamageFlashColor, "%s damage flash" % enemy.name)
	await _frames(10)
	for enemy in actors:
		_check(enemy.ResolveSpineSprite().modulate == Color.WHITE, "%s flash recovery" % enemy.name)
	world.queue_free()
	await _frames(2)

func _check_enemy_rig(enemy, width: float, follows_bones: bool) -> void:
	var spine = enemy.ResolveSpineSprite()
	var anim = enemy.get_node("AnimationController")
	_check(enemy.VisualGroup is CanvasGroup and enemy.VisualGroup.OutlineWidth == width
		and enemy.VisualGroup.OutlineEnabled and enemy.VisualGroup.ScaleWithZoom
		and spine != null and enemy.find_children("*", "SpineSprite").size() == 1
		and anim.get_node_or_null(anim.SpineSpritePath) == spine and spine.hit_received.get_connections().size() == 1,
		"%s outline width, skeleton and hit source" % enemy.name)
	if follows_bones:
		for follower in [enemy.get_node("Shadow"), enemy.get_node("VisualEffectPosition")]:
			var bone = follower.get_node_or_null(follower.TargetBone)
			_check(bone is SpineBoneNode and spine.is_ancestor_of(bone), "%s %s bone" % [enemy.name, follower.name])

func _check_machines_and_geishas(view: SubViewport) -> void:
	var world := Node2D.new()
	view.add_child(world)
	var geishas := {}
	var markers := 0
	for id in ["D1_drone", "D1_printerMachine", "E1_geishaA", "E1_geishaB"]:
		var enemy = load("res://scenes/actors/characters/Enemy_%s.tscn" % id).instantiate()
		enemy.position.x = world.get_child_count() * 1600
		world.add_child(enemy)
		var machine: bool = id.begins_with("D1_")
		_check_enemy_rig(enemy, 5.0 if machine else 20.0, machine)
		markers += _check_effect_markers(enemy)
		if not machine:
			geishas[id] = enemy
	_check(markers == 13, "all 13 machine and geisha marker references")
	await _frames(3)
	for enemy in world.get_children():
		var track = enemy.ResolveSpineSprite().get_animation_state().get_current(0)
		track.set_time_scale(0.0)
		enemy.get_node("Shadow").hide()
		await _check_rim_size(view, enemy, 0.65)
		enemy.get_node("Shadow").show()
		track.set_time_scale(1.0)
	for enemy in geishas.values():
		enemy.RequestTransform()
	await _frames(4)
	for enemy in geishas.values():
		_check(_animation(enemy.ResolveSpineSprite()) == enemy.get_node("AnimationController").TransformAnimation,
			"%s transform animation" % enemy.name)
	for i in 120:
		if geishas.values().all(func(enemy): return not enemy.IsTransforming):
			break
		await process_frame
	await _frames(2)
	for enemy in geishas.values():
		_check(enemy.get_node("Shadow").scale == enemy.SpiderShadowScale
			and not enemy.get_node("SpiderBodyShape").disabled and not enemy.get_node("Sprite2D/HitArea/SpiderHitShape").disabled,
			"%s spider shadow and shapes" % enemy.name)

	# 残影挂在敌人的父节点下，卸载敌人时也必须单独清理。
	var blink = geishas["E1_geishaB"]
	var trail = blink.get_node("AfterimageController")
	var source = blink.ResolveSpineSprite()
	blink.FlipFacing(false)
	trail.start()
	await _frames(2)
	_check(trail.get_node_or_null(trail.sprite_path) == source and not trail._ghosts.is_empty(),
		"geisha B afterimage source")
	if not trail._ghosts.is_empty():
		var ghost = trail._ghosts[0]
		_check(_animation(ghost) == _animation(source) and ghost.global_transform.is_equal_approx(source.global_transform),
			"afterimage animation and facing")
		blink.queue_free()
		await _frames(2)
		_check(not is_instance_valid(ghost), "unload during afterimage")
	world.queue_free()
	await _frames(2)

func _check_effect_markers(enemy: Node) -> int:
	var count := 0
	for source in enemy.find_children("*", "", true, false):
		var effects = source.get("Effects")
		if not effects is Array:
			continue
		for effect in effects:
			if effect == null or effect.get("SpawnMarkerPaths") == null:
				continue
			for path in effect.SpawnMarkerPaths:
				var marker = source.get_node_or_null(path)
				if marker == null:
					marker = enemy.get_node_or_null(path)
				_check(marker is Marker2D and enemy.is_ancestor_of(marker), "%s %s" % [enemy.name, path])
				count += 1
	return count
