extends "res://scripts/tests/RogueTurretChecks.gd"
## 仅使用正式过场中的场景与覆盖参数。玩家越线时保留原有飞行物。
var jars := []
var room
var guard
var jar
var control

func check(ok, description):
    print("[Cannon] ", "ok " if ok else "FAIL ", description)
    if not ok: failures += 1

func observe(node):
    super.observe(node)
    if node.scene_file_path.ends_with("/jar_mozhua_assist.tscn"):
        jars.append(node)

func setup():
    new_world()
    jars.clear()
    room = add_room("F_a1", 500)
    camera_for(room)
    player.global_position = room.to_global(Vector2(-1216,944))
    guard = add_guard(room,"F_a1")
    control = guard.get_node("StateMachine/Attack/AttackController")
    var cfg = load("res://resources/cutscene/F_a1_intro.tres").Steps[0].Effects[1]
    jar = cfg.EffectScene.instantiate()
    jar.add_to_group(cfg.GroupToAdd)
    jar.position = world.to_local(room.get_node("JarSpawnPoint").global_position)
    world.add_child(jar)

func clear_room():
    world.queue_free()
    await process_frame
    await physics_frame

func frames(n):
    for i in range(n): await physics_frame

func check_crossing():
    setup()
    var start = player.global_position
    var end = jar.global_position + Vector2(260,0)
    var t0 := -1
    var shot_x := 0.0
    var passed := -1
    var at_line := 0
    var fan := -1
    var fixed := true
    var post := Vector2.ZERO
    var machine = room.get_node("row6/trans_belt_machine/Sprite2D")
    for tick in range(480):
        await physics_frame
        if t0<0 and control.get_node("SimpleMeleeAttack").IsRunning:
            t0=tick
            post=guard.global_position
        if t0>=0 and passed<0:
            fixed = fixed and post.distance_to(guard.global_position)<2
        # 第一发出现后立即向主罐跑，跨线时已有在途弹。
        if indicators.size()>0 and shot_x == 0:
            var shot = cannon_shots.front()
            shot_x = room.to_local(shot.global_position).x
            check(not shot.z_as_relative and shot.z_index>machine.z_index,"arc flies above machine")
            check(guard.FacingRight and indicators[0].global_position.x>shot.global_position.x,
                "first landing ahead of actual right-facing muzzle " + str(shot_x))
        if shot_x != 0:
            start=start.move_toward(end,1000.0/60)
        player.global_position=start
        if passed<0 and room.to_local(start).x < -2366:
            passed=tick
            at_line=cannon_shots.size()
        if control.IsAttackRunning("CannonFan") and fan<0:
            fan=tick
        if passed>=0 and tick-passed>85: break
    check(t0>=0 and fixed and room.to_local(post).x < -3100, "both axes locked during salvo")
    check(jars.size()==1 and is_instance_valid(jars[0]) and jars[0].MaxHealth==10,"one support jar with first salvo")
    check(passed>=0 and at_line>0 and at_line<6 and indicators.size()==at_line
        and cannon_shots.size()==at_line+1 and impacts.size()==at_line,
        "only the first interception orb follows the last airborne salvo shots " + str([passed,at_line,cannon_shots.size(),impacts.size()]))
    check(fan>=passed and passed>=0 and fan-passed<45,"interception replaces active fire promptly " + str([passed,fan]))
    check(jar.CurrentHealth==610,"left jar starts at 610")
    await clear_room()

func add_core():
    var center = add_room("F_boss_core", room.get_node("OverloadRoom").WorldBounds.end.x - world.global_position.x)
    var cfg = load("res://resources/cutscene/F_boss_core_intro.tres").Steps[-1].Effects[0]
    var rail = cfg.EffectScene.instantiate()
    for key in cfg.PropertyOverrides: rail.set(key,cfg.PropertyOverrides[key])
    rail.position = world.to_local(center.get_node("Animation_rogueAI").global_position)
    world.add_child(rail)
    return rail.get_node("Mount").get_child(0)

