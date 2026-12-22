@tool
extends VBoxContainer
## Arrivées (maquette C1) : titre et compteur, puces de filtre, groupes par jour (AUJOURD'HUI / HIER / date), lignes de 44 px.
## Au-dessus de la liste : bandeau du résultat récent et carte d'état (hors ligne, révoquée…). Aucune logique réseau ni fichier.

const P := preload("res://addons/prefably/ui/palette.gd")
const Strings := preload("res://addons/prefably/strings.gd")
const Model := preload("res://addons/prefably/ui/history_model.gd")
const Row := preload("res://addons/prefably/ui/arrival_row.gd")
const Chips := preload("res://addons/prefably/ui/chips.gd")
const Notice := preload("res://addons/prefably/ui/notice_card.gd")
const Solid := preload("res://addons/prefably/ui/solid_button.gd")
const Composer := preload("res://addons/prefably/ui/composer.gd")

signal row_activated(path: String)
signal clear_requested
signal reconnect_requested
signal repair_requested
signal generate_requested(type_id: String, count: int, prompt: String)

var french := true
var bias := 0
var filter := "all"
var title_label: Label
var count_label: Label
var clear_button: Button
var chips: ScrollContainer
var notice: PanelContainer
var state_card: PanelContainer
var reconnect_button: Button
var repair_button: Button
var empty_label: Label
var groups_box: VBoxContainer
var ai_note: PanelContainer
var composer: PanelContainer
var rows: Array = []
var group_labels: Array = []
var _entries: Array = []
var _now := 0
var _scroll: ScrollContainer


func _init() -> void:
	add_theme_constant_override("separation", 0)
	size_flags_vertical = Control.SIZE_EXPAND_FILL
	var head := MarginContainer.new()
	head.add_theme_constant_override("margin_left", P.px(12))
	head.add_theme_constant_override("margin_right", P.px(12))
	head.add_theme_constant_override("margin_top", P.px(12))
	head.add_theme_constant_override("margin_bottom", P.px(8))
	add_child(head)
	var head_row := HBoxContainer.new()
	head_row.add_theme_constant_override("separation", P.px(4))
	head.add_child(head_row)
	title_label = P.label("", 14.0, P.TITLE, true, false)
	head_row.add_child(title_label)
	count_label = P.label("", 12.0, P.MUTED, false, false)
	count_label.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	head_row.add_child(count_label)
	clear_button = Solid.make("ghost", "")
	clear_button.pressed.connect(_on_clear)
	head_row.add_child(clear_button)
	var chips_margin := MarginContainer.new()
	chips_margin.add_theme_constant_override("margin_left", P.px(12))
	chips_margin.add_theme_constant_override("margin_right", P.px(12))
	chips_margin.add_theme_constant_override("margin_bottom", P.px(10))
	add_child(chips_margin)
	chips = Chips.new()
	chips.selected.connect(_on_filter)
	chips_margin.add_child(chips)
	add_child(P.rule(P.LINE))
	_scroll = ScrollContainer.new()
	_scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	_scroll.size_flags_vertical = Control.SIZE_EXPAND_FILL
	add_child(_scroll)
	var pad := MarginContainer.new()
	pad.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	pad.add_theme_constant_override("margin_left", P.px(8))
	pad.add_theme_constant_override("margin_right", P.px(8))
	pad.add_theme_constant_override("margin_top", P.px(8))
	pad.add_theme_constant_override("margin_bottom", P.px(10))
	_scroll.add_child(pad)
	var list := VBoxContainer.new()
	list.add_theme_constant_override("separation", P.px(6))
	pad.add_child(list)
	notice = Notice.new()
	notice.visible = false
	list.add_child(notice)
	state_card = Notice.new()
	state_card.visible = false
	list.add_child(state_card)
	empty_label = P.label("", 12.0, P.MUTED)
	empty_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	list.add_child(empty_label)
	groups_box = VBoxContainer.new()
	groups_box.add_theme_constant_override("separation", P.px(2))
	list.add_child(groups_box)
	ai_note = Notice.new()
	list.add_child(ai_note)
	var composer_margin := MarginContainer.new()
	for side in ["left", "right", "bottom"]:
		composer_margin.add_theme_constant_override("margin_" + side, P.px(8))
	composer_margin.add_theme_constant_override("margin_top", P.px(4))
	add_child(composer_margin)
	composer = Composer.new()
	composer.generate_requested.connect(_on_generate)
	composer_margin.add_child(composer)


