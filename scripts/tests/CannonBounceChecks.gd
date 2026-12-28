extends "res://scripts/tests/RogueCannonChecks.gd"
## 拦截时才锁定纵向。测试用实际 Cannon、玩家、罐和传送带，选招与命中由正式物理帧推进。

var charges := []
var previews := 0

func observe(node):
    super.observe(node)
    if node.scene_file_path.ends_with("/EnergyOrbCharge.tscn"): charges.append(node)
    if node.scene_file_path.ends_with("/GroundWarning.tscn"): previews += 1

func charge_active():
    return charges.size()==1 and is_instance_valid(charges[0])

func charge_visible():
    return charge_active() and charges[0].get_node("Orb").is_visible_in_tree()

func at_jar(empowered):
    setup()
    charges.clear()
    previews = 0
    player.global_position = room.to_global(Vector2(-2510, 1000))
    if empowered: guard.get_node("EmpowerController").Activate()
    if not captures.is_empty():
        var camera = root.get_camera_2d()
        var left: float = room.get_node("OverloadRoom").WorldBounds.position.x
        camera.global_position = Vector2(left + root.get_visible_rect().size.x / (2 * camera.zoom.x),
            room.to_global(Vector2(0, 770)).y)
    for i in range(220):
        await physics_frame
        if control.IsAttackRunning("CannonFan"):
            check(charge_active(), "one charge on interception")
            return true
    check(false, "no interception after crossing the belt")
    return false

func small_pool(pool):
    return is_instance_valid(pool) and pool.DamagePerTick == 4 and pool.scale.is_equal_approx(Vector2(.5,.5)) \
        and pool.has_node("GroundObjectController")

func check_fan(pro):
    if not await at_jar(pro):
        await clear_room()
        return
    var origin = guard.global_position
    var hp = player.CurrentHealth
    var muzzle = guard.get_node("VisualGroup/SpineSprite/SpineBoneNode2/Marker2D")
    var lanes := 3 if pro else 1
    var label := "CannonFanPro" if pro else "CannonFanNormal"
    var launch := -1
    var first := -1
    var second := -1
    var landings := []
    for tick in range(1, 123):
        await physics_frame
        if tick == 24:
            check(charge_visible(), "interception charge visible at half warmup " + label)
        if tick == 40:
            check(charge_visible() and charges[0].global_position.distance_to(muzzle.global_position)<5
                and cannon_shots.is_empty(), "orb visible on muzzle before launch " + label)
            await capture(label + "Charge")
            if pro: guard.get_node("EmpowerController").Clear() # 预热中强化结束，已锁定的三路不变。
            player.global_position = origin + Vector2(1100,0) # 站在原扇形直击范围内。
            player.StateMachine.process_mode = Node.PROCESS_MODE_INHERIT
        if tick == 56:
            check(hp == player.CurrentHealth and absf(player.global_position.x-origin.x-1100)<30,
                "no instant fan damage or knockback")
            check(charges.size()==1 and not is_instance_valid(charges[0]), "charge clears on launch")
            player.global_position = origin + Vector2(980, 590)
            await capture(label + "Launch")
        if not cannon_shots.is_empty() and launch < 0:
            launch = tick
            var from_muzzle = cannon_shots.size() == lanes
            for shot in cannon_shots:
                from_muzzle = from_muzzle and shot.global_position.distance_to(muzzle.global_position) < 5 \
                    and shot.z_index == 3 and not shot.z_as_relative
            check(from_muzzle, "small arcs leave the muzzle together " + label)
        while impacts.size() > landings.size():
            var index = landings.size()
            var pool = impacts[index]
            if index == 0: first = tick
            if index == lanes: second = tick
            check(small_pool(pool), "half-sized pool with ground carry " + str(index))
            landings.append(pool.global_position)
        if first >= 0 and tick == first+12: await capture(label + "Bounce")
        if second >= 0 and tick == second+19: await capture(label + "Land")
    check(launch>=47 and launch<=50 and first-launch>=23 and first-launch<=26 and second-first>=23
        and second-first<=25 and cannon_shots.size()==lanes and landings.size()==lanes*2,
        "two hops per lane pro=" + str(pro) + " " + str([launch,first,second]))
    if landings.size()==lanes*2:
        var edge = room.get_node("CannonPosts/BeltEdge").global_position
        var belt = room.get_node("CannonSalvoTargets/JarSide").global_position
        for i in range(lanes):
            var dir = i-1 if pro else 0
            check(landings[i].x > jar.global_position.x + 250 and landings[i].x < edge.x - 170
                and absf(landings[i+lanes].x-belt.x)<100
                and signf(landings[i].y-origin.y)==dir and signf(landings[i+lanes].y-landings[i].y)==dir,
                "first hop clears jar, second lands on first belt, lane " + str(dir))
    check(previews==0, "no sector or path at any point " + label)
    check(indicators.is_empty() and explosions==0 and hp==player.CurrentHealth and jar.CurrentHealth==jar.MaxHealth,
        "no landing warning, blast, stray damage or friendly fire")
    if impacts.size()==lanes*2:
        var mid = lanes+int(pro)
        check(impacts[mid].global_position.y>landings[mid].y+40, "second pool rides first belt")
        player.global_position = impacts[mid].global_position
        await frames(9)
        check(hp-player.CurrentHealth==4, "standing in the second center pool takes four damage")
    await clear_room()

