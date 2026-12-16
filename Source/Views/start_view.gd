extends CenterContainer
## 显示已确认人类、初始资金与持仓条件，并通过信号请求开始本轮交易。

## 玩家按下开始交易按钮时发出。
signal start_requested

const UI := preload("res://Source/Views/ui.gd")

var _start_button: Button
var _human: Label
var _capital: Label
var _price: Label


## 创建开始卡片和开始交易按钮。每个页面实例在加入场景时初始化一次。
## [param config] 为控制器配置字典，提供持仓上限。
func setup(config: Dictionary) -> void:
	var card := UI.panel(int(UI.layout.start_card_padding))
	card.custom_minimum_size.x = UI.layout.start_card_width
	add_child(card)
	var body := VBoxContainer.new()
	body.add_theme_constant_override("separation", int(UI.layout.start_section_spacing))
	card.add_child(body)
	body.add_child(UI.label(UI.text("start_subtitle"), -1, UI.ACCENT))
	body.add_child(UI.label(UI.text("game_title"), int(UI.theme_settings.start_title_font_size)))
	_human = UI.label("", int(UI.theme_settings.chart_title_font_size), UI.ACCENT)
	_human.name = "PreparedHumanLabel"
	body.add_child(_human)
	var intro := UI.label(UI.text("start_intro"), int(UI.theme_settings.start_intro_font_size), UI.MUTED)
	body.add_child(intro)
	body.add_child(HSeparator.new())
	var stats := HBoxContainer.new()
	body.add_child(stats)
	_capital = _add_stat(stats, UI.text("initial_capital"), "")
	_price = _add_stat(stats, UI.text("initial_price"), "")
	_add_stat(stats, UI.text("position_cap"), UI.text("quantity") % config.max_position)
	_start_button = UI.button(UI.text("start_game"))
	_start_button.name = "StartButton"
	body.add_child(_start_button)
	_start_button.pressed.connect(func() -> void: start_requested.emit())


## 在交易准备阶段显示已锁定的人类及本轮开局数据。[br]
## [param human] 为控制器提供的已锁定人类快照。[br]
## [param capital] 为挑战初始资金的格式化数值。
func show_human(human: Dictionary, capital: String) -> void:
	_human.text = UI.text("round_human") % human.name
	_capital.text = UI.money(capital)
	_price.text = UI.money(human.initial_value)


## 离开本轮后清除已隐藏的交易准备信息。
func clear_human() -> void:
	_human.text = ""
	_capital.text = ""
	_price.text = ""


## 将键盘焦点移到开始交易按钮。由主场景在开始页显示时调用。
func focus_start() -> void:
	_start_button.grab_focus()


## 在横向信息栏中加入一项上下排列的指标。[br]
## [param parent] 接收指标控件的横向容器。[br]
## [param title] 显示的指标名。[br]
## [param value] 已格式化的指标值及其单位。[br]
## 返回可由主场景通过此页面更新的值标签。
func _add_stat(parent: HBoxContainer, title: String, value: String) -> Label:
	var stack := VBoxContainer.new()
	stack.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	stack.add_theme_constant_override("separation", int(UI.layout.start_stat_spacing))
	parent.add_child(stack)
	stack.add_child(UI.label(title, int(UI.theme_settings.legend_font_size), UI.MUTED))
	var value_label := UI.label(value, int(UI.theme_settings.start_stat_font_size))
	stack.add_child(value_label)
	return value_label
