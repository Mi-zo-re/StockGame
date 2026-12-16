extends Control
## 绘制全局和结算行情图，并提供坐标轴、折线裁剪与成交标记的共用绘制逻辑。

const UI := preload("res://Source/Views/ui.gd")
var _display_duration := 0.0
var _decimals: int
var _points := PackedVector2Array()
var _trades: Array = []
var _events: Array = []
var _chart_style: Dictionary
var _dimensions: Dictionary
var _axis_font_size: int
var _compact := false
var _show_viewport := false
# 保存主图请求的完整窗口，绘制时按最新报价范围重新裁剪。
var _viewport_window := Vector2.ZERO


## 初始化报价精度、图表样式和观察窗口高亮，并在调整尺寸时重绘。[br]
## [param config] 为控制器提供的展示配置。[br]
## [param compact] 启用侧栏图规格和精简刻度，默认使用大图规格。
func setup(config: Dictionary, compact: bool = false) -> void:
	_decimals = config.price_decimals
	_chart_style = config.ui.charts
	_dimensions = _chart_style.compact if compact else _chart_style.regular
	_compact = compact
	_show_viewport = compact and config.chart.show_overview_viewport
	_axis_font_size = int(_dimensions.axis_font_size)
	custom_minimum_size = Vector2(_dimensions.minimum_width, _dimensions.minimum_height)
	size_flags_vertical = Control.SIZE_EXPAND_FILL
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	clip_contents = true
	resized.connect(queue_redraw)


## 保存本次绘图快照。新报价更新全局图的时间范围，下一帧按最新范围重新投影全部历史。[br]
## [param data] 包含报价点、成交和人生事件。各历史项都使用交易秒数及单份价格定位。[br]
## [param duration] 为结算图使用的实际结束秒数，可为零。省略时横轴止于最新公开报价，无报价时为零。
func display(data: Dictionary, duration: float = -1.0) -> void:
	_points = data.points
	_trades = data.trades
	_events = data.get("events", [])
	_display_duration = duration if duration >= 0.0 else (0.0 if _points.is_empty() else _points[-1].x)
	queue_redraw()


## 清空已保存的数据，并请求重画以移除上一局的曲线和标记。
func clear() -> void:
	_points = PackedVector2Array()
	_trades = []
	_events = []
	_display_duration = 0.0
	_viewport_window = Vector2.ZERO
	queue_redraw()


## 保存侧栏图要高亮的实时窗口，绘制时再与当时的报价范围求交集。[br]
## [param window] 的 X 和 Y 分别是实时图当前的绝对起止秒数。
func set_viewport_window(window: Vector2) -> void:
	if _show_viewport and window != _viewport_window:
		_viewport_window = window
		queue_redraw()


## 返回实时窗口在当前横轴内的可见区间。两端重合时跳过高亮绘制。
func _visible_viewport_window() -> Vector2:
	return _viewport_window.clamp(Vector2.ZERO, Vector2(_display_duration, _display_duration))


## 根据已公开报价计算全局图价格范围，包含单点和横盘时的留白。
## 返回纵轴下限与上限。调用方需先确认存在公开报价。
func _published_price_range() -> Vector2:
	var low := _points[0].y
	var high := low
	for point in _points:
		low = minf(low, point.y)
		high = maxf(high, point.y)
	# 单点和横盘时也留出纵轴范围，确保价格映射的分母大于零。
	var minimum_padding: float = _chart_style.minimum_price_padding_ticks * pow(10.0, -_decimals)
	var padding := maxf((high - low) * _chart_style.price_range_padding_ratio,
		maxf(absf(high) * _chart_style.flat_price_padding_ratio, minimum_padding))
	return Vector2(low - padding, high + padding)


## 绘制全局或结算行情图及成交标记，侧栏图使用紧凑刻度和较小的标记。
func _draw() -> void:
	if _points.is_empty():
		return
	var prices := _published_price_range()
	var duration := _display_duration
	var last_tick := UI.seconds_text(duration) + "s"
	if duration > 0.0 and last_tick == "0s":
		last_tick = "<0.01s"
	var plot := _plot_rect(prices, last_tick)
	if not plot.has_area():
		return
	# 零时长只有原点一笔报价。给投影一个非零分母，同时不生成后续时间刻度。
	var domain := Rect2(0.0, prices.x, duration if duration > 0.0 else 1.0, prices.y - prices.x)
	var visible_window := _visible_viewport_window()
	if _show_viewport and visible_window.y > visible_window.x:
		var left := plot.position.x + visible_window.x / domain.size.x * plot.size.x
		var width := (visible_window.y - visible_window.x) / domain.size.x * plot.size.x
		draw_rect(Rect2(left, plot.position.y, width, plot.size.y), Color(UI.ACCENT, _chart_style.viewport_highlight_opacity))

	var price_divisions := int(_dimensions.price_divisions)
	for i in range(price_divisions + 1):
		var fraction := float(i) / price_divisions
		_draw_y_tick(plot, fraction, _format_price(lerpf(prices.y, prices.x, fraction)))
	_draw_x_tick(plot, 0.0, "0s")
	if duration > 0.0:
		var configured_divisions := int(_dimensions.time_divisions)
		var time_divisions := configured_divisions if _compact else clampi(floori(duration), 1, configured_divisions)
		for i in range(1, time_divisions + 1):
			var fraction := float(i) / time_divisions
			_draw_x_tick(plot, fraction, last_tick if i == time_divisions else UI.seconds_text(duration * fraction) + "s")
	_draw_curve(plot, domain, _points[-1].x)
	draw_circle(_project(_points[-1], plot, domain), _dimensions.point_radius, UI.TEXT, true, -1.0, true)
	_draw_event_markers(plot, domain, duration)
	# 保留逐笔成交的真实时间。全局图延伸到成交时刻后，标记自然进入绘图区。
	_draw_trade_markers(plot, domain, duration)


