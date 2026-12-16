extends Control
## 主场景的界面入口。按上层流程和单轮快照切页，将控件与键盘请求交给对应的 C# 控制器。

const UI := preload("res://Source/Views/ui.gd")
const MainMenuView := preload("res://Source/Views/main_menu_view.gd")
const HumanSelectionView := preload("res://Source/Views/human_selection_view.gd")
const StartView := preload("res://Source/Views/start_view.gd")
const TradingView := preload("res://Source/Views/trading_view.gd")
const SettlementView := preload("res://Source/Views/settlement_view.gd")
const PauseMenu := preload("res://Source/Views/pause_menu.gd")
const PAUSE_MENU_SCENE := preload("res://Source/Scenes/PauseMenu.tscn")

@onready var _controller: Node = $GameController
@onready var _flow: Node = $GameFlowController

var _menu: MainMenuView
var _selection: HumanSelectionView
var _start: StartView
var _trading: TradingView
var _settlement: SettlementView
var _pause_menu: PauseMenu
# 上次已渲染的阶段和行情标识，用于判断切页、焦点与重绘。
var _last_stage := ""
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
	_menu = MainMenuView.new()
	_menu.name = "MainMenuView"
	_menu.setup()
	add_child(_menu)
	_menu.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	_selection = HumanSelectionView.new()
	_selection.name = "HumanSelectionView"
	_selection.setup(config.human_ui)
	add_child(_selection)
	_selection.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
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

	_menu.start_requested.connect(func() -> void: _flow.call("StartRun"))
	_menu.exit_requested.connect(func() -> void: _flow.call("ExitGame"))
	_selection.back_requested.connect(func() -> void: _flow.call("ReturnHome"))
	_selection.refresh_requested.connect(func() -> void: _flow.call("RefreshCandidates"))
	_selection.select_requested.connect(func(human_id: String) -> void: _flow.call("SelectHuman", human_id))
	_selection.confirm_requested.connect(func() -> void: _flow.call("ConfirmHuman"))
	_start.start_requested.connect(func() -> void: _controller.call("StartRound"))
	_trading.buy_requested.connect(func() -> void: _controller.call("Buy"))
	_trading.sell_requested.connect(func() -> void: _controller.call("Sell"))
	_trading.pause_requested.connect(func() -> void: _controller.call("RequestPause"))
	_settlement.restart_requested.connect(func() -> void: _controller.call("RestartRound"))
	_settlement.home_requested.connect(func() -> void: _flow.call("ReturnHome"))
	_pause_menu.resume_requested.connect(func() -> void: _controller.call("RequestResume"))
	_pause_menu.end_requested.connect(func() -> void: _controller.call("RequestEndGame"))
	_flow.connect(&"FlowChanged", _refresh_flow)
	_controller.connect(&"ViewChanged", _refresh_round)
	_refresh_flow()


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


## 按上层快照切换页面。进入单轮时先同步人类资料，退出时清空视图缓存并还原焦点。
func _refresh_flow() -> void:
	var flow: Dictionary = _flow.call("GetFlowView")
	var stage: String = flow.stage
	var changed := stage != _last_stage
	_menu.visible = stage == "MainMenu"
	_selection.visible = stage == "HumanSelection"
	_selection.show_candidates(flow.candidates, flow.selected_human_id)
	if stage == "RoundActive":
		_start.show_human(flow.human, flow.initial_capital)
		_settlement.show_human(flow.human)
		_refresh_round()
	else:
		set_process(false)
		_start.hide()
		_trading.hide()
		_settlement.hide()
		_pause_menu.set_open(false)
		if _last_stage == "RoundActive":
			_start.clear_human()
			_trading.clear_round()
			_settlement.clear_round()
			_settlement.show_human({})
			_last_chart = Vector2i(-2, -1)
			_last_state = ""
		if changed and _menu.visible:
			_menu.focus_start()
		elif changed and _selection.visible:
			_selection.focus_first()
	_last_stage = stage


## 根据单轮快照切页并同步行情。暂停时保留交易页作背景，结算页接收冻结的账户、报价和历史。
func _refresh_round() -> void:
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
		# 阶段、报价索引或成交数变化时刷新图表数据。盘中事件随触发的报价一起发布。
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
