extends SceneTree
## --fixed-fps 60 --script res://scripts/tests/RogueEncounterChecks.gd
## 使用过场中的轨道配置和真实房间尺寸。每次重建世界，检验卸载后不会残留破罐订阅。
var player
var world
var rooms := []
var doors := []
var errors := 0

func check(ok, label):
    print("[FCheck] ", "ok " if ok else "FAILED ", label)
    if not ok: errors += 1

func _initialize():
    run.call_deferred()

func frames(n):
    for i in range(n):
        await physics_frame

func run():
    seed(735)
    await frames(3)
    for scenario in ["chain","door","friendly"]:
        await battle(scenario)
    print("[FCheck] COMPLETE errors=", errors)
    quit(0 if errors==0 else 1)

func check_wing_layout(room, jar, direction, gate, edge_x, gate_x, sweep_x):
    var area = room.get_node("OverloadRoom")
    var edge = area.WorldBounds.position.x if direction > 0 else area.WorldBounds.end.x
    check(is_equal_approx(edge - room.global_position.x, edge_x)
        and is_equal_approx(room.to_local(area.get_node(gate).global_position).x, gate_x),
        "unchanged Core seam and gate " + str(room.name))
    var sweep = area.get_node("SweepLeft" if direction < 0 else "SweepRight")
    check(is_equal_approx(room.to_local(sweep.global_position).x, sweep_x), "outer sweep " + str(room.name))
    # 只测罐外一段，避开罐自身碰撞。实际玩家的身体与导航都应能进入新增空间。
    var start: Transform2D = player.global_transform
    start.origin = jar.global_position + direction * Vector2(600, 0)
    var travel := Vector2(750 * direction, 0)
    var goal := start.origin + travel
    var nearest := NavigationServer2D.map_get_closest_point(world.get_world_2d().navigation_map, goal)
    check(area.ContainsPoint(goal, 0.0) and not player.test_move(start, travel) and nearest.distance_to(goal) < 1,
        "walkable 1350 beyond jar " + str(room.name))

func check_return(guard, room, post_x):
    # 以首次结束回防的物理帧为准。等待期间通过炮位或靠近主罐不算到位。
    for tick in range(180):
        if guard.IsDefendingWing and not guard.IsReturning: break
        await physics_frame
    var local = room.to_local(guard.global_position)
    check(guard.IsDefendingWing and not guard.IsReturning and room.ContainsPoint(guard.global_position, 0.0)
        and absf(local.x - post_x) < 2, "return to outer guard post " + str(local))