func set_texts(is_french: bool) -> void:
	french = is_french
	title_label.text = Strings.get_text("arrivals", french)
	clear_button.set_texts(Strings.get_text("clear", french))
	clear_button.tooltip_text = Strings.get_text("clear_tip", french)
	var items: Array = []
	for id in Model.FILTERS:
		items.append({"id": id, "text": Strings.get_text("chip_" + id, french)})
	chips.set_items(items, filter)
	ai_note.show_notice("info", Strings.get_text("ai_note", french))
	composer.set_texts(french)


func _action_button(text_key: String, tip_key: String, request: Signal) -> Button:
	var button := Solid.make("secondary", Strings.get_text(text_key, french))
	button.tooltip_text = Strings.get_text(tip_key, french)
	button.pressed.connect(func() -> void: request.emit())
	return button


## Carte d'état selon la liaison : connected / idle (rien), offline, stopped_*.
func set_link_state(state: String) -> void:
	state_card.visible = false
	state_card.set_buttons([])
	reconnect_button = null
	repair_button = null
	match state:
		"offline":
			state_card.show_notice("warn", Strings.get_text("offline_text", french))
			reconnect_button = _action_button("reconnect", "reconnect_tip", reconnect_requested)
			state_card.set_buttons([reconnect_button])
		"stopped_revoked":
			state_card.show_notice("error", Strings.get_text("revoked_text", french))
			repair_button = _action_button("repair", "repair_tip", repair_requested)
			state_card.set_buttons([repair_button])
		"stopped_unauthorized":
			state_card.show_notice("error", Strings.get_text("unauthorized_text", french))
			repair_button = _action_button("repair", "repair_tip", repair_requested)
			state_card.set_buttons([repair_button])
		"stopped_suspended":
			state_card.show_notice("error", Strings.get_text("suspended_text", french))
			reconnect_button = _action_button("reconnect", "reconnect_tip", reconnect_requested)
			state_card.set_buttons([reconnect_button])


func set_entries(entries: Array, now_unix: int, bias_minutes: int, is_french: bool) -> void:
	french = is_french
	bias = bias_minutes
	_entries = entries
	_now = now_unix
	_rebuild()


func _rebuild() -> void:
	for child in groups_box.get_children():
		groups_box.remove_child(child)
		child.queue_free()
	rows.clear()
	group_labels.clear()
	var all_rows := Model.build(_entries)
	var shown := Model.filter_rows(all_rows, filter)
	count_label.text = str(all_rows.size()) if not all_rows.is_empty() else ""
	clear_button.visible = not all_rows.is_empty()
	empty_label.text = Strings.get_text("history_empty" if all_rows.is_empty() else "filter_empty", french)
	empty_label.visible = shown.is_empty()
	for group in Model.group_by_day(shown, _now, bias):
		var heading := P.eyebrow(_group_title(group))
		heading.add_theme_constant_override("line_spacing", 0)
		var holder := MarginContainer.new()
		holder.add_theme_constant_override("margin_left", P.px(4))
		holder.add_theme_constant_override("margin_top", P.px(10))
		holder.add_theme_constant_override("margin_bottom", P.px(4))
		holder.add_child(heading)
		groups_box.add_child(holder)
		group_labels.append(heading)
		for data in group.rows:
			var row := Row.new()
			groups_box.add_child(row)
			row.show_entry(data, _now, bias, french)
			row.activated.connect(_on_row_activated)
			rows.append(row)


func _group_title(group: Dictionary) -> String:
	match int(group.day_offset):
		0:
			return Strings.get_text("group_today", french).to_upper()
		1:
			return Strings.get_text("group_yesterday", french).to_upper()
	return Strings.short_date(int(group.month), int(group.day), french).to_upper()


func refresh_times(now_unix: int) -> void:
	_now = now_unix
	_rebuild()


func _on_filter(id: String) -> void:
	filter = id
	_rebuild()


func _on_clear() -> void:
	clear_requested.emit()


func _on_row_activated(path: String) -> void:
	row_activated.emit(path)


func _on_generate(type_id: String, count: int, prompt: String) -> void:
	generate_requested.emit(type_id, count, prompt)
