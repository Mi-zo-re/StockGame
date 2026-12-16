extends Control
## 主场景的界面入口。负责切换业务页面和暂停菜单，并将控件与键盘请求交给 C# 控制器。

const UI := preload("res://Source/Views/ui.gd")
const StartView := preload("res://Source/Views/start_view.gd")
const TradingView := preload("res://Source/Views/trading_view.gd")
const SettlementView := preload("res://Source/Views/settlement_view.gd")
const PauseMenu := preload("res://Source/Views/pause_menu.gd")
const PAUSE_MENU_SCENE := preload("res://Source/Scenes/PauseMenu.tscn")

@onready var _controller: Node = $GameController

var _start: StartView
var _trading: TradingView
var _settlement: SettlementView
var _pause_menu: PauseMenu
var _last_state := ""
var _last_chart := Vector2i(-2, -1)
var _smooth_vertical := false


## 在节点就绪时创建页面、绑定页面信号，并用当前会话状态完成首次渲染。
func _ready() -> void:
	# 在 C# 控制器完成本帧推进后，再读取其时间用于平滑滚动。
	process_priority = 1
	var config: Dictionary = _controller.call("GetConfig")
	if config.has("error"):
		_show_configuration_error(config.error)
		set_process(false)
		set_process_input(false)
		return
	UI.configure(config.ui, config.localization)
	get_window().min_size = Vector2i(UI.layout.minimum_window_width, UI.layout.minimum_window_height)
	theme = UI.make_theme()
	var background := ColorRect.new()
	background.color = UI.BACKGROUND
	background.mouse_filter = Control.MOUSE_FILTER_IGNORE
	add_child(background)
	background.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)

	_smooth_vertical = config.chart.enable_vertical_smoothing
	_start = StartView.new()
	_start.name = "StartView"
	_start.setup(config)
	add_child(_start)
	_start.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	_trading = TradingView.new()
	_trading.name = "TradingView"
	_trading.setup(config)
	add_child(_trading)
	_trading.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	_settlement = SettlementView.new()
	_settlement.name = "SettlementView"
	_settlement.setup(config)
	add_child(_settlement)
	_settlement.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	_pause_menu = PAUSE_MENU_SCENE.instantiate() as PauseMenu
	add_child(_pause_menu)

	_start.start_requested.connect(_start_round)
	_trading.buy_requested.connect(func() -> void: _controller.call("Buy"))
	_trading.sell_requested.connect(func() -> void: _controller.call("Sell"))
	_trading.pause_requested.connect(func() -> void: _controller.call("RequestPause"))
	_settlement.restart_requested.connect(_start_round)
	_settlement.home_requested.connect(func() -> void: _controller.call("ReturnHome"))
	_pause_menu.resume_requested.connect(func() -> void: _controller.call("RequestResume"))
	_pause_menu.end_requested.connect(func() -> void: _controller.call("RequestEndGame"))
	_controller.connect(&"ViewChanged", _refresh)
	_refresh()


## 配置读取失败时显示控制器报告的错误。[br]
## [param message] 包含配置路径和错误细节。
func _show_configuration_error(message: String) -> void:
	var center := CenterContainer.new()
	add_child(center)
	center.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	var notice := Label.new()
	notice.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	notice.text = "游戏配置读取失败\n" + message
	center.add_child(notice)


## 在交易阶段逐帧同步横轴和全局高亮。启用纵轴平滑时，也同步绘制中心与成本区间。[br]
## [param _delta] 为 Godot 传入的帧间隔，单位为秒。图表时间直接取自会话的单调时钟。
func _process(_delta: float) -> void:
	_trading.show_trading_time(_controller.call("GetTradingElapsed"))
	if _smooth_vertical:
		_trading.show_vertical_state(_controller.call("GetChartVerticalState"))


## 在 GUI 收到输入之前处理暂停快捷键。有效阶段的按下和自动重复事件均在此消费。[br]
## [param event] 为 Godot 输入事件。仅接受 Input Map 中暂停动作的非重复按下事件。
func _input(event: InputEvent) -> void:
	if not _trading.visible or not event.is_action_pressed(&"pause_game", true):
		return
	get_viewport().set_input_as_handled()
	if not event.is_echo():
		_controller.call("RequestResume" if _last_state == "Paused" else "RequestPause")


## 将开始页和结算页的开局请求转交给 C# 控制器。
func _start_round() -> void:
	_controller.call("StartRound")


## 根据控制器快照切换页面与暂停遮罩，并同步已公开行情。暂停时保留交易页作为背景，结算时移交冻结的图表数据。
func _refresh() -> void:
	var view: Dictionary = _controller.call("GetView")
	var state: String = view.state
	var paused := state == "Paused"
	var changes_screen := state != _last_state
	var chart_stamp := Vector2i(view.market_index, view.trade_count)
	set_process(state == "Trading")
	if not paused:
		_pause_menu.set_open(false)
	_start.visible = state == "Ready"
	_trading.visible = state == "Countdown" or state == "Trading" or paused
	_settlement.visible = state == "Settlement"
	if state == "Ready" or state == "Countdown":
		if changes_screen:
			_settlement.clear_round()
	if state == "Ready" and changes_screen:
		_trading.clear_round()
		_start.focus_start()
	elif _trading.visible:
		_trading.show_view(view)
		# 仅更新时间时沿用现有图表。切换阶段、新报价或新成交到达时再读取图表数据。
		if changes_screen or chart_stamp != _last_chart:
			_trading.show_chart(_controller.call("GetChart"))
		_pause_menu.set_open(paused)
	elif state == "Settlement" and changes_screen:
		var final_chart: Dictionary = _controller.call("GetChart")
		_trading.show_view(view)
		_trading.show_chart(final_chart)
		_settlement.show_result(view, final_chart)
	_last_chart = chart_stamp
	_last_state = state
