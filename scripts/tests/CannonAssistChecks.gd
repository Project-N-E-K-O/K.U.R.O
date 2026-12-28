extends "res://scripts/tests/RogueCannonChecks.gd"
## 使用正式滑轨、主角、支援罐和选招流程。不手动推进技能、眩晕或强化。

func check_stun_and_reentry():
    setup()
    var center = add_room("F_boss_core", room.get_node("OverloadRoom").WorldBounds.end.x - world.global_position.x)
    var marker = room.get_node("CannonSalvoTargets").AssistJar
    var stun = guard.get_node("StateMachine/JarAssistStun")
    var assist = control.get_node("JarAssistAttack")
    var normal = control.get_node("SimpleMeleeAttack")
    var ready := false
    for tick in range(320):
        await physics_frame
        player.global_position = marker.global_position + Vector2(380, 0)
        if jars.size() == 1 and is_instance_valid(jars[0]) and jars[0].get_node("AnimationPlayer").current_animation == "liquid_down":
            ready = true
            break
    check(ready, "support reaches its actual damage window")
    if not ready:
        await clear_room()
        return
    check(normal.IsRunning and jars[0].global_position.distance_to(marker.global_position) < 1,
        "opening support at the middle marker during normal fire")
    check(assist.CooldownRemaining > 27 and assist.CooldownRemaining <= 30, "opening uses the existing 30s assist cooldown")
    capture("CannonSupportSpawn")

    # 玩家先转向再普攻，经过正常命中帧打碎临时罐。
    player.get_node("StateMachine").process_mode = Node.PROCESS_MODE_INHERIT
    Input.action_press("move_left")
    await frames(8)
    Input.action_release("move_left")
    Input.action_press("attack")
    for tick in range(75):
        await physics_frame
        if stun.IsActive: break
    Input.action_release("attack")
    player.get_node("StateMachine").process_mode = Node.PROCESS_MODE_DISABLED
    check(stun.IsActive and not normal.IsRunning and jar.CurrentHealth == 610,
        "player attack breaks support, interrupts fire and leaves main jar intact")
    var sent = cannon_shots.size()
    var start = player.global_position
    var goal = jar.global_position + Vector2(300, 0)
    var crossed := false
    var intercepted := false
    var recovered := -1
    for tick in range(390):
        start = start.move_toward(goal, 1000.0/60)
        player.global_position = start
        await physics_frame
        if start.is_equal_approx(goal) and stun.IsActive: crossed = true
        if not stun.IsActive and recovered < 0: recovered = tick
        intercepted = intercepted or control.IsAttackRunning("CannonFan")
        if recovered >= 0 and tick - recovered >= 60: break
    check(crossed and abs(recovered - 300) <= 2, "player reaches main jar during 5s stun, recovery frame " + str(recovered))
    check(not intercepted and not guard.get_node("EmpowerController").IsEmpowered, "no delayed interception or empowerment after stun")
    check(sent == cannon_shots.size(), "no new shots during interrupted salvo")

    player.global_position = center.get_node("OverloadRoom").WorldBounds.get_center() + Vector2(0, 900)
    await frames(25)
    check(not guard.IsDefendingWing, "guard leaves defense mode in Core")
    # 等待旧冷却自然结束，避免冷却掩盖反复进门重送首轮罐的问题。
    var opposite = add_room("F_c1", center.get_node("OverloadRoom").WorldBounds.end.x - world.global_position.x)
    player.global_position = opposite.get_node("JarSpawnPoint").global_position + Vector2(-260,0)
    for tick in range(1805):
        await physics_frame
        if not assist.IsOnCooldown: break
    check(not assist.IsOnCooldown and jars.size() == 1, "assist available before returning from the opposite wing")
    for tick in range(360):
        player.global_position = room.to_global(Vector2(2540, 1150))
        await physics_frame
        if cannon_shots.size() > sent: break
    check(guard.IsDefendingWing and cannon_shots.size() > sent and jars.size() == 1,
        "reentry launches another salvo without duplicating support")
    await clear_room()

func check_salvo(ticks, interval, forward, fixed, label):
    check(ticks.size() == 6 and fixed, label + " stays at the actual two-axis post for all six shots")
    check(forward and ticks.size() == 6, label + " all landings are in front of the right-facing muzzle")
    var timed: bool = ticks.size() == 6
    for i in range(1, ticks.size()):
        timed = timed and abs(ticks[i] - ticks[0] - 60 * interval * i) <= 1.1
    check(timed, label + " shot times at 60fps " + str(ticks))

