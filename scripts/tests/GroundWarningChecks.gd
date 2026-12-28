extends SceneTree
## 只实例化指示器。--fixed-fps 60，传入 --capture=目录 保存四形状对照图。
const WARNING = preload("res://resources/effects/GroundWarning.tscn")
var viewport := SubViewport.new()
var failures := 0

func _initialize():
    run.call_deferred()

func check(ok: bool, label: String):
    print("[Indicator] ", "ok " if ok else "FAIL ", label)
    if not ok: failures += 1

func spawn(host, label, pos, shape):
    var instance = WARNING.instantiate()
    instance.name = label
    instance.position = pos
    instance.Kind = shape
    instance.Progress = .64
    host.add_child(instance)
    return instance

func frame() -> Image:
    await process_frame
    await RenderingServer.frame_post_draw
    return viewport.get_texture().get_image()

func painted(image: Image, item: Node2D, x: float, y: float) -> bool:
    var p := Vector2i(item.to_global(Vector2(x, y)))
    return image.get_pixelv(p).r > image.get_pixel(0, 0).r + .05

func has_yellow(image: Image) -> bool:
    for y in range(0, image.get_height(), 5):
        for x in range(0, image.get_width(), 5):
            var pixel := image.get_pixel(x, y)
            if pixel.r > .75 and pixel.g > .55 and pixel.b < .55: return true
    return false

# 以起手静态底色为参照，采样扇面内部的红色增量，避免把轮廓或黄色线当成扩散。
func red_gain(image: Image, base: Image, origin: Vector2, from_x: int, end_x: int) -> float:
    var total := 0.0
    var pixels := 0
    for x in range(from_x, end_x, 4):
        for y in [-36, -18, 0, 18, 36]:
            var point := Vector2i(origin) + Vector2i(x, y)
            var c := image.get_pixelv(point) - base.get_pixelv(point)
            total += c.r - c.g
            pixels += 1
    return total / pixels

