@tool
extends RefCounted

## ExportCsv.gd — 资源数据导出工具
## 将 resources/ 目录下的 .tres 文件导出为 data/*.csv
##
## 由 RunCsv.gd / RunCsvEditor.gd 调用，不自行启动引擎。

# ── 源目录 ─────────────────────────────────────────────────────────────────────
const ITEMS_DIR  := "res://resources/items"
const SKILLS_DIR := "res://resources/items/skills"
const LOOT_DIR   := "res://resources/loot"
const CHAR_DIR  := "res://scenes/actors/characters"

# ── 输出路径 ───────────────────────────────────────────────────────────────────
const OUT_ITEMS  := "res://data/items.csv"
const OUT_CHARACTERS := "res://data/characters.csv"
const OUT_SKILLS := "res://data/skills.csv"
const OUT_LOOT   := "res://data/loot.csv"
const RoomCatalogCsv := preload("res://scripts/tools/HotelRoomCatalogCsv.gd")
const BASE_FILES := ["items.csv", "skills.csv", "loot.csv", "characters.csv"]
const REWARD_FILES := ["rewards.csv", "shop_offers.csv", "chest_rewards.csv", "chest_profiles.csv"]
var _directory := "res://data"
var _failed := false

# ══════════════════════════════════════════════════════════════════════════════
#  入口
# ══════════════════════════════════════════════════════════════════════════════

static func files_for_scope(scope: String) -> Array:
	match scope:
		"base": return BASE_FILES.duplicate()
		"rooms": return ["hotel_room_catalog.csv"]
		"rewards": return REWARD_FILES.duplicate()
		"all": return BASE_FILES + ["hotel_room_catalog.csv"] + REWARD_FILES
	return []

func export_data(scope: String = "all", directory: String = "res://data") -> bool:
	var files := files_for_scope(scope)
	if files.is_empty(): return false
	_directory = directory
	_failed = false
	if DirAccess.make_dir_recursive_absolute(ProjectSettings.globalize_path(directory)) != OK:
		push_error("[ExportCsv] Cannot create directory: " + directory)
		return false
	for filename in files:
		var pending := ProjectSettings.globalize_path(directory.path_join(filename + ".tmp"))
		if FileAccess.file_exists(pending) and DirAccess.remove_absolute(pending) != OK:
			push_error("[ExportCsv] Cannot clear previous temporary file: " + pending)
			return false
	print("[ExportCsv] Starting export...")
	if scope in ["all", "rewards"]:
		var reward_tool: RefCounted = load("res://scripts/tools/RewardCatalogCsv.cs").new()
		if not reward_tool.ExportData(directory, ".tmp"): return false
	if scope in ["all", "rooms"]:
		var rooms := RoomCatalogCsv.export_rows()
		if rooms.is_empty() or not _write_csv(RoomCatalogCsv.CSV_PATH, rooms): return false
		print("[ExportCsv] hotel_room_catalog.csv -> %d rows" % (rooms.size() - 1))
	if scope in ["all", "base"]:
		_export_items()
		_export_skills()
		_export_loot()
		_export_characters()
	if _failed: return false
	# 所有表生成成功后才替换目标CSV；不再依赖某个启动脚本重命名。
	for filename in files:
		if not FileAccess.file_exists(directory.path_join(filename + ".tmp")): return false
	for filename in files:
		var path := ProjectSettings.globalize_path(directory.path_join(filename))
		if DirAccess.rename_absolute(path + ".tmp", path) != OK:
			push_error("[ExportCsv] Cannot replace CSV: " + path)
			return false
	print("[ExportCsv] Completed %d tables (%s)." % [files.size(), scope])
	return true
# ══════════════════════════════════════════════════════════════════════════════
#  ITEMS  (resources/items/*.tres  →  ItemDefinition)
# ══════════════════════════════════════════════════════════════════════════════

