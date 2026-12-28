extends "res://scripts/tests/RogueCannonChecks.gd"
## --fixed-fps 60，罐前起步后只写输入。六条传送带、家具、伤害、受击和移动状态均正常运行。

var charge

func observe(node):
    super.observe(node)
    if node.scene_file_path.ends_with("/EnergyOrbCharge.tscn"): charge = node

func release_inputs():
    stop_inputs()
    Input.action_release("dash")

func place_camera(x):
    if captures.is_empty(): return
    var camera = root.get_camera_2d()
    var bounds = room.get_node("AreaSize/CollisionShape2D")
    var edges = bounds.transform * bounds.shape.get_rect()
    var half_width: float = root.get_visible_rect().size.x / (2 * camera.zoom.x)
    camera.global_position = room.to_global(Vector2(clampf(x, edges.position.x + half_width,
        edges.end.x - half_width),830))

func capture(label):
    if captures.is_empty(): return
    await RenderingServer.frame_post_draw
    var frame := root.get_texture().get_image()
    check(frame.save_png(captures.path_join(label + ".png")) == OK, label + " captured")
    # 采样地板实拍，确保颜色确实盖过传送带，同时保留未淹没的退路。
    var red := 0
    var green := 0
    var gold := 0
    var screen := Rect2i(Vector2i.ZERO, frame.get_size())
    for x in range(-3000,2300,45):
        for y in range(250,2000,45):
            var pixel := Vector2i(room.get_global_transform_with_canvas() * Vector2(x,y))
            if not screen.has_point(pixel): continue
            var color := frame.get_pixelv(pixel)
            if color.r > color.g + .10 and color.r > color.b + .1: red += 1
            if color.g > color.r + .15 and color.g > color.b + .13: green += 1
            if color.r > .85 and color.g > .65 and color.b < .51: gold += 1
    match label:
        "CannonFloodCharge": check(red > 1000 and gold < 12, "red warning area without gold guide arrows")
        "CannonFloodAdvance": check(red > 500 and green > 500, "readable wave front and remaining route")
        "CannonFloodFull": check(green > 1200, "visible liquid on the belts")

func prepare_flood(with_impact := true):
    setup()
    if not with_impact: room.get_node("CannonSalvoTargets").FloodImpact = null
    player.get_node("StateMachine").process_mode = Node.PROCESS_MODE_INHERIT
    player.global_position = room.to_global(Vector2(2700,980))
    await wait_for_salvo()
    player.global_position = jar.global_position + Vector2(310,0)
    jar.TakeDamage(300.0)
    for tick in 120:
        await physics_frame
        if wave(): return wave()
    check(false, "first shell starts flood")
    return null

