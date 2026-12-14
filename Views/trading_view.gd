extends MarginContainer
## 倒计时和交易共用的页面，显示实时图表、账户和订单控件，并将订单请求交给主场景。

## 玩家点击买入按钮时发出。
signal buy_requested
## 玩家点击卖出按钮时发出。
signal sell_requested

const UI := preload("res://Views/ui.gd")
const PriceChart := preload("res://Views/price_chart.gd")
const TradingChart := preload("res://Views/trading_chart.gd")

var _price: Label
var _time: Label
var _equity: Label
var _last_trade: Label
var _buy: Button
var _sell: Button
var _chart: TradingChart
var _overview: PriceChart
var _overlay: ColorRect
var _countdown: Label
var _values: Dictionary[String, Label] = {}
var _duration: int


## 构建交易页的报价栏、双图布局、账户面板、买卖按钮和倒计时遮罩。
## [param config] 为控制器配置字典，提供交易时长、行情间隔、小数位数、图表配置和单笔份数。
func setup(config: Dictionary) -> void:
	_duration = ceili(config.trading_duration)
	for side in ["left", "top", "right", "bottom"]:
		add_theme_constant_override("margin_" + side, 24)
	var page := VBoxContainer.new()
	page.add_theme_constant_override("separation", 14)
	add_child(page)
	_build_header(page)

	var body := HBoxContainer.new()
	body.size_flags_vertical = Control.SIZE_EXPAND_FILL
	page.add_child(body)
	var chart_card := UI.panel(18)
	chart_card.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	chart_card.size_flags_stretch_ratio = 7.0
	body.add_child(chart_card)
	var chart_body := VBoxContainer.new()
	chart_card.add_child(chart_body)
	var chart_header := HBoxContainer.new()
	chart_body.add_child(chart_header)
	var chart_title := UI.label("实时交易图", 20)
	chart_title.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	chart_header.add_child(chart_title)
	chart_header.add_child(UI.label("每 %s 秒更新" % UI.seconds_text(config.price_interval), 14, UI.MUTED))
	_chart = TradingChart.new()
	_chart.name = "LiveChart"
	_chart.setup(config)
	chart_body.add_child(_chart)
	chart_body.add_child(UI.legend())
	var sidebar := VBoxContainer.new()
	sidebar.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	sidebar.size_flags_stretch_ratio = 3.0
	body.add_child(sidebar)
	var overview_ratio: float = config.chart.overview_height_ratio
	_build_overview(sidebar, config, overview_ratio)
	_build_account(sidebar, config.order_quantity, 1.0 - overview_ratio)
	_build_countdown()


## 刷新倒计时、价格、剩余时间、账户与买卖按钮的可用状态。
## [param view] 为控制器的页面快照，包含交易阶段、经过和剩余秒数、账户展示数据、买卖可用性及主图纵轴状态。
func show_view(view: Dictionary) -> void:
	_chart.set_quote(view)
	show_trading_time(view.trading_elapsed)
	var in_countdown: bool = view.state == "Countdown"
	_overlay.visible = in_countdown
	if in_countdown:
		_countdown.text = str(view.seconds)
	var seconds: int = _duration if in_countdown else view.seconds
	_time.text = "%02d:%02d" % [floori(seconds / 60.0), seconds % 60]
	_price.text = UI.money(view.market_price)
	_equity.text = UI.money(view.equity)
	_values.cash.text = UI.money(view.cash)
	_values.position.text = "%d / %d 份" % [view.position, view.max_position]
	_values.average_cost.text = UI.money(view.average_cost) if view.position > 0 else "—"
	_values.position_value.text = UI.money(view.position_value)
	_values.realized.text = UI.money(view.realized)
	_values.realized.add_theme_color_override("font_color", UI.sign_color(view.realized_sign))
	_values.unrealized.text = UI.money(view.unrealized)
	_values.unrealized.add_theme_color_override("font_color", UI.sign_color(view.unrealized_sign))
	_buy.disabled = not view.can_buy
	_sell.disabled = not view.can_sell


## 用同一份已公开行情更新实时图和全局图，并同步最近成交摘要。
## [param data] 为控制器图表字典，包含 [code]points[/code] 报价坐标和按时间排列的 [code]trades[/code] 成交数组。
func show_chart(data: Dictionary) -> void:
	_chart.display(data)
	_overview.display(data)
	var trades: Array = data.trades
	if trades.is_empty():
		_last_trade.text = "暂无成交"
		return
	var trade: Dictionary = trades.back()
	var side := "买入" if trade.side == "Buy" else "卖出"
	_last_trade.text = "最近成交  %s %d 份 · ¥ %s" % [side, trade.quantity, trade.price_text]


## 先同步主图时钟，再把主图计算出的实际窗口传给全局图做高亮。[br]
## [param elapsed] 为控制器时钟的经过秒数。该方法沿用两张图已收到的公开行情。
func show_trading_time(elapsed: float) -> void:
	_chart.set_trading_time(elapsed)
	_overview.set_viewport_window(_chart.time_window())