func _export_items() -> void:
	var files := _list_tres(ITEMS_DIR)
	if files.is_empty():
		push_warning("[ExportCsv] No .tres found in " + ITEMS_DIR)
		return

	var headers := [
		"file", "ItemId", "DisplayName", "Description", "Category", "Tags",
		"MaxStackSize", # "BuildClass" -- build 重做后已失效
		"IsThrowable", "IsThrowWeapon", "PreventDropDuringCooldown", "SpawnEffectOnThrow",
		"ThrowStartOffset", "ThrowParabolicDuration", "ThrowParabolicPeakHeight",
		"ThrowHorizontalDistance", "ThrowParabolicLandingYOffset", "ThrowWeaponCooldown",
		"UnpickedLifetime",
		"ThrowTier", "attack_power", "SkillRefs"
	]
	var rows: Array = [headers]

	for fpath_v in files:
		var fpath: String = str(fpath_v)
		var p := _parse_tres(fpath)
		if p.is_empty():
			continue
		var r: Dictionary   = p["resource"]
		var sub: Dictionary = p["sub_resources"]
		var ext: Dictionary = p["ext_resources"]

		# 从 AttributeEntries 中取 attack_power
		var atk: String = ""
		for sid in sub:
			if _str(str(sub[sid].get("AttributeId", ""))) == "attack_power":
				atk = str(sub[sid].get("Value", ""))
				break

		# WeaponSkillResources → 收集引用的技能文件名
		var skill_refs: String = ""
		var skill_raw: String = str(r.get("WeaponSkillResources", ""))
		if not skill_raw.is_empty():
			var ids := _extres_ids(skill_raw)
			var names: Array = []
			for id in ids:
				if id in ext:
					names.append(str(ext[id]["path"]).get_file().get_basename())
			skill_refs = "|".join(names)

		rows.append([
			fpath.get_file().get_basename(),
			_str(str(r.get("ItemId", ""))),
			_str(str(r.get("DisplayName", ""))),
			_str(str(r.get("Description", ""))),
			_str(str(r.get("Category", ""))),
			_arr_str(str(r.get("Tags", ""))),
			str(r.get("MaxStackSize", "1")),
			# _str(str(r.get("BuildClass", ""))),  # build 重做后已失效
			str(r.get("IsThrowable", "false")),
			str(r.get("IsThrowWeapon", "false")),
			str(r.get("PreventDropDuringCooldown", "false")),
			str(r.get("SpawnEffectOnThrow", "false")),
			_vec2_str(str(r.get("ThrowStartOffset", "Vector2(0, -400)"))),
			str(r.get("ThrowParabolicDuration", "0.35")),
			str(r.get("ThrowParabolicPeakHeight", "10")),
			str(r.get("ThrowHorizontalDistance", "500")),
			str(r.get("ThrowParabolicLandingYOffset", "300")),
			str(r.get("ThrowWeaponCooldown", "2.0")),
			str(r.get("UnpickedLifetime", "0")),
			str(r.get("ThrowTier", "0")),
			atk, skill_refs
		])

	_write_csv(OUT_ITEMS, rows)
	print("[ExportCsv] items.csv -> %d rows" % (rows.size() - 1))

# ══════════════════════════════════════════════════════════════════════════════
#  SKILLS  (resources/items/skills/*.tres  →  WeaponSkillDefinition)
# ══════════════════════════════════════════════════════════════════════════════

