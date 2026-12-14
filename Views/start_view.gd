extends CenterContainer
## 显示开局说明、初始资金与持仓条件，并通过信号请求进入新一局。

## 玩家按下开始交易按钮时发出。
signal start_requested

const UI := preload("res://Views/ui.gd")

var _start_button: Button


## 创建开始卡片和开始交易按钮。每个页面实例在加入场景时初始化一次。
## [param config] 为控制器配置字典，提供交易时长、初始资金文本、初始报价文本和持仓上限。
func setup(config: Dictionary) -> void:
	var card := UI.panel(36)
	card.custom_minimum_size.x = 660
	add_child(card)
	var body := VBoxContainer.new()
	body.add_theme_constant_override("separation", 18)
	card.add_child(body)
	body.add_child(UI.label("单标的实时模拟交易", 16, UI.ACCENT))
	body.add_child(UI.label("交易一刻", 56))
	var duration := UI.seconds_text(config.trading_duration)
	var intro := UI.label("在 %s 秒内观察价格，买卖模拟标的。\n到时按最后一个价格计算剩余持仓市值。" % duration, 18, UI.MUTED)
	body.add_child(intro)
	body.add_child(HSeparator.new())
	var stats := HBoxContainer.new()
	body.add_child(stats)
	_add_stat(stats, "初始资金", UI.money(config.capital))
	_add_stat(stats, "起始价格", UI.money(config.initial_price))
	_add_stat(stats, "持仓上限", "%d 份" % config.max_position)
	_start_button = UI.button("开始交易")
	_start_button.name = "StartButton"
	body.add_child(_start_button)
	_start_button.pressed.connect(func() -> void: start_requested.emit())


## 将键盘焦点移到开始交易按钮。由主场景在开始页显示时调用。
func focus_start() -> void:
	_start_button.grab_focus()


## 在横向信息栏中加入一项上下排列的指标。[br]
## [param parent] 接收指标控件的横向容器。[br]
## [param title] 显示的指标名。[br]
## [param value] 已格式化的指标值及其单位。
func _add_stat(parent: HBoxContainer, title: String, value: String) -> void:
	var stack := VBoxContainer.new()
	stack.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	stack.add_theme_constant_override("separation", 3)
	parent.add_child(stack)
	stack.add_child(UI.label(title, 14, UI.MUTED))
	stack.add_child(UI.label(value, 22))
