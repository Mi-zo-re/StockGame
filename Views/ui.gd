extends RefCounted
## 为各页面提供共用的控件、主题和文本格式，统一账户与交易信息的视觉表现。

const BACKGROUND := Color("101720")
const PANEL := Color("192430")
const BORDER := Color("30414f")
const TEXT := Color("f2f6f8")
const MUTED := Color("a7bac8")
const ACCENT := Color("7adfbd")
const LOSS := Color("ff968d")


## 创建包含中文字体候选、字号和基础布局间距的项目主题。
## 返回可直接设置到主场景上的新 [Theme]。
static func make_theme() -> Theme:
	var theme := Theme.new()
	var font := SystemFont.new()
	font.font_names = PackedStringArray(["Microsoft YaHei UI", "Noto Sans CJK SC", "Segoe UI"])
	theme.default_font = font
	theme.default_font_size = 16
	theme.set_color("font_color", "Label", TEXT)
	theme.set_constant("separation", "VBoxContainer", 10)
	theme.set_constant("separation", "HBoxContainer", 12)
	return theme


## 创建带统一圆角和边线的平面背景样式。[br]
## [param fill] 为背景色，[param border] 为边线颜色。[br]
## [param padding] 为四边的内容内边距，默认 16 像素。[br]
## 返回可赋给控件主题项的 [StyleBoxFlat]。
static func surface(fill: Color, border: Color, padding: int = 16) -> StyleBoxFlat:
	var style := StyleBoxFlat.new()
	style.bg_color = fill
	style.border_color = border
	style.set_border_width_all(1)
	style.set_corner_radius_all(12)
	for side in [SIDE_LEFT, SIDE_TOP, SIDE_RIGHT, SIDE_BOTTOM]:
		style.set_content_margin(side, padding)
	return style


## 创建应用项目颜色和边框的卡片容器。[br]
## [param padding] 为卡片内边距，默认 18 像素。[br]
## 返回可加入页面并承载子控件的 [PanelContainer]。
static func panel(padding: int = 18) -> PanelContainer:
	var card := PanelContainer.new()
	card.add_theme_stylebox_override("panel", surface(PANEL, BORDER, padding))
	return card


## 创建使用指定文案、字号与颜色的标签。[br]
## [param value] 为要展示的初始文案。[br]
## [param font_size] 为字号，默认 16。[br]
## [param color] 为正文颜色，默认使用项目主题的主文字色。[br]
## 返回新建的 [Label]，由调用方加入场景。
static func label(value: String, font_size: int = 16, color: Color = TEXT) -> Label:
	var node := Label.new()
	node.text = value
	node.add_theme_font_size_override("font_size", font_size)
	node.add_theme_color_override("font_color", color)
	return node


## 创建配置了悬停、按下、禁用及键盘焦点样式的按钮。[br]
## [param value] 为按钮文案。[br]
## [param fill] 为普通状态填充色，默认使用项目强调色。[br]
## 返回可加入页面并绑定信号的 [Button]。
static func button(value: String, fill: Color = ACCENT) -> Button:
	var node := Button.new()
	node.text = value
	node.mouse_default_cursor_shape = Control.CURSOR_POINTING_HAND
	node.custom_minimum_size.y = 44
	node.add_theme_stylebox_override("normal", surface(fill, fill, 10))
	node.add_theme_stylebox_override("hover", surface(fill.lightened(0.12), fill, 10))
	node.add_theme_stylebox_override("pressed", surface(fill.darkened(0.12), fill, 10))
	node.add_theme_stylebox_override("disabled", surface(Color("25323e"), BORDER, 10))
	node.add_theme_stylebox_override("focus", surface(Color.TRANSPARENT, TEXT, 10))
	for state in ["font_color", "font_hover_color", "font_pressed_color", "font_focus_color"]:
		node.add_theme_color_override(state, BACKGROUND)
	node.add_theme_color_override("font_disabled_color", MUTED)
	return node


## 在父容器中增加一行由指标标题和数值组成的明细。[br]
## [param parent] 为接收明细行的容器。[br]
## [param title] 为左侧指标名称。[br]
## 返回右侧初始为空的 [Label]，供后续刷新指标值。
static func value_row(parent: Container, title: String) -> Label:
	var row := HBoxContainer.new()
	parent.add_child(row)
	var caption := label(title, 15, MUTED)
	caption.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	row.add_child(caption)
	var value := label("", 15)
	row.add_child(value)
	return value


## 创建行情、买入和卖出的颜色及符号说明。
## 返回包含三项图例的 [HBoxContainer]。
static func legend() -> HBoxContainer:
	var row := HBoxContainer.new()
	row.add_child(label("━  行情", 14, TEXT))
	row.add_child(label("▲  买入", 14, ACCENT))
	row.add_child(label("▼  卖出", 14, LOSS))
	return row


## 根据盈亏符号选择界面文本颜色。[br]
## [param sign_value] 为有符号整数，通常由 C# 控制器按金额求得。[br]
## 返回强调色、亏损色或主文字色，分别对应正数、负数和零。
static func sign_color(sign_value: int) -> Color:
	if sign_value > 0:
		return ACCENT
	if sign_value < 0:
		return LOSS
	return TEXT


## 给格式化后的金额添加人民币货币符号。[br]
## [param value] 为控制器提供的金额文本，可能带正负号。[br]
## 返回可直接显示的金额文本。
static func money(value: String) -> String:
	return "¥ " + value


## 格式化时间数值并去掉整数后多余的小数尾缀。[br]
## [param seconds] 为以秒计的时长或刻度值。[br]
## 返回最多两位小数的数字文本，由调用方追加时间单位。
static func seconds_text(seconds: float) -> String:
	return String.num(seconds, 2).trim_suffix(".0")
