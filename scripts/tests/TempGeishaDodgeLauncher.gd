extends SceneTree
func _initialize():
	var n = Node.new()
	n.set_script(load("res://scripts/tests/TempGeishaDodgeProbe.cs"))
	root.add_child(n)
