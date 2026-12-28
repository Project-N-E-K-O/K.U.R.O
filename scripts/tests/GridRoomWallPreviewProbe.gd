extends SceneTree
## 构建后用独立用户数据目录运行 --headless --script res://scripts/tests/GridRoomWallPreviewProbe.gd。
## 逐个切入实际内容场景，覆盖派生房间重写生命周期方法的情况。

const PREVIEW := preload("res://scenes/environments/GridRoomWallPreview.tscn")
const GRID := 1
const STRUCTURAL := [0, 5, 6, 7, 8, 9] # RoomType 的首尾与 Boss 结构房
var failures := 0

func _initialize() -> void:
	_run.call_deferred()

func _check(ok: bool, message: String) -> void:
	if not ok:
		failures += 1
		push_error("[WallPreview] " + message)

func _previews(room: Node) -> Array:
	return room.get_children(true).filter(func(child): return child.scene_file_path == PREVIEW.resource_path)

func _run() -> void:
	var config := PREVIEW.instantiate()
	var count := 0
	var previous: Node
	for definition in config.Catalog.Rooms:
		if definition.LayoutKind != GRID or definition.RoomType in STRUCTURAL or not config.Floors.has(definition.FloorTheme):
			continue
		var path: String = definition.ScenePath
		var packed := load(path) as PackedScene
		if not packed:
			_check(false, path + " 加载失败")
			continue
		var content := packed.instantiate()
		_check(_previews(content).is_empty() and not content.has_node("WallPreview"), path + " 打包了预览")
		content.free()
		if change_scene_to_packed(packed) != OK:
			_check(false, path + " 切换失败")
			continue
		await scene_changed
		_check(not is_instance_valid(previous), path + " 上间房的预览未释放")
		var previews := _previews(current_scene)
		_check(previews.size() == 1, path + " 独立运行时应恰有一个预览")
		if previews.size() != 1:
			continue
		previous = previews.front()
		var cells: Vector2i = current_scene.get("Footprint")
		_check(previous.owner == null and not current_scene.get_children().has(previous), path + " 预览应为临时内部节点")
		_check(previous.get_child_count() == cells.x + 2 * cells.y, path + " 三面外墙段数错误")
		_check(previous.find_children("*", "StaticBody2D", true, false).is_empty(), path + " 预览增加了实体墙")
		var enabled: bool = config.Floors[definition.FloorTheme].AmbientLighting != null
		var lighting := get_nodes_in_group("ambient_lighting")
		_check(lighting.size() == int(enabled), path + " 单房运行时应沿用楼层环境光开关")
		if enabled and lighting.size() == 1:
			var system := lighting.front() as Node
			_check(system.owner == null and current_scene.is_ancestor_of(system) and system.get_child_count() == 1,
				path + " 单房暗幕应由当前房间临时持有")
		count += 1
	config.free()
	unload_current_scene()
	await process_frame
	_check(not is_instance_valid(previous) and count > 0, "检查房间数量或末间房释放失败")
	print("[WallPreview] rooms=", count, " failures=", failures)
	quit(1 if failures else 0)