func blast(source):
    var explosion = load("res://resources/effects/BoomDmgEffect.tscn").instantiate()
    explosion.Attacker=source
    explosion.position=world.to_local(jar.global_position)
    world.add_child(explosion)

func wave():
    return room.get_node_or_null("OverloadRoom/RogueCannonFlood")

func wait_for_salvo():
    for i in range(180):
        await physics_frame
        if control.IsAttackRunning("HeavyCannon"): return
    check(false, "defense reaches opening salvo warmup")

func check_local_return():
    setup()
    var layout = room.get_node("CannonSalvoTargets")
    var near_jar = jar.global_position + Vector2(400,540)
    player.global_position = near_jar
    for i in range(240):
        await physics_frame
        if control.IsAttackRunning("CannonFan"): break
    check(control.IsAttackRunning("CannonFan"), "intercept before retreat")
    await frames(150)
    var from = guard.global_position
    var target = layout.SalvoPost.global_position
    var steps := []
    player.global_position = room.to_global(Vector2(2600,1000))
    for i in range(120):
        await physics_frame
        steps.append(from.distance_to(guard.global_position))
        from=guard.global_position
        if from.distance_to(target)<.1: break
    check(from.distance_to(target)<.1 and steps.size()>45 and steps.max()<=23
        and steps.front()<4 and steps[15]>12 and steps[-4]<5,
        "local return accelerates, brakes and stops at salvo post " + str([steps.size(),steps.max()]))
    await frames(30)
    player.global_position = near_jar
    for i in range(60):
        await physics_frame
        if control.IsAttackRunning("CannonFan"): break
    check(control.IsAttackRunning("CannonFan"), "crossing after cooldown can intercept again")
    await clear_room()

func check_two_shells():
    setup()
    player.global_position = room.to_global(Vector2(2570,1000))
    await wait_for_salvo()
    blast(guard)
    await frames(4)
    check(jar.CurrentHealth==610,"own guard blast cannot harm main jar")
    blast(player)
    await frames(4)
    check(jar.CurrentHealth==550,"same explosion from player still damages main jar")
    jar.TakeDamage(900.0)
    jar.TakeDamage(900.0)
    check(jar.CurrentHealth==310,"first shell clamps overflow and protects transition")
    await frames(3)
    var first=wave()
    check(first!=null and not first.IsReleased and cannon_shots.is_empty(),"first break interrupts salvo warmup")
    await frames(24)
    jar.TakeDamage(300.0)
    check(jar.CurrentHealth==10 and first==wave(),"core stays fragile, second break keeps first charge")
    var launches := []
    var begins := []
    var old=0
    var released=false
    for tick in range(1170):
        await physics_frame
        var current=wave()
        if current==null: continue
        if current.get_instance_id()!=old:
            old=current.get_instance_id()
            released=false
            begins.append(tick+28)
        if current.IsReleased and not released:
            launches.append(tick+28)
            released=true
    check(launches.size()==2 and launches[0]>=149 and launches[0]<158,
        "two waves, first still releases at 2.5s " + str([begins,launches]))
    check(begins.size()==2 and launches.size()==2 and begins[1]>=launches[0]+327
        and launches[1]-begins[1]>=149 and wave()==null,"no overlap, second charge has full duration")
    check(jar.CurrentHealth==10,"waves do not hurt core")
    await clear_room()

func check_charge_stun():
    setup()
    var hazard = room.get_node("FallRegion_F_a2/HazardArea/CollisionShape2D")
    var lower_edge = hazard.global_position.y - hazard.shape.size.y * 0.5 - 5
    player.global_position = room.to_global(Vector2(2500,1000))
    await wait_for_salvo()
    jar.TakeDamage(300.0)
    await frames(60)
    var first = wave()
    player.global_position.y = lower_edge
    await frames(15)
    check(is_instance_valid(first) and wave()==first, "last walkable strip above pit stays in the room during charge")
    player.global_position = room.to_global(Vector2(2500,1000))
    await frames(8)
    if not jars.is_empty() and is_instance_valid(jars[0]): jars[0].TakeDamage(10.0)
    await frames(5)
    check(guard.get_node("StateMachine/JarAssistStun").IsActive and wave()==null,
        "breaking support interrupts an active flood warning")
    var restart = -1
    for tick in range(425):
        await physics_frame
        if wave()!=null and restart<0: restart=tick
    check(restart>=293 and restart<335 and wave()!=null and not wave().IsReleased,
        "stun delays the shell response, then restarts a full warning " + str(restart))
    guard.KillForced()
    await frames(220)
    check(wave()==null and jar.CurrentHealth==310,"killing Cannon during charge cancels unreleased flood")
    await clear_room()