## 将当前动画帧的纵轴状态交给主图，使价格与成本指示器用同一绘制范围。[br]
## [param state] 为控制器向量，X 为绘制中心，Y 为逻辑中心，Z 为精确比较后的成本区间方向。
func show_vertical_state(state: Vector3) -> void:
	_chart.set_vertical_state(state)


## 清除两张图和最近成交提示，并禁用买卖按钮。
func clear_round() -> void:
	_chart.clear()
	_overview.clear()
	_last_trade.text = "暂无成交"
	_buy.disabled = true
	_sell.disabled = true


## 构建顶部报价和剩余交易时间显示，并保存后续更新使用的标签。
## [param parent] 接收顶部信息栏的页面容器。
func _build_header(parent: Container) -> void:
	var card := UI.panel(16)
	parent.add_child(card)
	var header := HBoxContainer.new()
	card.add_child(header)
	var market := VBoxContainer.new()
	market.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	market.add_theme_constant_override("separation", 2)
	header.add_child(market)
	market.add_child(UI.label("模拟标的 · 当前价格", 15, UI.MUTED))
	_price = UI.label("", 32)
	market.add_child(_price)
	var clock := VBoxContainer.new()
	clock.add_theme_constant_override("separation", 2)
	header.add_child(clock)
	clock.add_child(UI.label("剩余交易时间", 15, UI.MUTED))
	_time = UI.label("", 32, UI.ACCENT)
	_time.name = "TradingClock"
	_time.horizontal_alignment = HORIZONTAL_ALIGNMENT_RIGHT
	clock.add_child(_time)


## 在侧边栏顶部构建全局行情图。[br]
## [param parent] 为侧栏容器，[param config] 为控制器配置，[param height_ratio] 为图表面板的纵向分配比例。
func _build_overview(parent: Container, config: Dictionary, height_ratio: float) -> void:
	var card := UI.panel(12)
	card.size_flags_vertical = Control.SIZE_EXPAND_FILL
	card.size_flags_stretch_ratio = height_ratio
	parent.add_child(card)
	var body := VBoxContainer.new()
	body.add_theme_constant_override("separation", 4)
	card.add_child(body)
	body.add_child(UI.label("全局行情图", 16))
	_overview = PriceChart.new()
	_overview.name = "OverviewChart"
	_overview.setup(config, true)
	body.add_child(_overview)


## 构建账户明细、买卖按钮和最近成交摘要。[br]
## [param parent] 为侧栏容器，[param quantity] 为单笔份数，[param height_ratio] 为账户面板的纵向分配比例。
func _build_account(parent: Container, quantity: int, height_ratio: float) -> void:
	var card := UI.panel(18)
	card.custom_minimum_size.x = 310
	card.size_flags_vertical = Control.SIZE_EXPAND_FILL
	card.size_flags_stretch_ratio = height_ratio
	parent.add_child(card)
	var account := VBoxContainer.new()
	card.add_child(account)
	account.add_child(UI.label("账户总权益", 15, UI.MUTED))
	_equity = UI.label("", 30)
	account.add_child(_equity)
	account.add_child(HSeparator.new())
	_values.cash = UI.value_row(account, "可用现金")
	_values.position = UI.value_row(account, "持仓 / 上限")
	_values.average_cost = UI.value_row(account, "平均持仓成本")
	_values.position_value = UI.value_row(account, "持仓市值")
	_values.realized = UI.value_row(account, "已实现盈亏")
	_values.unrealized = UI.value_row(account, "未实现盈亏")
	var spacer := Control.new()
	spacer.size_flags_vertical = Control.SIZE_EXPAND_FILL
	account.add_child(spacer)
	var orders := HBoxContainer.new()
	account.add_child(orders)
	_buy = UI.button("买入 %d 份" % quantity)
	_buy.name = "BuyButton"
	_buy.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_buy.pressed.connect(func() -> void: buy_requested.emit())
	orders.add_child(_buy)
	_sell = UI.button("卖出 %d 份" % quantity, UI.LOSS)
	_sell.name = "SellButton"
	_sell.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_sell.pressed.connect(func() -> void: sell_requested.emit())
	orders.add_child(_sell)
	_last_trade = UI.label("暂无成交", 13, UI.MUTED)
	account.add_child(_last_trade)


## 建立独立于账户布局的倒计时遮罩。开盘前由 [method show_view] 显示数字并遮挡交易控件。
func _build_countdown() -> void:
	# 普通 Control 隔开外层容器的布局约束，让倒计时卡片保持自身大小并居中。
	var layer := Control.new()
	layer.mouse_filter = Control.MOUSE_FILTER_IGNORE
	add_child(layer)
	_overlay = ColorRect.new()
	_overlay.color = Color(0.03, 0.06, 0.09, 0.72)
	layer.add_child(_overlay)
	_overlay.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	var center := CenterContainer.new()
	_overlay.add_child(center)
	center.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	var card := UI.panel(24)
	card.custom_minimum_size.x = 220
	center.add_child(card)
	var content := VBoxContainer.new()
	card.add_child(content)
	var title := UI.label("交易即将开始", 17, UI.MUTED)
	title.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	content.add_child(title)
	_countdown = UI.label("", 68, UI.ACCENT)
	_countdown.name = "CountdownNumber"
	_countdown.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	content.add_child(_countdown)
