extends "res://Source/Views/price_chart.gd"
## 在固定跨度的时间窗和纵轴死区内绘制已公开报价、成交和持仓成本。
##
## 横轴根据会话时间决定何时滚动，纵轴读取控制器计算的观察中心。现价参考线和成本指示器共用同一个绘制坐标系。

## 按当前持仓及实际绘制范围选择的成本指示器状态。
enum CostIndicator {
	## 空仓或尚无账户快照时隐藏指示器。
	HIDDEN,
	## 均价在可视范围内或恰等于边界时，显示水平虚线。
	IN_RANGE,
	## 均价高于可视范围时，在右上角显示箭头。
	ABOVE_RANGE,
	## 均价低于可视范围时，在右下角显示箭头。
	BELOW_RANGE
}

var _chart_settings: Dictionary
# 用公开参考时长估算刻度标签宽度，投影范围由 time_window() 计算。
var _reference_duration: float
var _time := 0.0
var _quote: Dictionary = {}
var _vertical_state := Vector3.ZERO


## 初始化实时图。调用方须在开始传入报价或设置时钟之前调用。[br]
## [param config] 提供预留横轴标签宽度的参考时长、报价精度和主图设置。[br]
## [param compact] 控制基类的布局尺寸和刻度字号，交易页使用默认的大图规格。
func setup(config: Dictionary, compact: bool = false) -> void:
	_chart_settings = config.chart
	_reference_duration = config.trading_duration
	super.setup(config, compact)


## 应用本帧行情和账户展示快照，并请求重绘。[br]
## [param view] 为控制器字典，数值报价与均价用于投影，持仓和盈亏符号控制指示器的可见性与颜色，[code]chart_vertical_state[/code] 提供绘制范围及精确成本分类。
func set_quote(view: Dictionary) -> void:
	_quote = view
	_vertical_state = view.chart_vertical_state
	queue_redraw()


## 在纵轴平滑时同步动画帧，只在状态变化时请求重绘。[br]
## [param state] 的 X 和 Y 分别是以元计的绘制中心与逻辑中心。Z 等于 1、0、-1 时分别表示成本高于、位于或低于当前绘制范围。
func set_vertical_state(state: Vector3) -> void:
	if state != _vertical_state:
		_vertical_state = state
		queue_redraw()


## 同步现价参考线和横轴跟随位置，并在时间改变时请求重绘。[br]
## [param elapsed] 是控制器提供的开盘后经过秒数。倒计时传零，结算时传最终交易秒数。
func set_trading_time(elapsed: float) -> void:
	if elapsed != _time:
		_time = elapsed
		queue_redraw()


## 计算横轴窗口，现价点到达跟随阈值前沿用开盘位置，到达阈值后滚动。[br]
## 返回绝对交易秒数的起点与终点。跨度恒定，窗口可包含负时间和当前时刻以后的留白。
func time_window() -> Vector2:
	var width: float = _chart_settings.horizontal_duration
	var initial_min := -width * float(_chart_settings.initial_position_ratio)
	var minimum := maxf(initial_min, _time - width * float(_chart_settings.follow_position_ratio))
	return Vector2(minimum, minimum + width)


## 以当前绘制中心价为基准确定纵轴范围。开局报价须先由 [method set_quote] 提供。[br]
## 返回以元计的最低与最高可见价格，二者各距绘制中心一个配置半幅。
func price_window() -> Vector2:
	var margin: float = _chart_settings.price_range
	return Vector2(_vertical_state.x - margin, _vertical_state.x + margin)


## 用持仓数量和 C# 的十进制边界比较结果决定成本展示方式。[br]
## 返回一个 [enum CostIndicator]，分别对应隐藏、范围内虚线、右上箭头或右下箭头。
func cost_indicator() -> CostIndicator:
	if _quote.is_empty() or _quote.position <= 0:
		return CostIndicator.HIDDEN
	if _vertical_state.z > 0:
		return CostIndicator.ABOVE_RANGE
	if _vertical_state.z < 0:
		return CostIndicator.BELOW_RANGE
	return CostIndicator.IN_RANGE


## 清除上一局的行情、持仓展示和观察窗口位置。
func clear() -> void:
	_time = 0.0
	_quote = {}
	_vertical_state = Vector3.ZERO
	super.clear()


