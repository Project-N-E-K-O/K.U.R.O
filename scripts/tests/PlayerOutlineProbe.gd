extends SceneTree
## 使用项目的 Spine Godot 图形后端运行 --fixed-fps 60 --script res://scripts/tests/PlayerOutlineProbe.gd。
## 武器场景的高亮材质需要实际的渲染后端。
const PLAYER = preload("res://scenes/actors/characters/main_character.tscn")
const BAR = preload("res://scripts/systems/inventory/InventoryContainer.cs")
const BAGUETTE = preload("res://resources/items/Weapon_Slash_Baguette.tres")
const BRIEFCASE = preload("res://resources/items/Weapon_Throw_Briefcase.tres")
var failures := 0
var hits := []
var projectiles := []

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

func _tap_attack() -> void:
	Input.action_press("attack")
	await _frames(3)
	Input.action_release("attack")

func _attached(visual, bone, attachment) -> bool:
	return (is_instance_valid(visual) and visual.is_visible_in_tree() and visual.get_parent() == bone
		and visual.global_position.is_equal_approx(bone.to_global(attachment.BoneIconOffset)))

func _run() -> void:
	var world := Node2D.new()
	world.position = Vector2(50, 23)
	world.scale = Vector2(0.89, 0.89)
	root.add_child(world)
	current_scene = world
	var hero = PLAYER.instantiate()
	hero.name = "EquipmentTest"
	hero.position = Vector2(850, 590)
	world.add_child(hero)
	await _frames(4)
	var rig = hero.ResolveSpineSprite()
	var back = hero.get_node("ItemAttachment")
	var hand = hero.get_node("ItemHoldingAttachment")
	var back_bone = back.get_node_or_null(back.SpineSlotNodePath)
	var hand_bone = hand.get_node_or_null(hand.SpineSlotNodePath)
	_check(hero.VisualGroup is CanvasGroup and hero.VisualGroup.SpineSprite == rig
		and hero.find_children("*", "SpineSprite") == [rig], "single player rig")
	_check(back_bone is SpineBoneNode and hand_bone is SpineBoneNode and back_bone != hand_bone
		and back_bone.get_parent() == rig and hand_bone.get_parent() == rig
		and hero.get_node_or_null(hero.LeftHandAttachmentPath) == back_bone
		and back.get_node_or_null(back.AttachmentParentPath) == rig
		and hand.get_node_or_null(hand.AttachmentParentPath) == rig, "equipment and holding paths")
	if failures == 0:
		var meshes = rig.get_children(true).filter(func(node): return node.is_class("SpineMesh2D"))
		_check(rig.back_attachment == back_bone and not meshes.is_empty()
			and back_bone.z_index == 0 and hand_bone.z_index == 0
			and back_bone.show_behind_parent and hand_bone.show_behind_parent
			and back_bone.get_index(true) < meshes.front().get_index(true)
			and meshes.back().get_index(true) < hand_bone.get_index(true),
			"same Z, back attachment below meshes and hand above")
	if failures == 0:
		var bar = BAR.new()
		bar.SlotCount = 3
		world.add_child(bar)
		hero.InventoryComponent.SetQuickBar(bar)
		hero.ConnectQuickBarSignals()
		# 只隔离落地后触发的独立效果，保留投掷实体、动画帧与冷却。
		var item = BRIEFCASE.duplicate()
		item.EffectEntries.clear()
		_check(bar.TryAddItemToSlot(BAGUETTE, 1, 0) == 1 and bar.TryAddItemToSlot(item, 1, 1) == 1
			and hero.TrySwitchQuickBarSlot(0), "equip from quick bar")
		await _frames(5)
		await _melee(hero, rig, back, back_bone)
		var path = load(item.WorldScenePath).resource_path
		world.child_entered_tree.connect(func(node):
			if node.scene_file_path == path:
				projectiles.append(node))
		await _throw(hero, hand, hand_bone)
		await _furniture(hero, hand, hand_bone)
	world.queue_free()
	await _frames(4)
	_check(not is_instance_valid(hero) and not is_instance_valid(rig), "unload player and attachments")
	print("[SpineProbe] COMPLETE failures=", failures)
	quit(int(failures > 0))