func _export_skills() -> void:
	var files := _list_tres(SKILLS_DIR)
	if files.is_empty():
		push_warning("[ExportCsv] No .tres found in " + SKILLS_DIR)
		return

	# 保留现有列顺序；新增字段追加到末尾，跳过注释 Note 与效果数组字段。
	var headers := [
		"file", "SkillId", "DisplayName", "SkillType", "AnimationName",
		"DamageMultiplier", "DashDamageMultiplier", "CooldownSeconds", "ShowHitboxDebug",
		"Description", "ActivationAction", "AllowHoldContinuousAttack",
		"WarmupDuration", "ActiveDuration", "RecoveryDuration",
		"WarmupAnimationSpeed", "ActiveAnimationSpeed", "RecoveryAnimationSpeed",
		"DashAnimationName",
		"DashWarmupDuration", "DashActiveDuration", "DashRecoveryDuration",
		"DashWarmupAnimationSpeed", "DashActiveAnimationSpeed", "DashRecoveryAnimationSpeed",
		"DashAttackSpeedSource", "DashAttackFixedSpeed", "DashAttackSpeedMultiplier", "DashAttackDecayWindow",
		"AttackFallImmunities", "DashAttackFallImmunities"
	]
	var rows: Array = [headers]

	for fpath_v in files:
		var fpath: String = str(fpath_v)
		var p := _parse_tres(fpath)
		if p.is_empty():
			continue
		var r: Dictionary = p["resource"]
		rows.append([
			fpath.get_file().get_basename(),
			_str(str(r.get("SkillId", ""))),
			_str(str(r.get("DisplayName", ""))),
			str(r.get("SkillType", "1")),
			_str(str(r.get("AnimationName", ""))),
			str(r.get("DamageMultiplier", "1.0")),
			str(r.get("DashDamageMultiplier", "-1")),
			str(r.get("CooldownSeconds", "0.5")),
			str(r.get("ShowHitboxDebug", "true")),
			_str(str(r.get("Description", ""))),
			_str(str(r.get("ActivationAction", ""))),
			str(r.get("AllowHoldContinuousAttack", "true")),
			str(r.get("WarmupDuration", "-1")),
			str(r.get("ActiveDuration", "-1")),
			str(r.get("RecoveryDuration", "-1")),
			str(r.get("WarmupAnimationSpeed", "1.0")),
			str(r.get("ActiveAnimationSpeed", "1.0")),
			str(r.get("RecoveryAnimationSpeed", "1.0")),
			_str(str(r.get("DashAnimationName", ""))),
			str(r.get("DashWarmupDuration", "-1")),
			str(r.get("DashActiveDuration", "-1")),
			str(r.get("DashRecoveryDuration", "-1")),
			str(r.get("DashWarmupAnimationSpeed", "-1")),
			str(r.get("DashActiveAnimationSpeed", "-1")),
			str(r.get("DashRecoveryAnimationSpeed", "-1")),
			str(r.get("DashAttackSpeedSource", "-1")),
			str(r.get("DashAttackFixedSpeed", "-1")),
			str(r.get("DashAttackSpeedMultiplier", "-1")),
			str(r.get("DashAttackDecayWindow", "-1")),
			str(r.get("AttackFallImmunities", "0")),
			str(r.get("DashAttackFallImmunities", "0"))
		])

	_write_csv(OUT_SKILLS, rows)
	print("[ExportCsv] skills.csv -> %d rows" % (rows.size() - 1))

# ══════════════════════════════════════════════════════════════════════════════
#  LOOT  (resources/loot/*.tres  →  LootDropTable，每个掉落条目一行)
# ══════════════════════════════════════════════════════════════════════════════

