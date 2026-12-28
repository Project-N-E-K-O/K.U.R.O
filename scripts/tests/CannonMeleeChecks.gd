extends "res://scripts/tests/RogueCannonChecks.gd"
## 用真实滑轨、攻击队列和 hit 事件。仅筛掉无关的随机招式，测量从玩家开始撤退到结算的整段轨迹。

func select_melee(pro):
    var attack = "MeleeAttackPro" if pro else "MeleeAttack"
    var blocked = PackedStringArray(["HeavyCannon","HeavyCannonPro","JarAssistAttack","CannonFan"])
    control.NormalOnlyAttackNames = blocked + PackedStringArray(["MeleeAttack"])
    control.EmpoweredOnlyAttackNames = blocked + PackedStringArray(["MeleeAttackPro"])
    if pro: guard.get_node("EmpowerController").Activate()
    return attack

func in_core(pro, gap, side):
    setup()
    var core = add_room("F_boss_core",room.get_node("OverloadRoom").WorldBounds.end.x-world.global_position.x)
    var rail = guard.get_parent().get_parent()
    rail.ResolveNow()
    var edge = core.get_node("OverloadRoom").WorldBounds.position.x
    guard.global_position.x = edge+1600 if side>0 else rail.CarriageHi-240
    # 左向极限距离用例避开 Core 平台边缘，防止场景碰撞推开静止目标。
    if side<0 and gap>1500: guard.global_position.x -= 400
    rail.OffsetAxis(core.to_global(Vector2(0,1050)).y-guard.global_position.y)
    player.global_position = guard.global_position + Vector2(gap*side,0)
    return select_melee(pro)

func began(attack, limit):
    for f in limit:
        await physics_frame
        if control.IsAttackRunning(attack): return true
    return false

func maneuver(pro, gap, side, action):
    var attack = in_core(pro, gap, side)
    var label = attack+" "+action+str(gap)
    if not await began(attack, 15):
        check(false, label+" start in approach range")
        await clear_room()
        return
    var start = guard.global_position
    var hp = player.CurrentHealth
    var positions = [start]
    var damage_at = -1
    var dashed = false
    var forward = "move_right" if side>0 else "move_left"
    player.get_node("StateMachine").process_mode = Node.PROCESS_MODE_INHERIT
    if not captures.is_empty():
        var cam = root.get_camera_2d()
        cam.zoom = Vector2.ONE*root.get_visible_rect().size.x/4500.
        cam.global_position = start+Vector2(720*side,-275)
    if action in ["run","dodge"]:
        Input.action_press("run")
        Input.action_press(forward)
    if action=="lateral":
        Input.action_press("run")
        Input.action_press("move_back")
    for tick in range(1,59):
        if action=="dodge" and tick==39: Input.action_press("dash")
        if tick==41: Input.action_release("dash")
        await physics_frame
        positions.append(guard.global_position)
        if action=="hold" and tick==48:
            check(abs(player.global_position.distance_to(start)-gap)<3, label+" holds the original gap from launch point")
        if player.CurrentHealth<hp and damage_at<0: damage_at=tick
        dashed = dashed or player.get_node("StateMachine").CurrentState.name=="Dash"
        if tick in [8,24,36,48,54]: await capture(label+str(tick))
    stop_inputs()
    var travel = (positions[38]-start)*Vector2(side,1)
    print("[Track] ",label," travel, hit tick, health lost ",[travel,damage_at,hp-player.CurrentHealth])
    check(positions.slice(38).all(func(p): return p.distance_to(positions[38])<2),
        label+" stationary before swing and through contact")
    if action=="lateral":
        check(travel.y>200 and travel.y<600, label+" follows along slot")
    elif action=="hold":
        var speeds = []
        for i in [3,9,15,21,27,33,37]:
            speeds.append(roundi(positions[i].distance_to(positions[i-2])*30))
        print("[Track] start and brake speeds ",speeds)
        check(speeds[0]<speeds[1] and speeds[1]<1600 and speeds[2]>speeds[1]+450,
            label+" gradual acceleration through the first quarter second")
        check(speeds[3]>speeds[4] and speeds[4]>1100 and speeds[4]>speeds[5] and speeds[6]<100,
            label+" early braking with a gradual coast to rest")
        check(travel.x>650 and travel.x<1250 and positions[1].distance_to(start)<10,
            label+" approaches without crossing target")
    else:
        check(travel.x>450 and travel.x<850, label+" pursues moving player within reach")
    if action=="dodge":
        check(dashed and damage_at<0, label+" dash at the end of warmup escapes")
    else:
        check(damage_at in range(49,54) and hp-player.CurrentHealth==15, label+" only one original melee hit")
    await clear_room()