## 用菱形标出窗口内已发生的人生事件。[br]
## [param plot] 为可绘制矩形，[param domain] 为时间和价格窗口，[param known_until] 为已公开的最晚秒数。
func _draw_event_markers(plot: Rect2, domain: Rect2, known_until: float) -> void:
	var radius: float = _dimensions.point_radius
	for event: Dictionary in _events:
		var point := Vector2(event.time, event.price)
		if float(event.time) > known_until or not domain.has_point(point):
			continue
		var center := _project(point, plot, domain)
		draw_colored_polygon(PackedVector2Array([
			center + Vector2(0, -radius), center + Vector2(radius, 0),
			center + Vector2(0, radius), center + Vector2(-radius, 0)]), UI.SECONDARY_BUTTON)


## 为轴标签预留空间。[br]
## [param prices] 依次为价格下限和上限，[param right_tick] 为横轴最宽的右侧标签。[br]
## [param minimum_left] 为绘图区最小左边距，允许实时图在报价变化时保持布局稳定。[br]
## 返回控件内有效的绘图区。空间不足时返回空矩形。
func _plot_rect(prices: Vector2, right_tick: String, minimum_left: float = 0.0) -> Rect2:
	var label_width := maxf(_text_width(_format_price(prices.x)), _text_width(_format_price(prices.y)))
	var left := maxf(minimum_left, label_width + _chart_style.price_axis_label_padding)
	var right := maxf(_chart_style.time_axis_minimum_right_padding, _text_width(right_tick) * 0.5 + _chart_style.time_axis_label_padding)
	var top: float = _dimensions.plot_top
	var bottom: float = _dimensions.plot_bottom
	var extent := Vector2(size.x - left - right, size.y - top - bottom)
	return Rect2(Vector2(left, top), extent) if extent.x > 0.0 and extent.y > 0.0 else Rect2()


## 绘制一条横向价格网格线及其标签。[br]
## [param plot] 为绘图区，[param fraction] 为自上而下的比例，[param caption] 为刻度文本。
## [param emphasized] 控制是否突出当前价格刻度。
func _draw_y_tick(plot: Rect2, fraction: float, caption: String, emphasized: bool = false) -> void:
	var y := plot.position.y + plot.size.y * fraction
	var grid_color := Color(UI.ACCENT, _chart_style.price_highlight_opacity) if emphasized else UI.BORDER
	draw_line(Vector2(plot.position.x, y), Vector2(plot.end.x, y), grid_color)
	var label_position := Vector2(plot.position.x - _text_width(caption) - _chart_style.price_axis_label_gap,
		y + _chart_style.price_axis_label_baseline)
	draw_string(get_theme_default_font(), label_position, caption,
		HORIZONTAL_ALIGNMENT_LEFT, -1, _axis_font_size, UI.ACCENT if emphasized else UI.MUTED)


## 绘制一条竖向时间网格线及其标签。[br]
## [param plot] 为绘图区，[param fraction] 为从左到右的比例，[param caption] 为刻度文本。
## [param emphasized] 控制是否突出当前时间参考线。
func _draw_x_tick(plot: Rect2, fraction: float, caption: String, emphasized: bool = false) -> void:
	var x := plot.position.x + plot.size.x * fraction
	var grid_color := Color(UI.ACCENT, _chart_style.time_highlight_opacity) if emphasized else UI.BORDER
	draw_line(Vector2(x, plot.position.y), Vector2(x, plot.end.y), grid_color)
	draw_string(get_theme_default_font(), Vector2(x - _text_width(caption) * 0.5, plot.end.y + _dimensions.time_label_baseline), caption,
		HORIZONTAL_ALIGNMENT_LEFT, -1, _axis_font_size, UI.ACCENT if emphasized else UI.MUTED)


## 生成窗口内可绘制的行情线段。[br]
## [param domain] 以时间为横轴、价格为纵轴，[param known_until] 为已到达的交易秒数。[br]
## [param held_price] 为当前生效报价。传入数值时，将最后一笔已知报价延续到当前时间。[br]
## 返回按相邻端点成对排列的裁剪后坐标。
func _curve_segments(domain: Rect2, known_until: float, held_price: float = NAN) -> PackedVector2Array:
	var segments := PackedVector2Array()
	if _points.is_empty() or _points[0].x > known_until:
		return segments
	var previous := _points[0]
	for i in range(1, _points.size()):
		var point := _points[i]
		# 先按时间排除未经公开的点，避免用未来端点计算裁剪交点。
		if point.x > known_until:
			break
		if point.x >= domain.position.x:
			_append_clipped(segments, previous, point, domain)
		previous = point
	if not is_nan(held_price) and previous.x < known_until:
		_append_clipped(segments, previous, Vector2(known_until, held_price), domain)
	return segments


