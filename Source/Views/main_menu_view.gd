extends CenterContainer
## 显示应用程序的标题和入口操作，将开始挑战或退出请求交给主场景。

## 玩家按下开始游戏时发出。
signal start_requested
## 玩家按下退出游戏时发出。
signal exit_requested

const UI := preload("res://Source/Views/ui.gd")

var _start: Button


## 使用共享主题构建主菜单。每个页面实例只初始化一次。
func setup() -> void:
	var card := UI.panel(int(UI.layout.start_card_padding))
	card.custom_minimum_size.x = UI.layout.start_card_width
	add_child(card)
	var body := VBoxContainer.new()
	body.add_theme_constant_override("separation", int(UI.layout.start_section_spacing))
	card.add_child(body)
	body.add_child(UI.label(UI.text("game_title"), int(UI.theme_settings.start_title_font_size)))
	body.add_child(HSeparator.new())
	_start = UI.button(UI.text("main_menu_start"))
	_start.name = "StartGameButton"
	body.add_child(_start)
	_start.pressed.connect(func() -> void: start_requested.emit())
	var exit := UI.button(UI.text("main_menu_exit"), UI.SECONDARY_BUTTON)
	exit.name = "ExitGameButton"
	body.add_child(exit)
	exit.pressed.connect(func() -> void: exit_requested.emit())


## 主菜单显示后，将键盘焦点交给开始游戏按钮。
func focus_start() -> void:
	_start.grab_focus()