func interruption(shutdown):
    var attack = in_core(false,1450,1)
    check(await began(attack,15), "attack before interruption")
    var hp = player.CurrentHealth
    var start = guard.global_position
    await frames(15)
    check(guard.global_position.x>start.x+120,"interruption during advance")
    if shutdown: guard.ShutdownAI()
    else: guard.EnterJarAssistStun(5.)
    var stopped = guard.global_position
    await frames(50)
    check(not control.IsAttackRunning(attack) and guard.global_position.distance_to(stopped)<2
        and player.CurrentHealth==hp, "no residual movement or hit after "+("shutdown" if shutdown else "stun"))
    await clear_room()

func shell_interrupt():
    setup()
    # 先引导拦截偏离罐前，再回到罐边让炮台追击。
    player.global_position = jar.global_position+Vector2(300,600)
    var attack = select_melee(false)
    check(await began("CannonFan",180), "wing intercept has priority over melee")
    await frames(100)
    player.global_position = jar.global_position+Vector2(300,0)
    check(await began(attack,300), "wing melee at main jar")
    var start = guard.global_position
    var hp = player.CurrentHealth
    await frames(15)
    check(guard.global_position.x>start.x+150, "wing approaches during warmup")
    jar.TakeDamage(300.0)
    check(await began("CannonFlood",10) and not control.IsAttackRunning(attack), "shell break interrupts approach")
    var stopped = guard.global_position
    await frames(50)
    check(guard.global_position.distance_to(stopped)<2 and player.CurrentHealth==hp,
        "flood charge holds position without a residual melee hit")
    await clear_room()

func approach_limits():
    var attack = in_core(false,260,1)
    check(await began(attack,15), "already close when starting melee")
    var start = guard.global_position
    var hp = player.CurrentHealth
    await frames(55)
    check(start.distance_to(guard.global_position)<2 and hp-player.CurrentHealth==15,
        "already close holds position and hits once")
    await clear_room()

    attack = in_core(false,1450,1)
    check(await began(attack,15), "melee before bypass")
    await frames(14)
    hp = player.CurrentHealth
    player.global_position = guard.global_position-Vector2(1200,0)
    await frames(2)
    var stopped = guard.global_position
    await frames(40)
    check(guard.global_position.distance_to(stopped)<2 and hp==player.CurrentHealth,
        "crossing behind stops pursuit without turning the swing")
    await clear_room()

    attack = in_core(false,1450,1)
    check(await began(attack,15), "melee before room change")
    await frames(14)
    hp = player.CurrentHealth
    player.global_position = jar.global_position+Vector2(300,0)
    await frames(3)
    check(not control.IsAttackRunning(attack), "leaving Core cancels pursuit")
    await frames(40)
    check(hp==player.CurrentHealth, "no old melee hit during wing return")
    await clear_room()

func braking(pro):
    var attack = in_core(pro,1500,1)
    check(await began(attack,15), attack+" before sudden close")
    await frames(14)
    var start = guard.global_position
    player.global_position = start+Vector2(380,0)
    await frames(3)
    var early = guard.global_position.x-start.x
    await frames(21)
    var coast = guard.global_position.x-start.x
    print("[Track] ",attack," coast ",early," -> ",coast)
    check(early>40 and coast>early+50 and coast<350, attack+" brakes inside spacing without crossing")
    await clear_room()

func run():
    seed(735)
    for option in OS.get_cmdline_user_args():
        if option.begins_with("--capture="): captures = option.trim_prefix("--capture=")
    node_added.connect(observe)
    await physics_frame
    var attack = in_core(false,2700,1)
    check(not await began(attack,30),"distant player cannot trigger a melee swing")
    await clear_room()
    await maneuver(false,1500,1,"hold")
    await maneuver(false,550,1,"run")
    await maneuver(true,550,-1,"run")
    await maneuver(true,550,-1,"lateral")
    await maneuver(false,550,1,"dodge")
    await interruption(false)
    await interruption(true)
    await shell_interrupt()
    await approach_limits()
    await braking(false)
    await braking(true)
    await maneuver(false,1820,1,"hold")
    await maneuver(true,1820,-1,"hold")
    print("[Cannon] COMPLETE failures=",failures)
    quit(int(failures>0))