func retreat():
    var wave = await prepare_flood()
    if not wave:
        await clear_room()
        return
    var targets = room.get_node("CannonSalvoTargets")
    var safe_x: float = targets.FloodLimit.global_position.x
    var impact = targets.FloodImpact
    check(is_instance_valid(impact) and wave.global_position.distance_to(impact.global_position) < 1
        and impact.global_position.x > jar.global_position.x, "wave starts at configured point in front of jar")
    var hp = player.CurrentHealth
    var release := -1
    var landed := -1
    var muzzle = guard.get_node("VisualGroup/SpineSprite/SpineBoneNode2/Marker2D")
    var origin := Vector2.ZERO
    var harmless := true
    var safe := -1
    var fell := false
    var corrected := false
    var ahead := true
    var full := false
    for t in 540:
        await physics_frame
        if not is_instance_valid(wave): break
        var p: Vector2 = room.to_local(player.global_position)
        place_camera(p.x)
        fell = fell or player.IsFalling
        corrected = corrected or player.velocity.y < -500
        if wave.IsReleased and release < 0:
            release = t
            origin = muzzle.global_position
            check(cannon_shots.size() == 1 and is_instance_valid(cannon_shots[0])
                and cannon_shots[0].global_position.distance_to(origin) < 10,
                "single flood orb leaves the muzzle")
            check(cannon_shots.size() == 1 and is_instance_valid(cannon_shots[0])
                and cannon_shots[0].scale.is_equal_approx(Vector2.ONE), "fired orb keeps its original size")
        if release >= 0 and t == release + 10:
            check(cannon_shots.size() == 1 and is_instance_valid(cannon_shots[0])
                and cannon_shots[0].global_position.distance_to(origin.lerp(wave.global_position, .5))
                    < origin.distance_to(wave.global_position) * .08, "orb travels straight to impact")
        if landed < 0 and not wave.IsDangerous:
            harmless = harmless and wave.Progress == 0 and not wave.Covers(wave.global_position)
        if wave.IsDangerous:
            if landed < 0:
                landed = t
                check(cannon_shots.size() == 1 and not is_instance_valid(cannon_shots[0])
                    and wave.Covers(wave.global_position), "impact creates a wave at the orb landing point")
            ahead = ahead and wave.FrontPosition.x < player.global_position.x
            if wave.Progress >= 1 and not full:
                full = true
                check(wave.Covers(jar.global_position - Vector2(290,0)), "no refuge behind jar")
                check(wave.Covers(room.get_node("CannonSalvoTargets/EntrySide").global_position), "last belt flooded")
                check(not wave.Covers(player.global_position), "safety strip remains dry at peak")
                capture("CannonFloodFull")
        if player.global_position.x >= safe_x + 180:
            if safe < 0: safe = t
            release_inputs()
        elif t >= 22:
            Input.action_press("run")
            Input.action_press("move_right")
            if p.y > 730 and p.x < 1700: Input.action_press("move_forward")
            else: Input.action_release("move_forward")
        if t == 58:
            check(is_instance_valid(charge) and charge.FollowAnchor == muzzle and cannon_shots.is_empty(),
                "orb charges before release")
            check(is_instance_valid(charge) and charge.get_node("Orb").is_visible_in_tree()
                and charge.scale.is_equal_approx(Vector2(2, 2)), "double-sized flood charge on muzzle")
            capture("CannonFloodCharge")
        if t == 94: capture("CannonFloodChargeLate")
        if t == landed + 126 and landed >= 0: capture("CannonFloodAdvance")
    release_inputs()
    print("[Flood] release, landing, safety, final position ",[release,landed,safe,room.to_local(player.global_position)])
    check(release >= 148 and release <= 151, "2.5 s warning before launch")
    check(harmless and landed - release in range(18,21), "no wave or damage until 0.3 s flight ends")
    check(cannon_shots.size() == 1 and indicators.is_empty() and impacts.is_empty() and explosions == 0,
        "one flood orb without secondary warning, blast or pool")
    check(safe >= 0 and safe < landed + 300 and corrected and not fell, "real run corrects downhill drift and reaches safety")
    check(ahead and player.CurrentHealth == hp, "running ahead takes no damage")
    check(full and not is_instance_valid(wave), "liquid holds briefly then fully recedes")
    await clear_room()

# 直接寻找两侧受击边缘，核对实拍的线内外颜色，避开局部玩家及家具遮挡。
func sample_front(flood, label):
    if not captures.is_empty():
        place_camera(room.to_local(flood.global_position).x)
        await RenderingServer.frame_post_draw
    var frame := root.get_texture().get_image() if not captures.is_empty() else null
    if frame: frame.save_png(captures.path_join(label + ".png"))
    var sides := {}
    for side in [-1,1]:
        var positions := []
        var matches := 0
        for y in range(-800,801,100):
            var low := 0.0
            var high := 2400.0
            for i in 11:
                var x := (low + high) * .5
                if flood.Covers(flood.to_global(Vector2(x * side, y))): low = x
                else: high = x
            positions.append(roundi(low))
            if not frame: continue
            var canvas: Transform2D = flood.get_global_transform_with_canvas()
            var a := Vector2i(canvas * Vector2((low - 65) * side, y))
            var b := Vector2i(canvas * Vector2((low + 65) * side, y))
            if not Rect2i(Vector2i.ZERO, frame.get_size()).has_point(b): continue
            var wet := frame.get_pixelv(a)
            var dry := frame.get_pixelv(b)
            if wet.g > wet.b + .1 and dry.r > dry.g + .08: matches += 1
        sides[side] = positions
        if frame: check(matches >= 11, "%s rendered liquid bounds agree with hits on side %d, rows %d"%[label,side,matches])
    return sides

# 峰高基准取强起伏档，调低关卡预设时仍验证同一变形能力。常规实战直接使用场景值。
func check_strong_front():
    var flood = await prepare_flood()
    if not flood:
        await clear_room()
        return
    flood.Warning.FrontIrregularity = .92
    await frames(264)
    if not is_instance_valid(flood) or not flood.IsDangerous:
        check(false, "strong wave reaches the sampled expansion phase")
        await clear_room()
        return
    var sides = await sample_front(flood, "CannonFloodStrongSides")
    for side in [-1,1]:
        var positions: Array = sides[side]
        var bends := 0
        for i in range(2, positions.size()-2):
            if positions[i] > max(positions[i-2], positions[i+2]) + 50: bends += 1
        check(bends >= 2, "liquid has distinct advancing lobes on side %d "%side + str(positions))
    var different := 0
    for i in sides[-1].size():
        if absf(sides[-1][i] - sides[1][i]) > 60: different += 1
    check(different >= 5, "the two wave fronts have different contours")
    await clear_room()

