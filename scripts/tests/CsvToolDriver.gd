extends SceneTree

func _initialize() -> void:
	var fixture: RefCounted = load("res://scripts/tests/CsvToolFixture.cs").new()
	if "--verify" in OS.get_cmdline_user_args(): fixture.VerifyAll()
	else: fixture.Create()
	print("[CsvFixture] Driver completed")
	quit()
