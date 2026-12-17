extends RefCounted
## 为各页面提供共用的控件、主题和文本格式，统一账户与交易信息的视觉表现。

static var BACKGROUND: Color
static var PANEL: Color
static var BORDER: Color
static var TEXT: Color
static var MUTED: Color
static var ACCENT: Color
static var LOSS: Color
static var SECONDARY_BUTTON: Color
static var _disabled_button: Color
static var _text: Dictionary
static var theme_settings: Dictionary
static var layout: Dictionary
static var chart_style: Dictionary


## 在构建页面前载入控制器下发的界面设置。[br]
## [param settings] 包含颜色、字号、布局和绘图样式。[br]
## [param translations] 为当前语言的文案字典。
static func configure(settings: Dictionary, translations: Dictionary) -> void:
	var palette: Dictionary = settings.palette
	BACKGROUND = Color.html(palette.background)
	PANEL = Color.html(palette.panel)
	BORDER = Color.html(palette.border)
	TEXT = Color.html(palette.text)
	MUTED = Color.html(palette.muted)
	ACCENT = Color.html(palette.accent)
	LOSS = Color.html(palette.loss)
	SECONDARY_BUTTON = Color.html(palette.secondary_button)
	_disabled_button = Color.html(palette.disabled_button)
	_text = translations
	theme_settings = settings.theme
	layout = settings.layout
	chart_style = settings.charts


## 从本地化词表读取一条文案。[br]
## [param key] 为 [code]Localization/zh-CN.json[/code] 中的文案键。[br]
## 返回文案或包含占位符的格式字符串。
static func text(key: String) -> String:
	return _text[key]


## 创建包含中文字体候选、字号和基础布局间距的项目主题。
## 返回可直接设置到主场景上的新 [Theme]。
static func make_theme() -> Theme:
	var theme := Theme.new()
	var font := SystemFont.new()
	font.font_names = PackedStringArray(theme_settings.font_families)
	theme.default_font = font
	theme.default_font_size = int(theme_settings.default_font_size)
	theme.set_color("font_color", "Label", TEXT)
	theme.set_constant("separation", "VBoxContainer", int(theme_settings.vertical_separation))
	theme.set_constant("separation", "HBoxContainer", int(theme_settings.horizontal_separation))
	return theme


## 创建带统一圆角和边线的平面背景样式。[br]
## [param fill] 为背景色，[param border] 为边线颜色。[br]
## [param padding] 为四边的内容内边距。[br]
## 返回可赋给控件主题项的 [StyleBoxFlat]。
static func surface(fill: Color, border: Color, padding: int) -> StyleBoxFlat:
	var style := StyleBoxFlat.new()
	style.bg_color = fill
	style.border_color = border
	style.set_border_width_all(int(theme_settings.border_width))
	style.set_corner_radius_all(int(theme_settings.corner_radius))
	for side in [SIDE_LEFT, SIDE_TOP, SIDE_RIGHT, SIDE_BOTTOM]:
		style.set_content_margin(side, padding)
	return style


## 创建应用项目颜色和边框的卡片容器。[br]
## [param padding] 为卡片内边距。[br]
## 返回可加入页面并承载子控件的 [PanelContainer]。
static func panel(padding: int) -> PanelContainer:
	var card := PanelContainer.new()
	card.add_theme_stylebox_override("panel", surface(PANEL, BORDER, padding))
	return card


## 创建使用指定文案、字号与颜色的标签。[br]
## [param value] 为要展示的初始文案。[br]
## [param font_size] 为字号。负数表示使用配置中的默认字号。[br]
## [param color] 为正文颜色，默认使用项目主题的主文字色。[br]
## 返回新建的 [Label]，由调用方加入场景。
static func label(value: String, font_size: int = -1, color: Color = Color.TRANSPARENT) -> Label:
	var node := Label.new()
	node.text = value
	node.add_theme_font_size_override("font_size", int(theme_settings.default_font_size) if font_size < 0 else font_size)
	node.add_theme_color_override("font_color", TEXT if color == Color.TRANSPARENT else color)
	return node


## 创建配置了悬停、按下、禁用及键盘焦点样式的按钮。[br]
## [param value] 为按钮文案。[br]
## [param fill] 为普通状态填充色，默认使用项目强调色。[br]
## 返回可加入页面并绑定信号的 [Button]。
static func button(value: String, fill: Color = Color.TRANSPARENT) -> Button:
	var node := Button.new()
	node.text = value
	style_button(node, ACCENT if fill == Color.TRANSPARENT else fill)
	return node


## 为场景中已有的按钮应用项目统一的交互样式。[br]
## [param node] 为要设置的按钮，[param fill] 为普通状态填充色。
static func style_button(node: Button, fill: Color) -> void:
	node.mouse_default_cursor_shape = Control.CURSOR_POINTING_HAND
	node.custom_minimum_size.y = theme_settings.button_height
	var padding := int(theme_settings.button_padding)
	node.add_theme_stylebox_override("normal", surface(fill, fill, padding))
	node.add_theme_stylebox_override("hover", surface(fill.lightened(theme_settings.button_hover_lightening), fill, padding))
	node.add_theme_stylebox_override("pressed", surface(fill.darkened(theme_settings.button_pressed_darkening), fill, padding))
	node.add_theme_stylebox_override("disabled", surface(_disabled_button, BORDER, padding))
	node.add_theme_stylebox_override("focus", surface(Color.TRANSPARENT, TEXT, padding))
	for state in ["font_color", "font_hover_color", "font_pressed_color", "font_focus_color"]:
		node.add_theme_color_override(state, BACKGROUND)
	node.add_theme_color_override("font_disabled_color", MUTED)


## 在父容器中增加一行由指标标题和数值组成的明细。[br]
## [param parent] 为接收明细行的容器。[br]
## [param title] 为左侧指标名称。[br]
## 返回右侧初始为空的 [Label]，供后续刷新指标值。
static func value_row(parent: Container, title: String) -> Label:
	var row := HBoxContainer.new()
	parent.add_child(row)
	var caption := label(title, int(theme_settings.detail_font_size), MUTED)
	caption.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	row.add_child(caption)
	var value := label("", int(theme_settings.detail_font_size))
	row.add_child(value)
	return value


## 创建行情、买入、卖出和人生事件的颜色及符号说明。
## 返回包含四项图例的 [HBoxContainer]。
static func legend() -> HBoxContainer:
	var row := HBoxContainer.new()
	var font_size := int(theme_settings.legend_font_size)
	row.add_child(label(text("legend_price"), font_size, TEXT))
	row.add_child(label(text("legend_buy"), font_size, ACCENT))
	row.add_child(label(text("legend_sell"), font_size, LOSS))
	row.add_child(label(text("legend_event"), font_size, SECONDARY_BUTTON))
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
	return text("currency") % value


## 格式化时间数值并去掉整数后多余的小数尾缀。[br]
## [param seconds] 为以秒计的时长或刻度值。[br]
## 返回最多两位小数的数字文本，由调用方追加时间单位。
static func seconds_text(seconds: float) -> String:
	return String.num(seconds, 2).trim_suffix(".0")