func stay_for_hit():
    var wave = await prepare_flood()
    if not wave:
        await clear_room()
        return
    var hp = player.CurrentHealth
    var first := -1
    var first_pos := Vector2.ZERO
    var initial_push := 0.0
    var rise := 0.0
    var hits := 0
    var tick_count := 0
    var dashing := false
    var dash_request := -1
    var last_state := ""
    var drift := 0.0
    var previous: Vector2 = player.global_position
    for t in 530:
        await physics_frame
        if not is_instance_valid(wave): break
        place_camera(room.to_local(player.global_position).x)
        if t == 159: capture("CannonFloodOrb")
        if t == 180: capture("CannonFloodImpact")
        if t == 263 and not captures.is_empty(): sample_front(wave, "CannonFloodSides")
        tick_count = wave.DamageTicks
        var state: String = player.StateMachine.CurrentState.name
        if state == "Hit" and last_state != state: hits += 1
        if tick_count > 0 and first < 0:
            first = t
            first_pos = player.global_position
            capture("CannonFloodHit")
        if first >= 0:
            if t == first + 21: initial_push = player.global_position.x - first_pos.x
            if t > first + 23 and player.global_position.y > 580:
                Input.action_press("move_forward")
                Input.action_press("run")
            else: Input.action_release("move_forward")
            if state == "Run" and wave.Covers(previous) and player.velocity.x == 0:
                drift += player.global_position.x - previous.x
            if state == "Run": rise = maxf(rise,first_pos.y-player.global_position.y)
            if dash_request < 0 and tick_count >= 2 and state == "Run":
                dash_request = t
                Input.action_press("dash")
            if dash_request >= 0 and t == dash_request + 3: Input.action_release("dash")
            if state == "Dash" and wave.IsDangerous: dashing = true
        last_state = state
        previous = player.global_position
    release_inputs()
    print("[Flood] hit frame, impact, ticks, hit states, rise, drift ",[first,initial_push,tick_count,hits,rise,drift])
    check(first in range(168,175) and initial_push > 300, "only the advancing wave pushes the player toward entry")
    check(tick_count >= 2 and hp-player.CurrentHealth > 15 and hits == 1, "continued damage without repeated hit stun")
    check(rise > 100 and drift > 120, "can steer across the continuing current")
    check(dashing, "dash remains usable during the flood")
    check(jar.CurrentHealth == 310, "liquid does not damage the jar")
    await clear_room()

# 入口线为横坐标零点。固定镜头下取地面色差的中位数，排除家具和传送带接缝。
func edge_red(frame: Image, offset: float, span := 650, center_y := 0) -> float:
    var boundary = room.get_node("CannonSalvoTargets").FloodLimit
    var samples := PackedFloat32Array()
    for y in range(-span, span + 1, 25):
        var point := Vector2i(boundary.get_global_transform_with_canvas() * Vector2(offset, y + center_y))
        if Rect2i(Vector2i.ZERO, frame.get_size()).has_point(point):
            var color := frame.get_pixelv(point)
            samples.append(color.r - color.g)
    samples.sort()
    return samples[samples.size()/2] if not samples.is_empty() else INF

# 纵深压缩后，上下两侧的弧光均应落后于中线。按实拍最红处比较，避免复写着色器。
func check_perspective(frame, center):
    var peaks := []
    for y in [0, -800, 800, -280, 280]:
        var strength := 0.0
        var x := 0
        for dx in range(-680, 281, 4):
            var red := edge_red(frame, center + dx, 50, y)
            if red > strength:
                strength = red
                x = dx
        peaks.append(x)
    check(peaks[0] - maxi(peaks[1], peaks[2]) > 200, "projected red arc on both sides " + str(peaks))
    check(abs(peaks[3] - peaks[4]) > 110, "red advance has distinct bends across the floor")

