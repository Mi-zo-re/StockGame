extends SceneTree
## 驱动真实 Godot 场景完成一次实时交易流程，验证界面、账户、结算和重开之间的连通性。

const TradingChart := preload("res://Source/Views/trading_chart.gd")

var _failures := 0
var _controller: Node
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
	var start := scene.find_child("StartButton", true, false) as Button
	var buy := scene.find_child("BuyButton", true, false) as Button
	var sell := scene.find_child("SellButton", true, false) as Button
	var restart := scene.find_child("RestartButton", true, false) as Button
	var home := scene.find_child("HomeButton", true, false) as Button
	var history := scene.find_child("TradeHistory", true, false) as ItemList
	var count := scene.find_child("CountdownNumber", true, false) as Label
	var live_chart := scene.find_child("LiveChart", true, false) as TradingChart
	var overview := scene.find_child("OverviewChart", true, false) as Control
	var settlement_chart := scene.find_child("SettlementChart", true, false) as Control
	if not _check(start and buy and sell and restart and home and history and count and live_chart and overview and settlement_chart,
		"scene includes the expected controls"):
		quit(1)
		return
	live_chart.draw.connect(func() -> void: _draws += 1)
	settlement_chart.draw.connect(func() -> void: _draws += 1)
	_controller.connect(&"ViewChanged", _track_state)
	_check(start.is_visible_in_tree() and _view().state == "Ready", "starts at main menu")
	var start_tick := Time.get_ticks_msec()
	start.pressed.emit()
	_check(_view().state == "Countdown" and count.text == "3", "button enters countdown showing 3")
	_check(buy.disabled and sell.disabled and _chart().points.size() == 1, "countdown exposes only initial quote and locks trade")
	_check(live_chart.time_window() == Vector2(-6.0, 24.0) and live_chart.price_window() == Vector2(30.0, 70.0)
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
	_check(_view().seconds == 180 and not buy.disabled and sell.disabled, "live timer and initial button states")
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
	_check(points.size() >= 3 and points.size() < 361 and is_equal_approx(points[-1].x, _view().market_index * 0.5),
		"chart publishes due points only")
	_check(_view().seconds < 180 and float(_view().market_price) == snappedf(points[-1].y, 0.01), "chart, clock and quote agree")
	_check(live_chart.size.x >= 240 and live_chart.size.y >= 230, "live chart gets a usable layout")
	_check(overview.is_visible_in_tree() and overview.global_position.x > live_chart.get_global_rect().end.x
		and overview.get_global_rect().end.y < buy.global_position.y, "overview sits above the account and to the right of the live chart")
	_check((overview.get("_points") as PackedVector2Array) == points, "both charts share the published price series")
	_check(live_chart.time_window() == Vector2(-6.0, 24.0) and overview.get("_viewport_window") == Vector2(0.0, 24.0),
		"both viewports remain fixed before the time threshold")
	root.size = Vector2i(900, 640)
	await process_frame
	await process_frame
	_check(buy.get_global_rect().end.y <= scene.size.y and sell.get_global_rect().end.x <= scene.size.x,
		"orders fit at the minimum scene size")
	while _view().trading_elapsed < 19.0 and Time.get_ticks_msec() - start_tick < 25000:
		await process_frame
	_check(live_chart.time_window().x > -6.0 and overview.get("_viewport_window").y > 24.0,
		"overview follows the live viewport after the time threshold")

	guard = start_tick + 190000
	while _view().state != "Settlement" and Time.get_ticks_msec() < guard:
		await process_frame
	var round_elapsed := Time.get_ticks_msec() - start_tick
	if not _check(_view().state == "Settlement", "settles automatically"):
		quit(1)
		return
	var result := _view()
	var final_chart := _chart()
	points = final_chart.points
	_check(result.end_reason == "TimeExpired" and result.actual_trading_duration == 180.0
		and result.configured_trading_duration == 180.0
		and scene.find_child("EndReasonLabel", true, false).text.contains("时间耗尽"),
		"natural settlement displays the reason and both durations")
	_check(round_elapsed >= 183000 and round_elapsed < 184500, "real-time countdown plus trading deadline (%d ms)" % round_elapsed)
	_check(points.size() == 361 and is_equal_approx(points[-1].x, 180.0) and
		is_equal_approx(float(result.market_price), points[-1].y), "all ticks including the terminal quote are present")
	_check(result.position == 11 and is_equal_approx(float(result.equity), float(result.cash) + 11 * float(result.market_price)),
		"unclosed holdings contribute to marked-to-market equity")
	_check(final_chart.trades.size() == 13 and history.item_count == 13 and history.get_item_text(12).contains("卖出"),
		"all fills reach the settlement chart and history")
	_controller.call("Sell")
	await process_frame
	_check(_settlement_changes == 1 and _view() == result, "settlement fires once and post-deadline trade cannot mutate it")
	_check(settlement_chart.is_visible_in_tree() and settlement_chart.size.x >= 240 and _draws > 0, "visible charts draw at usable dimensions")
	_check(not live_chart.is_visible_in_tree() and live_chart.time_window() == Vector2(156.0, 186.0),
		"live chart freezes at the terminal time while settlement renders the full chart")

	if "--home" in OS.get_cmdline_user_args():
		home.pressed.emit()
		_check(start.is_visible_in_tree() and _view().state == "Ready" and _chart().points.is_empty(), "return to menu clears round")
		start.pressed.emit()
	else:
		restart.pressed.emit()
	result = _view()
	_check(result.state == "Countdown" and result.cash == "1000.00" and result.position == 0 and result.trade_count == 0
		and _chart().points.size() == 1 and _chart().trades.is_empty() and history.item_count == 0,
		"new round clears cash, markers, history and clock")
	_check(live_chart.time_window() == Vector2(-6.0, 24.0) and live_chart.price_window() == Vector2(30.0, 70.0)
		and live_chart.cost_indicator() == TradingChart.CostIndicator.HIDDEN
		and (overview.get("_points") as PackedVector2Array).size() == 1,
		"new round resets both charts and hides cost markers")
	print("GODOT_SMOKE %s (%d ms, %d chart draws)" % ["PASS" if _failures == 0 else "FAIL", round_elapsed, _draws])
	quit(0 if _failures == 0 else 1)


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
