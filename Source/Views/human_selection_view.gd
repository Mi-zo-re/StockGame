extends MarginContainer
## 显示候选卡片并转交返回、刷新、选择和确认请求。候选池及选中状态以 C# 快照为准。

## 玩家放弃筛选并返回主菜单时发出。
signal back_requested
## 玩家免费刷新候选时发出。
signal refresh_requested
## 玩家选中卡片时发出候选编号。
signal select_requested(human_id: String)
## 玩家确认当前选中项时发出。
signal confirm_requested

const UI := preload("res://Source/Views/ui.gd")
const HumanCard := preload("res://Source/Views/human_card.gd")

var _grid: GridContainer
var _cards: Array[HumanCard] = []
var _confirm: Button
var _portrait_height: float


## 创建筛选页、候选网格和操作栏。页面实例创建后只调用一次。[br]
## [param layout] 为人类配置提供的网格列数和肖像占位高度。
func setup(layout: Dictionary) -> void:
	_portrait_height = layout.portrait_height
	for side in ["left", "top", "right", "bottom"]:
		add_theme_constant_override("margin_" + side, int(UI.layout.page_margin))
	var page := VBoxContainer.new()
	page.add_theme_constant_override("separation", int(UI.layout.page_spacing))
	add_child(page)
	page.add_child(UI.label(UI.text("human_selection_title"), int(UI.theme_settings.settlement_title_font_size)))
	var note := UI.label(UI.text("human_experimental_note"), int(UI.theme_settings.detail_font_size), UI.MUTED)
	note.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	page.add_child(note)
	var scroll := ScrollContainer.new()
	scroll.size_flags_vertical = Control.SIZE_EXPAND_FILL
	scroll.follow_focus = true
	page.add_child(scroll)
	_grid = GridContainer.new()
	_grid.name = "HumanCards"
	_grid.columns = int(layout.card_columns)
	_grid.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_grid.add_theme_constant_override("h_separation", int(UI.theme_settings.horizontal_separation))
	_grid.add_theme_constant_override("v_separation", int(UI.theme_settings.vertical_separation))
	scroll.add_child(_grid)

	var actions := HBoxContainer.new()
	page.add_child(actions)
	var back := UI.button(UI.text("human_back"), UI.SECONDARY_BUTTON)
	back.name = "HumanBackButton"
	back.pressed.connect(func() -> void: back_requested.emit())
	actions.add_child(back)
	var space := Control.new()
	space.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	actions.add_child(space)
	var refresh := UI.button(UI.text("human_refresh"), UI.SECONDARY_BUTTON)
	refresh.name = "HumanRefreshButton"
	refresh.pressed.connect(func() -> void: refresh_requested.emit())
	actions.add_child(refresh)
	_confirm = UI.button(UI.text("human_confirm"))
	_confirm.name = "HumanConfirmButton"
	_confirm.disabled = true
	_confirm.pressed.connect(func() -> void: confirm_requested.emit())
	actions.add_child(_confirm)


## 更新卡片和确认按钮。已有卡片在刷新时复用，退出时传入空候选以清除显示。[br]
## [param candidates] 为控制器提供的当前候选池快照。刷新后已有卡片会展示新编号。[br]
## [param selected_id] 为控制器保存的唯一选中编号，未选时为空。
func show_candidates(candidates: Array, selected_id: String) -> void:
	while _cards.size() < candidates.size():
		var card := HumanCard.new()
		card.name = "HumanCard%d" % (_cards.size() + 1)
		card.setup(_portrait_height)
		card.select_requested.connect(func(human_id: String) -> void: select_requested.emit(human_id))
		_grid.add_child(card)
		_cards.append(card)
	for i in _cards.size():
		_cards[i].show_candidate(candidates[i] if i < candidates.size() else {}, selected_id)
	_confirm.disabled = selected_id.is_empty()


## 初次进入筛选时，将焦点放到第一张可选卡片。
func focus_first() -> void:
	if not _cards.is_empty():
		_cards[0].focus_select()
