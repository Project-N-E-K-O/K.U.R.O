extends SceneTree
## 使用渲染器运行 --fixed-fps 60 --script res://scripts/tests/AssistJarIndicatorProbe.gd
## 在实际生成回调处接入，手动推进攻击的时间，不依赖寻路和战斗随机数。
var failures := 0

func _initialize() -> void:
	run.call_deferred()

func check(ok: bool, message: String) -> void:
	if not ok:
		failures += 1
		push_error(message)

func capture(gauge: Node2D, file: String) -> int:
	await RenderingServer.frame_post_draw
	var image := root.get_texture().get_image()
	var point := Vector2i(gauge.position * Vector2(image.get_size()) / root.get_visible_rect().size)
	var crop := image.get_region(Rect2i(point - Vector2i(45,45), Vector2i(90,90)))
	crop.save_png("res://.godot/jar-gauge-check/" + file + ".png")
	# 只数绿色进度环，排除中央黄色图标和箭头。
	var count := 0
	for y in range(90):
		for x in range(90):
			var radius := Vector2(x - 45, y - 45).length() / gauge.scale.x
			if radius < 23 or radius > 31: continue
			var pixel := crop.get_pixel(x,y)
			if pixel.g > .7 and pixel.g > pixel.r + .12: count += 1
	return count

func run() -> void:
	DirAccess.make_dir_recursive_absolute(ProjectSettings.globalize_path("res://.godot/jar-gauge-check"))
	var host := Node2D.new()
	root.add_child(host)
	host.rotation = .3
	host.scale = Vector2(1.2,.9)
	var size := root.get_visible_rect().size
	var center := size / 2
	for kind in ["Cannon","MachineGun"]:
		var enemy = load("res://scenes/actors/characters/Enemy_F1_rogueAI_"+kind+".tscn").instantiate()
		var attack = enemy.find_child("JarAssistAttack",true,false)
		attack.get_parent().remove_child(attack)
		attack.name = "RenamedAttack"
		host.add_child(attack)
		attack.Initialize(enemy)
		attack.set_process(false)
		var jar = attack.Effects[0].Scene.instantiate()
		jar.name = "RenamedJar"
		host.add_child(jar)
		jar.global_position += center + Vector2(size.x,0) - jar.get_node("IndicatorAnchor").global_position
		attack.OnAttackEffectSpawned(jar,attack.Effects[0])
		var layer = attack.find_child("JarAssistIndicatorLayer",true,false)
		var gauge = layer.get_child(0)
		check(gauge.visible and gauge.position.x > center.x and is_equal_approx(gauge.position.y,center.y), "right edge")
		check(gauge.FrameIrregularity > 0 and gauge.Icon != null, "ink and icon")
		var full := await capture(gauge,kind+"0")
		jar.global_position -= Vector2(size.x,0)
		attack._Process(attack.AssistSeconds * .25)
		check(not gauge.visible, "hide on screen")
		jar.global_position += Vector2(size.x,0)
		attack._Process(attack.AssistSeconds * .25)
		check(gauge.visible, "resume offscreen")
		var half := await capture(gauge,kind+"1")
		attack._Process(attack.AssistSeconds * .25)
		var quarter := await capture(gauge,kind+"2")
		print("[JarGauge] ",kind," ring pixels ",[full,half,quarter])
		check(full > 0 and abs(half * 2 - full) < full * .15 and abs(quarter * 4 - full) < full * .2, "remaining time drives ring")
		if kind == "Cannon":
			attack.CancelAssist()
		else:
			attack._Process(attack.AssistSeconds * .25)
		check(not layer.visible, "hide immediately on cancellation or completion")
		await process_frame
		await process_frame
		check(not is_instance_valid(layer), "release layer")
		attack.free()
		enemy.free()
	host.free()
	print("[JarGauge] COMPLETE failures=", failures)
	quit(int(failures > 0))