func battle(scenario):
    rooms.clear()
    doors.clear()
    world = Node2D.new()
    world.name = "World"
    root.add_child(world)
    var x := 0.0
    for res in ["F_a1","F_boss_core","F_c1"]:
        var source = load("res://scenes/levels/"+res+".tscn").instantiate()
        var shape = source.get_node("AreaSize/CollisionShape2D")
        var w = shape.shape.size.x
        var left = shape.position.x - w/2
        var room = source
        room.name = res
        room.position = Vector2(x-left,0)
        world.add_child(room)
        var s = load("res://scripts/scenes/RoomScope2D.cs").new()
        s.HorizontalOnly = true
        s.Bounds = Rect2(left,-1500,w,3000)
        room.add_child(s)

        rooms.append(room)
        x += w
        doors.append(x)
    player = load("res://scenes/actors/characters/main_character.tscn").instantiate()
    player.position = rooms[0].global_position + Vector2(2450, 1200)
    world.add_child(player)
    player.get_node("StateMachine").process_mode = Node.PROCESS_MODE_DISABLED

    player.RestoreHealth(5000,5000)
    var entry = load("res://resources/cutscene/F_boss_core_intro.tres").Steps[-1].Effects[0]
    var rail = entry.EffectScene.instantiate()
    for key in entry.PropertyOverrides:
        rail.set(key,entry.PropertyOverrides[key])
    world.add_child(rail)
    rail.global_position = rooms[1].get_node("Animation_rogueAI").global_position
    var boss = rail.get_node("Mount").get_child(0)
    var ctrl = boss.get_node("StateMachine/Attack/AttackController")
    var normal = ctrl.get_node("RogueAIOverload")
    var pro = ctrl.get_node("RogueAIOverloadPro")
    var jars = []
    var guns = []
    for i in range(3):
        var room=rooms[i]
        room.name = "Room%d"%i
        var jar = (load("res://resources/cutscene/F_a1_intro.tres").Steps[0].Effects[1].EffectScene
            if i == 0 else load("res://scenes/environments/jar_mozhua.tscn")).instantiate()
        jar.add_to_group(boss.PartGroup)
        jar.position=room.get_node("JarSpawnPoint").global_position
        world.add_child(jar)
        jars.append(jar)
        if i==1: continue
        var intro=load("res://resources/cutscene/"+("F_a1" if i==0 else "F_c1")+"_intro.tres")
        var cfg=intro.Steps[0].Effects[0]
        var wheel=cfg.EffectScene.instantiate()
        for k in cfg.PropertyOverrides: wheel.set(k,cfg.PropertyOverrides[k])
        wheel.position=room.get_node("SlideRailSpawnPoint").position
        room.add_child(wheel)
        guns.append(wheel.get_node("Mount").get_child(0))
    var left=rooms[0].get_node("OverloadRoom")
    var core=rooms[1].get_node("OverloadRoom")
    var right=rooms[2].get_node("OverloadRoom")
    if scenario == "chain":
        check(rooms[0].to_local(guns[0].global_position).is_equal_approx(Vector2(2780, 100))
            and rooms[2].to_local(guns[1].global_position).is_equal_approx(Vector2(-2920, 100)),
            "original guard spawn positions before rail movement")
    await frames(4)
    check(not boss.IsPlayerWithinDetectionRange() and not guns[1].IsPlayerWithinDetectionRange(),"no cross-room detection")
    if scenario == "chain":
        check_wing_layout(rooms[0], jars[0], -1, "RightGate", 3310, 3262, -4200)
        check_wing_layout(rooms[2], jars[2], 1, "LeftGate", -3465, -3413, 4100)
        for area in [left, core, right]:
            var start = area.get_node("SweepLeft").global_position.x
            var end = area.get_node("SweepRight").global_position.x
            check(rail.CarriageLo <= start and start < end and end <= rail.CarriageHi,
                "Part2 rail covers both sweep ends " + str(area.get_parent().name))
    await check_return(guns[0], left, -4550)
    check(core.ContainsPoint(boss.global_position,0.0),"intact wing excludes boss")
    check(not guns[0].IsAIShutdown and not guns[1].IsAIShutdown and boss.CurrentHealth==40, "start intact")
    if scenario != "chain":
        if scenario == "door":
            await edge_checks(boss, ctrl, guns, jars, left, core)
        else:
            await friendly_check(boss, guns, jars, right, normal)
        world.queue_free()
        await frames(4)
        return
    jars[0].KillForced()
    check(guns[0].IsAIShutdown and not guns[1].IsAIShutdown and boss.CurrentHealth==30,"break shuts down only left immediately")
    jars[2].KillForced()
    jars[1].KillForced()
    check(guns[1].IsAIShutdown and boss.CurrentHealth==10,"both guards off, 3 breaks")
    var order=[]
    var old=""
    var camera=Camera2D.new()
    camera.zoom=Vector2.ONE*rooms[0].get_node("CameraZone").ZoomLevel
    world.add_child(camera)
    camera.global_position=player.global_position
    camera.make_current()
    var warned=false
    var entered=-1
    for f in range(2400):
        await physics_frame
        var label = "Pro" if pro.IsRunning else ("Normal" if normal.IsRunning else "")
        if order.size()==1 and normal.IsRunning:
            if entered == -1 and left.ContainsPoint(boss.global_position,0.0): entered=f
            if not warned and entered >= 0 and not root.get_visible_rect().has_point(boss.get_global_transform_with_canvas().origin):
                for layer in normal.get_children():
                    if layer is CanvasLayer and layer.get_child_count()>0:
                        var icon=layer.get_child(0)
                        if icon.visible and root.get_visible_rect().has_point(icon.position):
                            warned=true
                            if "--capture" in OS.get_cmdline_user_args() and DisplayServer.get_name()!="headless":
                                capture_charge()
            if normal.Phase==2 and entered>=0:
                check(f-entered>=175,"full warning after room entry")
                entered=-2
        if label!=old:
            print("[FCheck] f=",f," start=",label," x=",boss.global_position.x," hp=",boss.CurrentHealth)
            if label!="":
                if order.is_empty():
                    check(f>=46 and f<80 and not left.ContainsPoint(boss.global_position,0.0),"down transition and lock before entry")
                order.append(label)
                check(left.IsLockedBy(normal) or left.IsLockedBy(pro),"lock player room")
            else:
                check(not left.IsLockedBy(normal) and not left.IsLockedBy(pro),"unlock on recovery")
                if order.size()>=3: break
            old=label
    check(warned,"charge outside camera has visible warning")
    check(entered==-2,"first sweep charged inside wing")
    check(order==["Normal","Normal","Pro"],"ordered overloads %s"%str(order))
    # Leave an open wing after the last sweep. No fresh damage trigger to help the boss move.
    player.global_position = right.global_position+Vector2(2150,1150)
    await frames(800)
    check(right.ContainsPoint(boss.global_position,0.0),"down follows player to opposite wing")
    world.queue_free()
    await frames(4)