func _export_loot() -> void:
	var files := _list_tres(LOOT_DIR)
	if files.is_empty():
		push_warning("[ExportCsv] No .tres found in " + LOOT_DIR)
		return

	var headers := [
		"table_file", "SelectionMode", "GlobalDropChance", "MaxDrops",
		"ScatterRadius", "DefaultImpulse",
		"entry_index", "item_file", "DropChance", "MaxStacks",
		"ImpulseStrength", "ImpulseSpreadDegrees"
	]
	var rows: Array = [headers]

	for fpath_v in files:
		var fpath: String = str(fpath_v)
		var p := _parse_tres(fpath)
		if p.is_empty():
			continue
		var r: Dictionary   = p["resource"]
		var sub: Dictionary = p["sub_resources"]
		var ext: Dictionary = p["ext_resources"]

		var tname: String         = fpath.get_file().get_basename()
		var sel_mode: String      = str(r.get("SelectionMode", "1"))
		var global_chance: String = str(r.get("GlobalDropChance", "1.0"))
		var max_drops: String     = str(r.get("MaxDrops", "0"))
		var scatter: String       = str(r.get("ScatterRadius", "24.0"))
		var impulse: String       = str(r.get("DefaultImpulse", "0.0"))

		var entries_raw: String = str(r.get("Entries", ""))
		var entry_ids := _subres_ids(entries_raw)

		if entry_ids.is_empty():
			rows.append([tname, sel_mode, global_chance, max_drops, scatter, impulse,
						 "", "", "", "", "", ""])
			continue

		for i in entry_ids.size():
			var eid: String  = str(entry_ids[i])
			var entry: Dictionary = sub.get(eid, {}) as Dictionary

			var item_ref: String = str(entry.get("Item", ""))
			var item_file: String = ""
			if item_ref.begins_with("ExtResource"):
				var rid: String = _extres_id(item_ref)
				if rid in ext:
					item_file = str(ext[rid]["path"]).get_file().get_basename()

			rows.append([
				tname, sel_mode, global_chance, max_drops, scatter, impulse,
				str(i + 1), item_file,
				str(entry.get("DropChance", "")),
				str(entry.get("MaxStacks", "1")),
				str(entry.get("ImpulseStrength", "")),
				str(entry.get("ImpulseSpreadDegrees", ""))
			])

	_write_csv(OUT_LOOT, rows)
	print("[ExportCsv] loot.csv -> %d rows" % (rows.size() - 1))

# ══════════════════════════════════════════════════════════════════════════════
#  CHARACTERS  (scenes/actors/characters/*.tscn)
# ══════════════════════════════════════════════════════════════════════════════

func _export_characters() -> void:
	var files := _list_tscn(CHAR_DIR)
	if files.is_empty():
		push_warning("[ExportCsv] No .tscn found in " + CHAR_DIR)
		return

	var headers := ["file", "Speed", "AttackDamage", "AttackCooldown", "MaxHealth", "AiDescription"]
	var rows: Array = [headers]

	for fpath_v in files:
		var fpath: String = str(fpath_v)
		var props: Dictionary = _parse_tscn_root(fpath)
		if props.is_empty():
			continue

		rows.append([
			fpath.get_file().get_basename(),
			props.get("Speed", ""),
			props.get("AttackDamage", ""),
			props.get("AttackCooldown", ""),
			props.get("MaxHealth", ""),
			_str(str(props.get("AiDescription", "")))
		])

	_write_csv(OUT_CHARACTERS, rows)
	print("[ExportCsv] characters.csv -> %d rows" % (rows.size() - 1))

# ══════════════════════════════════════════════════════════════════════════════
#  .tres 文本解析器
# ══════════════════════════════════════════════════════════════════════════════

## 解析一个 .tres 文件，返回：
##   result["script_class"]   : String
##   result["resource"]       : Dictionary { key -> value_string }
##   result["sub_resources"]  : Dictionary { id -> {key -> value_string} }
##   result["ext_resources"]  : Dictionary { id -> {path, type} }
func _parse_tres(path: String) -> Dictionary:
	var f := FileAccess.open(path, FileAccess.READ)
	if not f:
		_failed = true
		push_error("[ExportCsv] Cannot read: " + path)
		return {}

	var result := {
		"script_class": "",
		"resource":      {},
		"sub_resources": {},
		"ext_resources": {}
	}

	var lines   := f.get_as_text().split("\n")
	f.close()

	var section := ""   # "res" | "sub" | ""
	var sub_id  := ""
	var cur_key := ""
	var cur_val := ""

	for raw_line in lines:
		var s := raw_line.strip_edges()

		# ── 区段标头 ──────────────────────────────────────────────────────────
		if s.begins_with("[") and s.ends_with("]"):
			if cur_key != "":
				_kv_store(result, section, sub_id, cur_key, cur_val)
			cur_key = ""; cur_val = ""

			var hdr := s.substr(1, s.length() - 2)

			if hdr.begins_with("gd_resource"):
				result["script_class"] = _hattr(hdr, "script_class")
				section = ""

			elif hdr.begins_with("ext_resource"):
				var eid := _hattr(hdr, "id")
				result["ext_resources"][eid] = {
					"path": _hattr(hdr, "path"),
					"type": _hattr(hdr, "type")
				}
				section = ""

			elif hdr.begins_with("sub_resource"):
				sub_id = _hattr(hdr, "id")
				result["sub_resources"][sub_id] = {}
				section = "sub"

			elif hdr == "resource":
				section = "res"
				sub_id = ""

			else:
				section = ""
			continue

		if section == "" or s.is_empty():
			continue

		# ── 键值对 ─────────────────────────────────────────────────────────────
		var eq := s.find(" = ")
		if eq >= 0:
			if cur_key != "":
				_kv_store(result, section, sub_id, cur_key, cur_val)
			cur_key = s.left(eq).strip_edges()
			cur_val = s.substr(eq + 3)
		elif cur_key != "":
			cur_val += "\n" + s   # 多行值续行

	if cur_key != "":
		_kv_store(result, section, sub_id, cur_key, cur_val)

	return result

