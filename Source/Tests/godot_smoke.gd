extends SceneTree
## 驱动默认人生模拟直至死亡，验证成交、事件、失效结算及重开路径。

const TradingChart := preload("res://Source/Views/trading_chart.gd")
const PriceChart := preload("res://Source/Views/price_chart.gd")

var _failures := 0
var _controller: Node
var _flow: Node
var _settlement_changes := 0
var _draws := 0


## 场景树初始化时安排测试，在根节点就绪后开始执行。
func _initialize() -> void:
	call_deferred("_run")


## 实例化主场景，通过按钮信号走完交易和结算流程，然后用进程退出码报告测试结果。
## 命令行有 [code]--home[/code] 时测试从结算页回到首页后开局，否则直接测试重开。
func _run() -> void:
	var scene: Node = load("res://Source/Scenes/Main.tscn").instantiate()
	root.add_child(scene)
	await process_frame
	_controller = scene.get_node("GameController")
	_flow = scene.get_node("GameFlowController")
	var start := scene.find_child("StartButton", true, false) as Button
	var buy := scene.find_child("BuyButton", true, false) as Button
	var sell := scene.find_child("SellButton", true, false) as Button
	var restart := scene.find_child("RestartButton", true, false) as Button
	var home := scene.find_child("HomeButton", true, false) as Button
	var history := scene.find_child("TradeHistory", true, false) as ItemList
	var count := scene.find_child("CountdownNumber", true, false) as Label
	var live_chart := scene.find_child("LiveChart", true, false) as TradingChart
	var overview := scene.find_child("OverviewChart", true, false) as PriceChart
	var settlement_chart := scene.find_child("SettlementChart", true, false) as Control
	var event_log := scene.find_child("SettlementLifeEvents", true, false) as ItemList
	if not _check(start and buy and sell and restart and home and history and count and live_chart and overview and settlement_chart,
		"scene includes the expected controls"):
		quit(1)
		return
	live_chart.draw.connect(func() -> void: _draws += 1)
	settlement_chart.draw.connect(func() -> void: _draws += 1)
	_controller.connect(&"ViewChanged", _track_state)
	_check(_flow.call("GetFlowView").stage == "MainMenu" and _view().is_empty(), "starts at main menu without a round")
	_open_preparation(scene)
	var human: Dictionary = _flow.call("GetFlowView").human
	var opening_price := float(human.initial_value)
	var opening_window := Vector2(opening_price - 20.0, opening_price + 20.0)
	var config: Dictionary = _controller.call("GetConfig")
	var reference: float = config.trading_duration
	_check(start.is_visible_in_tree() and _view().state == "Ready", "confirmation opens preparation")
	var start_tick := Time.get_ticks_msec()
	start.pressed.emit()
	_check(_view().state == "Countdown" and count.text == "3", "button enters countdown showing 3")
	_check(buy.disabled and sell.disabled and _chart().points.size() == 1, "countdown exposes only initial quote and locks trade")
	_check(overview._display_duration == 0.0, "overview opens at zero seconds")
	_check(is_equal_approx(_chart().points[0].y, opening_price) and float(_view().market_price) == opening_price,
		"opening quote uses the confirmed human value")
	_check(live_chart.time_window() == Vector2(-6.0, 24.0) and live_chart.price_window().is_equal_approx(opening_window)
		and live_chart.cost_indicator() == TradingChart.CostIndicator.HIDDEN,
		"countdown chart starts with an empty cost overlay and a full time window")
	_controller.call("Buy")
	_check(_view().trade_count == 0, "C# rejects countdown order")

	var digits: Array[String] = [count.text]
	var guard := start_tick + 5000
	while _view().state == "Countdown" and Time.get_ticks_msec() < guard:
		await process_frame
		if digits.back() != count.text:
			digits.append(count.text)
	_check(digits == ["3", "2", "1"], "all countdown digits shown")
	if not _check(_view().state == "Trading" and Time.get_ticks_msec() - start_tick >= 3000, "three real seconds before trading"):
		quit(1)
		return
	_check(_view().seconds == 0 and not buy.disabled and sell.disabled and _view().life_debug.is_empty(),
		"elapsed time starts at zero, orders are enabled and debug data is hidden")
	for i in range(12):
		buy.pressed.emit()
	_check(_view().position == 12 and buy.disabled and not sell.disabled, "twelve rapid buys hit cap and refresh controls")
	_check(live_chart.cost_indicator() == TradingChart.CostIndicator.IN_RANGE, "buying shows the holding cost")
	buy.pressed.emit()
	_check(_view().trade_count == 12, "forced click cannot exceed cap")
	sell.pressed.emit()
	_check(_view().position == 11 and _view().trade_count == 13 and not buy.disabled, "sell re-enables buy and records fill")
	var points: PackedVector2Array = _chart().points
	guard = start_tick + 8000
	while _view().market_index < 2 and Time.get_ticks_msec() < guard:
		await process_frame
	points = _chart().points
	_check(points.size() >= 3 and is_equal_approx(points[-1].x, _view().market_index * config.price_interval),
		"chart publishes due points only")
	_check(_view().seconds >= 1 and _view().life_age > 0.0, "trading elapsed time and age advance")
	_check(absf(float(_view().market_price) - points[-1].y) < 0.005,
		"chart projection matches the displayed quote within half a cent")
	_check(live_chart.size.x >= 240 and live_chart.size.y >= 230, "live chart gets a usable layout")
	_check(overview.is_visible_in_tree() and overview.global_position.x > live_chart.get_global_rect().end.x
		and overview.get_global_rect().end.y < buy.global_position.y, "overview sits above the account and to the right of the live chart")
	_check((overview.get("_points") as PackedVector2Array) == points, "both charts share the published price series")
	_check(overview._display_duration == points[-1].x, "overview ends at the latest quote")
	_check(live_chart.time_window() == Vector2(-6.0, 24.0)
		and overview._visible_viewport_window() == Vector2(0.0, points[-1].x),
		"overview highlights only the published portion of the opening live window")
	root.size = Vector2i(900, 640)
	await process_frame
	await process_frame
	_check(buy.get_global_rect().end.y <= scene.size.y and sell.get_global_rect().end.x <= scene.size.x,
		"orders fit at the minimum scene size")
	while _view().trading_elapsed < 19.0 and Time.get_ticks_msec() - start_tick < 25000:
		await process_frame
	var latest_points: PackedVector2Array = _chart().points
	_check(live_chart.time_window().x > -6.0 and overview._display_duration == latest_points[-1].x
		and overview._display_duration > points[-1].x
		and overview._visible_viewport_window() == Vector2(0.0, latest_points[-1].x),
		"the overview extends with quotes as the live viewport starts scrolling")

	guard = start_tick + ceili(reference * 1000.0) + 6500
	while _view().state != "Settlement" and Time.get_ticks_msec() < guard:
		await process_frame
	var round_elapsed := Time.get_ticks_msec() - start_tick
	if not _check(_view().state == "Settlement", "settles automatically"):
		quit(1)
		return
	var result := _view()
	var final_chart := _chart()
	points = final_chart.points
	_check(result.end_reason in ["CausalExhaustion", "NaturalLifespanLimit"] and result.is_death
		and result.life_age >= 5.0 and result.life_age <= 120.0 and result.actual_trading_duration <= reference
		and not scene.find_child("EndReasonLabel", true, false).text.contains("时间耗尽"),
		"natural settlement reports a life death reason and age")
	_check(absf(round_elapsed / 1000.0 - 3.0 - result.actual_trading_duration) < 1.5,
		"death follows the real trading clock (%d ms including countdown)" % round_elapsed)
	_check(points.size() == result.market_index + 3 and is_equal_approx(points[-1].x, result.actual_trading_duration)
		and points[-1].y == 0.0 and is_equal_approx(points[-2].y, float(result.last_market_price)),
		"the chart holds the last live quote until death and then marks zero")
	_check(result.position == 11 and result.equity == result.cash and result.market_price == "0.00"
		and result.position_value == "0.00" and float(result.unrealized) < 0.0 and not result.can_sell,
		"expired holdings remain visible but are written down without a sale")
	_check(not final_chart.events.is_empty() and event_log.item_count == final_chart.events.size()
		and final_chart.events[-1].time < result.actual_trading_duration,
		"settlement shows all published events and no event at or after death")
	_check(final_chart.trades.size() == 13 and history.item_count == 13 and history.get_item_text(12).contains("卖出"),
		"all fills reach the settlement chart and history")
	_check(scene.find_child("SettledHumanLabel", true, false).text.contains(human.name),
		"settlement identifies the confirmed human")
	_controller.call("Sell")
	await process_frame
	_check(_settlement_changes == 1 and _view() == result, "settlement fires once and post-deadline trade cannot mutate it")
	_check(settlement_chart.is_visible_in_tree() and settlement_chart.size.x >= 240 and _draws > 0, "visible charts draw at usable dimensions")
	_check(not live_chart.is_visible_in_tree() and live_chart.time_window().is_equal_approx(
		Vector2(result.actual_trading_duration - 24.0, result.actual_trading_duration + 6.0)),
		"live chart freezes at the reported death time")

	if "--home" in OS.get_cmdline_user_args():
		var previous_run: String = _flow.call("GetFlowView").run_id
		home.pressed.emit()
		_check(_flow.call("GetFlowView").stage == "MainMenu" and _view().is_empty() and _chart().points.is_empty(),
			"return to menu clears run and round")
		_open_preparation(scene)
		var new_flow: Dictionary = _flow.call("GetFlowView")
		_check(new_flow.run_id != previous_run, "a new run has a distinct identity")
		var new_price := float(new_flow.human.initial_value)
		opening_window = Vector2(new_price - 20.0, new_price + 20.0)
		start.pressed.emit()
	else:
		restart.pressed.emit()
		_check(_flow.call("GetFlowView").human == human, "restart retains the confirmed human")
	result = _view()
	_check(result.state == "Countdown" and result.cash == "1000.00" and result.position == 0 and result.trade_count == 0
		and _chart().points.size() == 1 and _chart().trades.is_empty() and history.item_count == 0,
		"new round clears cash, markers, history and clock")
	_check(live_chart.time_window() == Vector2(-6.0, 24.0) and live_chart.price_window().is_equal_approx(opening_window)
		and live_chart.cost_indicator() == TradingChart.CostIndicator.HIDDEN
		and overview._points.size() == 1 and overview._display_duration == 0.0,
		"new round resets both charts and hides cost markers")
	if not "--home" in OS.get_cmdline_user_args():
		guard = Time.get_ticks_msec() + 6000
		while _view().market_index < 2 and Time.get_ticks_msec() < guard:
			await process_frame
		var replay: PackedVector2Array = _chart().points
		_check(replay.size() >= 3 and replay.slice(0, 3) == points.slice(0, 3),
			"restarting with the same human reproduces the opening price sequence")
	print("GODOT_SMOKE %s (%d ms, %d chart draws)" % ["PASS" if _failures == 0 else "FAIL", round_elapsed, _draws])
	quit(0 if _failures == 0 else 1)