func check_cancel(pro, exit_room):
    if await at_jar(pro):
        await frames(39)
        check(charge_visible(), "cancel while muzzle orb is visible")
        if exit_room:
            var core = add_room("F_boss_core", room.get_node("OverloadRoom").WorldBounds.end.x - world.global_position.x)
            player.global_position = core.global_position
        else: guard.ShutdownAI()
        await frames(3)
        check(charges.size()==1 and not is_instance_valid(charges[0]), "charge clears promptly on cancellation")
        await frames(87)
        check(previews==0 and impacts.is_empty() and cannon_shots.is_empty() and indicators.is_empty(),
            "no preview or shot after " + ("exit" if exit_room else "shutdown"))
    await clear_room()

func check_clipped():
    if not await at_jar(true):
        await clear_room()
        return
    # 测试局部地形变动。用真实坠落区挡住上路首落点，房间边界位于第一、二跳之间。
    var origin = guard.global_position
    player.global_position = origin + Vector2(1300,0)
    var pit = room.get_node("FallRegion_F_a1")
    pit.global_position.y = origin.y - 380
    for scope in get_nodes_in_group("room_scopes"):
        if scope.get_parent() != room: continue
        var bounds = scope.Bounds
        bounds.end.x = scope.to_local(room.get_node("CannonPosts/BeltEdge").global_position).x
        scope.Bounds = bounds
    await frames(118)
    check(impacts.size() == 2, "one lane ends over the pit and no second hop outside the room")
    for pool in impacts:
        check(is_instance_valid(pool) and absf(pool.global_position.x-jar.global_position.x-320)<2
            and pool.global_position.y>=origin.y, "no edge stacking or hazard deposit")
    await clear_room()

