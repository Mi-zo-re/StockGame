extends MarginContainer
## 显示本轮死因或主动结束原因、估值、人生事件和成交历史，提供重开与返回主界面的操作。

## 玩家按下重新开始按钮时发出。
signal restart_requested
## 玩家按下返回主界面按钮时发出。
signal home_requested

const UI := preload("res://Source/Views/ui.gd")
const PriceChart := preload("res://Source/Views/price_chart.gd")
const LifeEventLog := preload("res://Source/Views/life_event_log.gd")

var _chart: PriceChart
var _equity: Label
var _performance: Label
var _reason: Label
var _duration: Label
var _subtitle: Label
var _life_summary: Label
var _human: Label
var _chart_title: Label
var _values: Dictionary[String, Label] = {}
var _entries: ItemList
var _life_log: LifeEventLog
var _empty_history: Label
var _tabs: TabContainer
var _restart: Button


## 构建结算摘要、价格走势、明细页签与页面操作按钮。
## [param config] 为控制器配置字典，其中的交易时长和报价精度用于设置结算图表。
func setup(config: Dictionary) -> void:
	for side in ["left", "top", "right", "bottom"]:
		add_theme_constant_override("margin_" + side, int(UI.layout.page_margin))
	var page := VBoxContainer.new()
	page.add_theme_constant_override("separation", int(UI.layout.page_spacing))
	add_child(page)
	_build_header(page)
	var main := HBoxContainer.new()
	main.size_flags_vertical = Control.SIZE_EXPAND_FILL
	page.add_child(main)

	var chart_card := UI.panel(int(UI.layout.chart_card_padding))
	chart_card.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	main.add_child(chart_card)
	var chart_body := VBoxContainer.new()
	chart_card.add_child(chart_body)
	_chart_title = UI.label("", int(UI.theme_settings.chart_title_font_size))
	chart_body.add_child(_chart_title)
	_chart = PriceChart.new()
	_chart.name = "SettlementChart"
	_chart.setup(config)
	chart_body.add_child(_chart)
	chart_body.add_child(UI.legend())
	_build_details(main)

	var actions := HBoxContainer.new()
	actions.alignment = BoxContainer.ALIGNMENT_END
	page.add_child(actions)
	var home := UI.button(UI.text("return_home"), UI.SECONDARY_BUTTON)
	home.name = "HomeButton"
	home.custom_minimum_size.x = UI.layout.settlement_action_width
	home.pressed.connect(func() -> void: home_requested.emit())
	actions.add_child(home)
	_restart = UI.button(UI.text("restart"))
	_restart.name = "RestartButton"
	_restart.custom_minimum_size.x = UI.layout.settlement_action_width
	_restart.pressed.connect(func() -> void: restart_requested.emit())
	actions.add_child(_restart)


