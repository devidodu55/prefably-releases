@tool
extends Button
## Boutons de la charte : primary (vert, 44 px, texte à gauche et mention à droite), secondary, danger, ghost.

const P := preload("res://addons/prefably/ui/palette.gd")

var kind := "secondary"
var caption := ""
var side_text := ""
var _left: Label
var _right: Label


static func make(button_kind: String, text: String, side: String = "") -> Button:
	var made: Button = load("res://addons/prefably/ui/solid_button.gd").new()
	made.setup(button_kind, text, side)
	return made


func setup(button_kind: String, text: String, side: String = "") -> void:
	kind = button_kind
	focus_mode = Control.FOCUS_ALL
	mouse_default_cursor_shape = Control.CURSOR_POINTING_HAND
	var background := P.S1
	var border := P.LINE_CTRL
	var ink := P.TEXT
	var height := 34.0
	match kind:
		"primary":
			background = P.ACCENT
			border = Color(0, 0, 0, 0)
			ink = P.ACCENT_INK
			height = 44.0
		"danger":
			background = P.ERR_BG
			border = P.ERR_LINE
			ink = P.ERR
		"ghost":
			background = Color(0, 0, 0, 0)
			border = Color(0, 0, 0, 0)
			ink = P.MUTED
			height = 28.0
	custom_minimum_size = Vector2(0, P.px(height))
	add_theme_stylebox_override("normal", P.flat(background, border, P.R_CONTROL, 10.0, 4.0))
	var hover_bg := background.lightened(0.1) if kind == "primary" else (P.S3 if kind != "danger" else ERR_HOVER())
	add_theme_stylebox_override("hover", P.flat(hover_bg, border, P.R_CONTROL, 10.0, 4.0))
	add_theme_stylebox_override("pressed", P.flat(background.darkened(0.1), border, P.R_CONTROL, 10.0, 4.0))
	add_theme_stylebox_override("disabled", P.flat(P.S3 if kind == "primary" else background, P.LINE_CTRL if kind == "primary" else border, P.R_CONTROL, 10.0, 4.0))
	var focus := P.flat(Color(0, 0, 0, 0), P.ACTIVE_LINE, P.R_CONTROL, 10.0, 4.0)
	add_theme_stylebox_override("focus", focus)
	for color_name in ["font_color", "font_hover_color", "font_pressed_color", "font_focus_color", "font_disabled_color"]:
		add_theme_color_override(color_name, ink if color_name != "font_disabled_color" or kind != "primary" else P.MUTED)
	add_theme_font_size_override("font_size", P.px(13))
	add_theme_font_override("font", P.bold_font(self))
	set_texts(text, side)


static func ERR_HOVER() -> Color:
	return P.ERR_BG.lightened(0.08)


func set_texts(text: String, side: String = "") -> void:
	caption = text
	side_text = side
	if kind == "primary" and not side.is_empty():
		self.text = ""
		if _left != null:
			_left.get_parent().visible = true
		if _left == null:
			var row := HBoxContainer.new()
			row.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
			row.offset_left = P.px(12)
			row.offset_right = -P.px(12)
			row.mouse_filter = Control.MOUSE_FILTER_IGNORE
			add_child(row)
			_left = P.label("", 13.0, P.ACCENT_INK, true, false)
			_left.size_flags_horizontal = Control.SIZE_EXPAND_FILL
			_left.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
			row.add_child(_left)
			_right = P.label("", 12.0, P.ACCENT_INK, true, false)
			_right.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
			row.add_child(_right)
		_left.text = text
		_right.text = side
		var tint := P.MUTED if disabled else P.ACCENT_INK
		_left.add_theme_color_override("font_color", tint)
		_right.add_theme_color_override("font_color", tint)
	else:
		self.text = text
		if _left != null:
			_left.get_parent().visible = false


func set_busy_state(value: bool) -> void:
	disabled = value
	if _left != null:
		_left.add_theme_color_override("font_color", P.MUTED if value else P.ACCENT_INK)
		_right.add_theme_color_override("font_color", P.MUTED if value else P.ACCENT_INK)
