extends SceneTree
## --fixed-fps 60 --script res://scripts/tests/RogueTurretChecks.gd
## 不手动推进招式。让两翼的过场滑轨、正式玩家、选招、动画事件和地面承载实际运行。
const PLAYER_SCENE = preload("res://scenes/actors/characters/main_character.tscn")
var room_scenes := {}
var failures := 0
var world: Node2D
var player
var cannon_shots := []
var indicators := []
var impacts := []
var bullets := []
var explosions := 0
var captures := ""

func camera_for(room):
    if captures.is_empty(): return
    var camera = Camera2D.new()
    camera.zoom = Vector2.ONE * room.get_node("CameraZone").ZoomLevel
    world.add_child(camera)
    camera.global_position = room.to_global(Vector2(0, 800))
    camera.make_current()

func capture(label):
    if captures.is_empty(): return
    await RenderingServer.frame_post_draw
    root.get_texture().get_image().save_png(captures.path_join(label + ".png"))

func _initialize():
    run.call_deferred()

func check(ok, description):
    print("[Turret] ", "ok " if ok else "FAIL ", description)
    if not ok: failures += 1

func observe(node):
    if not node.has_meta("enemy_attack_owner_id"): return
    match node.scene_file_path.get_file().get_basename():
        "EnergyOrbShot": cannon_shots.append(node)
        "LandingIndicatorA": indicators.append(node)
        "EnergyOrbImpact": impacts.append(node)
        "BoomDmgEffect": explosions += 1
        "EnergyBullet": bullets.append(node)

func add_room(id, left):
    # 与正式关卡目录一样保留 PackedScene，每个用例仍创建并卸载独立的房间实例。
    if not room_scenes.has(id):
        room_scenes[id] = load("res://scenes/levels/" + id + ".tscn")
    var room = room_scenes[id].instantiate()
    var size = room.get_node("AreaSize/CollisionShape2D")
    var bounds = size.transform * size.shape.get_rect()
    room.position.x = left - bounds.position.x
    room.name = "Renamed" + str(world.get_child_count())
    world.add_child(room)
    var scope = load("res://scripts/scenes/RoomScope2D.cs").new()
    scope.Bounds = bounds
    scope.HorizontalOnly = true
    room.add_child(scope)
    return room

func add_guard(room, id):
    var entry = load("res://resources/cutscene/" + id + "_intro.tres").Steps[0].Effects[0]
    var rail = entry.EffectScene.instantiate()
    for key in entry.PropertyOverrides:
        rail.set(key, entry.PropertyOverrides[key])
    rail.position = room.get_node("SlideRailSpawnPoint").position
    room.add_child(rail)
    return rail.get_node("Mount").get_child(0)

func new_world():
    world = Node2D.new()
    world.position = Vector2(360, 230)
    root.add_child(world)
    player = PLAYER_SCENE.instantiate()
    world.add_child(player)
    player.get_node("StateMachine").process_mode = Node.PROCESS_MODE_DISABLED
    player.RestoreHealth(5000, 5000)
    cannon_shots.clear()
    indicators.clear()
    impacts.clear()
    bullets.clear()
    explosions = 0

