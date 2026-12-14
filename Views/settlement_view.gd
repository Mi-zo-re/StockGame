extends MarginContainer
## 显示已结束一局的最终权益、完整行情和成交历史。用户可重开一局或返回主界面。

## 玩家按下重新开始按钮时发出。
signal restart_requested
## 玩家按下返回主界面按钮时发出。
signal home_requested

const UI := preload("res://Views/ui.gd")
const PriceChart := preload("res://Views/price_chart.gd")

var _chart: PriceChart
var _equity: Label
var _performance: Label
var _values: Dictionary[String, Label] = {}
var _entries: ItemList
var _empty_history: Label
var _tabs: TabContainer
var _restart: Button


## 构建结算摘要、完整价格曲线、明细页签与页面操作按钮。
## [param config] 为控制器配置字典，其中的交易时长和报价精度用于设置结算图表。
func setup(config: Dictionary) -> void:
	for side in ["left", "top", "right", "bottom"]:
		add_theme_constant_override("margin_" + side, 24)
	var page := VBoxContainer.new()
	page.add_theme_constant_override("separation", 14)
	add_child(page)
	_build_header(page)
	var main := HBoxContainer.new()
	main.size_flags_vertical = Control.SIZE_EXPAND_FILL
	page.add_child(main)

	var chart_card := UI.panel(18)
	chart_card.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	main.add_child(chart_card)
	var chart_body := VBoxContainer.new()
	chart_card.add_child(chart_body)
	chart_body.add_child(UI.label("完整价格走势", 20))
	_chart = PriceChart.new()
	_chart.name = "SettlementChart"
	_chart.setup(config)
	chart_body.add_child(_chart)
	chart_body.add_child(UI.legend())
	_build_details(main)

	var actions := HBoxContainer.new()
	actions.alignment = BoxContainer.ALIGNMENT_END
	page.add_child(actions)
	var home := UI.button("返回主界面", Color("c7d6e1"))
	home.name = "HomeButton"
	home.custom_minimum_size.x = 140
	home.pressed.connect(func() -> void: home_requested.emit())
	actions.add_child(home)
	_restart = UI.button("重新开始")
	_restart.name = "RestartButton"
	_restart.custom_minimum_size.x = 140
	_restart.pressed.connect(func() -> void: restart_requested.emit())
	actions.add_child(_restart)


## 显示冻结的本局结果并填充成交清单。默认选中账户明细，将焦点移到重新开始按钮。[br]
## [param view] 为结算阶段的视图字典，包含最终权益、盈亏、持仓及成交统计。[br]
## [param chart] 为图表字典，包含完整价格序列及全部成功成交。
func show_result(view: Dictionary, chart: Dictionary) -> void:
	_equity.text = UI.money(view.equity)
	_performance.text = "%s  ·  %s" % [UI.money(view.pnl), view.return_rate]
	_performance.add_theme_color_override("font_color", UI.sign_color(view.pnl_sign))
	for key in ["initial_capital", "total_buy", "total_sell", "cash", "market_price", "position_value",
		"realized", "unrealized"]:
		_values[key].text = UI.money(view[key])
	_values.position.text = "%d / %d 份" % [view.position, view.max_position]
	_values.average_cost.text = UI.money(view.average_cost) if view.position > 0 else "—"
	_values.counts.text = "%d / %d 笔" % [view.buy_count, view.sell_count]
	_values.realized.add_theme_color_override("font_color", UI.sign_color(view.realized_sign))
	_values.unrealized.add_theme_color_override("font_color", UI.sign_color(view.unrealized_sign))
	_chart.display(chart)
	_entries.clear()
	var trades: Array = chart.trades
	_empty_history.visible = trades.is_empty()
	_entries.visible = not trades.is_empty()
	for trade: Dictionary in trades:
		var bought: bool = trade.side == "Buy"
		var side := "买入" if bought else "卖出"
		var item := _entries.add_item("%.2fs   %s %d 份   ¥ %s" % [trade.time, side, trade.quantity, trade.price_text])
		_entries.set_item_custom_fg_color(item, UI.ACCENT if bought else UI.LOSS)
		_entries.set_item_tooltip(item, "#%d  成交金额 ¥ %s\n现金 ¥ %s → ¥ %s\n持仓 %d → %d 份\n本笔已实现盈亏 ¥ %s" % [
			trade.id, trade.amount, trade.cash_before, trade.cash_after,
			trade.position_before, trade.position_after, trade.realized])
	_tabs.current_tab = 0
	_restart.grab_focus()


