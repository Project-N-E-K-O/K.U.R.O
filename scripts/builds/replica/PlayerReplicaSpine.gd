extends SpineSprite

# 共用骨架资源。只读本体已播放的轨道，投影不订阅 hit、effect 等事件。
func sync_pose(source: SpineSprite) -> void:
	if skeleton_data_res != source.skeleton_data_res:
		skeleton_data_res = source.skeleton_data_res
	var original := source.get_animation_state()
	var state := get_animation_state()
	if not original or not state:
		return
	var track := original.get_current(0)
	if not track or not track.get_animation():
		return
	var animation_name := track.get_animation().get_name()
	var mirror := state.get_current(0)
	if not mirror or mirror.get_animation().get_name() != animation_name:
		mirror = state.set_animation(animation_name, false)
		if not mirror:
			return
		mirror.set_mix_duration(0.0)
		mirror.set_time_scale(0.0)
	mirror.set_track_time(track.get_animation_time() if track.has_method("get_animation_time") else track.get_track_time())