func check_interruptions():
    setup()
    var boss = add_core()
    var start = room.to_global(Vector2(2600,1000))
    player.global_position=start
    await wait_for_salvo()
    jar.TakeDamage(300.0)
    await frames(80)
    check(wave()!=null and not wave().IsReleased,"charge before exit")
    player.global_position=boss.global_position
    await frames(90)
    check(wave()==null and not control.IsAttackRunning("CannonFlood"),"exiting cancels telegraph")
    player.global_position=start
    var warned=-1
    var fired=-1
    for i in range(350):
        await physics_frame
        if wave()!=null:
            if warned<0: warned=i
            if wave().IsReleased:
                fired=i
                break
    check(warned>=0 and fired-warned>=149,"return gives a fresh telegraph " + str([warned,fired]))
    jar.TakeDamage(300.0)
    await frames(24)
    jar.TakeDamage(10.0)
    await frames(10)
    var normal = boss.get_node("StateMachine/Attack/AttackController/RogueAIOverload")
    check(guard.IsAIShutdown and jar.CurrentHealth==0 and boss.CurrentHealth==30
        and room.get_node("OverloadRoom").IsLockedBy(normal),"final hit shuts off guard and starts real overload")
    check(wave()!=null and wave().IsDangerous,"released flood survives shutdown")
    await frames(350)
    check(wave()==null and not control.IsRunning,"retreat finishes with no queued second wave")
    await clear_room()

func check_unprotected_rush():
    setup()
    var boss=add_core()
    player.global_position=room.to_global(Vector2(2500,1000))
    await wait_for_salvo()
    player.global_position=jar.global_position+Vector2(320,0)
    player.AttackDamage=50.0
    player.get_node("StateMachine").process_mode=Node.PROCESS_MODE_INHERIT
    Input.action_press("move_left")
    await frames(8)
    Input.action_release("move_left")
    Input.action_press("attack")
    var hp = player.CurrentHealth
    var contact := -1
    for i in range(90):
        await physics_frame
        if player.CurrentHealth<hp and contact<0: contact=impacts.size()
    Input.action_release("attack")
    check(jar.CurrentHealth>310 and jar.CurrentHealth<610 and boss.CurrentHealth==40
        and contact==1 and hp-player.CurrentHealth==4 and player.global_position.x<jar.global_position.x+400,
        "standing in the first pool takes damage on landing without an instant push")
    await clear_room()

func stop_inputs():
    for action in ["move_forward","move_back","move_left","move_right","run","attack"]:
        Input.action_release(action)

