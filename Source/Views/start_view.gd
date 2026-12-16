extends CenterContainer
## 显示开局说明、初始资金与持仓条件，并通过信号请求进入新一局。

## 玩家按下开始交易按钮时发出。
signal start_requested

const UI := preload("res://Source/Views/ui.gd")

var _start_button: Button


## 创建开始卡片和开始交易按钮。每个页面实例在加入场景时初始化一次。
## [param config] 为控制器配置字典，提供交易时长、初始资金文本、初始报价文本和持仓上限。
func setup(config: Dictionary) -> void:
	var card := UI.panel(int(UI.layout.start_card_padding))
	card.custom_minimum_size.x = UI.layout.start_card_width
	add_child(card)
	var body := VBoxContainer.new()
	body.add_theme_constant_override("separation", int(UI.layout.start_section_spacing))
	card.add_child(body)
	body.add_child(UI.label(UI.text("start_subtitle"), -1, UI.ACCENT))
	body.add_child(UI.label(UI.text("game_title"), int(UI.theme_settings.start_title_font_size)))
	var duration := UI.seconds_text(config.trading_duration)
	var intro := UI.label(UI.text("start_intro") % duration, int(UI.theme_settings.start_intro_font_size), UI.MUTED)
	body.add_child(intro)
	body.add_child(HSeparator.new())
	var stats := HBoxContainer.new()
	body.add_child(stats)
	_add_stat(stats, UI.text("initial_capital"), UI.money(config.capital))
	_add_stat(stats, UI.text("initial_price"), UI.money(config.initial_price))
	_add_stat(stats, UI.text("position_cap"), UI.text("quantity") % config.max_position)
	_start_button = UI.button(UI.text("start_game"))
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
	stack.add_theme_constant_override("separation", int(UI.layout.start_stat_spacing))
	parent.add_child(stack)
	stack.add_child(UI.label(title, int(UI.theme_settings.legend_font_size), UI.MUTED))
	stack.add_child(UI.label(value, int(UI.theme_settings.start_stat_font_size)))