func check_unbroken_support():
    setup()
    var boost = guard.get_node("EmpowerController")
    var targets = room.get_node("CannonSalvoTargets")
    var post = targets.SalvoPost
    var begin := -1
    var powered := -1
    var checked := 0
    var shots := 0
    var seen_warnings := 0
    var ticks := []
    var fixed := true
    var forward := true
    var muzzle_x := 0.0
    # 普通轮从入口向罐侧，强化轮从罐侧向入口，读每一发真实炮口及预警位置。
    for tick in range(1400):
        player.global_position = room.to_global(Vector2(2540 if powered < 0 else -1300, 1100))
        await physics_frame
        if begin < 0 and not jars.is_empty(): begin = tick
        if powered < 0 and boost.IsEmpowered: powered = tick
        var pro := checked == 1
        var firing = control.IsAttackRunning("HeavyCannonPro" if pro else "HeavyCannon")
        if firing: fixed = fixed and guard.global_position.distance_to(post.global_position) < 2
        if cannon_shots.size() > shots:
            shots = cannon_shots.size()
            muzzle_x = cannon_shots.back().global_position.x
            if firing: ticks.append(tick)
        if indicators.size() == seen_warnings: continue
        seen_warnings = indicators.size()
        if not firing or ticks.is_empty() or seen_warnings != shots: continue
        var target = targets.get_child(ticks.size() - 1 if pro else 6 - ticks.size())
        forward = forward and guard.FacingRight and target.global_position.x > muzzle_x \
            and indicators.back().global_position.distance_to(target.global_position) < 1
        if ticks.size() == 5: capture("CannonProFire" if pro else "CannonSupport")
        if ticks.size() == 6:
            check_salvo(ticks, 0.3 if pro else 0.38, forward, fixed, "empowered" if pro else "normal")
            checked += 1
            if checked == 2: break
            ticks = []
            forward = true
            fixed = true
    check(begin >= 0 and abs(powered - begin - 450) <= 2,
        "unbroken support grants empowerment after 7.5s " + str([begin, powered]))
    check(checked == 2 and jars.size() == 1, "normal and empowered salvos share one opening jar")
    await clear_room()

func check_preheat_crossing():
    setup()
    var edge = room.get_node("CannonSalvoTargets").BeltEdge
    for tick in range(220):
        await physics_frame
        if control.IsAttackRunning("HeavyCannon"): break
    await frames(10)
    check(control.IsAttackRunning("HeavyCannon") and cannon_shots.is_empty(), "player starts crossing during charge")
    player.global_position = edge.global_position - Vector2(50, 0)
    await physics_frame
    check(not control.IsAttackRunning("HeavyCannon"), "crossing interrupts preheat on that physics tick")
    var started := -1
    var uninterrupted := true
    var same_attack := true
    for tick in range(95):
        await physics_frame
        if control.IsAttackRunning("CannonFan") and started < 0: started = tick
        if started >= 0:
            # 先贴线走动，再越过迟滞带并立即返回。正在蓄力的拦截不能被取消或重新起手。
            if tick - started < 15:
                player.global_position = edge.global_position + Vector2(80 if tick % 2 else -80, 0)
                uninterrupted = uninterrupted and control.IsAttackRunning("CannonFan")
            else:
                var retreat = room.get_node("CannonSalvoTargets").RouteHysteresis + 40
                player.global_position = edge.global_position + Vector2(retreat if tick - started < 21 else -80, 0)
                same_attack = same_attack and control.IsAttackRunning("CannonFan")
    check(started >= 0 and started < 45 and uninterrupted, "single interception stays active across edge jitter")
    check(started >= 0 and same_attack, "recrossing during cooldown does not cancel the active interception")
    check(cannon_shots.size()==1 and indicators.is_empty() and impacts.size()==1 and explosions==0,
        "only the two-hop interception fires after interrupted salvo warmup")
    await clear_room()

func run():
    seed(735)
    for option in OS.get_cmdline_user_args():
        if option.begins_with("--capture="): captures = option.trim_prefix("--capture=")
    node_added.connect(observe)
    await physics_frame
    await check_stun_and_reentry()
    await check_unbroken_support()
    await check_preheat_crossing()
    print("[Cannon] COMPLETE failures=",failures)
    quit(int(failures>0))
