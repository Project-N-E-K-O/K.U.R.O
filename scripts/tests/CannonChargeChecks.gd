extends "res://scripts/tests/RogueCannonChecks.gd"
## --fixed-fps 60。读取真实 Spine 时间和炮口位置，确保变速、换招和中断都保留动作起手。

var charge

func observe(node):
    super.observe(node)
    if node.scene_file_path.ends_with("/EnergyOrbCharge.tscn"): charge = node

func check_timing(label, attack, duration, left = false):
    setup()
    var spine = guard.get_node("VisualGroup/SpineSprite")
    var melee = attack.begins_with("MeleeAttack")
    var muzzle = spine.get_node("SpineBoneNode3/MeleeMuzzle" if melee else "SpineBoneNode2/Marker2D")
    var hits := []
    spine.hit_received.connect(func(_step, _clip): hits.append(Engine.get_physics_frames()))
    var previous_charge
    player.global_position = room.to_global(Vector2(2570,1000))
    if label == "intercept":
        player.global_position = room.to_global(Vector2(-2510,1000))
    elif label == "flood":
        await wait_for_salvo()
        await frames(30)
        previous_charge = charge
        check(is_instance_valid(charge) and charge.get_node("Orb").is_visible_in_tree(),
            "shell break interrupts an already visible salvo charge")
        jar.TakeDamage(300.0)
    elif melee or left:
        # 在 Core 让玩家站到对应侧的技能触发区，仅过滤随机候选。
        var core = add_room("F_boss_core", room.get_node("OverloadRoom").WorldBounds.end.x - world.global_position.x)
        player.global_position = Vector2(core.get_node("OverloadRoom").WorldBounds.position.x+1100,guard.global_position.y)
        guard.global_position = player.global_position + Vector2(420 if melee else 1500,0)*(1 if left else -1)
        var blocked = PackedStringArray(["MeleeAttack","MeleeAttackPro","HeavyCannon","HeavyCannonPro","JarAssistAttack","CannonFan"])
        blocked.remove_at(blocked.find(attack))
        control.NormalOnlyAttackNames = blocked
        control.EmpoweredOnlyAttackNames = blocked
        if attack.ends_with("Pro"): guard.get_node("EmpowerController").Activate()
    for i in range(245):
        await physics_frame
        if control.IsAttackRunning(attack): break
    if not control.IsAttackRunning(attack) or not is_instance_valid(charge):
        check(false,label+" could not start charge")
        await clear_room()
        return
    var start = Engine.get_physics_frames()
    var health = player.CurrentHealth
    if label == "flood":
        check(not is_instance_valid(previous_charge), "flood replaces the interrupted charge")
    var orb = charge.get_node("Orb")
    var animation = charge.get_node("AnimationPlayer")
    var clip = ("d_" if left else "") + ("skill" if melee else "preheat")
    var first := -1
    var linked := true
    var stop := -1
    var first_pose := -1.0
    var last_pose := -1.0
    var max_drift := 0.0
    for tick in range(duration+6):
        if not is_instance_valid(charge):
            stop = tick
            break
        if not captures.is_empty():
            var cam = root.get_camera_2d()
            cam.zoom = Vector2.ONE*(.45 if melee else .65)
            cam.global_position = guard.global_position + Vector2(0 if melee else (-540 if left else 540),-300)
            if tick in [6,duration/2,duration-3] or (melee and tick == 36): capture(label+str(tick))
        if orb.is_visible_in_tree():
            var track = spine.get_animation_state().get_current(0)
            if first < 0:
                first = tick
                first_pose = track.get_track_time()
                capture(label+"First")
            last_pose = track.get_track_time()
            # 近战先向玩家反侧抡炮蓄力。远程发射骨骼在这段动作的前半程仍留在原侧。
            if melee: linked = linked and ((muzzle.global_position.x > guard.global_position.x) == left)
            linked = linked and track.get_animation().get_name() == clip and charge.global_position.distance_to(muzzle.global_position)<5
            max_drift = maxf(max_drift,absf(animation.current_animation_position-last_pose))
        await physics_frame
    print("[Timing] ",label," first/stop/first pose/last pose/drift ",[first, stop, first_pose, last_pose, max_drift])
    # 控制器先切片，Spine 和光球在同一渲染帧更新。即便预热被加速，也不能落后一帧。
    check(linked and first_pose>=.495 and first_pose<.56 and max_drift<.005, label+" muzzle and pose synchronized")
    check(abs(first-(30 if melee else duration/4))<=1 and abs(stop-duration)<=2, label+" original light delay and release")
    if melee:
        check(player.CurrentHealth==health, "no early damage during melee charge")
        await frames(9)
        check(hits.size()==1 and abs(hits[0]-start-51)<=2 and player.CurrentHealth<health,
            "one melee hit at 0.85 s")
    else:
        check(last_pose>1.90 and last_pose<2.05,label+" full preheat without looping")
    await clear_room()

func run():
    seed(735)
    for option in OS.get_cmdline_user_args():
        if option.begins_with("--capture="): captures = option.trim_prefix("--capture=")
    node_added.connect(observe)
    await physics_frame
    await check_timing("melee","MeleeAttack",48,true)
    await check_timing("meleePro","MeleeAttackPro",48)
    await check_timing("intercept","CannonFan",48)
    await check_timing("salvo","HeavyCannon",72)
    await check_timing("flood","CannonFlood",150)
    await check_timing("direct","HeavyCannon",120,true)
    await check_timing("directPro","HeavyCannonPro",120,true)
    print("[Cannon] COMPLETE failures=",failures)
    quit(int(failures>0))
