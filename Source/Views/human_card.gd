extends PanelContainer
## 展示单个候选快照与选中样式，将选择请求连同当前候选编号交给父页面。

## 玩家选择此卡片时发出当前候选编号。
signal select_requested(human_id: String)

const UI := preload("res://Source/Views/ui.gd")

var _human_id := ""
var _name_label: Label
var _initial: Label
var _details: Dictionary[String, Label] = {}
var _select: Button


## 创建肖像占位、初始价值、实验参数和选择操作。每张卡片只构建一次。[br]
## [param portrait_height] 为人类筛选配置指定的肖像占位高度，单位为像素。
func setup(portrait_height: float) -> void:
	size_flags_horizontal = Control.SIZE_EXPAND_FILL
	var body := VBoxContainer.new()
	add_child(body)
	var portrait := PanelContainer.new()
	portrait.custom_minimum_size.y = portrait_height
	portrait.add_theme_stylebox_override("panel", UI.surface(UI.BACKGROUND, UI.BORDER, 0))
	body.add_child(portrait)
	var placeholder := UI.label(UI.text("human_portrait_placeholder"), int(UI.theme_settings.legend_font_size), UI.MUTED)
	placeholder.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	placeholder.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
	portrait.add_child(placeholder)
	_name_label = UI.label("", int(UI.theme_settings.chart_title_font_size))
	body.add_child(_name_label)
	body.add_child(UI.label(UI.text("human_initial_value"), int(UI.theme_settings.legend_font_size), UI.MUTED))
	_initial = UI.label("", int(UI.theme_settings.start_stat_font_size))
	body.add_child(_initial)
	body.add_child(HSeparator.new())
	_details.base_floor_value = UI.value_row(body, UI.text("human_base_floor"))
	_details.base_ceiling_value = UI.value_row(body, UI.text("human_base_ceiling"))
	_details.base_average_value = UI.value_row(body, UI.text("human_base_average"))
	_details.total_chaos_potential = UI.value_row(body, UI.text("human_chaos_potential"))
	_select = UI.button(UI.text("human_select"), UI.SECONDARY_BUTTON)
	_select.name = "SelectButton"
	body.add_child(_select)
	_select.pressed.connect(func() -> void: select_requested.emit(_human_id))


## 显示 C# 提供的候选快照并用边框、按钮颜色和文字标出选择。[br]
## [param human] 为空时清空卡片并隐藏，否则提供编号、初值及实验参数。[br]
## [param selected_id] 为控制器记录的当前选择编号，空字符串表示未选择。
func show_candidate(human: Dictionary, selected_id: String) -> void:
	_human_id = human.get("human_id", "")
	visible = not human.is_empty()
	_name_label.text = human.get("name", "")
	_initial.text = "" if human.is_empty() else UI.money(human.initial_value)
	for key in ["base_floor_value", "base_ceiling_value", "base_average_value"]:
		_details[key].text = "" if human.is_empty() else UI.money(human[key])
	_details.total_chaos_potential.text = "" if human.is_empty() else str(human.total_chaos_potential)
	var selected := visible and _human_id == selected_id
	add_theme_stylebox_override("panel", UI.surface(UI.PANEL, UI.ACCENT if selected else UI.BORDER, int(UI.layout.chart_card_padding)))
	UI.style_button(_select, UI.ACCENT if selected else UI.SECONDARY_BUTTON)
	_select.text = UI.text("human_selected" if selected else "human_select")


## 在页面进入筛选时给当前可见卡片的选择操作分配键盘焦点。
func focus_select() -> void:
	_select.grab_focus()
