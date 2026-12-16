extends MarginContainer
## 倒计时、交易和暂停共用的背景页面，显示行情和账户，并转发买卖与暂停按钮的请求。

## 玩家点击买入按钮时发出。
signal buy_requested
## 玩家点击卖出按钮时发出。
signal sell_requested
## 玩家点击顶部暂停按钮时发出。
signal pause_requested

const UI := preload("res://Source/Views/ui.gd")
const PriceChart := preload("res://Source/Views/price_chart.gd")
const TradingChart := preload("res://Source/Views/trading_chart.gd")
const LifeEventLog := preload("res://Source/Views/life_event_log.gd")

var _price: Label
var _time: Label
var _equity: Label
var _last_trade: Label
var _latest_event: Label
var _life_log: LifeEventLog
var _life_debug: Label
var _buy: Button
var _sell: Button
var _pause: Button
var _chart: TradingChart
var _overview: PriceChart
var _overlay: ColorRect
var _countdown: Label
var _values: Dictionary[String, Label] = {}


## 构建交易页的报价栏、双图布局、账户面板、买卖按钮和倒计时遮罩。
## [param config] 提供行情间隔、图表、单笔份数和人生事件清单尺寸。
func setup(config: Dictionary) -> void:
	for side in ["left", "top", "right", "bottom"]:
		add_theme_constant_override("margin_" + side, int(UI.layout.page_margin))
	var page := VBoxContainer.new()
	page.add_theme_constant_override("separation", int(UI.layout.page_spacing))
	add_child(page)
	_build_header(page)

	var body_area := MarginContainer.new()
	body_area.size_flags_vertical = Control.SIZE_EXPAND_FILL
	page.add_child(body_area)
	var body := HBoxContainer.new()
	body_area.add_child(body)
	var chart_ratio: float = UI.layout.trading_chart_width_ratio
	var chart_card := UI.panel(int(UI.layout.chart_card_padding))
	chart_card.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	chart_card.size_flags_stretch_ratio = chart_ratio
	body.add_child(chart_card)
	var chart_body := VBoxContainer.new()
	chart_card.add_child(chart_body)
	var chart_header := HBoxContainer.new()
	chart_body.add_child(chart_header)
	var chart_title := UI.label(UI.text("live_chart"), int(UI.theme_settings.chart_title_font_size))
	chart_title.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	chart_header.add_child(chart_title)
	chart_header.add_child(UI.label(UI.text("quote_interval") % UI.seconds_text(config.price_interval), int(UI.theme_settings.legend_font_size), UI.MUTED))
	_chart = TradingChart.new()
	_chart.name = "LiveChart"
	_chart.setup(config)
	chart_body.add_child(_chart)
	chart_body.add_child(UI.legend())
	_latest_event = UI.label(UI.text("life_no_events"), int(UI.theme_settings.detail_font_size), UI.SECONDARY_BUTTON)
	_latest_event.name = "LatestLifeEvent"
	chart_body.add_child(_latest_event)
	_life_log = LifeEventLog.new()
	_life_log.name = "TradingLifeEvents"
	_life_log.custom_minimum_size.y = config.life_log_height
	chart_body.add_child(_life_log)
	_life_log.clear_round()
	_life_debug = UI.label("", int(UI.theme_settings.legend_font_size), UI.MUTED)
	_life_debug.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_life_debug.hide()
	chart_body.add_child(_life_debug)
	var sidebar := VBoxContainer.new()
	sidebar.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	sidebar.size_flags_stretch_ratio = 1.0 - chart_ratio
	body.add_child(sidebar)
	var overview_ratio: float = config.chart.overview_height_ratio
	_build_overview(sidebar, config, overview_ratio)
	_build_account(sidebar, config.order_quantity, 1.0 - overview_ratio)
	_build_countdown(body_area)


## 刷新倒计时、价格、年龄、经过时间与账户，并按阶段切换暂停和交易控件。
## [param view] 为控制器快照，包含阶段、年龄、开盘后的经过秒数、倒计时余量、账户、买卖可用性及主图纵轴状态。
func show_view(view: Dictionary) -> void:
	_chart.set_quote(view)
	show_trading_time(view.trading_elapsed)
	var in_countdown: bool = view.state == "Countdown" or view.previous_state == "Countdown"
	_overlay.visible = in_countdown
	if in_countdown:
		_countdown.text = str(view.seconds)
	var seconds := floori(view.trading_elapsed)
	_time.text = UI.text("life_clock") % [view.life_age, floori(seconds / 60.0), seconds % 60]
	_show_life_debug(view.life_debug, view.life_average)
	_price.text = UI.money(view.market_price)
	_equity.text = UI.money(view.equity)
	_values.cash.text = UI.money(view.cash)
	_values.position.text = UI.text("position_and_limit") % [view.position, view.max_position]
	_values.average_cost.text = UI.money(view.average_cost) if view.position > 0 else UI.text("no_position_cost")
	_values.position_value.text = UI.money(view.position_value)
	_values.realized.text = UI.money(view.realized)
	_values.realized.add_theme_color_override("font_color", UI.sign_color(view.realized_sign))
	_values.unrealized.text = UI.money(view.unrealized)
	_values.unrealized.add_theme_color_override("font_color", UI.sign_color(view.unrealized_sign))
	_buy.disabled = not view.can_buy
	_sell.disabled = not view.can_sell
	_pause.visible = view.state != "Ready" and view.state != "Settlement"
	_pause.disabled = view.state != "Countdown" and view.state != "Trading"


