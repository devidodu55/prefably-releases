@tool
extends PanelContainer
## Feuille ⋯ (maquette C4) : voile sous la barre du haut, puis une carte de 10 px de rayon avec le projet, le dossier de livraison,
## « Avancé » (adresse du serveur), les boutons « Nouveau code » et « Dissocier le projet » (avec confirmation) et la ligne de version.
## Aucune logique réseau : elle émet des signaux.

const P := preload("res://addons/prefably/ui/palette.gd")
const Solid := preload("res://addons/prefably/ui/solid_button.gd")
const Strings := preload("res://addons/prefably/strings.gd")

signal show_folder_requested
signal repair_requested
signal unlink_confirmed
signal closed

var french := true
var linked := false
var scrim: ColorRect
var card: PanelContainer
var avatar_label: Label
var name_label: Label
var sub_label: Label
var head: Control
var folder_row: Control
var folder_title: Label
var folder_sub: Label
var folder_action: Label
var advanced_row: Control
var advanced_title: Label
var advanced_sub: Label
var advanced_value: Label
var buttons_row: Control
var repair_button: Button
var unlink_button: Button
var confirm_box: Control
var confirm_title: Label
var confirm_text: Label
var confirm_button: Button
var cancel_button: Button
var version_label: Label
var _rules: Array[Control] = []