func check_cannon(interrupt):
    new_world()
    var room = add_room("F_a1", 0)
    camera_for(room)
    var salvo = room.get_node("CannonSalvoTargets")
    var points = salvo.get_children()
    var near = points.front().global_position.lerp(points.back().global_position, .2)
    var far = points.back().global_position + Vector2(500, 800)
    var forward = salvo.Snapshot(near)
    check(forward.size() == 6 and forward.front() == points.front() and forward.back() == points.back(), "near starts beside jar")
    check(salvo.Snapshot(room.get_node("JarSpawnPoint").global_position).is_empty(), "inside the last marker uses direct fire")
    var close = points.front().global_position.lerp(points.back().global_position, .38) + Vector2(0,800)
    player.global_position = close if interrupt else far
    var guard = add_guard(room, "F_a1")
    var warnings := []
    var landings := []
    var moved := false
    var stopped := -1
    for frame in range(520):
        await physics_frame
        # 近侧玩家持续逆传送带移动，保持在守卫房间内直到停机。
        if interrupt and stopped < 0: player.global_position = close
        if indicators.size() > warnings.size():
            warnings.append(indicators.back().global_position)
            if not interrupt: player.global_position = near
            if interrupt and warnings.size() == 2:
                guard.ShutdownAI()
                stopped = frame
        if impacts.size() > landings.size():
            landings.append(impacts.back().global_position)
            check(warnings.size() >= landings.size(), "warning precedes landing")
            if not interrupt and landings.size() == 2: capture("salvo")
        if not landings.is_empty() and is_instance_valid(impacts[0]):
            moved = moved or impacts[0].global_position.y > landings[0].y + 40
        if landings.size() >= 6 or (stopped >= 0 and frame - stopped >= 130): break
    if interrupt:
        check(guard.IsAIShutdown and cannon_shots.size() == 2 and warnings.size() == 2 and landings.size() == 2,
            "shutdown stops further shots and keeps both airborne shots " + str([cannon_shots.size(), warnings.size(), landings.size()]))
    else:
        check(guard.IsDefendingWing and cannon_shots.size() == 6 and warnings.size() == 6 and landings.size() == 6,
            "six shots, warnings and pools, actual counts " + str([cannon_shots.size(), warnings.size(), landings.size()]))
        points.reverse()
    for i in range(mini(warnings.size(), landings.size())):
        check(warnings[i].distance_to(points[i].global_position) < 1 and landings[i].distance_to(warnings[i]) < 1,
            ("near begins at jar " if interrupt else "entry to jar order survives player movement ") + str(i))
    check(moved and explosions == 0, "liquid travels on the floor without a blast")
    world.queue_free()
    await process_frame
    await physics_frame

func check_gun_registration():
    new_world()
    var room = add_room("F_c1", 0)
    # 普通机枪先入树也不能占用过场守卫的名额。
    var rail = load("res://scenes/actors/etc/SlideRail_wheel.tscn").instantiate()
    rail.CarriagePrefab = load("res://scenes/actors/characters/Enemy_F1_rogueAI_MachineGun.tscn")
    room.add_child(rail)
    var base = rail.get_node("Mount").get_child(0)
    var guard = add_guard(room, "F_c1")
    check(base.HomeRoom == null and guard.HomeRoom == room.get_node("OverloadRoom"),
        "only the wing guard registers, even when the base gun spawned first")
    world.queue_free()
    await process_frame
    await physics_frame