## 用同一份已公开行情更新双图、事件日志和最近成交摘要。全局图横轴随最后一笔公开报价延伸。
## [param data] 包含报价坐标、成交数组及按时间排列的人生事件。
func show_chart(data: Dictionary) -> void:
	_chart.display(data)
	_overview.display(data)
	var events: Array = data.events
	_life_log.show_events(events)
	_latest_event.text = UI.text("life_no_events")
	if not events.is_empty():
		var latest: Dictionary = events.back()
		_latest_event.text = UI.text("life_latest_event") % [latest.age, UI.text(latest.name)]
	var trades: Array = data.trades
	if trades.is_empty():
		_last_trade.text = UI.text("no_recent_trade")
		return
	var trade: Dictionary = trades.back()
	var side := UI.text("buy") if trade.side == "Buy" else UI.text("sell")
	_last_trade.text = UI.text("recent_trade") % [side, trade.quantity, UI.money(trade.price_text)]


## 用会话时钟推进主图窗口，再将窗口传给全局图裁剪高亮。[br]
## [param elapsed] 为开盘后经过秒数。全局图的横轴终点由报价决定，逐帧时钟仅移动观察窗口。
func show_trading_time(elapsed: float) -> void:
	_chart.set_trading_time(elapsed)
	_overview.set_viewport_window(_chart.time_window())


## 将当前动画帧的纵轴状态交给主图，使价格与成本指示器用同一绘制范围。[br]
## [param state] 为控制器向量，X 为绘制中心，Y 为逻辑中心，Z 为精确比较后的成本区间方向。
func show_vertical_state(state: Vector3) -> void:
	_chart.set_vertical_state(state)


## 清除两张图和最近成交提示，禁用买卖并隐藏暂停按钮。
func clear_round() -> void:
	_chart.clear()
	_overview.clear()
	_life_log.clear_round()
	_latest_event.text = UI.text("life_no_events")
	_life_debug.hide()
	_last_trade.text = UI.text("no_recent_trade")
	_buy.disabled = true
	_sell.disabled = true
	_pause.hide()


## 按开发配置显示调试快照，读取数据不会推进人生模拟。[br]
## [param debug] 为空时隐藏调试信息，否则包含锚点、潜能、效果及条件性余寿。[br]
## [param average] 是历史实际均价文本，年龄零时为空。
func _show_life_debug(debug: Dictionary, average: String) -> void:
	_life_debug.visible = not debug.is_empty()
	if debug.is_empty():
		return
	var effects := PackedStringArray()
	for key: String in debug.effects:
		effects.append(UI.text(key))
	_life_debug.text = UI.text("life_debug") % [debug.seed, debug.base_average, debug.base_anchor, debug.anchor,
		debug.volatility, debug.remaining, debug.budget, debug.consumed,
		average if not average.is_empty() else "—", debug.conditional_years, ", ".join(effects)]


## 构建顶部暂停按钮、报价和交易时钟，并保存后续更新使用的控件。
## [param parent] 接收顶部信息栏的页面容器。
func _build_header(parent: Container) -> void:
	var card := UI.panel(int(UI.layout.header_padding))
	parent.add_child(card)
	var header := HBoxContainer.new()
	card.add_child(header)
	_pause = UI.button(UI.text("pause_icon"), UI.SECONDARY_BUTTON)
	_pause.name = "PauseButton"
	_pause.tooltip_text = UI.text("pause_tooltip")
	_pause.custom_minimum_size.x = UI.layout.pause_button_width
	_pause.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	_pause.pressed.connect(func() -> void: pause_requested.emit())
	header.add_child(_pause)
	var market := VBoxContainer.new()
	market.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	market.add_theme_constant_override("separation", int(UI.layout.header_label_spacing))
	header.add_child(market)
	market.add_child(UI.label(UI.text("current_price"), int(UI.theme_settings.detail_font_size), UI.MUTED))
	_price = UI.label("", int(UI.theme_settings.trading_quote_font_size))
	market.add_child(_price)
	var clock := VBoxContainer.new()
	clock.add_theme_constant_override("separation", int(UI.layout.header_label_spacing))
	header.add_child(clock)
	_time = UI.label("", int(UI.theme_settings.trading_quote_font_size), UI.ACCENT)
	_time.name = "TradingClock"
	_time.horizontal_alignment = HORIZONTAL_ALIGNMENT_RIGHT
	clock.add_child(_time)