func _kv_store(result: Dictionary, section: String, sid: String,
		key: String, val: String) -> void:
	match section:
		"res":
			result["resource"][key] = val.strip_edges()
		"sub":
			if sid in result["sub_resources"]:
				result["sub_resources"][sid][key] = val.strip_edges()

## 从区段标头中提取属性值，如 id="xxx" → "xxx"
## 搜索时加前缀空格，避免 uid="..." 被当作 id="..." 误匹配
func _hattr(header: String, attr: String) -> String:
	var search := " " + attr + "=\""
	var pos := header.find(search)
	if pos < 0:
		return ""
	pos += search.length()
	var end := header.find("\"", pos)
	return header.substr(pos, end - pos) if end >= 0 else header.substr(pos)

# ══════════════════════════════════════════════════════════════════════════════
#  值提取工具
# ══════════════════════════════════════════════════════════════════════════════

## 提取 "some text" → some text

## u63d0u53d6 Vector2(x, y) u2192 "x|y"
func _vec2_str(raw: String) -> String:
	var s := raw.strip_edges()
	var start := s.find("(")
	var comma := s.find(",")
	var end   := s.find(")")
	if start < 0 or comma < 0 or end < 0:
		return ""
	return s.substr(start + 1, comma - start - 1).strip_edges() + "|" + s.substr(comma + 1, end - comma - 1).strip_edges()
func _str(raw: String) -> String:
	var s := raw.strip_edges()
	if s.length() >= 2 and s.begins_with("\"") and s.ends_with("\""):
		return s.substr(1, s.length() - 2)
	return s

## 提取字符串数组 → "a|b"（兼容两种输入格式：
## 原始 tres 文本 `Array[String](["a","b"])` 或解析后的 Variant `["a","b"]`——统一找 `[` `]` 提取）
func _arr_str(raw: String) -> String:
	var start := raw.find("[")
	var end   := raw.rfind("]")
	if start < 0 or end < 0 or end <= start:
		return ""
	var inner := raw.substr(start + 1, end - start - 1)
	var re := RegEx.new()
	re.compile('"([^"]*)"')
	var out: Array = []
	for m in re.search_all(inner):
		out.append(m.get_string(1))
	return "|".join(out)

## 提取 SubResource("id") → id（取第一个）
func _subres_id(raw: String) -> String:
	var re := RegEx.new()
	re.compile('SubResource\\("([^"]+)"\\)')
	var m := re.search(raw)
	return m.get_string(1) if m else ""

## 提取所有 SubResource("id")
func _subres_ids(raw: String) -> Array:
	var re := RegEx.new()
	re.compile('SubResource\\("([^"]+)"\\)')
	var out: Array = []
	for m in re.search_all(raw):
		out.append(m.get_string(1))
	return out

## 提取 ExtResource("id") → id（取第一个）
func _extres_id(raw: String) -> String:
	var re := RegEx.new()
	re.compile('ExtResource\\("([^"]+)"\\)')
	var m := re.search(raw)
	return m.get_string(1) if m else ""

