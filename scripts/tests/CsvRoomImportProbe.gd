extends SceneTree

const Tool := preload("res://scripts/tools/HotelRoomCatalogCsv.gd")
const CSV := "res://data/room-import-probe.csv"
var checks := 0
var failed := false

func _initialize() -> void:
	call_deferred("_run")

func _check(condition: bool, message: String) -> void:
	if condition:
		checks += 1
		print("[CsvRoomImport] PASS " + message)
	else:
		failed = true
		push_error("[CsvRoomImport] FAIL " + message)

func _write(rows: Array, headers: Array = Tool.COLUMNS) -> void:
	var file := FileAccess.open(CSV, FileAccess.WRITE)
	file.store_csv_line(PackedStringArray(headers))
	for row in rows:
		file.store_csv_line(PackedStringArray(row))

func _catalog() -> Resource:
	return ResourceLoader.load(Tool.CATALOG_PATH, "", ResourceLoader.CACHE_MODE_IGNORE)

func _run() -> void:
	if ProjectSettings.get_setting("application/config/name") != "KurosCsvCheck" \
			or not ProjectSettings.globalize_path("res://").replace("\\", "/").contains("/.godot/csv-check/project-"):
		quit(1)
		return
	var paths := ["res://scenes/B_begin.tscn", "res://scenes/B_combat.tscn", "res://scenes/B_puzzle.tscn"]
	for path in paths:
		var node := Node2D.new()
		node.position = Vector2(24, 48)
		var scene := PackedScene.new()
		scene.pack(node)
		node.free()
		_check(ResourceSaver.save(scene, path) == OK, "create isolated scene " + path)
	var scene_bytes := FileAccess.get_file_as_bytes(paths[1])
	var original_catalog := _catalog()
	original_catalog.get("Rooms")[0].set_meta("csv_identity", "preserve-original-definition")
	_check(ResourceSaver.save(original_catalog, Tool.CATALOG_PATH) == OK, "existing definition has metadata not represented in CSV")
	var catalog_uid := ResourceUID.create_id()
	_check(ResourceSaver.set_uid(Tool.CATALOG_PATH, catalog_uid) == OK \
		and ResourceLoader.get_resource_uid(Tool.CATALOG_PATH) == catalog_uid, "fixture has a real catalog UID before import")
	var before := FileAccess.get_file_as_bytes(Tool.CATALOG_PATH)
	var uid := ResourceLoader.get_resource_uid(Tool.CATALOG_PATH)
	var existing := ["res://scenes/empty.tscn", "C", "Combat", "keep", "现有房更新", "", "Grid", ""]
	var begin := [paths[0], "B", "Begin", "", "入口", "", "Grid", ""]
	var combat := [paths[1], "B", "Combat", "test|branch", "战斗,房间", "", "Grid", ""]
	_write([begin, existing, combat])
	_check(Tool.import_rooms(CSV, Tool.CATALOG_PATH, true), "preflight accepts new B Grid scenes")
	_check(FileAccess.get_file_as_bytes(Tool.CATALOG_PATH) == before, "preflight leaves catalog bytes unchanged")
	_check(Tool.import_rooms(CSV), "mixed update and additions import")
	var rooms: Array = _catalog().get("Rooms")
	_check(rooms.size() == 3 and rooms[1].get("ElevatorPreviewName") == "现有房更新", "updates original room alongside two new entries")
	_check(rooms[0].get("ScenePath") == paths[0] and rooms[1].get("ScenePath") == existing[0] and rooms[2].get("ScenePath") == paths[1], "new and existing rooms interleave in CSV order")
	_check(rooms[0].get("FloorTheme") == "B" and rooms[0].get("RoomType") == 0 and rooms[0].get("LayoutKind") == 1, "new resource uses B Begin Grid fields")
	_check(rooms[2].get("RouteTags") == PackedStringArray(["test", "branch"]) and rooms[2].get("ElevatorPreviewName") == "战斗,房间", "new resource retains tags and quoted Chinese text")
	_check(ResourceLoader.get_resource_uid(Tool.CATALOG_PATH) == uid, "catalog UID retained")
	before = FileAccess.get_file_as_bytes(Tool.CATALOG_PATH)
	_check(Tool.import_rooms(CSV) and FileAccess.get_file_as_bytes(Tool.CATALOG_PATH) == before, "reimport is idempotent without duplicate entries or save")
	_write([combat, begin, existing])
	_check(Tool.import_rooms(CSV, Tool.CATALOG_PATH, true) and FileAccess.get_file_as_bytes(Tool.CATALOG_PATH) == before, "order-only preflight does not save")
	_check(Tool.import_rooms(CSV), "order-only import succeeds without field changes")
	rooms = _catalog().get("Rooms")
	_check(rooms[0].get("ScenePath") == paths[1] and rooms[1].get("ScenePath") == paths[0] and rooms[2].get("ScenePath") == existing[0], "order-only import persists CSV order")
	_check(rooms[2].get_meta("csv_identity") == "preserve-original-definition" and ResourceLoader.get_resource_uid(Tool.CATALOG_PATH) == uid, "reordering preserves original definition metadata and catalog UID")
	before = FileAccess.get_file_as_bytes(Tool.CATALOG_PATH)
	_check(Tool.import_rooms(CSV) and FileAccess.get_file_as_bytes(Tool.CATALOG_PATH) == before, "repeating reordered CSV does not save")
	_write([begin])
	_check(Tool.import_rooms(CSV), "partial order-only import succeeds")
	rooms = _catalog().get("Rooms")
	_check(rooms.size() == 3 and rooms[0].get("ScenePath") == paths[0] and rooms[1].get("ScenePath") == paths[1] and rooms[2].get("ScenePath") == existing[0], "omitted rooms retain their relative order at the tail")
	var exported := Tool.export_rows()
	_check(exported[1][0] == paths[0] and exported[2][0] == paths[1] and exported[3][0] == existing[0], "export follows reordered catalog")
	before = FileAccess.get_file_as_bytes(Tool.CATALOG_PATH)
	_write([])
	_check(Tool.import_rooms(CSV) and FileAccess.get_file_as_bytes(Tool.CATALOG_PATH) == before, "header-only CSV preserves every room without saving")
	_write([[paths[1], "B", "Combat", "", "部分更新", "", "Grid", ""]])
	_check(Tool.import_rooms(CSV) and _catalog().get("Rooms").size() == 3, "partial import preserves omitted rooms")
	before = FileAccess.get_file_as_bytes(Tool.CATALOG_PATH)
	var puzzle := [paths[2], "B", "Challenge", "", "谜题", "", "Grid", "Puzzle"]
	var invalid_cases := [
		["missing scene", ["res://scenes/missing.tscn", "B", "End", "", "", "", "Grid", ""]],
		["wrong resource type", ["res://resources/items/CsvProbe.tres", "B", "End", "", "", "", "Grid", ""]],
		["invalid type", [paths[0], "B", "Typo", "", "", "", "Grid", ""]],
		["invalid layout", [paths[0], "B", "Begin", "", "", "", "Typo", ""]],
		["invalid challenge kind", [paths[0], "B", "Challenge", "", "", "", "Grid", "Typo"]],
		["invalid icon", [paths[0], "B", "Begin", "", "", "res://missing.png", "Grid", ""]],
		["new embedded icon", [paths[2], "B", "Challenge", "", "", "@embedded", "Grid", "Puzzle"]],
		["duplicate new path", puzzle],
	]
	for test in invalid_cases:
		_write([existing, test[1]] if test[0] == "new embedded icon" else [existing, puzzle, test[1]])
		_check(not Tool.import_rooms(CSV) and FileAccess.get_file_as_bytes(Tool.CATALOG_PATH) == before,
			"reject " + test[0] + " before saving any updates or additions")
	var alias := ResourceUID.create_id()
	ResourceUID.add_id(alias, paths[2])
	_write([puzzle, [ResourceUID.id_to_text(alias), "B", "Challenge", "", "", "", "Grid", "Puzzle"]])
	_check(not Tool.import_rooms(CSV) and FileAccess.get_file_as_bytes(Tool.CATALOG_PATH) == before, "UID and path aliases cannot duplicate a new room")
	ResourceUID.remove_id(alias)
	_write([puzzle])
	_check(Tool.import_rooms(CSV) and _catalog().get("Rooms")[0].get("ChallengeKind") == 1, "new Puzzle challenge persists its subtype at CSV position")
	var rows := Tool.export_rows()
	_check(rows.size() == 5 and rows[1][7] == "Puzzle", "new entries appear in normal export with layout and subtype")
	_check(FileAccess.get_file_as_bytes(paths[1]) == scene_bytes, "import never changes scene transforms or contents")
	# 旧表兼容：新行缺少布局/子类型列时使用 RoomDefinition 默认值。
	var empty_catalog: Resource = load("res://scripts/systems/stage/RoomCatalog.cs").new()
	var empty_path := "res://resources/stages/empty_catalog.tres"
	_check(ResourceSaver.save(empty_catalog, empty_path) == OK, "create empty catalog fixture")
	_write([[paths[0], "B", "Begin", "", "", ""]], Tool.COLUMNS.slice(0, 6))
	_check(Tool.import_rooms(CSV, empty_path), "first row can populate an empty catalog")
	var first: Resource = ResourceLoader.load(empty_path, "", ResourceLoader.CACHE_MODE_IGNORE).get("Rooms")[0]
	_check(first.get("LayoutKind") == 0 and first.get("ChallengeKind") == 0, "legacy new row defaults to Linear and Combat")
	print("[CsvRoomImport] COMPLETE %d checks" % checks)
	quit(1 if failed else 0)
