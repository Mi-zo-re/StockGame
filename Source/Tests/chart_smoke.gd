extends SceneTree
## 用固定报价验证实时图与全局图的坐标、裁剪和成本指示器，无需等待整局结束。

const PriceChart := preload("res://Source/Views/price_chart.gd")
const TradingChart := preload("res://Source/Views/trading_chart.gd")
const UI := preload("res://Source/Views/ui.gd")

## 记录侧栏图是否实际进入成交标记绘制，并保留原绘制行为。
class OverviewProbe extends PriceChart:
	var sides_drawn: Array[String] = []
	var time_labels: Array[String] = []

	## 记录横轴标签，再绘制原刻度。[br]
	## [param plot] 为局部绘图区，[param fraction] 为横轴比例，[param caption] 为标签文本。
	## [param emphasized] 控制是否高亮刻度。
	func _draw_x_tick(plot: Rect2, fraction: float, caption: String, emphasized: bool = false) -> void:
		time_labels.append(caption)
		super._draw_x_tick(plot, fraction, caption, emphasized)

	## 采集时间筛选后的买卖方向，再交给实际标记绘制。[br]
	## [param plot] 为局部绘图区，[param domain] 为实际时间和价格窗口，[param known_until] 为允许显示成交的最晚时刻。
	func _draw_trade_markers(plot: Rect2, domain: Rect2, known_until: float) -> void:
		for trade: Dictionary in _trades:
			if trade.time <= known_until:
				sides_drawn.append(trade.side)
		super._draw_trade_markers(plot, domain, known_until)

## 采集实际绘制的成本文本、颜色和相对纵向位置。
class TradingChartProbe extends TradingChart:
	var cost_caption := ""
	var cost_color := Color.TRANSPARENT
	var cost_fraction := -1.0

	## 记录传给绘制方法的内容，供断言检查状态、颜色和位置。[br]
	## [param plot] 为绘图区，[param line_y] 为虚线或箭头定位使用的纵坐标。[br]
	## [param caption] 为显示的均价文本和可选箭头，[param color] 为按实际盈利状态选择的颜色。
	func _draw_cost_label(plot: Rect2, line_y: float, caption: String, color: Color) -> void:
		cost_caption = caption
		cost_color = color
		cost_fraction = (line_y - plot.position.y) / plot.size.y
		super._draw_cost_label(plot, line_y, caption, color)

var _assertions := 0
var _failures := 0


## 将测试计划延迟到场景树就绪后执行。
func _initialize() -> void:
	call_deferred("_run")