## 在侧边栏顶部构建全局行情图。[br]
## [param parent] 为侧栏容器，[param config] 为控制器配置，[param height_ratio] 为图表面板的纵向分配比例。
func _build_overview(parent: Container, config: Dictionary, height_ratio: float) -> void:
	var card := UI.panel(int(UI.layout.overview_padding))
	card.size_flags_vertical = Control.SIZE_EXPAND_FILL
	card.size_flags_stretch_ratio = height_ratio
	parent.add_child(card)
	var body := VBoxContainer.new()
	body.add_theme_constant_override("separation", int(UI.layout.overview_spacing))
	card.add_child(body)
	body.add_child(UI.label(UI.text("overview_chart")))
	_overview = PriceChart.new()
	_overview.name = "OverviewChart"
	_overview.setup(config, true)
	body.add_child(_overview)


## 构建账户明细、买卖按钮和最近成交摘要。[br]
## [param parent] 为侧栏容器，[param quantity] 为单笔份数，[param height_ratio] 为账户面板的纵向分配比例。
func _build_account(parent: Container, quantity: int, height_ratio: float) -> void:
	var card := UI.panel(int(UI.layout.trading_account_padding))
	card.custom_minimum_size.x = UI.layout.trading_account_width
	card.size_flags_vertical = Control.SIZE_EXPAND_FILL
	card.size_flags_stretch_ratio = height_ratio
	parent.add_child(card)
	var account := VBoxContainer.new()
	card.add_child(account)
	account.add_child(UI.label(UI.text("account_equity"), int(UI.theme_settings.detail_font_size), UI.MUTED))
	_equity = UI.label("", int(UI.theme_settings.trading_equity_font_size))
	account.add_child(_equity)
	account.add_child(HSeparator.new())
	_values.cash = UI.value_row(account, UI.text("available_cash"))
	_values.position = UI.value_row(account, UI.text("position_limit"))
	_values.average_cost = UI.value_row(account, UI.text("average_cost"))
	_values.position_value = UI.value_row(account, UI.text("position_value"))
	_values.realized = UI.value_row(account, UI.text("realized"))
	_values.unrealized = UI.value_row(account, UI.text("unrealized"))
	var spacer := Control.new()
	spacer.size_flags_vertical = Control.SIZE_EXPAND_FILL
	account.add_child(spacer)
	var orders := HBoxContainer.new()
	account.add_child(orders)
	_buy = UI.button(UI.text("buy_button") % quantity)
	_buy.name = "BuyButton"
	_buy.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_buy.pressed.connect(func() -> void: buy_requested.emit())
	orders.add_child(_buy)
	_sell = UI.button(UI.text("sell_button") % quantity, UI.LOSS)
	_sell.name = "SellButton"
	_sell.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_sell.pressed.connect(func() -> void: sell_requested.emit())
	orders.add_child(_sell)
	_last_trade = UI.label(UI.text("no_recent_trade"), int(UI.theme_settings.trading_recent_order_font_size), UI.MUTED)
	account.add_child(_last_trade)


## 在主图和账户区上方建立倒计时遮罩，顶部暂停按钮保留可点击状态。
## [param parent] 为承载主图和侧栏的内容容器。
func _build_countdown(parent: Container) -> void:
	var layer := Control.new()
	layer.mouse_filter = Control.MOUSE_FILTER_IGNORE
	parent.add_child(layer)
	_overlay = ColorRect.new()
	var rgb: Array = UI.layout.countdown_overlay_rgb
	_overlay.color = Color(rgb[0], rgb[1], rgb[2], UI.layout.countdown_overlay_opacity)
	layer.add_child(_overlay)
	_overlay.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	var center := CenterContainer.new()
	_overlay.add_child(center)
	center.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	var card := UI.panel(int(UI.layout.countdown_card_padding))
	card.custom_minimum_size.x = UI.layout.countdown_card_width
	center.add_child(card)
	var content := VBoxContainer.new()
	card.add_child(content)
	var title := UI.label(UI.text("countdown_title"), int(UI.theme_settings.countdown_title_font_size), UI.MUTED)
	title.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	content.add_child(title)
	_countdown = UI.label("", int(UI.theme_settings.countdown_value_font_size), UI.ACCENT)
	_countdown.name = "CountdownNumber"
	_countdown.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	content.add_child(_countdown)
