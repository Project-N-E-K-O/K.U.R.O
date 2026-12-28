extends "res://scripts/tests/RogueTurretChecks.gd"

var ground_warnings = 0
var charge

func observe(node):
    if node.scene_file_path.ends_with("/GroundWarning.tscn"): ground_warnings+=1
    if node.scene_file_path.ends_with("/EnergyOrbCharge.tscn"): charge=node
    super.observe(node)

# 使用基础炮台或左翼真实挂件进入 Core。仅排除随机的其他招式，不直接调用 TryStart。
func check_shared_cannon(wing, pro, bounce, direction):
    new_world()
    ground_warnings=0
    var left = add_room("F_a1", 0) if wing else null
    var arena = add_room("F_boss_core", left.get_node("OverloadRoom").WorldBounds.end.x - world.global_position.x if wing else 560)
    player.global_position = arena.to_global(Vector2(-120,1000))
    var where = player.global_position - Vector2(1500*direction,0)
    var cannon
    if wing:
        cannon=add_guard(left,"F_a1")
        cannon.global_position.x=where.x
        var mount=cannon.get_parent().get_parent()
        mount.OffsetAxis(where.y - cannon.global_position.y)
    else:
        var rail=load("res://scenes/actors/etc/SlideRail_wheel.tscn").instantiate()
        rail.CarriagePrefab=load("res://scenes/actors/characters/Enemy_F1_rogueAI_Cannon.tscn")
        rail.FlipCarriageEnds=direction<0
        rail.position=arena.to_local(where)-Vector2(rail.CarriageFarOffset*direction,0)
        arena.add_child(rail)
        cannon=rail.get_node("Mount").get_child(0)
    var controller = cannon.get_node("StateMachine/Attack/AttackController")
    var label = str(["Core guard" if wing else "base", "empowered" if pro else "normal", "bounce" if bounce else "direct",direction])
    var attack = "CannonFan" if bounce else ("HeavyCannonPro" if pro else "HeavyCannon")
    var fan = controller.get_node_or_null("CannonFan")
    check(fan!=null and controller.has_node("CannonFlood")==wing, "shared bounce and wing-only flood "+label)
    if bounce and fan==null:
        world.queue_free()
        await process_frame
        return
    var normal=controller.NormalOnlyAttackNames
    var enhanced=controller.EmpoweredOnlyAttackNames
    for key in ["MeleeAttack","MeleeAttackPro","HeavyCannon","HeavyCannonPro","CannonFan","JarAssistAttack"]:
        if key!=attack:
            normal.append(key)
            enhanced.append(key)
    controller.NormalOnlyAttackNames=normal
    controller.EmpoweredOnlyAttackNames=enhanced
    if pro: cannon.get_node("EmpowerController").Activate()
    var start = -1
    var origin = Vector2.ZERO
    var long_burst
    if wing and bounce:
        var right=add_room("F_c1",arena.get_node("OverloadRoom").WorldBounds.end.x - world.global_position.x)
        var gun=add_guard(right,"F_c1")
        gun.global_position.x=player.global_position.x+1600
        gun.get_node("EmpowerController").Activate()
        long_burst=gun.find_child("SimpleMeleeAttackPro",true,false)
    var aligned = false
    var overlap = false
    var fired = false
    for tick in 490:
        await physics_frame
        if long_burst and long_burst.IsRunning:
            fired=true
            overlap = overlap or controller.IsAttackRunning(attack)
        if start<0 and controller.IsAttackRunning(attack):
            start=tick
            origin=cannon.global_position
        if start<0: continue
        if tick-start==(24 if bounce else 60) and is_instance_valid(charge):
            var pose = cannon.get_node("VisualGroup/SpineSprite").get_animation_state().get_current(0)
            aligned = charge.get_node("Orb").is_visible_in_tree() and absf(pose.get_track_time() - 1.0)<.06 \
                and absf(pose.get_track_time()-charge.get_node("AnimationPlayer").current_animation_position)<.005
        if tick-start>=(140 if bounce else 189) and (not long_burst or fired): break
    check(aligned, "charge tracks actual preheat "+label)
    if long_burst: check(fired and not overlap, "Core long burst and empowered fan take turns")
    check(start>=0 and not cannon.IsDefendingWing and cannon.FacingRight==(direction>0), "independent selection and facing "+label)
    if bounce:
        var count = 3 if pro else 1
        var expected = []
        for lane in ([-1,0,1] if pro else [0]):
            expected.append(Vector2(1500*direction,380*lane))
            expected.append(Vector2(2150*direction,620*lane))
        for pool in impacts:
            if is_instance_valid(pool) and pool.DamagePerTick==4:
                expected.erase((pool.global_position-origin).round())
        check(ground_warnings==0 and indicators.is_empty() and explosions==0 and cannon_shots.size()==count
            and impacts.size()==2*count and expected.is_empty(),"two hops on each forward lane without preview "+label+str(expected))
    else:
        var expected = [Vector2.ZERO]
        if pro: expected.append_array([Vector2.LEFT*510,Vector2.RIGHT*510,Vector2.UP*510,Vector2.DOWN*510])
        for pool in impacts:
            if is_instance_valid(pool): expected.erase((pool.global_position-player.global_position).round())
        check(indicators.size()==1 and explosions==1 and impacts.size()==(5 if pro else 1)
            and expected.is_empty(), "one main impact and only empowered shots split "+label+str(expected))
    world.queue_free()
    await process_frame
    await physics_frame

func run():
    seed(735)
    node_added.connect(observe)
    await physics_frame
    await check_shared_cannon(false,false,false,1)
    await check_shared_cannon(false,true,false,-1)
    await check_shared_cannon(false,false,true,1)
    await check_shared_cannon(false,true,true,-1)
    await check_shared_cannon(true,true,false,1)
    await check_shared_cannon(true,true,true,1)
    print("[Turret] COMPLETE failures=", failures)
    quit(int(failures>0))