## 在 Godot 绘制回调中采用当前横纵观察窗画出参考线、公开行情、成交和持仓成本。现价点的右侧保留不同底色。
func _draw() -> void:
	if _points.is_empty() or _quote.is_empty():
		return
	var times := time_window()
	var prices := price_window()
	var width: float = _chart_settings.horizontal_duration
	var reserved_price := _format_price(_chart_style.live_axis_reserved_price)
	var minimum_left: float = _text_width(reserved_price) + _chart_style.price_axis_label_padding
	var plot := _plot_rect(prices, UI.seconds_text(_reference_duration + width) + "s", minimum_left)
	if not plot.has_area():
		return
	var domain := Rect2(times.x, prices.x, width, prices.y - prices.x)
	var now := _project(Vector2(_time, _quote.market_price_value), plot, domain)
	draw_rect(Rect2(now.x, plot.position.y, plot.end.x - now.x, plot.size.y), Color(UI.BACKGROUND, _chart_style.future_area_opacity))
	if _chart_settings.show_dead_zone_debug:
		_draw_dead_zone_debug(plot, domain)
	_draw_axes(plot, domain, now)
	# 上一笔已公开报价持续生效到下一笔公布。曲线只延伸到 NOW。
	_draw_curve(plot, domain, _time, _quote.market_price_value)
	_draw_event_markers(plot, domain, _time)
	_draw_trade_markers(plot, domain, _time)
	_draw_cost(plot, domain)
	draw_circle(now, _dimensions.point_radius, UI.TEXT, true, -1.0, true)


## 绘制绝对时间刻度、价格轴及对齐真实报价点的两条参考线。[br]
## [param plot] 为控件内的绘图区，[param domain] 为交易秒数与价格组成的数据窗口。[br]
## [param now] 为现价点的控件局部坐标，横纵参考线在此相交。
func _draw_axes(plot: Rect2, domain: Rect2, now: Vector2) -> void:
	var time_step: float = _chart_settings.time_grid_interval
	for i in range(ceili(domain.position.x / time_step), floori(domain.end.x / time_step) + 1):
		var seconds := i * time_step
		_draw_x_tick(plot, (seconds - domain.position.x) / domain.size.x, UI.seconds_text(seconds) + "s")
	draw_line(Vector2(now.x, plot.position.y), Vector2(now.x, plot.end.y), Color(UI.ACCENT, _chart_style.time_highlight_opacity))
	var font := get_theme_default_font()
	var now_text := UI.text("now")
	var now_label := Vector2(now.x - _text_width(now_text) * 0.5,
		plot.position.y + font.get_ascent(_axis_font_size) + _chart_style.live_label_gap)
	draw_string(font, now_label,
		now_text, HORIZONTAL_ALIGNMENT_LEFT, -1, _axis_font_size, UI.ACCENT)

	var center := _vertical_state.x
	var price_range: float = _chart_settings.price_range
	var price_step: float = _chart_settings.price_grid_interval
	var now_fraction := (now.y - plot.position.y) / plot.size.y
	var label_gap: float = (font.get_height(_axis_font_size) + _chart_style.live_label_gap) / plot.size.y
	_draw_background_price_tick(plot, 0.0, center + price_range, now_fraction, label_gap)
	for i in range(1, ceili(price_range / price_step)):
		var offset := i * price_step
		var fraction := offset / (2.0 * price_range)
		_draw_background_price_tick(plot, 0.5 - fraction, center + offset, now_fraction, label_gap)
		_draw_background_price_tick(plot, 0.5 + fraction, center - offset, now_fraction, label_gap)
	_draw_background_price_tick(plot, 0.5, center, now_fraction, label_gap)
	_draw_background_price_tick(plot, 1.0, center - price_range, now_fraction, label_gap)
	_draw_y_tick(plot, now_fraction, _format_price(_quote.market_price_value), true)


## 绘制价格网格，并给真实现价的标签留出空间。[br]
## [param plot] 为绘图区，[param fraction] 是自上而下的刻度位置比例，[param price] 是以元计的刻度值。[br]
## [param now_fraction] 是现价的纵向位置比例，[param label_gap] 是容纳两个标签所需的最小高度比例。间距不足时仅绘制网格线。
func _draw_background_price_tick(plot: Rect2, fraction: float, price: float, now_fraction: float, label_gap: float) -> void:
	var caption := _format_price(price) if absf(fraction - now_fraction) >= label_gap else ""
	_draw_y_tick(plot, fraction, caption)