func sample_charge(history, arcs, tick):
    await RenderingServer.frame_post_draw
    var frame := root.get_texture().get_image()
    history.append(edge_red(frame, -90))
    if tick in [5, 55, 95, 135]:
        check(history.back() > .10 and absf(edge_red(frame, 90)) < .05
            and edge_red(frame, -10) > history.back() + .08,
            "stationary flood outline at entrance during charge " + str(tick))
        # 从实际落点向入口取 55、95 帧的预计弧面。允许采样有少量帧差。
        var targets = room.get_node("CannonSalvoTargets")
        var axis: float = targets.FloodLimit.global_position.x - targets.FloodImpact.global_position.x
        for arrival in arcs:
            var peak := 0.0
            var x: float = -axis * (1 - arrival / 150.0)
            if tick == 55 and arrival == tick: check_perspective(frame, x)
            for dx in range(-140, 141, 4):
                peak = maxf(peak, edge_red(frame, x+dx, 150))
            arcs[arrival].append(peak)

func check_detached_wave():
    var flood = await prepare_flood()
    if not flood:
        await clear_room()
        return
    var history := []
    var arcs := {55: [], 95: []}
    for t in 156:
        if not captures.is_empty() and t < 145 and t % 10 == 5: sample_charge(history, arcs, t)
        await physics_frame
    if not captures.is_empty():
        var stable := history.size() == 14
        for i in range(1, history.size()):
            stable = stable and history[i] >= history[i-1] - .025
        check(stable, "no periodic flicker through 2.5s charge " + str([history.min(), history.max()]))
        for arrival in arcs:
            var readings: Array = arcs[arrival]
            var peak := 1 if arrival == 55 else 2
            check(readings.size() == 4 and readings[peak] > maxf(readings[peak-1], readings[peak+1]) + .08,
                "red arc advances from impact and fades at " + str(arrival) + " " + str(readings))
    var start: Vector2 = player.global_position
    var hp = player.CurrentHealth
    check(flood.IsReleased and not flood.IsDangerous and not is_instance_valid(charge)
        and cannon_shots.size() == 1 and is_instance_valid(cannon_shots[0]),
        "guard removed between launch and impact")
    guard.queue_free()
    player.StartHitInvincibility(.65)
    await frames(28)
    check(is_instance_valid(flood) and flood.Covers(start) and flood.DamageTicks == 0
        and player.CurrentHealth == hp and player.global_position.distance_to(start) < 1,
        "invulnerability prevents both damage and water movement")
    await frames(46)
    check(is_instance_valid(flood) and flood.DamageTicks == 1 and player.CurrentHealth < hp
        and player.global_position.x > start.x + 300, "released wave still hits after guard removal")
    await clear_room()

func check_cleared_orb():
    var flood = await prepare_flood(false)
    if flood:
        check(flood.global_position.distance_to(jar.global_position) < 1, "missing impact marker uses jar anchor")
        var hp = player.CurrentHealth
        await frames(156)
        if cannon_shots.size() == 1 and is_instance_valid(cannon_shots[0]): cannon_shots[0].queue_free()
        await frames(48)
        check(cannon_shots.size() == 1 and wave() == null and player.CurrentHealth == hp,
            "clearing an airborne orb frees its warning without a delayed wave")
    await clear_room()

func check_second_warning():
    setup()
    var boss = add_core()
    var inside = room.to_global(Vector2(2600,1000))
    player.global_position = inside
    await wait_for_salvo()
    check(is_instance_valid(charge) and charge.scale.is_equal_approx(Vector2.ONE),
        "regular salvo keeps its original charge size")
    jar.TakeDamage(300.0)
    await frames(27)
    jar.TakeDamage(300.0)
    var first = wave()
    for i in 650:
        await physics_frame
        if wave()!=null and wave()!=first: break
    await frames(40)
    check(wave()!=null and wave()!=first and not wave().IsReleased, "second shell is charging")
    check(is_instance_valid(charge) and charge.scale.is_equal_approx(Vector2(2, 2)),
        "second shell receives the same double-sized charge")
    player.global_position = boss.global_position
    await frames(30)
    check(wave()==null, "the second warning clears on exit")
    player.global_position = inside
    var warned := -1
    var fired := -1
    for i in 350:
        await physics_frame
        if wave()==null: continue
        if warned<0: warned=i
        if wave().IsReleased:
            fired=i
            break
    check(warned>=0 and fired-warned in range(149,152), "second warning restarts fully and can fire after reentry")
    await clear_room()

func run():
    seed(735)
    for option in OS.get_cmdline_user_args():
        if option.begins_with("--capture="): captures = option.trim_prefix("--capture=")
    node_added.connect(observe)
    await physics_frame
    await retreat()
    await stay_for_hit()
    await check_detached_wave()
    await check_cleared_orb()
    await check_second_warning()
    await check_strong_front()
    print("[Cannon] COMPLETE failures=",failures)
    quit(int(failures>0))
