extends SceneTree
## 驱动主场景验证应用入口、筛选、准备、提前结算及回到入口。通过真正的退出按钮结束进程。

var _failures := 0
var _flow_changes := 0
var _flow: Node
var _trading: Node


## 根窗口就绪后安排流程测试。
func _initialize() -> void:
	call_deferred("_run")


## 在最小窗口尺寸走完筛选、刷新、放弃与重新开始，并校验确认和开始交易彼此独立。
func _run() -> void:
	root.size = Vector2i(900, 640)
	var scene: Control = load("res://Source/Scenes/Main.tscn").instantiate()
	root.add_child(scene)
	await process_frame
	await process_frame
	_flow = scene.get_node("GameFlowController")
	_trading = scene.get_node("GameController")
	_flow.connect(&"FlowChanged", func() -> void: _flow_changes += 1)
	var start_game := scene.find_child("StartGameButton", true, false) as Button
	var exit_game := scene.find_child("ExitGameButton", true, false) as Button
	var back := scene.find_child("HumanBackButton", true, false) as Button
	var refresh := scene.find_child("HumanRefreshButton", true, false) as Button
	var confirm := scene.find_child("HumanConfirmButton", true, false) as Button
	var start_trade := scene.find_child("StartButton", true, false) as Button
	var modal := scene.get_node("PauseMenu") as Control
	var grid := scene.find_child("HumanCards", true, false) as GridContainer
	if not _check(start_game and exit_game and back and refresh and confirm and start_trade and grid, "flow controls exist"):
		quit(1)
		return

	_press_escape()
	_trading.call("StartRound")
	_check(_snapshot().stage == "MainMenu" and start_game.is_visible_in_tree() and not start_trade.is_visible_in_tree()
		and not modal.visible and _trading.call("GetView").is_empty() and not _trading.is_processing(), "starts in menu without a trade session")
	_click(start_game)
	var first := _snapshot()
	start_game.pressed.emit()
	if not _check(first.stage == "HumanSelection" and first.candidates.size() == 4 and _flow_changes == 1
		and _snapshot() == first and grid.get_child_count() == 4, "repeated start creates one run and four cards"):
		quit(1)
		return
	_check(first.initial_capital == "1000.00" and first.round_index == 1, "run initializes default capital and one-based round index")
	await process_frame
	await process_frame
	var first_card := grid.get_child(0) as Control
	var last_card := grid.get_child(3) as Control
	var first_select := first_card.find_child("SelectButton", true, false) as Button
	var last_select := last_card.find_child("SelectButton", true, false) as Button
	_check(first_card.is_visible_in_tree() and last_card.get_global_rect().end.x <= scene.size.x
		and (last_select.get_global_rect().end.y <= confirm.global_position.y), "four cards and actions fit the minimum window")
	_press_escape()
	_trading.call("RequestPause")
	confirm.pressed.emit()
	_check(confirm.disabled and _snapshot() == first and not modal.visible and _trading.call("GetChart").points.is_empty()
		and not _trading.is_processing(), "selection ignores Escape and disabled confirmation cannot start trading")
	_click(first_select)
	_check(not confirm.disabled and _snapshot().selected_human_id == first.candidates[0].human_id, "mouse selects the first card")
	_click(last_select)
	_check(_snapshot().selected_human_id == first.candidates[3].human_id and first_select.text == "选择"
		and last_select.text == "已选中", "a different card replaces the selected visual and identity")
	_click(refresh)
	var refreshed := _snapshot()
	_check(refreshed.run_id == first.run_id and refreshed.run_seed == first.run_seed and refreshed.initial_capital == first.initial_capital
		and refreshed.round_index == first.round_index and refreshed.candidates.size() == 4 and refreshed.candidates != first.candidates
		and refreshed.selected_human_id.is_empty() and confirm.disabled and grid.get_child(0) == first_card,
		"free refresh replaces the whole pool in place without changing the run")
	_flow.call("SelectHuman", first.candidates[3].human_id)
	_check(_snapshot() == refreshed, "stale candidate ID is rejected")
	_click(back)
	var empty := _snapshot()
	_check(empty.stage == "MainMenu" and empty.run_id.is_empty() and empty.candidates.is_empty() and empty.human.is_empty()
		and empty.selected_human_id.is_empty() and root.gui_get_focus_owner() == start_game, "back clears the abandoned run and restores menu focus")
	_click(start_game)
	var next := _snapshot()
	_check(next.run_id != first.run_id and next.candidates.size() == 4 and grid.get_child_count() == 4,
		"a new run reuses the same four scene nodes")
	await process_frame
	await process_frame
	_click(last_select)
	var locked: Dictionary = next.candidates[3]
	var before_confirm := _flow_changes
	_click(confirm)
	confirm.pressed.emit()
	refresh.pressed.emit()
	back.pressed.emit()
	var ready := _snapshot()
	_check(ready.stage == "RoundActive" and ready.run_id == next.run_id and ready.human == locked
		and ready.candidates.is_empty() and ready.selected_human_id.is_empty() and _flow_changes == before_confirm + 1,
		"confirmation locks one round and stale screening requests cannot change it")
	await create_timer(0.2).timeout
	_press_escape()
	_trading.call("Buy")
	_trading.call("Sell")
	var prepared: Dictionary = _trading.call("GetView")
	_check(prepared.state == "Ready" and prepared.market_price == locked.initial_value and prepared.cash == ready.initial_capital
		and prepared.trading_elapsed == 0.0 and prepared.trade_count == 0 and not prepared.can_buy and not prepared.can_sell
		and _trading.call("GetChart").points.is_empty() and not _trading.is_processing() and not modal.visible
		and start_trade.is_visible_in_tree() and scene.find_child("PreparedHumanLabel", true, false).text.contains(locked.name),
		"preparation shows the locked human without publishing a quote or starting time")
	_click(start_trade)
	start_trade.pressed.emit()
	var countdown: Dictionary = _trading.call("GetView")
	var points: PackedVector2Array = _trading.call("GetChart").points
	_check(countdown.state == "Countdown" and countdown.seconds == 3 and points.size() == 1
		and is_equal_approx(points[0].y, float(locked.initial_value)) and _trading.is_processing(), "start trading publishes the human opening price and starts the clock")
	_press_escape()
	_trading.call("RequestEndGame")
	_check(_trading.call("GetView").state == "Settlement" and not _trading.is_processing()
		and scene.find_child("SettledHumanLabel", true, false).text.contains(locked.name), "early settlement retains human identity and stops processing")
	await process_frame
	await process_frame
	var home := scene.find_child("HomeButton", true, false) as Button
	_click(home)
	_check(_snapshot() == empty and _trading.call("GetView").is_empty() and not _trading.is_processing()
		and _trading.call("GetChart").points.is_empty() and not modal.visible and root.gui_get_focus_owner() == start_game,
		"settlement return releases the run, human, chart and session without leaving modal focus")
	if _failures > 0:
		quit(1)
		return

	await process_frame
	await process_frame
	print("FLOW_SMOKE PASS (requesting exit through the main menu)")
	_click(exit_game)
	process_frame.connect(func() -> void:
		printerr("FAIL: Exit Game did not quit the application")
		quit(1), CONNECT_ONE_SHOT)


## 返回上层控制器中当前页面、挑战和候选的字典快照。
func _snapshot() -> Dictionary:
	return _flow.call("GetFlowView")


## 在 [param button] 的视口位置注入完整鼠标点击。
func _click(button: Button) -> void:
	var position := button.get_global_rect().get_center()
	var motion := InputEventMouseMotion.new()
	motion.position = position
	motion.global_position = position
	root.push_input(motion, true)
	var down := InputEventMouseButton.new()
	down.button_index = MOUSE_BUTTON_LEFT
	down.position = position
	down.global_position = position
	down.pressed = true
	root.push_input(down, true)
	var up := down.duplicate() as InputEventMouseButton
	up.pressed = false
	root.push_input(up, true)


## 在根视口注入 Escape 的按下与释放。
func _press_escape() -> void:
	var input := InputEventKey.new()
	input.keycode = KEY_ESCAPE
	input.pressed = true
	root.push_input(input, true)
	var up := input.duplicate() as InputEventKey
	up.pressed = false
	root.push_input(up, true)


## 检查 [param condition]，并在失败时输出 [param description]。返回原条件供必要时提前退出。
func _check(condition: bool, description: String) -> bool:
	if not condition:
		_failures += 1
		printerr("FAIL: " + description)
	return condition
