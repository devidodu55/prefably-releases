@tool
extends PanelContainer
## Une arrivée (maquette C1) : vignette de 44 px, nom, « type · dossier », « ● new » ou l'heure. Survol : fond #171918.
## Un clic (ou Entrée) émet `activated(path)` ; la ligne n'ouvre ni n'exécute rien elle-même.

const P := preload("res://addons/prefably/ui/palette.gd")
const Icons := preload("res://addons/prefably/icons.gd")
const Strings := preload("res://addons/prefably/strings.gd")

signal activated(path: String)

var path := ""
var entry: Dictionary = {}
var tile_icon: TextureRect
var tile: PanelContainer
var has_thumbnail := false
var name_label: Label
var sub_label: Label
var warning_label: Label
var warning_icon: TextureRect
var right_label: Label
var _hover := false


func _init() -> void:
	focus_mode = Control.FOCUS_ALL
	mouse_filter = Control.MOUSE_FILTER_STOP
	var row := HBoxContainer.new()
	row.add_theme_constant_override("separation", P.px(10))
	add_child(row)
	tile = PanelContainer.new()
	tile.custom_minimum_size = Vector2(P.px(44), P.px(44))
	tile.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	tile.mouse_filter = Control.MOUSE_FILTER_IGNORE
	tile.clip_contents = true
	tile.add_theme_stylebox_override("panel", P.flat(P.S1, P.LINE_CARD, P.R_CONTROL))
	row.add_child(tile)
	tile_icon = TextureRect.new()
	tile_icon.expand_mode = TextureRect.EXPAND_IGNORE_SIZE
	tile_icon.stretch_mode = TextureRect.STRETCH_KEEP_ASPECT_CENTERED
	tile_icon.custom_minimum_size = Vector2(P.px(20), P.px(20))
	tile_icon.size_flags_horizontal = Control.SIZE_SHRINK_CENTER
	tile_icon.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	tile_icon.mouse_filter = Control.MOUSE_FILTER_IGNORE
	tile.add_child(tile_icon)
	var column := VBoxContainer.new()
	column.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	column.add_theme_constant_override("separation", P.px(1))
	column.mouse_filter = Control.MOUSE_FILTER_IGNORE
	row.add_child(column)
	name_label = _ellipsis(P.label("", 12.5, P.TEXT, true, false))
	column.add_child(name_label)
	sub_label = _ellipsis(P.label("", 11.5, P.MUTED, false, false))
	column.add_child(sub_label)
	var warn_row := HBoxContainer.new()
	warn_row.add_theme_constant_override("separation", P.px(4))
	warn_row.mouse_filter = Control.MOUSE_FILTER_IGNORE
	column.add_child(warn_row)
	warning_icon = TextureRect.new()
	warning_icon.expand_mode = TextureRect.EXPAND_IGNORE_SIZE
	warning_icon.stretch_mode = TextureRect.STRETCH_KEEP_ASPECT_CENTERED
	warning_icon.custom_minimum_size = Vector2(P.px(12), P.px(12))
	warning_icon.size_flags_vertical = Control.SIZE_SHRINK_BEGIN
	warning_icon.mouse_filter = Control.MOUSE_FILTER_IGNORE
	warn_row.add_child(warning_icon)
	warning_label = P.label("", 11.5, P.WARN)
	warning_label.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	warn_row.add_child(warning_label)
	right_label = P.label("", 11.0, P.MUTED, false, false)
	right_label.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	row.add_child(right_label)
	mouse_entered.connect(_set_hover.bind(true))
	mouse_exited.connect(_set_hover.bind(false))
	_restyle()


func _ellipsis(label: Label) -> Label:
	label.text_overrun_behavior = TextServer.OVERRUN_TRIM_ELLIPSIS
	label.custom_minimum_size = Vector2(P.px(20), 0)
	label.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	return label


