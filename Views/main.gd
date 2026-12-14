extends Control
## 主场景的界面入口。负责在开始、交易和结算页面之间切换，并连接 Godot 控件与 C# 控制器。

const UI := preload("res://Views/ui.gd")
const StartView := preload("res://Views/start_view.gd")
const TradingView := preload("res://Views/trading_view.gd")
const SettlementView := preload("res://Views/settlement_view.gd")

@onready var _controller: Node = $GameController

var _start: StartView
var _trading: TradingView
var _settlement: SettlementView
var _last_state := ""
var _last_chart := Vector2i(-2, -1)
var _smooth_vertical := false


## 在节点就绪时创建页面、绑定页面信号，并用当前会话状态完成首次渲染。
func _ready() -> void:
	# 在 C# 控制器完成本帧推进后，再读取其时间用于平滑滚动。
	process_priority = 1
	get_window().min_size = Vector2i(900, 640)
	theme = UI.make_theme()
	var background := ColorRect.new()
	background.color = UI.BACKGROUND
	background.mouse_filter = Control.MOUSE_FILTER_IGNORE
	add_child(background)
	background.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)

	var config: Dictionary = _controller.call("GetConfig")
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

	_start.start_requested.connect(_start_round)
	_trading.buy_requested.connect(func() -> void: _controller.call("Buy"))
	_trading.sell_requested.connect(func() -> void: _controller.call("Sell"))
	_settlement.restart_requested.connect(_start_round)
	_settlement.home_requested.connect(func() -> void: _controller.call("ReturnHome"))
	_controller.connect(&"ViewChanged", _refresh)
	_refresh()


## 在交易阶段逐帧同步横轴和全局高亮。启用纵轴平滑时，也同步绘制中心与成本区间。[br]
## [param _delta] 为 Godot 传入的帧间隔，单位为秒。图表时间直接取自会话的单调时钟。
func _process(_delta: float) -> void:
	_trading.show_trading_time(_controller.call("GetTradingElapsed"))
	if _smooth_vertical:
		_trading.show_vertical_state(_controller.call("GetChartVerticalState"))


## 将开始页和结算页的开局请求转交给 C# 控制器。
func _start_round() -> void:
	_controller.call("StartRound")


## 按控制器的视图快照切换页面，并在阶段、报价或成交变化时同步图表数据。结算时保留实时图的最终窗口，并将完整行情传给结算页。
func _refresh() -> void:
	var view: Dictionary = _controller.call("GetView")
	var state: String = view.state
	var changes_screen := state != _last_state
	var chart_stamp := Vector2i(view.market_index, view.trade_count)
	set_process(state == "Trading")
	_start.visible = state == "Ready"
	_trading.visible = state == "Countdown" or state == "Trading"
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
	elif state == "Settlement" and changes_screen:
		var final_chart: Dictionary = _controller.call("GetChart")
		_trading.show_view(view)
		_trading.show_chart(final_chart)
		_settlement.show_result(view, final_chart)
	_last_chart = chart_stamp
	_last_state = state
