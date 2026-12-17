extends ItemList
## 以一致的文案模板展示盘中与结算的人生事件。每条记录带发生年龄、时间、报价和描述。

const UI := preload("res://Source/Views/ui.gd")
var _shown_count := -1


## 更新事件列表并把最新一条置顶。[br]
## [param events] 是控制器提供的历史快照。同一局按时间升序追加，重开时恢复为空。
func show_events(events: Array) -> void:
	# 同一局只追加事件，条数相同即可复用列表，保留滚动和选中项。
	if _shown_count == events.size():
		return
	_shown_count = events.size()
	clear()
	if events.is_empty():
		var empty := add_item(UI.text("life_no_events"))
		set_item_disabled(empty, true)
		return
	for index in range(events.size() - 1, -1, -1):
		var event: Dictionary = events[index]
		var item := add_item(UI.text("life_event_line") % [event.age, UI.text(event.name)])
		set_item_tooltip(item, UI.text("life_event_details") % [
			event.time, UI.money(event.price_text), UI.text(event.description)])


## 清除上一轮的事件及列表缓存。
func clear_round() -> void:
	_shown_count = -1
	show_events([])