## 调试时绘制横轴两条阈值线、逻辑死区以及实际绘制范围。[br]
## [param plot] 为绘图区，[param domain] 为当前实际绘制的绝对时间和价格范围。逻辑死区在该范围内投影并裁剪。
func _draw_dead_zone_debug(plot: Rect2, domain: Rect2) -> void:
	var color := Color(UI.MUTED, _chart_style.dead_zone_guide_opacity)
	for ratio: float in [_chart_settings.initial_position_ratio, _chart_settings.follow_position_ratio]:
		var x := plot.position.x + ratio * plot.size.x
		draw_dashed_line(Vector2(x, plot.position.y), Vector2(x, plot.end.y), color)
	var dead_zone: float = _chart_settings.dead_zone_range
	var logical_center := _vertical_state.y
	var upper := _project(Vector2(_time, logical_center + dead_zone), plot, domain).y
	var lower := _project(Vector2(_time, logical_center - dead_zone), plot, domain).y
	draw_rect(plot.intersection(Rect2(plot.position.x, upper, plot.size.x, lower - upper)), Color(UI.ACCENT, _chart_style.dead_zone_opacity))
	for y: float in [upper, lower, plot.get_center().y]:
		if y >= plot.position.y and y <= plot.end.y:
			draw_dashed_line(Vector2(plot.position.x, y), Vector2(plot.end.x, y), color)
	var caption := UI.text("chart_debug_range") % [domain.position.x, domain.end.x, domain.position.y, domain.end.y]
	var label_offset := Vector2(_chart_style.debug_label_x, _chart_style.debug_label_y)
	draw_string(get_theme_default_font(), plot.position + label_offset, caption,
		HORIZONTAL_ALIGNMENT_LEFT, -1, _axis_font_size, UI.MUTED)


## 根据实际可视范围绘制成本虚线或越界箭头，颜色取账户未实现盈亏的符号。[br]
## [param plot] 为控件内的绘图区，[param domain] 为投影真实均价所用的时间和价格范围。
func _draw_cost(plot: Rect2, domain: Rect2) -> void:
	var indicator := cost_indicator()
	if indicator == CostIndicator.HIDDEN:
		return
	var color := UI.sign_color(_quote.unrealized_sign)
	var caption := ""
	if _chart_settings.show_cost_label:
		caption = UI.text("cost_caption") % UI.money(_quote.average_cost)
		if _chart_settings.show_return_rate and not String(_quote.position_return_rate).is_empty():
			caption += " · " + String(_quote.position_return_rate)
	var y: float
	match indicator:
		CostIndicator.ABOVE_RANGE:
			y = plot.position.y
			caption = UI.text("cost_above") + caption
		CostIndicator.BELOW_RANGE:
			y = plot.end.y
			caption = UI.text("cost_below") + caption
		_:
			y = clampf(_project(Vector2(_time, _quote.average_cost_value), plot, domain).y, plot.position.y, plot.end.y)
			draw_dashed_line(Vector2(plot.position.x, y), Vector2(plot.end.x, y), color, -1.0, _chart_style.cost_dash_length)
	if not caption.is_empty():
		_draw_cost_label(plot, y, caption, color)


## 将成本标签靠右绘制，使其在价格边界上也保持在图内。[br]
## [param plot] 为绘图区，[param line_y] 为成本位置，[param caption] 为文字和可选箭头，[param color] 为盈利状态色。
func _draw_cost_label(plot: Rect2, line_y: float, caption: String, color: Color) -> void:
	var font := get_theme_default_font()
	var padding := Vector2(_chart_style.cost_label_horizontal_padding, _chart_style.cost_label_vertical_padding)
	var line_gap: float = _chart_style.cost_label_line_gap
	var width := minf(_text_width(caption) + padding.x * 2.0, plot.size.x)
	var height := font.get_height(_axis_font_size) + padding.y * 2.0
	var top := line_y - height - line_gap
	if top < plot.position.y:
		top = line_y + line_gap
	top = clampf(top, plot.position.y, plot.end.y - height)
	var badge := Rect2(plot.end.x - width, top, width, height)
	draw_rect(badge, UI.BACKGROUND)
	draw_string(font, badge.position + padding + Vector2(0.0, font.get_ascent(_axis_font_size)), caption,
		HORIZONTAL_ALIGNMENT_LEFT, width - padding.x * 2.0, _axis_font_size, color)