## 离开上一局后移除结算图表及成交清单中的历史数据。
func clear_round() -> void:
	_chart.clear()
	_entries.clear()


## 创建结算摘要栏，预留最终权益和收益率的更新位置。
## [param parent] 接收结算摘要栏的页面容器。
func _build_header(parent: Container) -> void:
	var card := UI.panel(16)
	parent.add_child(card)
	var header := HBoxContainer.new()
	card.add_child(header)
	var title := VBoxContainer.new()
	title.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	title.add_theme_constant_override("separation", 2)
	header.add_child(title)
	title.add_child(UI.label("本局结算", 28))
	title.add_child(UI.label("剩余持仓按最终价格计入权益", 14, UI.MUTED))
	var totals := VBoxContainer.new()
	totals.add_theme_constant_override("separation", 2)
	header.add_child(totals)
	totals.add_child(UI.label("最终账户总权益", 14, UI.MUTED))
	_equity = UI.label("", 27)
	totals.add_child(_equity)
	_performance = UI.label("", 16)
	_performance.horizontal_alignment = HORIZONTAL_ALIGNMENT_RIGHT
	totals.add_child(_performance)


## 创建可滚动的账户明细、成交列表及空记录提示。
## [param parent] 接收明细面板的容器。
func _build_details(parent: Container) -> void:
	var details := UI.panel(14)
	details.custom_minimum_size.x = 325
	parent.add_child(details)
	_tabs = TabContainer.new()
	_tabs.add_theme_stylebox_override("panel", UI.surface(UI.PANEL, UI.BORDER, 10))
	_tabs.add_theme_stylebox_override("tab_selected", UI.surface(UI.BORDER, UI.BORDER, 8))
	_tabs.add_theme_stylebox_override("tab_unselected", UI.surface(UI.PANEL, UI.PANEL, 8))
	details.add_child(_tabs)
	var scroll := ScrollContainer.new()
	scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	_tabs.add_child(scroll)
	_tabs.set_tab_title(0, "账户明细")
	var account := VBoxContainer.new()
	account.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	account.add_theme_constant_override("separation", 7)
	scroll.add_child(account)
	_values.initial_capital = UI.value_row(account, "初始资金")
	_values.total_buy = UI.value_row(account, "累计买入支出")
	_values.total_sell = UI.value_row(account, "累计卖出收入")
	_values.cash = UI.value_row(account, "剩余现金")
	_values.position = UI.value_row(account, "最终持仓 / 上限")
	_values.market_price = UI.value_row(account, "最终价格")
	_values.average_cost = UI.value_row(account, "平均持仓成本")
	_values.position_value = UI.value_row(account, "最终持仓市值")
	_values.realized = UI.value_row(account, "已实现盈亏")
	_values.unrealized = UI.value_row(account, "未实现盈亏")
	_values.counts = UI.value_row(account, "买入 / 卖出次数")

	var history := VBoxContainer.new()
	_tabs.add_child(history)
	_tabs.set_tab_title(1, "成交记录")
	_empty_history = UI.label("本局暂无成交", 15, UI.MUTED)
	history.add_child(_empty_history)
	_entries = ItemList.new()
	_entries.name = "TradeHistory"
	_entries.size_flags_vertical = Control.SIZE_EXPAND_FILL
	_entries.add_theme_constant_override("v_separation", 9)
	_entries.add_theme_stylebox_override("panel", UI.surface(UI.PANEL, UI.PANEL, 0))
	history.add_child(_entries)
