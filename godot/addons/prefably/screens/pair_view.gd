@tool
extends VBoxContainer
## Écran de liaison (maquette C0) : « Connecter <projet> », code en 8 cases, serveur, carte d'aide claire, et en bas le bouton vert.
## Aucune logique réseau : il émet `pair_requested(code, server)`.

const P := preload("res://addons/prefably/ui/palette.gd")
const Icons := preload("res://addons/prefably/icons.gd")
const Strings := preload("res://addons/prefably/strings.gd")
const CodeBoxes := preload("res://addons/prefably/ui/code_boxes.gd")
const Solid := preload("res://addons/prefably/ui/solid_button.gd")
const LightCard := preload("res://addons/prefably/ui/light_card.gd")

signal pair_requested(code: String, server: String)

var french := true
var project_name := "Godot"
var title_label: Label
var sub_label: Label
var code_eyebrow: Label
var code_boxes: Control
var error_label: Label
var help_label: Label
var server_eyebrow: Label
var server_edit: LineEdit
var help_card: PanelContainer
var connect_button: Button
var busy := false


func _init() -> void:
	add_theme_constant_override("separation", 0)
	size_flags_vertical = Control.SIZE_EXPAND_FILL
	var scroll := ScrollContainer.new()
	scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	scroll.size_flags_vertical = Control.SIZE_EXPAND_FILL
	add_child(scroll)
	var margin := MarginContainer.new()
	margin.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	margin.add_theme_constant_override("margin_left", P.px(14))
	margin.add_theme_constant_override("margin_right", P.px(14))
	margin.add_theme_constant_override("margin_top", P.px(22))
	margin.add_theme_constant_override("margin_bottom", P.px(14))
	scroll.add_child(margin)
	var column := VBoxContainer.new()
	column.add_theme_constant_override("separation", 0)
	margin.add_child(column)
	var head := HBoxContainer.new()
	head.add_theme_constant_override("separation", P.px(10))
	column.add_child(head)
	var tile := PanelContainer.new()
	tile.custom_minimum_size = Vector2(P.px(34), P.px(34))
	tile.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	tile.add_theme_stylebox_override("panel", P.flat(Color("#202321"), Color("#434745"), 9.0))
	head.add_child(tile)
	var glyph := TextureRect.new()
	glyph.texture = Icons.get_icon("model")
	glyph.expand_mode = TextureRect.EXPAND_IGNORE_SIZE
	glyph.stretch_mode = TextureRect.STRETCH_KEEP_ASPECT_CENTERED
	glyph.custom_minimum_size = Vector2(P.px(16), P.px(16))
	glyph.size_flags_horizontal = Control.SIZE_SHRINK_CENTER
	glyph.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	glyph.mouse_filter = Control.MOUSE_FILTER_IGNORE
	tile.add_child(glyph)
	var head_text := VBoxContainer.new()
	head_text.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	head_text.add_theme_constant_override("separation", P.px(1))
	head.add_child(head_text)
	title_label = P.label("", 14.0, P.TITLE, true)
	head_text.add_child(title_label)
	sub_label = P.label("", 12.0, P.MUTED)
	head_text.add_child(sub_label)
	column.add_child(P.spacer(22))
	code_eyebrow = P.eyebrow("")
	column.add_child(code_eyebrow)
	column.add_child(P.spacer(10))
	code_boxes = CodeBoxes.new()
	code_boxes.submitted.connect(_on_submitted)
	code_boxes.text_changed.connect(_on_code_changed)
	column.add_child(code_boxes)
	error_label = P.label("", 11.5, P.ERR)
	error_label.visible = false
	column.add_child(error_label)
	column.add_child(P.spacer(9))
	help_label = P.label("", 11.5, P.MUTED)
	column.add_child(help_label)
	column.add_child(P.spacer(22))
	server_eyebrow = P.eyebrow("")
	column.add_child(server_eyebrow)
	column.add_child(P.spacer(10))
	server_edit = LineEdit.new()
	server_edit.text_submitted.connect(_on_submitted)
	server_edit.add_theme_stylebox_override("normal", P.flat(P.S1, P.LINE_CTRL2, P.R_CONTROL, 10.0, 8.0))
	server_edit.add_theme_stylebox_override("focus", P.flat(P.S1, P.ACTIVE_LINE, P.R_CONTROL, 10.0, 8.0))
	server_edit.add_theme_stylebox_override("read_only", P.flat(P.S1, P.LINE_CTRL2, P.R_CONTROL, 10.0, 8.0))
	server_edit.add_theme_color_override("font_color", P.TEXT)
	server_edit.add_theme_color_override("caret_color", P.TEXT)
	server_edit.add_theme_font_size_override("font_size", P.px(13))
	column.add_child(server_edit)
	column.add_child(P.spacer(22))
	help_card = LightCard.new()
	column.add_child(help_card)
	add_child(P.rule(P.LINE))
	var foot := MarginContainer.new()
	for side in ["left", "right", "top", "bottom"]:
		foot.add_theme_constant_override("margin_" + side, P.px(10))
	add_child(foot)
	connect_button = Solid.make("primary", "", "")
	connect_button.pressed.connect(request_pair)
	foot.add_child(connect_button)


func set_texts(is_french: bool, project: String) -> void:
	french = is_french
	project_name = project
	title_label.text = Strings.get_text("connect_title", french, {"project": project})
	sub_label.text = Strings.get_text("connect_sub", french)
	code_eyebrow.text = Strings.get_text("eyebrow_code", french).to_upper()
	code_boxes.tooltip_text = Strings.get_text("code_tip", french)
	help_label.text = Strings.get_text("code_help", french) + " " + Strings.get_text("code_hint", french)
	server_eyebrow.text = Strings.get_text("eyebrow_server", french).to_upper()
	server_edit.tooltip_text = Strings.get_text("server_tip", french)
	help_card.set_texts(Strings.get_text("help_title", french), Strings.get_text("help_tag", french), Strings.get_text("help_text", french))
	connect_button.tooltip_text = Strings.get_text("connect_tip", french)
	_refresh_button()


func set_server(url: String) -> void:
	server_edit.text = url


func set_busy(value: bool) -> void:
	busy = value
	code_boxes.editable = not value
	server_edit.editable = not value
	_refresh_button()


func _refresh_button() -> void:
	connect_button.set_texts(Strings.get_text("connecting" if busy else "connect", french), "" if busy else Strings.get_text("connect_free", french))
	connect_button.set_busy_state(busy)


func show_error(text: String) -> void:
	error_label.text = text
	error_label.visible = not text.is_empty()


func clear_error() -> void:
	show_error("")


func clear_code() -> void:
	code_boxes.text = ""


func request_pair() -> void:
	if busy:
		return
	if code_boxes.text.is_empty():
		show_error(Strings.get_text("err_empty_code", french))
		if is_inside_tree():
			code_boxes.grab_focus()
		return
	clear_error()
	pair_requested.emit(code_boxes.text, server_edit.text)


func _on_submitted(_text: String) -> void:
	request_pair()


func _on_code_changed(_text: String) -> void:
	if error_label.visible:
		clear_error()