# 以同一套跑动与普攻从入口出发。入房后不再直接修改位置、状态、血量或招式。
func play_route(power, hold_ground=false):
    seed(735)
    setup()
    var boss=add_core()
    player.global_position=room.to_global(Vector2(3100,1000))
    player.AttackDamage=power
    player.get_node("StateMachine").process_mode=Node.PROCESS_MODE_INHERIT
    var hp=player.CurrentHealth
    var pressed=-1
    var attacking=false
    var retreating=false
    var safe=false
    var second=false
    var fan=-1
    var charged=false
    var fired=false
    var broken=-1
    var stunned=false
    var pushed_at=-1
    Input.action_press("run")
    Input.action_press("move_left")
    for f in range(1990):
        await physics_frame
        var p=room.to_local(player.global_position)
        if not captures.is_empty():
            root.get_camera_2d().global_position=room.to_global(Vector2(clampf(p.x,-950,565),820))
            if f==192 and power==30: capture("CannonOpening")
        stunned=stunned or guard.get_node("StateMachine/JarAssistStun").IsActive
        if wave()!=null:
            charged=true
            fired=fired or wave().IsReleased
            if hold_ground and player.CurrentHealth<hp and pushed_at<0:
                pushed_at=f
            if pushed_at>=0 and f>=pushed_at+24: break
            if power==30 and not hold_ground and not second and not retreating:
                stop_inputs()
                retreating=true
        if jar.CurrentHealth==0:
            broken=f
            break
        if retreating:
            if p.x>2450:
                stop_inputs()
                safe=true
            elif not safe:
                Input.action_press("run")
                Input.action_press("move_right")
                if p.y>730 and p.x<1700: Input.action_press("move_forward")
                else: Input.action_release("move_forward")
            if not safe or wave()!=null: continue
            check(jar.CurrentHealth==310 and hp==player.CurrentHealth,"one shell, safely returned to entrance")
            retreating=false
            second=true
            attacking=false
            Input.action_press("run")
            Input.action_press("move_left")
        if attacking: continue
        if p.x<105 and pressed<0:
            pressed=f
            stop_inputs()
            Input.action_press("attack")
        if pressed>=0 and f-pressed<28: continue
        if f-pressed==28 and pressed>=0:
            Input.action_release("attack")
            Input.action_press("run")
            Input.action_press("move_left")
        if second and fan<0 and control.IsAttackRunning("CannonFan") and p.x < -2605: fan=f
        if fan>=0:
            # 绕开罐前的持续液面，从新扩出的罐后场地转身打罐。
            if f-fan<25:
                Input.action_release("move_left")
                Input.action_press("move_forward")
            elif p.x > -3400 and not Input.is_action_pressed("move_right"):
                Input.action_release("move_forward")
                Input.action_press("move_left")
            elif p.y<990:
                Input.action_release("move_left")
                Input.action_press("move_back")
            elif p.x < -3300:
                Input.action_release("move_back")
                Input.action_press("move_right")
            else:
                attacking=true
                stop_inputs()
                Input.action_press("attack")
            continue
        if p.x< -2700:
            attacking=true
            stop_inputs()
            Input.action_press("attack")
        elif p.x< -2100:
            Input.action_release("move_forward")
            if p.y<985: Input.action_press("move_back")
            else: Input.action_release("move_back")
        elif p.y>960: Input.action_press("move_forward")
        elif p.y<680: Input.action_release("move_forward")
    stop_inputs()
    await frames(5)
    print("[Cannon] power, support, interception, kill, remaining ",[power,pressed,fan,broken,jar.CurrentHealth])
    if hold_ground:
        check(stunned and fired and pushed_at>=0 and broken<0 and jar.CurrentHealth==10
            and player.global_position.x>jar.global_position.x+500 and boss.CurrentHealth==40,
            "30 attack holding at the jar gets pushed off before the final hit")
        await clear_room()
        return
    check(stunned and hp==player.CurrentHealth,"hit the actual support jar and route without damage")
    if power==30:
        check(safe and second and fan>=0 and fired and broken>=0,"two visits with sidestep and final hit")
    else:
        check(broken>=0 and charged and not fired and not second,"sustained high damage beats both charges")
    check(wave()==null and guard.IsAIShutdown and boss.CurrentHealth==30,"stop pending waves, start boss phase")
    await clear_room()

func run():
    seed(735)
    for option in OS.get_cmdline_user_args():
        if option.begins_with("--capture="): captures = option.trim_prefix("--capture=")
    node_added.connect(observe)
    await physics_frame
    await check_crossing()
    await check_local_return()
    await check_two_shells()
    await check_charge_stun()
    await check_interruptions()
    await check_unprotected_rush()
    await play_route(30,true)
    await play_route(50)
    await play_route(30)
    print("[Cannon] COMPLETE failures=",failures)
    quit(int(failures>0))
