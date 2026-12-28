extends "res://scripts/controllers/SpineController.gd"

## 手持时朝向由挂点控制。出手后只读取这次投掷的方向，不再跟随玩家转身。
@export var projectile: Node2D
@export var clip: String
@export var fallback_clip: String
@export var fallback_tilt_degrees: float
@export var fallback_pivot: Vector2

func _ready() -> void:
	super()
	set_process(projectile != null)
	var selected := clip
	if not fallback_clip.is_empty() and not _has_clip(clip):
		selected = fallback_clip
		# 临时前倾仅用于旧骨架，正式投掷动画自带飞行姿势。
		transform = transform.translated_local(fallback_pivot).rotated_local(
			deg_to_rad(fallback_tilt_degrees)).translated_local(-fallback_pivot)
	play(selected, true, 0.0)

func _has_clip(animation_name: String) -> bool:
	var skeleton = get_skeleton()
	if skeleton and skeleton.has_method("has_animation"):
		return skeleton.has_animation(animation_name)
	var data = skeleton.get_data() if skeleton and skeleton.has_method("get_data") else skeleton_data_res
	return data and data.has_method("find_animation") and data.find_animation(animation_name) != null

func _process(_delta: float) -> void:
	if is_instance_valid(projectile) and projectile.ThrowDirection.x * global_transform.x.x < 0.0:
		transform = Transform2D.FLIP_X * transform