func check_gun(pro, wing):
    new_world()
    var room = add_room("F_c1" if wing else "F_boss_core", 0)
    camera_for(room)
    var guard
    if wing:
        player.global_position = room.to_global(Vector2(-2550, 1100))
        guard = add_guard(room, "F_c1")
        var jar = load("res://resources/cutscene/F_c1_intro.tres").Steps[0].Effects[1].EffectScene.instantiate()
        jar.position = room.get_node("JarSpawnPoint").position
        room.add_child(jar)
        if not captures.is_empty():
            var camera = root.get_camera_2d()
            camera.zoom = Vector2.ONE * .237
            camera.global_position = room.to_global(Vector2(570, 580))
    else:
        player.global_position = room.to_global(Vector2(0, 1000))
        var rail = load("res://scenes/actors/etc/SlideRail_wheel.tscn").instantiate()
        rail.CarriagePrefab = load("res://scenes/actors/characters/Enemy_F1_rogueAI_MachineGun.tscn")
        rail.position = room.to_local(player.global_position) - Vector2(1800 + rail.CarriageFarOffset, 0)
        room.add_child(rail)
        guard = rail.get_node("Mount").get_child(0)
    if pro: guard.get_node("EmpowerController").Activate()
    var label = ("wing" if wing else "base") + (" pro" if pro else " normal")
    var controller = guard.get_node("StateMachine/Attack/AttackController")
    var attack = controller.get_node("SimpleMeleeAttackPro" if pro else "SimpleMeleeAttack")
    var weak = guard.get_node("WeakpointWindow")
    check(guard.ReturnToFarEnd == wing and controller.WingDetectionShapes.size() == (3 if wing else 0)
        and (guard.HomeRoom != null) == wing, label + " guard configuration")
    var start := -1
    var end := -1
    var opened := -1
    var closed := -1
    var shots := []
    var line := false
    var ballistics := true
    var initial_health = player.CurrentHealth
    for frame in range(1000):
        await physics_frame
        line = line or not controller.find_children("*", "Line2D", true, false).is_empty()
        if not attack.IsRunning:
            if start < 0: continue
            end = frame - start
            break
        if start < 0:
            start = frame
            check(guard.IsDefendingWing == wing and not guard.IsReturning, label + " in position before firing")
            for shape in controller.WingDetectionShapes:
                check(not shape.disabled, label + " extended detection enabled")
        var elapsed = frame - start
        if opened < 0 and weak.IsOpen: opened = elapsed
        if opened >= 0 and not weak.IsOpen and closed < 0: closed = elapsed
        if wing and not pro and elapsed in [60, 165, 265]: capture("gun" + str(elapsed))
        if bullets.size() > shots.size():
            var shot = bullets.back()
            ballistics = ballistics and shot.Speed == (2400 if wing else 1200) and is_zero_approx(shot.LaunchAngleDegrees) \
                and is_equal_approx(shot.DragFactor, .002) and shot.AimJitterPixels == 400
            shots.append(elapsed)
    check(not line, label + " no aiming line throughout attack")
    check(not shots.is_empty() and ballistics, label + " forward weak tracking and speed")
    if wing: check(player.CurrentHealth < initial_health, label + " hits an exposed player at the entrance")
    check(abs(opened-18)<=2 and abs(closed-(726 if pro else 306))<=2 and not weak.IsOpen,
        label + " timed weak point " + str([opened,closed]))
    check(shots.size() == (30 if pro else 9) and bullets.size() == shots.size()
        and abs(shots.front()-126)<=2 and abs(shots.back()-(714 if pro else 294))<=2
        and abs(end-(752 if pro else 332))<=4, label + " shot frames and recovery " + str([shots,end]))
    world.queue_free()
    await process_frame
    await physics_frame

func check_gun_exit():
    new_world()
    var core = add_room("F_boss_core", 0)
    var right = add_room("F_c1", core.get_node("OverloadRoom").WorldBounds.end.x - world.global_position.x)
    player.global_position = right.to_global(Vector2(-2550, 1100))
    var gun = add_guard(right, "F_c1")
    gun.get_node("EmpowerController").Activate()
    var ctrl = gun.get_node("StateMachine/Attack/AttackController")
    var sweep = ctrl.get_node("SimpleMeleeAttackPro")
    for tick in range(450):
        await physics_frame
        if bullets.size() == 3: break
    check(sweep.IsRunning and bullets.size() == 3, "leave during an active long burst")
    if bullets.size() == 3:
        var shot = bullets.back()
        var launch_x = shot.global_position.x
        player.global_position = core.get_node("OverloadRoom").WorldBounds.get_center()
        # 下一发原应在 12 帧后出膛。切房后仅已离膛的弹继续飞行。
        for tick in range(30): await physics_frame
        check(not sweep.IsRunning and not gun.IsDefendingWing and not gun.get_node("WeakpointWindow").IsOpen
            and bullets.size() == 3 and is_instance_valid(shot) and shot.global_position.x < launch_x,
            "room exit stops firing and closes the weak point while airborne rounds continue")
        check(ctrl.WingDetectionShapes.all(func(shape): return shape.disabled), "wing range disabled in Core")
    world.queue_free()
    await process_frame
    await physics_frame