func _init() -> void:
	add_theme_stylebox_override("panel", StyleBoxEmpty.new())
	visible = false
	mouse_filter = Control.MOUSE_FILTER_STOP
	scrim = ColorRect.new()
	scrim.color = P.SCRIM
	scrim.mouse_filter = Control.MOUSE_FILTER_STOP
	scrim.gui_input.connect(_on_scrim_input)
	add_child(scrim)
	var margin := MarginContainer.new()
	for side in ["left", "right", "top"]:
		margin.add_theme_constant_override("margin_" + side, P.px(8))
	margin.size_flags_vertical = Control.SIZE_SHRINK_BEGIN
	margin.mouse_filter = Control.MOUSE_FILTER_IGNORE
	add_child(margin)
	card = PanelContainer.new()
	card.add_theme_stylebox_override("panel", P.flat(P.SURFACE, P.LINE_CTRL, P.R_SHEET))
	margin.add_child(card)
	var column := VBoxContainer.new()
	column.add_theme_constant_override("separation", 0)
	card.add_child(column)
	# En-tête : tuile verte, nom du projet, sous-ligne.
	var head_box := MarginContainer.new()
	for side in ["left", "right", "top", "bottom"]:
		head_box.add_theme_constant_override("margin_" + side, P.px(12))
	head = head_box
	column.add_child(head_box)
	var head_row := HBoxContainer.new()
	head_row.add_theme_constant_override("separation", P.px(10))
	head_box.add_child(head_row)
	var tile := PanelContainer.new()
	tile.custom_minimum_size = Vector2(P.px(30), P.px(30))
	tile.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	tile.add_theme_stylebox_override("panel", P.flat(P.ACCENT.darkened(0.15), P.ACCENT, 7.0))
	head_row.add_child(tile)
	avatar_label = P.label("", 12.0, P.ACCENT_INK, true, false)
	avatar_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	avatar_label.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
	tile.add_child(avatar_label)
	var head_text := VBoxContainer.new()
	head_text.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	head_text.add_theme_constant_override("separation", P.px(1))
	head_row.add_child(head_text)
	name_label = P.label("", 13.0, P.TITLE, true, false)
	name_label.text_overrun_behavior = TextServer.OVERRUN_TRIM_ELLIPSIS
	name_label.custom_minimum_size = Vector2(P.px(20), 0)
	head_text.add_child(name_label)
	sub_label = P.label("", 11.5, P.MUTED, false, false)
	sub_label.text_overrun_behavior = TextServer.OVERRUN_TRIM_ELLIPSIS
	sub_label.custom_minimum_size = Vector2(P.px(20), 0)
	head_text.add_child(sub_label)
	# Lignes d'outils.
	var rule1 := P.rule(P.LINE_IN)
	column.add_child(rule1)
	_rules.append(rule1)
	var folder_parts := _tool_row()
	folder_row = folder_parts.root
	folder_title = folder_parts.title
	folder_sub = folder_parts.sub
	folder_action = folder_parts.action
	folder_row.gui_input.connect(_on_row_input.bind("folder"))
	column.add_child(folder_row)
	var rule2 := P.rule(P.LINE_IN)
	column.add_child(rule2)
	_rules.append(rule2)
	var adv_parts := _tool_row()
	advanced_row = adv_parts.root
	advanced_title = adv_parts.title
	advanced_sub = adv_parts.sub
	advanced_value = P.label("", 11.5, P.SOFT, false, false)
	advanced_value.autowrap_mode = TextServer.AUTOWRAP_ARBITRARY
	advanced_value.visible = false
	adv_parts.column.add_child(advanced_value)
	adv_parts.action.text = "›"
	adv_parts.action.add_theme_color_override("font_color", P.MUTED)
	advanced_row.gui_input.connect(_on_row_input.bind("advanced"))
	column.add_child(advanced_row)
	# Boutons et confirmation.
	var foot := MarginContainer.new()
	for side in ["left", "right", "top"]:
		foot.add_theme_constant_override("margin_" + side, P.px(12))
	foot.add_theme_constant_override("margin_bottom", P.px(6))
	column.add_child(foot)
	var foot_column := VBoxContainer.new()
	foot_column.add_theme_constant_override("separation", P.px(8))
	foot.add_child(foot_column)
	buttons_row = HBoxContainer.new()
	buttons_row.add_theme_constant_override("separation", P.px(8))
	foot_column.add_child(buttons_row)
	repair_button = Solid.make("secondary", "")
	repair_button.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	repair_button.pressed.connect(_on_repair)
	buttons_row.add_child(repair_button)
	unlink_button = Solid.make("danger", "")
	unlink_button.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	unlink_button.pressed.connect(_ask_confirmation)
	buttons_row.add_child(unlink_button)
	confirm_box = PanelContainer.new()
	confirm_box.visible = false
	confirm_box.add_theme_stylebox_override("panel", P.flat(P.ERR_BG, P.ERR_LINE, P.R_ROW, 10.0, 10.0))
	foot_column.add_child(confirm_box)
	var confirm_column := VBoxContainer.new()
	confirm_column.add_theme_constant_override("separation", P.px(6))
	confirm_box.add_child(confirm_column)
	confirm_title = P.label("", 12.5, P.TITLE, true)
	confirm_column.add_child(confirm_title)
	confirm_text = P.label("", 11.5, P.SOFT)
	confirm_column.add_child(confirm_text)
	var confirm_row := HBoxContainer.new()
	confirm_row.add_theme_constant_override("separation", P.px(8))
	confirm_column.add_child(confirm_row)
	confirm_button = Solid.make("danger", "")
	confirm_button.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	confirm_button.pressed.connect(_confirm)
	confirm_row.add_child(confirm_button)
	cancel_button = Solid.make("secondary", "")
	cancel_button.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	cancel_button.pressed.connect(_cancel)
	confirm_row.add_child(cancel_button)
	var version_box := MarginContainer.new()
	for side in ["left", "right", "bottom"]:
		version_box.add_theme_constant_override("margin_" + side, P.px(12))
	version_box.add_theme_constant_override("margin_top", P.px(4))
	column.add_child(version_box)
	version_label = P.label("", 11.5, P.MUTED, false, false)
	version_label.text_overrun_behavior = TextServer.OVERRUN_TRIM_ELLIPSIS
	version_label.custom_minimum_size = Vector2(P.px(20), 0)
	version_box.add_child(version_label)