## row = une ligne de history_model.gd.
func show_entry(row: Dictionary, now_unix: int, bias_minutes: int, french: bool) -> void:
	entry = row
	path = str(row.get("path", ""))
	var type := str(row.get("type", "other"))
	var failed: bool = str(row.get("level", "ok")) == "error"
	_show_type_icon(failed)
	var shown_name := str(row.get("name", ""))
	if shown_name.is_empty():
		shown_name = Strings.get_text("type_" + str(row.get("kind", "other")), french) if Strings.FR.has("type_" + str(row.get("kind", ""))) else Strings.get_text("type_other", french)
	name_label.text = shown_name
	var folder := path.get_base_dir().trim_prefix("res://")
	var detail := str(row.get("message", "")) if failed else Strings.get_text("type_" + type, french) + (" · " + folder if not folder.is_empty() else "")
	sub_label.text = detail
	sub_label.add_theme_color_override("font_color", P.ERR if failed else P.MUTED)
	var warned := bool(row.get("tool_warning", false))
	warning_icon.texture = Icons.get_icon("warning")
	warning_icon.visible = warned and warning_icon.texture != null
	warning_label.text = Strings.get_text("row_tool_warning", french)
	warning_label.visible = warned
	if failed:
		right_label.text = Strings.get_text("status_error", french)
		right_label.add_theme_color_override("font_color", P.ERR)
	elif bool(row.get("ok", false)) and _is_new(row, now_unix):
		right_label.text = "● " + Strings.get_text("new", french)
		right_label.add_theme_color_override("font_color", P.ACCENT_TEXT)
		right_label.add_theme_font_override("font", P.bold_font(right_label))
	else:
		right_label.text = _when(row, now_unix, bias_minutes, french)
		right_label.add_theme_color_override("font_color", P.MUTED)
		right_label.remove_theme_font_override("font")
	tooltip_text = (path + "\n" + Strings.get_text("row_tip", french)) if not path.is_empty() else str(row.get("message", ""))
	focus_mode = Control.FOCUS_ALL if not path.is_empty() else Control.FOCUS_NONE


func _show_type_icon(failed: bool) -> void:
	has_thumbnail = false
	tile_icon.custom_minimum_size = Vector2(P.px(20), P.px(20))
	tile_icon.size_flags_horizontal = Control.SIZE_SHRINK_CENTER
	tile_icon.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	tile_icon.stretch_mode = TextureRect.STRETCH_KEEP_ASPECT_CENTERED
	tile_icon.texture = Icons.get_icon("error" if failed else Icons.for_entry(str(entry.get("kind", "")), path))


## Vignette de l'asset (l'aperçu fourni par l'éditeur) à la place de l'icône du type ; null laisse l'icône. Une ligne en erreur garde son icône.
func set_thumbnail(texture: Texture2D) -> void:
	if texture == null or str(entry.get("level", "ok")) == "error":
		return
	has_thumbnail = true
	tile_icon.texture = texture
	tile_icon.custom_minimum_size = Vector2(P.px(42), P.px(42))
	tile_icon.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	tile_icon.size_flags_vertical = Control.SIZE_EXPAND_FILL
	tile_icon.stretch_mode = TextureRect.STRETCH_KEEP_ASPECT_COVERED


func _is_new(row: Dictionary, now_unix: int) -> bool:
	var when := int(row.get("time_unix", 0))
	return when > 0 and now_unix - when < 600


func _when(row: Dictionary, now_unix: int, bias_minutes: int, french: bool) -> String:
	var when := int(row.get("time_unix", 0))
	if when <= 0:
		return ""
	var today := int(floor(float(now_unix + bias_minutes * 60) / 86400.0))
	var day := int(floor(float(when + bias_minutes * 60) / 86400.0))
	if day == today:
		return Strings.clock(when, bias_minutes)
	var stamp := Time.get_datetime_dict_from_unix_time(when + bias_minutes * 60)
	return Strings.short_date(int(stamp.month), int(stamp.day), french)


func update_time(now_unix: int, bias_minutes: int, french: bool) -> void:
	if not entry.is_empty():
		show_entry(entry, now_unix, bias_minutes, french)


func _restyle() -> void:
	var selected := _hover or has_focus()
	add_theme_stylebox_override("panel", P.flat(P.S2 if selected else Color(0, 0, 0, 0), P.LINE_CARD if selected else Color(0, 0, 0, 0), P.R_ROW, 4.0, 5.0))


func _set_hover(value: bool) -> void:
	_hover = value and not path.is_empty()
	_restyle()


func _gui_input(event: InputEvent) -> void:
	if path.is_empty():
		return
	if event is InputEventMouseButton and event.pressed and event.button_index == MOUSE_BUTTON_LEFT:
		grab_focus()
		activated.emit(path)
		accept_event()
	elif event.is_action_pressed("ui_accept"):
		activated.emit(path)
		accept_event()


func _notification(what: int) -> void:
	if what == NOTIFICATION_FOCUS_ENTER or what == NOTIFICATION_FOCUS_EXIT:
		_restyle()