## 使用真实控件和定值行情验证主图跟随、侧栏逐笔扩轴、纵轴投影、裁剪、高亮及成本标记。进程以退出码报告结果。
func _run() -> void:
	var scene := load("res://Source/Scenes/Main.tscn").instantiate() as Control
	root.add_child(scene)
	var config: Dictionary = scene.get_node("GameController").call("GetConfig")
	var chart := TradingChartProbe.new()
	chart.setup(config)
	root.add_child(chart)
	chart.size = Vector2(600, 320)
	var overview := OverviewProbe.new()
	overview.setup(config, true)
	root.add_child(overview)
	overview.position.y = 350
	overview.size = Vector2(240, 110)

	var area := Rect2(0, 0, 300, 200)
	var horizontal_cases := [
		[0.0, Vector2(-6, 24), 0.20], [6.0, Vector2(-6, 24), 0.40], [12.0, Vector2(-6, 24), 0.60],
		[18.0, Vector2(-6, 24), 0.80], [30.0, Vector2(6, 36), 0.80], [60.0, Vector2(36, 66), 0.80],
		[180.0, Vector2(156, 186), 0.80]
	]
	for entry in horizontal_cases:
		chart.set_trading_time(entry[0])
		var times := chart.time_window()
		_check(times.is_equal_approx(entry[1]), "time window at %ss" % entry[0])
		var now := chart._project(Vector2(entry[0], 50.0), area, Rect2(times.x, 30.0, times.y - times.x, 40.0))
		_check(is_equal_approx(now.x, 300.0 * float(entry[2])), "NOW moves freely and follows at the threshold")
	chart.set_trading_time(17.999)
	var before_threshold := chart.time_window()
	chart.set_trading_time(18.001)
	_check(is_equal_approx(before_threshold.x, -6.0) and absf(chart.time_window().x - before_threshold.x) < 0.002,
		"viewport transitions into scrolling without a jump")
	for center: float in [5.0, 50.0, 80.0]:
		chart.set_quote(_quote(center + 5.0, 0.0, 0, 0, center))
		var prices := chart.price_window()
		_check(prices == Vector2(center - 20.0, center + 20.0), "price range uses the viewport center")
		var above := chart._project(Vector2(12, center + 5.0), area, Rect2(-6, prices.x, 30, 40))
		var below := chart._project(Vector2(12, center - 5.0), area, Rect2(-6, prices.x, 30, 40))
		_check(is_equal_approx(above.y, 75.0) and is_equal_approx(below.y, 125.0), "price points move freely inside the dead zone")

	var domain := Rect2(5, 30, 30, 40)
	var demo := {"points": PackedVector2Array([Vector2(0, 20), Vector2(10, 40), Vector2(15, 80), Vector2(19, 50), Vector2(21, 900)]), "trades": []}
	chart.display(demo)
	var pieces := chart._curve_segments(domain, 20.0, 50.0)
	var expected := PackedVector2Array([Vector2(5, 30), Vector2(10, 40), Vector2(10, 40), Vector2(13.75, 70),
		Vector2(16.333334, 70), Vector2(19, 50), Vector2(19, 50), Vector2(20, 50)])
	_check(pieces.size() == expected.size(), "clipping keeps only segments that enter the window")
	for i in range(mini(pieces.size(), expected.size())):
		_check(pieces[i].is_equal_approx(expected[i]), "intersection %d uses original segment slope" % i)
	var published := {"points": PackedVector2Array([Vector2(0, 50), Vector2(1, 55), Vector2(3, 45)]), "trades": []}
	chart.display(published)
	var opening := chart._curve_segments(Rect2(-15, 30, 30, 40), 5.0, 45.0)
	_check(opening.size() > 0 and opening[0] == Vector2(0, 50) and opening[-1] == Vector2(5, 45),
		"pre-open and future regions remain empty")
	overview.display({"points": PackedVector2Array([Vector2(0, 50)]), "trades": []})
	await process_frame
	await process_frame
	_check(overview._display_duration == 0.0 and overview.time_labels == ["0s"],
		"the opening quote only shows the origin")

	overview.time_labels.clear()
	overview.display(published)
	var overview_prices := overview._published_price_range()
	for elapsed: float in [0.0, 12.0]:
		chart.set_trading_time(elapsed)
		overview.set_viewport_window(chart.time_window())
		_check(overview._visible_viewport_window() == Vector2(0, 3),
			"the live viewport highlight is limited to the published span")
	_check(overview_prices.is_equal_approx(Vector2(43.8, 56.2)), "overview fits the published range")
	var orders := [
		{"time": 1.2, "price": 55.0, "side": "Buy"}, {"time": 3.2, "price": 45.0, "side": "Sell"}
	]
	overview.display({"points": published.points, "trades": orders})
	await process_frame
	await process_frame
	_check(overview._display_duration == 3.0 and overview.time_labels.back() == "3s",
		"an order between quotes does not extend the time axis")
	_check(overview.sides_drawn.has("Buy") and not overview.sides_drawn.has("Sell"),
		"only trades inside the current quote span are displayed")
	var extended_points: PackedVector2Array = published.points.duplicate()
	extended_points.append(Vector2(4, 70))
	overview.time_labels.clear()
	overview.display({"points": extended_points, "trades": orders})
	await process_frame
	await process_frame
	_check(overview._display_duration == 4.0 and overview.time_labels.back() == "4s"
		and overview._published_price_range().is_equal_approx(Vector2(42, 73)),
		"the next quote redraws the time and price ranges")
	_check(overview.sides_drawn.has("Sell"), "the extension brings the existing sell marker into view")
	chart.set_trading_time(30.0)
	overview.set_viewport_window(chart.time_window())
	_check(overview._visible_viewport_window() == Vector2(4, 4), "a window beyond the quotes has no highlight")
	extended_points.append(Vector2(30, 50))
	overview.display({"points": extended_points, "trades": orders})
	_check(overview._visible_viewport_window() == Vector2(6, 30),
		"a quote update reclips the requested viewport to the new extent")
	overview.clear()
	_check(overview._display_duration == 0.0 and overview._visible_viewport_window() == Vector2.ZERO,
		"clearing resets the overview to a zero-length axis")

	chart.set_trading_time(5.0)
	var cases := [
		[0.0, 0, 0, TradingChart.CostIndicator.HIDDEN],
		[40.0, 1, 0, TradingChart.CostIndicator.IN_RANGE],
		[60.0, 1, 0, TradingChart.CostIndicator.IN_RANGE],
		[55.0, 1, 0, TradingChart.CostIndicator.IN_RANGE],
		[70.0, 1, 0, TradingChart.CostIndicator.IN_RANGE],
		[30.0, 1, 0, TradingChart.CostIndicator.IN_RANGE],
		[72.0, 1, 1, TradingChart.CostIndicator.ABOVE_RANGE],
		[28.0, 1, -1, TradingChart.CostIndicator.BELOW_RANGE],
		[40.0, 1, 0, TradingChart.CostIndicator.IN_RANGE],
		[0.0, 0, 0, TradingChart.CostIndicator.HIDDEN]
	]
	for entry in cases:
		chart.cost_caption = ""
		chart.set_quote(_quote(55.0, entry[0], entry[1], entry[2], 50.0))
		_check(chart.cost_indicator() == entry[3], "cost at %s selects the expected display" % entry[0])
		await process_frame
		await process_frame
		if entry[1] == 0:
			_check(chart.cost_caption.is_empty(), "no cost label is drawn for an empty position")
		else:
			var cost: float = entry[0]
			var expected_color := UI.ACCENT if cost < 55.0 else (UI.LOSS if cost > 55.0 else UI.TEXT)
			_check(chart.cost_color == expected_color, "actual market price sets the color at cost %s" % cost)
			var expected_fraction := clampf((70.0 - cost) / 40.0, 0.0, 1.0)
			_check(is_equal_approx(chart.cost_fraction, expected_fraction), "viewport bounds set the position at cost %s" % cost)
			if entry[2] != 0:
				var arrow := "▲" if entry[2] > 0 else "▼"
				_check(chart.cost_caption.begins_with(arrow) and chart.cost_caption.ends_with("%.2f" % cost),
					"out of range marker shows the direction and the true cost")
	chart.size = Vector2(420, 240)
	chart.set_vertical_state(Vector3(51.5, 54.0, 0))
	_check(chart.price_window() == Vector2(31.5, 71.5), "animated view projects using its render center")
	chart._chart_settings = config.chart.duplicate()
	chart._chart_settings.show_dead_zone_debug = true
	await process_frame
	await process_frame
	_check(chart.cost_indicator() == TradingChart.CostIndicator.HIDDEN, "resizing preserves empty position state")
	chart.clear()
	_check(chart.time_window() == Vector2(-6, 24), "clearing restores the opening window")
	print("CHART_SMOKE %s (%d assertions)" % ["PASS" if _failures == 0 else "FAIL", _assertions])
	quit(0 if _failures == 0 else 1)


## 模拟图表收到的展示数据。[br]
## [param price] 和 [param cost] 是当前价和成本，[param position] 是持仓份数。[br]
## [param range_side] 是桥接层的比较结果，[param center] 是观察中心。[br]
## 返回足够绘制成本指示器的字典。
func _quote(price: float, cost: float, position: int, range_side: int, center: float) -> Dictionary:
	return {"market_price_value": price, "average_cost_value": cost, "average_cost": "%.2f" % cost,
		"position": position, "chart_vertical_state": Vector3(center, center, range_side),
		"unrealized_sign": int(signf(price - cost)), "position_return_rate": ""}


## 记录 [param condition] 的断言结果，失败时输出 [param label]。
func _check(condition: bool, label: String) -> void:
	_assertions += 1
	if not condition:
		_failures += 1
		printerr("FAIL: " + label)