func check_core():
    new_world()
    var left = add_room("F_a1", 0)
    var center = add_room("F_boss_core", left.get_node("OverloadRoom").WorldBounds.end.x - world.global_position.x)
    var right = add_room("F_c1", center.get_node("OverloadRoom").WorldBounds.end.x - world.global_position.x)
    var target = center.get_node("OverloadRoom").WorldBounds.get_center() + Vector2(0, 900)
    player.global_position = target
    var cannon = add_guard(left, "F_a1")
    var gun = add_guard(right, "F_c1")
    # 本例专测直射重炮和长扫。1600 也在近战前压范围内，近战另由 CannonMeleeChecks 验证。
    var controller = cannon.get_node("StateMachine/Attack/AttackController")
    var excludes = controller.EmpoweredOnlyAttackNames
    excludes.append("CannonFan")
    excludes.append("MeleeAttack")
    controller.EmpoweredOnlyAttackNames = excludes
    gun.get_node("EmpowerController").Activate()
    # 只移动挂件的横轴，纵轴仍由各自的龙门滑槽校准。
    cannon.global_position.x = target.x - 1600
    gun.global_position.x = target.x + 1600
    var heavy = cannon.find_child("SimpleMeleeAttack", true, false)
    var long_burst = gun.find_child("SimpleMeleeAttackPro", true, false)
    var weak = cannon.get_node("WeakpointWindow")
    var guarded_start := false
    var vulnerable := false
    # 验证核心里两台已同时满足起手条件时，切房能中止预热及解除互斥，返回后能重新排队。
    for frame in range(150):
        await physics_frame
        if heavy.IsRunning:
            guarded_start = not weak.IsOpen
            for tick in range(32): await physics_frame
            vulnerable = weak.IsOpen
            break
    check(guarded_start and vulnerable, "cannon weak point opens during preheat")
    player.global_position = right.get_node("JarSpawnPoint").global_position
    for frame in range(3): await physics_frame
    check(not heavy.IsRunning and not weak.IsOpen and cannon_shots.is_empty() and bullets.is_empty(),
        "exit during warmup cancels unlaunched fire")
    player.global_position = target
    var fired_cannon := false
    var fired_gun := false
    var overlap := false
    var completed_burst := false
    var gun_line := false
    var wing_speed := true
    # 完整长扫占用 2 + 10 + 0.53 秒，再留出主炮起手、命中和收招的时间。
    for frame in range(1100):
        await physics_frame
        if frame % 90 == 0:
            print("[Turret] core ", frame, " offsets=", [cannon.global_position - player.global_position, gun.global_position - player.global_position], " active=", [heavy.IsRunning, long_burst.IsRunning], " artifacts=", [cannon_shots.size(), bullets.size(), explosions])
        fired_cannon = fired_cannon or heavy.IsRunning
        fired_gun = fired_gun or long_burst.IsRunning
        if not bullets.is_empty() and is_instance_valid(bullets.back()):
            wing_speed = wing_speed and bullets.back().Speed == 2400
        if not completed_burst and fired_gun and not long_burst.IsRunning:
            completed_burst = true
            check(bullets.size() == 30, "Core completes 30 shots before releasing heavy fire")
        gun_line = gun_line or not long_burst.find_children("*", "Line2D", true, false).is_empty()
        overlap = overlap or (heavy.IsRunning and long_burst.IsRunning)
        if fired_cannon and fired_gun and not heavy.IsRunning and not long_burst.IsRunning: break
    check(fired_cannon and completed_burst and not overlap and not gun_line and wing_speed,
        "Core heavy attacks alternate, wing gun retains speed without a line")
    check(not cannon_shots.is_empty() and not bullets.is_empty() and explosions > 0, "core retains direct cannon and shots")
    world.queue_free()
    await process_frame
    await physics_frame

func run():
    seed(735)
    for option in OS.get_cmdline_user_args():
        if option.begins_with("--capture="): captures = option.trim_prefix("--capture=")
    node_added.connect(observe)
    await physics_frame
    await check_cannon(false)
    await check_cannon(true)
    await check_gun_registration()
    for wing in [false, true]:
        await check_gun(false, wing)
        await check_gun(true, wing)
    await check_core()
    await check_gun_exit()
    print("[Turret] COMPLETE failures=", failures)
    quit(int(failures > 0))