func check_direct(pro, blocked = false):
    if not await at_jar(false):
        await clear_room()
        return
    # 从拦截弹下方绕开，随后进到炮管下。只排除随机近战，保留完整直射起手和飞行流程。
    player.global_position.y += 700
    var normal = control.NormalOnlyAttackNames
    normal.append("MeleeAttackPro")
    control.NormalOnlyAttackNames = normal
    var empowered = control.EmpoweredOnlyAttackNames
    empowered.append("MeleeAttack")
    control.EmpoweredOnlyAttackNames = empowered
    await frames(118)
    check(cannon_shots.size()==1 and impacts.size()==2, "opening shot finishes before direct fire")
    cannon_shots.clear()
    impacts.clear()
    if pro: guard.get_node("EmpowerController").Activate()
    var aim = jar.global_position + Vector2(310, 0)
    player.global_position = aim
    if blocked:
        var wall = StaticBody2D.new()
        var obstacle = CollisionShape2D.new()
        obstacle.shape = RectangleShape2D.new()
        obstacle.shape.size = Vector2(90, 90)
        wall.add_child(obstacle)
        world.add_child(wall)
        wall.global_position = aim + Vector2.UP*510
    var warning := -1
    var center := -1
    var deposits := []
    var expected = (3 if blocked else 4) if pro else 0
    for tick in range(500):
        await physics_frame
        if warning < 0 and not indicators.is_empty():
            warning = tick
            check(indicators.front().global_position.distance_to(aim) < 5 and cannon_shots.size() == 1,
                "one close shot locks under muzzle pro=" + str(pro))
            player.global_position.y += 690
            guard.ShutdownAI()
        if center < 0 and not impacts.is_empty():
            center = tick
            check(impacts.front().global_position.distance_to(aim) < 5 and impacts.front().DamagePerTick == 8
                and impacts.front().scale.is_equal_approx(Vector2.ONE), "center is unchanged")
        if center < 0: continue
        while impacts.size() > deposits.size()+1:
            var pool = impacts[deposits.size()+1]
            check(small_pool(pool) and tick-center >= 23, "only half pools after bounce")
            deposits.append((pool.global_position - aim).round())
        if pro and not blocked and tick == center+12: await capture("CannonCrossBounce")
        if tick == center+45:
            if pro and not blocked: await capture("CannonCrossLand")
            break
    check(warning >= 0 and center - warning >= 32 and explosions == 1 and indicators.size() == 1,
        "straight shot gives warning, one blast even after shutdown " + str([warning,center]))
    check(deposits.size() == expected and cannon_shots.size() == 1+expected,
        "cross count pro=" + str(pro) + " blocked=" + str(blocked) + " " + str(deposits))
    check(jar.CurrentHealth == jar.MaxHealth, "shot at jar side leaves its own main jar intact")
    if pro:
        check(Vector2.LEFT*510 in deposits and Vector2.RIGHT*510 in deposits and Vector2.DOWN*510 in deposits
            and ((Vector2.UP*510 in deposits) != blocked), "cardinal landings respect wall")
    await clear_room()

func check_charge_attack(attack):
    var pro = attack.ends_with("Pro")
    if not await at_jar(pro):
        await clear_room()
        return
    # 独立验证短蓄力。只过滤其余候选，出手时机、挂点和销毁仍由正式攻击处理。
    var blocked = PackedStringArray(["MeleeAttack","MeleeAttackPro","HeavyCannon","HeavyCannonPro","JarAssistAttack"])
    blocked.remove_at(blocked.find(attack))
    control.NormalOnlyAttackNames=blocked
    control.EmpoweredOnlyAttackNames=blocked
    control.NormalAttacksBeforeJarAssist=0
    var muzzle = guard.get_node("VisualGroup/SpineSprite/SpineBoneNode3/MeleeMuzzle")
    var start = -1
    for f in range(450):
        await physics_frame
        if f==110:
            charges.clear()
            player.global_position=guard.global_position + Vector2(420,0)
        if control.IsAttackRunning(attack) and start<0: start=f
        if start<0: continue
        var elapsed = f-start
        if attack == "JarAssistAttack":
            if elapsed==33:
                check(jars.size()==1 and is_instance_valid(jars[0]), "standalone support still places its jar")
                check(charges.is_empty(), "standalone jar support has no orb")
                await capture(attack + "Spawn")
                break
            continue
        if elapsed==24:
            if not captures.is_empty(): # 后摆会越过左墙，居中才能核对完整抡炮和球的位置。
                root.get_camera_2d().global_position = guard.global_position + Vector2(0,-300)
            check(charge_active() and not charge_visible() and charges[0].FollowAnchor==muzzle,
                attack+" charge waits on muzzle for original delay")
        if elapsed==36:
            check(charge_visible() and charges[0].global_position.distance_to(muzzle.global_position)<5,
                attack+" orb follows the moving melee muzzle")
            await capture(attack + "Charge")
        if elapsed==51:
            check(charges.size()==1 and not is_instance_valid(charges[0]), attack+" charge cleared at launch")
            break
    check(start>=0, attack+" warmup at "+str(start))
    await clear_room()

func run():
    seed(735)
    for option in OS.get_cmdline_user_args():
        if option.begins_with("--capture="): captures = option.trim_prefix("--capture=")
    node_added.connect(observe)
    await physics_frame
    for pro in [false, true]:
        await check_fan(pro)
        for leave in [false, true]: await check_cancel(pro, leave)
    await check_clipped()
    for attack in ["MeleeAttack","MeleeAttackPro","JarAssistAttack"]: await check_charge_attack(attack)
    await check_direct(false)
    await check_direct(true)
    await check_direct(true, true)
    print("[Cannon] COMPLETE failures=",failures)
    quit(int(failures>0))
