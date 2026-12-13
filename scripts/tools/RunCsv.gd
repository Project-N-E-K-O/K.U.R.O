@tool
extends SceneTree

## 命令行入口；编辑器入口复用execute，不另写一套调度。
const Exporter := preload("res://scripts/tools/ExportCsv.gd")
const Importer := preload("res://scripts/tools/ImportCsv.gd")
const HELP := "CSV: --mode=export|import|validate --scope=base|rooms|rewards|all [--data-dir=res://data]\nvalidate currently supports rewards only."

func _initialize() -> void:
	var args := OS.get_cmdline_user_args()
	if args.is_empty() or "--help" in args:
		print(HELP)
		quit(0)
		return
	var options := {"mode": "", "scope": "all", "data-dir": "res://data"}
	var seen := {}
	for arg in args:
		var pair := arg.trim_prefix("--").split("=", true, 1)
		if not arg.begins_with("--") or pair.size() != 2 or not options.has(pair[0]) or seen.has(pair[0]):
			push_error("[CsvTool] Invalid/duplicate argument: " + arg + "\n" + HELP)
			quit(2)
			return
		options[pair[0]] = pair[1]
		seen[pair[0]] = true
	quit(0 if execute(options.mode, options.scope, options["data-dir"]) else 1)

static func execute(mode: String, scope: String, directory: String = "res://data") -> bool:
	mode = mode.to_lower()
	scope = scope.to_lower()
	if mode not in ["export", "import", "validate"] or Exporter.files_for_scope(scope).is_empty() or directory.is_empty():
		push_error("[CsvTool] Invalid mode, scope or data directory.\n" + HELP)
		return false
	if mode == "validate" and scope != "rewards":
		push_error("[CsvTool] Validate currently supports --scope=rewards only.")
		return false
	print("[CsvTool] %s %s (%s)" % [mode, scope, directory])
	var ok: bool
	match mode:
		"export": ok = Exporter.new().export_data(scope, directory)
		"import": ok = Importer.new().import_data(scope, directory)
		_:
			var rewards: RefCounted = load("res://scripts/tools/RewardCatalogCsv.cs").new()
			ok = rewards.ImportData(directory, true)
	if ok: print("[CsvTool] COMPLETE %s %s" % [mode, scope])
	else: push_error("[CsvTool] FAILED %s %s; see preceding errors. Earlier successful writes may already be saved." % [mode, scope])
	return ok
