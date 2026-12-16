extends Control
## 交易页上方的模态菜单。管理遮罩和菜单焦点，并转发玩家的继续或结束请求。

## 玩家点击继续游戏时发出。
signal resume_requested
## 玩家点击结束游戏时发出。
signal end_requested

const UI := preload("res://Source/Views/ui.gd")

@onready var _card: PanelContainer = $Center/PauseCard
@onready var _actions: VBoxContainer = $Center/PauseCard/Actions
@onready var _backdrop: ColorRect = $Backdrop
@onready var _title: Label = $Center/PauseCard/Actions/Title
@onready var _resume: Button = $Center/PauseCard/Actions/ContinueButton
@onready var _end: Button = $Center/PauseCard/Actions/EndButton


## 应用项目共用的卡片和按钮主题，并连接两个菜单动作。
func _ready() -> void:
	_backdrop.color = Color(0.0, 0.0, 0.0, UI.layout.pause_overlay_opacity)
	_card.custom_minimum_size.x = UI.layout.pause_card_width
	_card.add_theme_stylebox_override("panel", UI.surface(UI.PANEL, UI.BORDER, int(UI.layout.pause_card_padding)))
	_actions.add_theme_constant_override("separation", int(UI.layout.pause_button_spacing))
	_title.add_theme_font_size_override("font_size", int(UI.theme_settings.pause_title_font_size))
	_title.text = UI.text("pause_title")
	_resume.text = UI.text("resume_game")
	_end.text = UI.text("end_game")
	UI.style_button(_resume, UI.ACCENT)
	UI.style_button(_end, UI.LOSS)
	_resume.pressed.connect(func() -> void: resume_requested.emit())
	_end.pressed.connect(func() -> void: end_requested.emit())


## 同步会话的暂停显示状态。在首次显示时聚焦继续按钮，关闭时释放菜单焦点。[br]
## [param open] 为控制器报告的暂停状态，为真时显示菜单。
func set_open(open: bool) -> void:
	if visible == open:
		return
	if open:
		show()
		_resume.grab_focus()
	else:
		var focused := get_viewport().gui_get_focus_owner()
		if focused == _resume or focused == _end:
			focused.release_focus()
		hide()