func run():
    viewport.size = Vector2i(1600, 960)
    viewport.disable_3d = true
    viewport.render_target_update_mode = SubViewport.UPDATE_ALWAYS
    root.add_child(viewport)
    var backdrop := ColorRect.new()
    backdrop.color = Color("18212f")
    backdrop.size = viewport.size
    viewport.add_child(backdrop)
    var host := Node2D.new()
    host.position = Vector2(904, 242)
    viewport.add_child(host)
    var sector = spawn(viewport, "Sweep", Vector2(128, 242), 0)
    sector.AngleDegrees = 76
    sector.Radius = 490
    var band = spawn(host, "Span", Vector2.ZERO, 1)
    band.Size = Vector2(568, 320)
    check(band.get("FrontIrregularity") == 0.0, "front distortion defaults off")
    var disc = spawn(viewport, "Disc", Vector2(400, 712), 2)
    disc.Radius = 246
    var path = spawn(viewport, "Trail", Vector2(904, 802), 3)
    path.Bend = Vector2(275, -206)
    path.EndPoint = Vector2(568, -82)
    check(is_equal_approx(sector.DepthRatio, .7) and is_equal_approx(disc.DepthRatio, .7),
        "sector and disc start with the same projected depth")
    var rendered := DisplayServer.get_name() != "headless"
    var preview: Image
    if rendered:
        preview = await frame()
        for option in OS.get_cmdline_user_args():
            if option.begins_with("--capture="):
                check(preview.save_png(option.trim_prefix("--capture=").path_join("GroundWarning.png")) == OK, "four shapes captured")
        check(not has_yellow(preview), "all four shapes have no yellow arrows or bars")
        check(painted(preview, sector, 225, 94) and not painted(preview, sector, 225, 154)
            and painted(preview, sector, 420, 145) and not painted(preview, sector, 420, 205)
            and not painted(preview, sector, 520, 0), "sector projects both angle and radial edge")
        check(painted(preview, band, 510, -135) and not painted(preview, band, 510, -180)
            and not painted(preview, band, -30, 0), "rectangle starts at its origin")
        check(painted(preview, disc, -220, 0) and painted(preview, disc, 0, 150)
            and not painted(preview, disc, 0, 195), "disc has projected depth")
        check(painted(preview, path, 137, -103) and painted(preview, path, 422, -144)
            and not painted(preview, path, 275, -40), "both path segments follow the bend")
        for ticks in [5, 10]:
            for i in ticks: await physics_frame
            var later := await frame()
            check(preview.get_data() == later.get_data(), "held progress has stable light over %d more ticks" % ticks)
        band.set("FrontIrregularity", 1.0)
        var organic := await frame()
        var span := Rect2i(904,82,568,320)
        check(organic.get_region(span).get_data() != preview.get_region(span).get_data()
            and organic.get_region(Rect2i(0,0,800,960)).get_data() == preview.get_region(Rect2i(0,0,800,960)).get_data(),
            "irregular front changes only its own footprint")
        check(not painted(organic,band,580,0) and not painted(organic,band,315,170),
            "irregular paint stays inside the warning outline")
        for i in 8: await physics_frame
        var held := await frame()
        check(held.get_data() == organic.get_data(), "held irregular front and texture do not flicker")
        band.set("FrontIrregularity", 0.0)

    sector.Progress = 0
    check(is_equal_approx(disc.Progress, .64) and disc.Radius == 246, "instances keep separate parameters")
    if rendered:
        var changed := await frame()
        var left := Rect2i(0,0,800,480)
        var right := Rect2i(800,0,800,480)
        check(preview.get_region(left).get_data() != changed.get_region(left).get_data()
            and preview.get_region(right).get_data() == changed.get_region(right).get_data(),
            "charge repaints without changing a sibling")
        sector.Progress = .36
        var early := await frame()
        sector.Progress = 1
        var late := await frame()
        var near := red_gain(early, changed, sector.position, 96, 164)
        var far := red_gain(preview, changed, sector.position, 228, 291)
        check(near > .05 and red_gain(early, changed, sector.position, 228, 291) < .02,
            "red fan first fills the near surface")
        check(far > .05 and absf(red_gain(late, changed, sector.position, 228, 291)) < .02,
            "red fan reaches farther ground and fades at the edge")
        print("[Indicator] near/far gains ", [near,far])
        # 其他技能可改色，扩散前缘不能混入 Cannon 的红色。
        var initial_tint: Color = sector.Tint
        sector.Tint = Color.BLUE
        sector.Progress = .64
        var recolored := await frame()
        var lip := recolored.get_pixelv(Vector2i(sector.to_global(Vector2(310, 0))))
        check(lip.b > .75 and lip.r < .08, "the moving arc uses only the configured tint " + str(lip))
        sector.Tint = initial_tint
        sector.Progress = 1
    host.rotation = .3
    host.scale = Vector2(1.5, .65)
    host.position = Vector2(1190, 242)
    band.Kind = 2
    band.Radius = 110
    sector.Radius = 300
    sector.AngleDegrees = 118
    sector.DepthRatio = 1
    disc.DepthRatio = .4
    check(band.Kind == 2 and sector.Kind == 0 and path.Kind == 3, "shape can change in place")
    if rendered:
        var edited := await frame()
        check(painted(edited, band, -95, 0) and not painted(edited, band, 0, 135)
            and not painted(edited, band, 170, 0), "redraw respects transformed parent and clears old rectangle")
        check(painted(edited, sector, 150, 175) and not painted(edited, sector, 410, 126),
            "editing radius and angle redraws the sector")
        check(painted(edited, disc, 0, 80) and not painted(edited, disc, 0, 130)
            and painted(edited, disc, 220, 0), "depth ratio can change independently")
        sector.DepthRatio = .4
        sector.ProjectOutline = false
        var locked := await frame()
        check(painted(locked, sector, 150, 175) and not painted(locked, sector, 330, 0),
            "an existing ground footprint is not compressed twice")
    viewport.queue_free()
    await process_frame
    await process_frame
    check(not is_instance_valid(band) and not is_instance_valid(sector), "unload while charging")
    print("[Indicator] COMPLETE failures=", failures)
    quit(int(failures > 0))
