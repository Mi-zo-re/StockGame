extends SceneTree
## 通过真实场景的视口输入验证暂停、恢复、提前结算和重开。失败时返回非零退出码。

const TradingChart := preload("res://Source/Views/trading_chart.gd")
const PriceChart := preload("res://Source/Views/price_chart.gd")

var _failures := 0
var _controller: Node
var _settlements := 0


## 根窗口准备后安排场景测试。
func _initialize() -> void:
	call_deferred("_run")


## 注入鼠标和键盘事件，覆盖倒计时暂停、交易暂停、提前结算、重开及返回首页。
func _run() -> void:
	var scene: Control = load("res://Source/Scenes/Main.tscn").instantiate()
	root.add_child(scene)
	await process_frame
	_controller = scene.get_node("GameController")
	var flow := scene.get_node("GameFlowController")
	_controller.connect(&"ViewChanged", _track_settlement)
	var start := scene.find_child("StartButton", true, false) as Button
	var pause := scene.find_child("PauseButton", true, false) as Button
	var resume := scene.find_child("ContinueButton", true, false) as Button
	var end := scene.find_child("EndButton", true, false) as Button
	var modal := scene.get_node("PauseMenu") as Control
	var card := modal.find_child("PauseCard") as Control
	var count := scene.find_child("CountdownNumber", true, false) as Label
	var buy := scene.find_child("BuyButton", true, false) as Button
	var sell := scene.find_child("SellButton", true, false) as Button
	var live := scene.find_child("LiveChart", true, false) as TradingChart
	var overview := scene.find_child("OverviewChart", true, false) as PriceChart
	var result_chart := scene.find_child("SettlementChart", true, false) as Control
	var reason := scene.find_child("EndReasonLabel", true, false) as Label
	var duration := scene.find_child("TradingDurationLabel", true, false) as Label
	var history := scene.find_child("TradeHistory", true, false) as ItemList
	var event_log := scene.find_child("SettlementLifeEvents", true, false) as ItemList
	var restart := scene.find_child("RestartButton", true, false) as Button
	var home := scene.find_child("HomeButton", true, false) as Button

	_key(KEY_ESCAPE)
	_check(_view().is_empty() and not modal.visible and not pause.is_visible_in_tree(), "home ignores pause input")
	scene.find_child("StartGameButton", true, false).pressed.emit()
	var card_choice := scene.find_child("HumanCard1", true, false)
	card_choice.find_child("SelectButton", true, false).pressed.emit()
	scene.find_child("HumanConfirmButton", true, false).pressed.emit()
	var human: Dictionary = flow.call("GetFlowView").human
	var opening_price := float(human.initial_value)
	await process_frame
	await process_frame
	_click(start.get_global_rect().get_center())
	var guard := Time.get_ticks_msec() + 2500
	while count.text == "3" and Time.get_ticks_msec() < guard:
		await process_frame
	if not _check(_view().state == "Countdown" and count.text == "2", "mouse starts the round and countdown reaches 2"):
		quit(1)
		return
	_click(pause.get_global_rect().get_center())
	_check(_view().state == "Paused" and _view().previous_state == "Countdown" and modal.visible,
		"mouse pause is available above the countdown overlay")
	_check(root.gui_get_focus_owner() == resume and buy.disabled and sell.disabled and pause.disabled,
		"menu owns focus and all background actions are disabled")
	_key(KEY_ESCAPE, true)
	await create_timer(1.15).timeout
	_check(_view().state == "Paused" and count.text == "2" and _chart().points.size() == 1,
		"key echo is ignored and countdown and opening quote stay frozen")
	root.size = Vector2i(900, 640)
	await process_frame
	await process_frame
	_check(card.get_global_rect().get_center().distance_to(scene.size / 2.0) <= 2.0
		and resume.size.is_equal_approx(end.size) and resume.get_global_rect().end.y < end.global_position.y,
		"equal-sized actions stay centered and stack vertically at minimum size")
	_check(pause.get_global_rect().end.x < scene.size.x and buy.get_global_rect().end.y <= scene.size.y,
		"the toolbar and trade controls fit at minimum size")
	_key(KEY_TAB)
	_check(root.gui_get_focus_owner() == end, "Tab moves focus to End")
	_key(KEY_TAB)
	_check(root.gui_get_focus_owner() == resume, "Tab wraps inside the modal")
	_click(resume.get_global_rect().get_center())
	_check(_view().state == "Countdown" and count.text == "2" and not modal.visible
		and root.gui_get_focus_owner() != resume, "Continue resumes the remaining countdown and clears menu focus")
	guard = Time.get_ticks_msec() + 2800
	while _view().state == "Countdown" and Time.get_ticks_msec() < guard:
		await process_frame
	if not _check(_view().state == "Trading" and not buy.disabled and sell.disabled, "the same countdown opens trading normally"):
		quit(1)
		return

	_click(buy.get_global_rect().get_center())
	_click(buy.get_global_rect().get_center())
	_click(sell.get_global_rect().get_center())
	_check(_view().trade_count == 3 and _view().position == 1, "mouse buys and sells through the trading page")
	guard = Time.get_ticks_msec() + 21000
	while float(_view().trading_elapsed) < 18.5 and Time.get_ticks_msec() < guard:
		await process_frame
	_check(live.time_window().x > -6.0, "the time window was scrolling before pause")
	_key(KEY_ESCAPE)
	var frozen := _view()
	var quotes := _chart()
	var windows := Vector4(live.time_window().x, live.time_window().y, live.price_window().x, live.price_window().y)
	var overview_window := overview._visible_viewport_window()
	var overview_duration := overview._display_duration
	var cost := live.cost_indicator()
	_check(frozen.state == "Paused" and frozen.previous_state == "Trading" and modal.visible, "Escape pauses trading")
	_click(buy.get_global_rect().get_center())
	_click(sell.get_global_rect().get_center())
	_check(root.gui_get_hovered_control() == modal, "the modal intercepts mouse input above background orders")
	_controller.call("Buy")
	_controller.call("Sell")
	_controller.call("RequestPause")
	_key(KEY_ESCAPE, true)
	await create_timer(0.65).timeout
	_check(_view() == frozen and _chart() == quotes, "mouse and direct orders cannot change paused time, quotes, account or fills")
	_check(Vector4(live.time_window().x, live.time_window().y, live.price_window().x, live.price_window().y) == windows
		and live.cost_indicator() == cost and overview._visible_viewport_window() == overview_window
		and overview._display_duration == overview_duration,
		"chart windows, overview highlight and the holding cost freeze together")
	_key(KEY_ESCAPE)
	_check(not modal.visible and _view().state == "Trading" and _view().trading_elapsed == frozen.trading_elapsed
		and not buy.disabled and not sell.disabled, "Escape resumes precisely at the paused time and restores orders")
	_key(KEY_ESCAPE)
	_check(_view().state == "Paused" and modal.visible, "a new genuine Escape press can pause again")
	await process_frame
	await process_frame
	frozen = _view()
	quotes = _chart()
	_click(end.get_global_rect().get_center())
	_controller.call("RequestEndGame")
	_controller.call("Sell")
	_key(KEY_ESCAPE)
	await process_frame
	await process_frame
	var result := _view()
	var elapsed_seconds := floori(float(frozen.trading_elapsed))
	var expected_duration := "%02d:%02d" % [floori(elapsed_seconds / 60.0), elapsed_seconds % 60]
	_check(result.state == "Settlement" and not modal.visible and _settlements == 1
		and not pause.is_visible_in_tree() and root.gui_get_focus_owner() == restart,
		"End opens one settlement, with no modal or pause shortcut")
	_check(result.end_reason == "PlayerTerminated" and result.actual_trading_duration == frozen.trading_elapsed
		and result.life_age == frozen.life_age and not result.is_death and reason.text.contains("主动结束")
		and duration.text.contains(expected_duration), "settlement displays the early termination reason, age and elapsed time")
	_check(_chart() == quotes and history.item_count == 3 and result.position == 1
		and result.market_price == frozen.market_price
		and is_equal_approx(float(result.equity), float(result.cash) + float(result.market_price)),
		"settlement values the open position at the frozen quote and preserves exactly the three fills")
	_check(result_chart.is_visible_in_tree() and result_chart.get("_display_duration") == frozen.trading_elapsed
		and (result_chart.get("_points") as PackedVector2Array) == quotes.points
		and result_chart.get_global_rect().end.y <= scene.size.y,
		"the early chart uses the actual time span and published quotes and fits the window")
	_check(quotes.events.size() > 0 and event_log.item_count == quotes.events.size(),
		"published life events and their timing survive voluntary settlement")

	_click(restart.get_global_rect().get_center())
	_check(_view().state == "Countdown" and _view().end_reason == "" and _view().previous_state == ""
		and not modal.visible and history.item_count == 0 and _chart().trades.is_empty(), "restart clears every pause and result")
	_key(KEY_ESCAPE)
	await process_frame
	await process_frame
	var draws: Array[int] = [0]
	result_chart.draw.connect(func() -> void: draws[0] += 1)
	_click(end.get_global_rect().get_center())
	await process_frame
	await process_frame
	result = _view()
	_check(_settlements == 2 and result.end_reason == "PlayerTerminated" and result.actual_trading_duration == 0.0
		and result.equity == "1000.00" and result.trade_count == 0 and duration.text.contains("00:00"),
		"ending during countdown produces a zero-duration settlement with the opening balance")
	_check(result_chart.get("_display_duration") == 0.0
		and (result_chart.get("_points") as PackedVector2Array) == PackedVector2Array([Vector2(0.0, opening_price)])
		and draws[0] > 0, "single-point settlement chart draws at time zero")
	_click(home.get_global_rect().get_center())
	_key(KEY_ESCAPE)
	_check(_view().is_empty() and flow.call("GetFlowView").stage == "MainMenu" and not modal.visible and _chart().points.is_empty(),
		"returning home clears the round and leaves Escape free")
	print("PAUSE_SMOKE %s" % ("PASS" if _failures == 0 else "FAIL"))
	quit(0 if _failures == 0 else 1)


## 在根视口的 [param position] 注入鼠标移动及完整左键点击，由 Godot 按层级传给控件。
func _click(position: Vector2) -> void:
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


## 在根视口注入 [param code] 的按下和释放。若 [param echo_only] 为真，只注入自动重复事件。
func _key(code: Key, echo_only: bool = false) -> void:
	var down := InputEventKey.new()
	down.keycode = code
	down.pressed = true
	down.echo = echo_only
	root.push_input(down, true)
	if not echo_only:
		var up := down.duplicate() as InputEventKey
		up.pressed = false
		root.push_input(up, true)


## 返回实际控制器提供的会话与账户视图快照。
func _view() -> Dictionary:
	return _controller.call("GetView")


## 返回实际控制器提供的已公开行情与成交数据。
func _chart() -> Dictionary:
	return _controller.call("GetChart")


## 记录控制器在结算状态下发出的通知次数，供重复结算断言使用。
func _track_settlement() -> void:
	if _view().state == "Settlement":
		_settlements += 1


## 检查 [param condition]，失败时输出 [param description] 并累计失败次数。返回传入的条件值。
func _check(condition: bool, description: String) -> bool:
	if not condition:
		_failures += 1
		printerr("FAIL: " + description)
	return condition