## 显示冻结的本局结果并填充成交清单。默认选中账户明细，将焦点移到重新开始按钮。[br]
## [param view] 为结算视图，包含结束原因、实际时长、结束年龄、终止估值和最后市场价。[br]
## [param chart] 包含结算报价、成交及人生事件。
func show_result(view: Dictionary, chart: Dictionary) -> void:
	var ended_early: bool = view.end_reason == "PlayerTerminated"
	var reason_keys := {
		"PlayerTerminated": "settlement_player_terminated",
		"CausalExhaustion": "settlement_causal_exhaustion",
		"NaturalLifespanLimit": "settlement_natural_death",
		"TimeExpired": "settlement_time_expired"
	}
	_subtitle.text = UI.text("settlement_death_subtitle" if view.is_death else "settlement_subtitle")
	_reason.text = UI.text("settlement_end_reason") % UI.text(reason_keys[view.end_reason])
	_duration.text = UI.text("settlement_duration") % _duration_text(view.actual_trading_duration)
	_life_summary.text = UI.text("settlement_life_age") % view.life_age
	_chart_title.text = UI.text("settlement_early_chart") if ended_early else UI.text("settlement_full_chart")
	_equity.text = UI.money(view.equity)
	_performance.text = "%s  ·  %s" % [UI.money(view.pnl), view.return_rate]
	_performance.add_theme_color_override("font_color", UI.sign_color(view.pnl_sign))
	for key in ["initial_capital", "total_buy", "total_sell", "cash", "market_price", "last_market_price", "position_value",
		"realized", "unrealized"]:
		_values[key].text = UI.money(view[key])
	_values.life_average.text = UI.money(view.life_average) if not view.life_average.is_empty() else UI.text("no_position_cost")
	_values.position.text = UI.text("position_and_limit") % [view.position, view.max_position]
	_values.average_cost.text = UI.money(view.average_cost) if view.position > 0 else UI.text("no_position_cost")
	_values.counts.text = UI.text("settlement_order_count_values") % [view.buy_count, view.sell_count]
	_values.realized.add_theme_color_override("font_color", UI.sign_color(view.realized_sign))
	_values.unrealized.add_theme_color_override("font_color", UI.sign_color(view.unrealized_sign))
	# 死亡时将零估值产生的未实现亏损列为持仓失效损失，保留原持仓和成交记录。
	_values.expired_loss.text = UI.money(view.unrealized)
	_values.expired_loss.add_theme_color_override("font_color", UI.sign_color(view.unrealized_sign))
	(_values.unrealized.get_parent() as Control).visible = not view.is_death
	(_values.expired_loss.get_parent() as Control).visible = view.is_death
	_chart.display(chart, view.actual_trading_duration)
	_life_log.show_events(chart.events)
	_entries.clear()
	var trades: Array = chart.trades
	_empty_history.visible = trades.is_empty()
	_entries.visible = not trades.is_empty()
	for trade: Dictionary in trades:
		var bought: bool = trade.side == "Buy"
		var side := UI.text("buy") if bought else UI.text("sell")
		var item := _entries.add_item(UI.text("settlement_trade_line") % [trade.time, side, trade.quantity, UI.money(trade.price_text)])
		_entries.set_item_custom_fg_color(item, UI.ACCENT if bought else UI.LOSS)
		_entries.set_item_tooltip(item, UI.text("settlement_trade_details") % [
			trade.id, UI.money(trade.amount), UI.money(trade.cash_before), UI.money(trade.cash_after),
			trade.position_before, trade.position_after, UI.money(trade.realized)])
	_tabs.current_tab = 0
	_restart.grab_focus()


## 显示本轮结果对应的人类。退出本轮时传入空字典清除摘要。[br]
## [param human] 为控制器提供的已锁定人类快照。
func show_human(human: Dictionary) -> void:
	_human.text = "" if human.is_empty() else UI.text("round_human") % human.name


## 将 [param seconds] 向下取整到整秒，返回结算摘要使用的分:秒文本。
func _duration_text(seconds: float) -> String:
	var whole := floori(seconds)
	return "%02d:%02d" % [floori(seconds / 60.0), whole % 60]


## 离开上一局后移除结算图表、成交及人生事件历史。
func clear_round() -> void:
	_chart.clear()
	_entries.clear()
	_life_log.clear_round()


## 创建结算摘要栏，预留交易标的、结束原因、交易时长、最终权益和收益率的更新位置。
## [param parent] 接收结算摘要栏的页面容器。
func _build_header(parent: Container) -> void:
	var card := UI.panel(int(UI.layout.header_padding))
	parent.add_child(card)
	var header := HBoxContainer.new()
	card.add_child(header)
	var title := VBoxContainer.new()
	title.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	title.add_theme_constant_override("separation", int(UI.layout.header_label_spacing))
	header.add_child(title)
	title.add_child(UI.label(UI.text("settlement_title"), int(UI.theme_settings.settlement_title_font_size)))
	var caption_size := int(UI.theme_settings.legend_font_size)
	_subtitle = UI.label("", caption_size, UI.MUTED)
	title.add_child(_subtitle)
	_human = UI.label("", caption_size, UI.ACCENT)
	_human.name = "SettledHumanLabel"
	title.add_child(_human)
	_reason = UI.label("", caption_size, UI.MUTED)
	_reason.name = "EndReasonLabel"
	title.add_child(_reason)
	_duration = UI.label("", caption_size, UI.MUTED)
	_duration.name = "TradingDurationLabel"
	title.add_child(_duration)
	_life_summary = UI.label("", caption_size, UI.MUTED)
	title.add_child(_life_summary)
	var totals := VBoxContainer.new()
	totals.add_theme_constant_override("separation", int(UI.layout.header_label_spacing))
	header.add_child(totals)
	totals.add_child(UI.label(UI.text("settlement_final_equity"), caption_size, UI.MUTED))
	_equity = UI.label("", int(UI.theme_settings.settlement_equity_font_size))
	totals.add_child(_equity)
	_performance = UI.label("")
	_performance.horizontal_alignment = HORIZONTAL_ALIGNMENT_RIGHT
	totals.add_child(_performance)


