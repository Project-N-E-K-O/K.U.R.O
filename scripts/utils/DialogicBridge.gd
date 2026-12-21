extends Node

## 同一资源可以被不同角色连续播放，只有本次播放的编号能结束它。0 表示空闲。
var active_id := 0
var _serial := 0
var _finished := Callable()
var _playing := false
var _starting_here := false
var _end_requested := false
var _resetting := false
var _last_end_frame := -1
signal reset_finished


func _ready() -> void:
	Dialogic.timeline_started.connect(_on_started)
	Dialogic.timeline_ended.connect(_on_ended)


func _exit_tree() -> void:
	# 气泡布局退出时会把角色资源和锚点写回 Engine。引擎关闭前释放这批引用。
	clear_dialogic_persistent_info()


func is_busy() -> bool:
	return active_id != 0 or Dialogic.current_timeline != null or _resetting


func play_timeline(path: String, label: String, style: String, character: String,
		anchor: Node, finished: Callable) -> int:
	if not Dialogic.timeline_exists(path):
		push_error("DialogicBridge: 无效时间线 " + path)
		return 0
	_finish(true)
	_serial += 1
	active_id = _serial
	_finished = finished
	_begin(active_id, path, label, style, character, anchor)
	return active_id


func _begin(id: int, path: String, label: String, style: String, character: String, anchor: Node) -> void:
	# clean() 会跨帧断开连接。旧清理结束前不能把新时间线交给 Dialogic。
	if _resetting:
		await reset_finished
	if id != active_id:
		return
	if Dialogic.current_timeline == Dialogic.dialog_ending_timeline:
		await Dialogic.timeline_ended
	# timeline_ended 发出时旧布局只是 queue_free，仍会收到文本信号。
	if _last_end_frame == Engine.get_process_frames():
		await get_tree().process_frame
	if id != active_id or _end_requested:
		return
	_finish_reveal()
	if not style.is_empty() or not Dialogic.Styles.has_active_layout_node():
		Dialogic.Styles.load_style(style)
	var layout := Dialogic.Styles.get_layout_node()
	# 布局延迟入树。等它就绪后再检查编号，避免已取消的 start 在 ready 时重新生效。
	if not layout.is_node_ready():
		await layout.ready
		if id != active_id or _end_requested:
			return
		if Dialogic.current_timeline == null:
			Dialogic.clear(DialogicGameHandler.ClearFlags.KEEP_VARIABLES)
	if not character.is_empty() and is_instance_valid(anchor) and layout.has_method("register_character"):
		layout.call("register_character", character, anchor)
	_playing = true
	_starting_here = true
	Dialogic.start(path, label)
	_starting_here = false


func _on_started() -> void:
	# 插件或外部脚本直接启动了另一段时间线时，旧调用方立即失去结束权限。
	if not _starting_here:
		_finish(true)


func _on_ended() -> void:
	_last_end_frame = Engine.get_process_frames()
	if _playing:
		_finish(false)


func _finish_reveal() -> void:
	# 先让等待 text_finished 的事件在有效索引下收尾，避免清空后继续读取事件 -1。
	if Dialogic.current_state == DialogicGameHandler.States.REVEALING_TEXT and Dialogic.current_event_idx >= 0:
		Dialogic.Text.skip_text_reveal()


func _finish(interrupted: bool) -> void:
	var callback := _finished
	_finished = Callable()
	active_id = 0
	_playing = false
	_end_requested = false
	if callback.is_valid():
		callback.call(interrupted)


func request_end(id: int) -> void:
	if id == 0 or id != active_id or _end_requested:
		return
	_end_requested = true
	# 气泡仍在跨帧测量文本。下一帧再收尾，进程退出时也不会启动新的 [clear]。
	await get_tree().process_frame
	_end_if_current(id)


func _end_if_current(id: int) -> void:
	if id != active_id or not is_inside_tree() or not is_instance_valid(Dialogic):
		return
	if not _playing:
		_finish(false)
	elif Dialogic.current_timeline == Dialogic.dialog_ending_timeline:
		return
	elif Dialogic.current_timeline != null:
		_finish_reveal()
		Dialogic.end_timeline()
	else:
		_finish(true)


func reset_playback() -> void:
	_finish(true)
	clear_dialogic_persistent_info()
	if _resetting:
		return
	_resetting = true
	_finish_reveal()
	await Dialogic.clear()
	_resetting = false
	reset_finished.emit()


## C# 无法直接调用 Engine.set_meta，通过此桥接清理 Dialogic 跨场景持久化数据。
func clear_dialogic_persistent_info() -> void:
	Engine.remove_meta("dialogic_persistent_style_info")