func _tool_row() -> Dictionary:
	var root := PanelContainer.new()
	root.focus_mode = Control.FOCUS_ALL
	root.mouse_filter = Control.MOUSE_FILTER_STOP
	root.mouse_default_cursor_shape = Control.CURSOR_POINTING_HAND
	root.add_theme_stylebox_override("panel", P.flat(Color(0, 0, 0, 0), Color(0, 0, 0, 0), 0.0, 12.0, 10.0))
	var row := HBoxContainer.new()
	row.add_theme_constant_override("separation", P.px(10))
	root.add_child(row)
	var column := VBoxContainer.new()
	column.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	column.add_theme_constant_override("separation", P.px(1))
	row.add_child(column)
	var title := P.label("", 12.5, P.TEXT, true)
	column.add_child(title)
	var sub := P.label("", 11.5, P.MUTED)
	column.add_child(sub)
	var action := P.label("", 11.5, P.ACCENT_TEXT, true, false)
	action.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	row.add_child(action)
	return {"root": root, "title": title, "sub": sub, "action": action, "column": column}


## info : { project, server, last_activity, linked, godot, plugin, french }.
func open(info: Dictionary) -> void:
	french = bool(info.get("french", true))
	linked = bool(info.get("linked", false))
	var project := str(info.get("project", "Godot"))
	avatar_label.text = project.substr(0, 2).to_upper()
	name_label.text = project
	sub_label.text = Strings.get_text("sheet_linked", french, {"server": str(info.get("server", ""))}) if linked else Strings.get_text("sheet_not_linked", french)
	folder_title.text = Strings.get_text("row_folder", french)
	folder_sub.text = str(info.get("folder", "res://prefably"))
	folder_action.text = Strings.get_text("act_show", french)
	advanced_title.text = Strings.get_text("row_advanced", french)
	advanced_sub.text = Strings.get_text("row_advanced_sub", french)
	advanced_value.text = str(info.get("server", ""))
	advanced_value.visible = false
	repair_button.set_texts(Strings.get_text("btn_repair", french))
	unlink_button.set_texts(Strings.get_text("btn_unlink", french))
	confirm_title.text = Strings.get_text("confirm_title", french)
	confirm_text.text = Strings.get_text("confirm_text", french)
	confirm_button.set_texts(Strings.get_text("confirm_yes", french))
	cancel_button.set_texts(Strings.get_text("cancel", french))
	version_label.text = Strings.get_text("version_line", french, {"godot": str(info.get("godot", "")), "plugin": str(info.get("plugin", ""))})
	for part in [head, folder_row, buttons_row]:
		part.visible = linked
	for rule in _rules:
		rule.visible = true
	_rules[0].visible = linked
	confirm_box.visible = false
	buttons_row.visible = linked
	visible = true


func close() -> void:
	if visible:
		visible = false
		closed.emit()


func _on_scrim_input(event: InputEvent) -> void:
	if event is InputEventMouseButton and event.pressed and event.button_index == MOUSE_BUTTON_LEFT:
		close()


func _on_row_input(event: InputEvent, which: String) -> void:
	if (event is InputEventMouseButton and event.pressed and event.button_index == MOUSE_BUTTON_LEFT) or event.is_action_pressed("ui_accept"):
		toggle_row(which)


func toggle_row(which: String) -> void:
	if which == "folder":
		show_folder_requested.emit()
	elif which == "advanced":
		advanced_value.visible = not advanced_value.visible


func _on_repair() -> void:
	close()
	repair_requested.emit()


func _ask_confirmation() -> void:
	buttons_row.visible = false
	confirm_box.visible = true
	if is_inside_tree():
		cancel_button.grab_focus()   # le choix par défaut est de ne rien faire


func _cancel() -> void:
	confirm_box.visible = false
	buttons_row.visible = linked


func _confirm() -> void:
	confirm_box.visible = false
	close()
	unlink_confirmed.emit()


func _unhandled_key_input(event: InputEvent) -> void:
	if visible and event.is_action_pressed("ui_cancel"):
		close()