## 创建可滚动的账户明细、成交记录和人生事件页签。
## [param parent] 接收明细面板的容器。
func _build_details(parent: Container) -> void:
	var details := UI.panel(int(UI.layout.settlement_details_padding))
	details.custom_minimum_size.x = UI.layout.settlement_details_width
	parent.add_child(details)
	_tabs = TabContainer.new()
	var tab_padding := int(UI.layout.tab_padding)
	_tabs.add_theme_stylebox_override("panel", UI.surface(UI.PANEL, UI.BORDER, int(UI.layout.tab_panel_padding)))
	_tabs.add_theme_stylebox_override("tab_selected", UI.surface(UI.BORDER, UI.BORDER, tab_padding))
	_tabs.add_theme_stylebox_override("tab_unselected", UI.surface(UI.PANEL, UI.PANEL, tab_padding))
	details.add_child(_tabs)
	var scroll := ScrollContainer.new()
	scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	_tabs.add_child(scroll)
	_tabs.set_tab_title(0, UI.text("settlement_details_tab"))
	var account := VBoxContainer.new()
	account.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	account.add_theme_constant_override("separation", int(UI.layout.settlement_detail_spacing))
	scroll.add_child(account)
	_values.initial_capital = UI.value_row(account, UI.text("initial_capital"))
	_values.total_buy = UI.value_row(account, UI.text("settlement_total_buy"))
	_values.total_sell = UI.value_row(account, UI.text("settlement_total_sell"))
	_values.cash = UI.value_row(account, UI.text("settlement_cash"))
	_values.position = UI.value_row(account, UI.text("settlement_position_limit"))
	_values.market_price = UI.value_row(account, UI.text("settlement_price"))
	_values.last_market_price = UI.value_row(account, UI.text("settlement_last_live_price"))
	_values.life_average = UI.value_row(account, UI.text("settlement_life_average"))
	_values.average_cost = UI.value_row(account, UI.text("average_cost"))
	_values.position_value = UI.value_row(account, UI.text("settlement_position_value"))
	_values.realized = UI.value_row(account, UI.text("realized"))
	_values.unrealized = UI.value_row(account, UI.text("unrealized"))
	_values.expired_loss = UI.value_row(account, UI.text("settlement_expired_loss"))
	_values.expired_loss.name = "ExpiredPositionLoss"
	_values.counts = UI.value_row(account, UI.text("settlement_order_counts"))

	var history := VBoxContainer.new()
	_tabs.add_child(history)
	_tabs.set_tab_title(1, UI.text("settlement_history_tab"))
	_empty_history = UI.label(UI.text("settlement_no_trades"), int(UI.theme_settings.detail_font_size), UI.MUTED)
	history.add_child(_empty_history)
	_entries = ItemList.new()
	_entries.name = "TradeHistory"
	_entries.size_flags_vertical = Control.SIZE_EXPAND_FILL
	_entries.add_theme_constant_override("v_separation", int(UI.layout.settlement_history_spacing))
	_entries.add_theme_stylebox_override("panel", UI.surface(UI.PANEL, UI.PANEL, 0))
	history.add_child(_entries)

	_life_log = LifeEventLog.new()
	_life_log.name = "SettlementLifeEvents"
	_tabs.add_child(_life_log)
	_tabs.set_tab_title(2, UI.text("life_events"))