## 提取所有 ExtResource("id")
func _extres_ids(raw: String) -> Array:
	var re := RegEx.new()
	re.compile('ExtResource\\("([^"]+)"\\)')
	var out: Array = []
	for m in re.search_all(raw):
		out.append(m.get_string(1))
	return out

# ══════════════════════════════════════════════════════════════════════════════
#  文件工具
# ══════════════════════════════════════════════════════════════════════════════

## 列出目录中所有 .tscn 文件（非递归）
func _list_tscn(dir_path: String) -> Array:
	var files: Array = []
	var dir := DirAccess.open(dir_path)
	if not dir:
		_failed = true
		push_error("[ExportCsv] Cannot open dir: " + dir_path)
		return files
	dir.list_dir_begin()
	var name := dir.get_next()
	while name != "":
		if not dir.current_is_dir() and name.ends_with(".tscn"):
			files.append(dir_path + "/" + name)
		name = dir.get_next()
	dir.list_dir_end()
	return files

## 解析 .tscn 文件，提取根节点属性字典
func _parse_tscn_root(path: String) -> Dictionary:
	var f := FileAccess.open(path, FileAccess.READ)
	if not f:
		_failed = true
		push_error("[ExportCsv] Cannot read: " + path)
		return {}
	var lines := f.get_as_text().split("\n")
	f.close()
	var props := {}
	var in_root := false
	var cur_key := ""
	var cur_val := ""
	for raw_line in lines:
		var s := raw_line.strip_edges()
		if s.begins_with("[") and s.ends_with("]"):
			if cur_key != "" and in_root:
				props[cur_key] = cur_val.strip_edges()
			cur_key = ""; cur_val = ""
			var hdr := s.substr(1, s.length() - 2)
			in_root = hdr.begins_with("node ") and not "parent=" in hdr
			continue
		if not in_root or s.is_empty():
			continue
		var eq := s.find(" = ")
		if eq >= 0:
			if cur_key != "":
				props[cur_key] = cur_val.strip_edges()
			cur_key = s.left(eq).strip_edges()
			cur_val = s.substr(eq + 3)
		elif cur_key != "":
			cur_val += "\n" + s
	if cur_key != "" and in_root:
		props[cur_key] = cur_val.strip_edges()
	return props

## 列出目录中所有 .tres 文件（非递归）
func _list_tres(dir_path: String) -> Array:
	var files: Array = []
	var dir := DirAccess.open(dir_path)
	if not dir:
		_failed = true
		push_error("[ExportCsv] Cannot open dir: " + dir_path)
		return files
	dir.list_dir_begin()
	var name := dir.get_next()
	while name != "":
		if not dir.current_is_dir() and name.ends_with(".tres"):
			files.append(dir_path + "/" + name)
		name = dir.get_next()
	dir.list_dir_end()
	return files

## 各表先写临时文件，export_data在所选范围全部生成成功后统一提交。
func _write_csv(res_path: String, rows: Array) -> bool:
	var abs_path := ProjectSettings.globalize_path(_directory.path_join(res_path.get_file()))
	var tmp_path := abs_path + ".tmp"
	var dir_path := abs_path.get_base_dir()
	if not DirAccess.dir_exists_absolute(dir_path):
		DirAccess.make_dir_recursive_absolute(dir_path)

	var content := ""
	for row in rows:
		var cells: Array = []
		for cell in row:
			cells.append(_csv_escape(str(cell)))
		content += ",".join(cells) + "\n"

	var f := FileAccess.open(tmp_path, FileAccess.WRITE)
	if not f:
		_failed = true
		push_error("[ExportCsv] Cannot write: " + tmp_path)
		return false
	f.store_string(content)
	var error := f.get_error()
	f.close()
	if error != OK:
		_failed = true
		push_error("[ExportCsv] Cannot write %s: %s" % [tmp_path, error_string(error)])
		return false
	return true

## CSV 转义：含逗号、引号、换行时加双引号包裹
func _csv_escape(s: String) -> String:
	if s.contains(",") or s.contains("\"") or s.contains("\n") or s.contains("\r"):
		return "\"" + s.replace("\"", "\"\"") + "\""
	return s