func _melee(hero, rig, back, bone) -> void:
	var icon = bone.get_child(0) if bone.get_child_count() else null
	var shape = hero.AttackArea.get_node("CollisionShape2D")
	for right in [true, false]:
		hero.FlipFacing(right)
		await _frames(4)
		_check(_attached(icon, bone, back) and icon.texture == BAGUETTE.Icon
			and (rig.transform.x.x > 0) == right and (hero.to_local(shape.global_position).x > 0) == right,
			"back attachment and attack shape, facing right=%s" % right)
	rig.hit_received.connect(func(step, clip): hits.append([step, clip]))
	await _tap_attack()
	_check(hero.StateMachine.CurrentState.name == "Attack" and not bone.is_visible_in_tree(),
		"weapon animation hides the back attachment")
	_check(hero.TrySwitchQuickBarSlot(1) and hero.LeftHandSlotIndex == 0, "queue weapon switch during attack")
	await _frames(52)
	_check(hits == [[1, "Weapon_Slash_Baguette"]] and hero.LeftHandSlotIndex == 1
		and is_instance_valid(icon) and not icon.is_visible_in_tree(), "one weapon hit before switching to briefcase")

func _throw(hero, hand, bone) -> void:
	_check(_attached(hand.GetHeldAnimatedSprite(), bone, hand), "animated briefcase on holding bone")
	await _tap_attack()
	_check(hero.StateMachine.ChangeState("Dash"), "cancel throw during warmup")
	await _frames(4)
	_check(hand.GetHeldAnimatedSprite() == null and projectiles.is_empty(), "cancel clears visual without spawning")
	await _frames(54)
	hero.FlipFacing(false)
	await _tap_attack()
	var frame = hero.get_node("ItemInteraction").PendingThrowFrame
	_check(frame >= 0 and _attached(hand.GetHeldAnimatedSprite(), bone, hand), "throw tracks moving hand and captures frame")
	for i in 30:
		if not projectiles.is_empty():
			break
		await process_frame
	_check(projectiles.size() == 1 and hand.GetHeldAnimatedSprite() == null, "release one projectile and hide held item")
	if projectiles.size() != 1:
		return
	var entity = projectiles[0]
	var body = entity.get_node(entity.RigidBodyPath)
	var origin = hero.global_position + BRIEFCASE.ThrowStartOffset
	_check(body.global_position.is_equal_approx(origin) and entity.ThrowHoldFrame == frame,
		"projectile starts at actor offset with held frame")
	await _frames(3)
	_check(body.global_position.x < origin.x and hand.GetHeldAnimatedSprite() == null, "left throw and hidden recovery")
	await _frames(35)
	_check(projectiles.size() == 1 and hero.StateMachine.CurrentState.name == "Idle"
		and hero.LeftHandSlotIndex == 1 and hero.InventoryComponent.GetActiveCombatWeaponDefinition() == null, "throw recovers once and starts cooldown")

func _furniture(hero, hand, bone) -> void:
	var inventory = hero.InventoryComponent
	for path in ["res://resources/items/Furniture_A_ChairOfficeA.tres", "res://resources/items/Furniture_E_ToiletA.tres", "res://resources/items/Furniture_A_CubeA.tres"]:
		var item = load(path).duplicate()
		item.PlayerHoldOffset = Vector2.ZERO
		var icon = item.Icon
		var anchor: Vector2 = hand.BoneIconOffset
		_check(inventory.AddItemSmart(item, 1, hero, false, false) == 1, "hold " + item.ItemId)
		await _frames(5)
		var visuals = bone.get_children().filter(func(n):
			return n is Node2D and n.is_visible_in_tree() and (n is Sprite2D or not n.scene_file_path.is_empty()))
		_check(visuals.size() == 1, "one visible furniture visual")
		if visuals.size() != 1:
			inventory.ClearFurnitureSlot(hero)
			return
		var visual: Node2D = visuals[0]
		# 普通家具使用图标，立方体用手持场景。按根节点局部坐标测量实际绘制中心。
		var sprite: Sprite2D = visual if item.HoldScenePath.is_empty() else visual.find_children("*", "Sprite2D").front()
		var center = func():
			return visual.to_local(sprite.to_global(sprite.get_rect().get_center())) - visual.to_local(bone.to_global(anchor))
		var baseline: Vector2 = center.call()
		var shift := Vector2(73, -125)
		item.PlayerHoldOffset = shift
		for right in [true, false]:
			hero.FlipFacing(right)
			await _frames(5)
			_check(sprite.is_visible_in_tree() and center.call().distance_to(baseline + shift) < 0.01
				and hand.BoneIconOffset == anchor and item.Icon == icon, "local offset follows facing on " + item.ItemId)
		# 在同一帧换到共用贴图或场景的另一份定义，避免复用时继承上一件的调整。
		var other = item.duplicate()
		other.PlayerHoldOffset = Vector2.ZERO
		inventory.ClearFurnitureSlot(hero)
		_check(inventory.AddItemSmart(other, 1, hero, false, false) == 1, "switch furniture")
		await _frames(4)
		_check(sprite.is_visible_in_tree() and center.call().distance_to(baseline) < 0.01, "restore original drawing on reuse")
		inventory.ClearFurnitureSlot(hero)
		await _frames(3)