func edge_checks(boss,ctrl,guns,jars,left,core):
    var normal=ctrl.get_node("RogueAIOverload")
    var pro=ctrl.get_node("RogueAIOverloadPro")
    var grenade=load("res://scenes/environments/jar_mozhua.tscn").instantiate()
    grenade.position=player.global_position+Vector2(-450,0)
    world.add_child(grenade)
    grenade.KillForced()
    check(boss.CurrentHealth==40 and not guns[0].IsAIShutdown,"unlinked jar ignored")
    player.global_position=Vector2(doors[0]-90,1300)
    jars[0].KillForced()
    await frames(34)
    check(not normal.IsRunning and not left.IsLockedBy(normal),"no lock on doorway")
    player.global_position=left.global_position+Vector2(2320,1100)
    await frames(4)
    check(normal.IsRunning and left.IsLockedBy(normal) and not left.ContainsPoint(boss.global_position,0.0),"lock immediately once clear")
    jars[2].KillForced()
    jars[1].KillForced()
    await frames(90)
    check(normal.IsRunning and left.IsLockedBy(normal) and ctrl.ConsumedUltimates==1,"extra breaks preserve active sweep")
    for f in range(650):
        await physics_frame
        if not normal.IsRunning: break
    check(not left.IsLockedBy(normal) and boss.CurrentHealth==10,"recovery reopens wing")
    player.global_position=core.global_position+Vector2(0,900)
    await frames(80)
    check(normal.IsRunning and core.IsLockedBy(normal) and not left.IsLockedBy(normal),"second sweep reselects player room")
    boss.Armor.KillForced()
    await frames(65)
    var blast=load("res://resources/effects/BoomDmgEffect.tscn").instantiate()
    blast.Attacker=player
    blast.position=boss.get_node("Sprite2D/HitArea/CollisionShape2D").global_position
    blast.Radius=500
    blast.TargetableFactions=2
    world.add_child(blast)
    await frames(8)
    check(not is_instance_valid(boss) or boss.CurrentHealth<=0,"lethal hit before final sweep")
    check(core.get_node("RightGate").collision_layer == 0 and core.get_node("LeftGate").collision_layer == 0,"early kill releases doors")
    await frames(150)
    check(not is_instance_valid(pro) or not pro.IsRunning,"no pro after death")

func friendly_check(boss, guns, jars, right, normal):
    # 真实机枪击碎最后 6 HP。玩家与机枪分别在罐体两侧。
    var gun=guns[1]
    var jar=jars[2]
    var fired=[]
    var count_shots=func(n):
        if n.scene_file_path.ends_with("EnergyBullet.tscn") and n.get_meta("enemy_attack_owner_id",0)==gun.get_instance_id():
            fired.append(n.get_instance_id())
    node_added.connect(count_shots)
    for i in [100,100,4]:
        jar.TakeDamage(float(i))
        await frames(90)
    check(jar.CurrentHealth==6 and boss.CurrentHealth==40,"damaging shell does not arm overload")
    player.global_position=jar.global_position-Vector2(365,0)
    await check_return(gun, right, 4410)
    check(gun.global_position.x > jar.global_position.x and player.global_position.x < jar.global_position.x
        and fired.is_empty(), "jar between player and gun before first shot")
    for f in range(800):
        await physics_frame
        if gun.IsAIShutdown: break
    check(fired.size()>0 and gun.IsAIShutdown and boss.CurrentHealth==30 and not guns[0].IsAIShutdown,"friendly fire shutdown")
    var before=fired.size()
    await frames(16)
    check(right.IsLockedBy(normal),"friendly fire immediate lock")
    await frames(100)
    check(fired.size()==before,"no more fire after shutdown")
    node_added.disconnect(count_shots)

func capture_charge():
    await RenderingServer.frame_post_draw
    check(root.get_texture().get_image().save_png("user://sweep.png")==OK,"saved sweep")