## 将裁剪后的行情线段投影至绘图区，用圆形接点减少急转处的尖刺。[br]
## [param plot] 为绘图区，[param domain] 为数据窗口，[param known_until] 为可用行情的最晚秒数。[br]
## [param held_price] 为可延续到当前时刻的报价，默认不延续。
func _draw_curve(plot: Rect2, domain: Rect2, known_until: float, held_price: float = NAN) -> void:
	var segments := _curve_segments(domain, known_until, held_price)
	if segments.is_empty():
		return
	var width: float = _dimensions.curve_width
	for i in range(segments.size()):
		segments[i] = _project(segments[i], plot, domain)
	draw_multiline(segments, UI.TEXT, width, true)
	for i in range(0, segments.size(), 2):
		draw_circle(segments[i], width * 0.5, UI.TEXT, true, -1.0, true)


## 使用成交时刻和成交价定位标记，画出绿色买入和红色卖出箭头，并裁剪越过绘图区的部分。侧栏规格使用较小的箭头。[br]
## [param plot] 为控件内的绘图区，[param domain] 为时间和价格的数据窗口，[param known_until] 为可画成交的最晚秒数，含该时刻。
func _draw_trade_markers(plot: Rect2, domain: Rect2, known_until: float) -> void:
	if _trades.is_empty():
		return
	var boundary := PackedVector2Array([plot.position, Vector2(plot.end.x, plot.position.y), plot.end, Vector2(plot.position.x, plot.end.y)])
	var half_width: float = _dimensions.trade_marker_half_width
	var height: float = _dimensions.trade_marker_height

	for trade: Dictionary in _trades:
		# 先用原始成交秒数判断是否到时，避免坐标舍入丢失恰好发生在截止时刻的标记。
		if float(trade.time) > known_until:
			continue
		var point := Vector2(trade.time, trade.price)
		if point.x < domain.position.x or point.x > domain.end.x or point.y < domain.position.y or point.y > domain.end.y:
			continue
		var anchor := _project(point, plot, domain)
		var bought: bool = trade.side == "Buy"
		var tail := height if bought else -height
		var marker := PackedVector2Array([anchor, anchor + Vector2(-half_width, tail), anchor + Vector2(half_width, tail)])
		if plot.has_point(marker[1]) and plot.has_point(marker[2]):
			draw_colored_polygon(marker, UI.ACCENT if bought else UI.LOSS)
			marker.append(anchor)
			draw_polyline(marker, UI.BACKGROUND, -1.0)
		else:
			for clipped in Geometry2D.intersect_polygons(marker, boundary):
				draw_colored_polygon(clipped, UI.ACCENT if bought else UI.LOSS)


## 求线段从两个坐标轴进入和离开窗口的参数区间，并写入实际交点。[br]
## [param segments] 接收两个有效端点，[param start] 和 [param finish] 为线段端点，[param domain] 为数据窗口。
static func _append_clipped(segments: PackedVector2Array, start: Vector2, finish: Vector2, domain: Rect2) -> void:
	var direction := finish - start
	var enter := 0.0
	var exit := 1.0
	for axis in range(2):
		if direction[axis] == 0.0:
			if start[axis] < domain.position[axis] or start[axis] > domain.end[axis]:
				return
			continue
		var a: float = (domain.position[axis] - start[axis]) / direction[axis]
		var b: float = (domain.end[axis] - start[axis]) / direction[axis]
		enter = maxf(enter, minf(a, b))
		exit = minf(exit, maxf(a, b))
		if enter >= exit:
			return
	segments.append(start.lerp(finish, enter))
	segments.append(start.lerp(finish, exit))


## 把时间与价格映射到控件局部坐标。[br]
## [param point] 为交易秒数与价格，[param plot] 为绘图区，[param domain] 为时间与价格窗口。[br]
## 返回投影位置。价格越高，返回的纵坐标越小。
func _project(point: Vector2, plot: Rect2, domain: Rect2) -> Vector2:
	return Vector2(
		plot.position.x + (point.x - domain.position.x) / domain.size.x * plot.size.x,
		plot.end.y - (point.y - domain.position.y) / domain.size.y * plot.size.y
	)


## 按图表轴标签的字号测量 [param value]，返回控件逻辑像素宽度。
func _text_width(value: String) -> float:
	return get_theme_default_font().get_string_size(value, HORIZONTAL_ALIGNMENT_LEFT, -1, _axis_font_size).x


## 按配置给 [param value] 保留价格小数位，返回用于纵轴的报价文本。
func _format_price(value: float) -> String:
	return "%.*f" % [_decimals, value]