## 通过 [param scene] 中的菜单、首张候选卡和确认按钮进入交易准备。
func _open_preparation(scene: Node) -> void:
	scene.find_child("StartGameButton", true, false).pressed.emit()
	var card := scene.find_child("HumanCard1", true, false)
	card.find_child("SelectButton", true, false).pressed.emit()
	scene.find_child("HumanConfirmButton", true, false).pressed.emit()


## 通过实际场景中的 C# 控制器读取界面状态。
## 返回包含当前阶段、账户数据、买卖可用性和交易时钟的字典。
func _view() -> Dictionary:
	return _controller.call("GetView")


## 通过实际场景中的 C# 控制器读取图表数据。
## 返回包含报价点与成交记录的字典，盘中报价点只覆盖已公开时间。
func _chart() -> Dictionary:
	return _controller.call("GetChart")


## 监听界面刷新信号，累计进入结算后的通知次数，用于检查结算只触发一次。
func _track_state() -> void:
	if _view().state == "Settlement":
		_settlement_changes += 1


## 执行一条场景断言，失败时累计次数并写入错误输出。[br]
## [param condition] 为测试条件，为真时通过。[br]
## [param description] 为失败时输出的断言说明。[br]
## 返回 [param condition]，调用方据此决定是否提前退出。
func _check(condition: bool, description: String) -> bool:
	if not condition:
		_failures += 1
		printerr("FAIL: " + description)
	return condition
