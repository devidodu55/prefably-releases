@tool
extends PanelContainer
## Barre du haut (46 px, #080909) : icône Prefably, pastille d'état (nom du projet quand tout va bien) et bouton ⋯.
## Maquettes PluginC0 / C1 / C4. Aucune logique : émet `pill_pressed` et `menu_pressed`.

const P := preload("res://addons/prefably/ui/palette.gd")
const Icons := preload("res://addons/prefably/icons.gd")

signal pill_pressed
signal menu_pressed

var logo: TextureRect
var pill: PanelContainer
var pill_label: Label
var menu_button: Control
var level := "muted"
var clickable := false
var _dot: Control


class Dot extends Control:
	var tint := Color.WHITE

	func _draw() -> void:
		draw_circle(size * 0.5, minf(size.x, size.y) * 0.5, tint)


class DotsButton extends Control:
	signal pressed
	var hover := false

	func _init() -> void:
		focus_mode = Control.FOCUS_ALL
		mouse_filter = Control.MOUSE_FILTER_STOP
		mouse_entered.connect(_set_hover.bind(true))
		mouse_exited.connect(_set_hover.bind(false))

	func _set_hover(value: bool) -> void:
		hover = value
		queue_redraw()

	func _draw() -> void:
		var palette := preload("res://addons/prefably/ui/palette.gd")
		if hover or has_focus():
			draw_style_box(palette.flat(palette.S3 if has_focus() else palette.S2, Color(0, 0, 0, 0), palette.R_CONTROL), Rect2(Vector2.ZERO, size))
		var color := palette.SOFT if hover else palette.MUTED
		var radius := maxf(1.0, size.y * 0.055)
		for i in 3:
			draw_circle(Vector2(size.x * 0.5 + (i - 1) * size.y * 0.27, size.y * 0.5), radius, color)

	func _gui_input(event: InputEvent) -> void:
		if (event is InputEventMouseButton and event.pressed and event.button_index == MOUSE_BUTTON_LEFT) or event.is_action_pressed("ui_accept"):
			pressed.emit()
			accept_event()

	func _notification(what: int) -> void:
		if what == NOTIFICATION_FOCUS_ENTER or what == NOTIFICATION_FOCUS_EXIT:
			queue_redraw()


func _init() -> void:
	custom_minimum_size = Vector2(0, P.px(46))
	var box := P.flat(P.NAV, Color(0, 0, 0, 0), 0.0, 10.0, 0.0)
	box.border_width_bottom = maxi(1, P.px(1))
	box.border_color = P.LINE
	add_theme_stylebox_override("panel", box)
	var row := HBoxContainer.new()
	row.add_theme_constant_override("separation", P.px(6))
	add_child(row)
	logo = TextureRect.new()
	logo.texture = Icons.get_icon("logo")
	logo.expand_mode = TextureRect.EXPAND_IGNORE_SIZE
	logo.stretch_mode = TextureRect.STRETCH_KEEP_ASPECT_CENTERED
	logo.custom_minimum_size = Vector2(P.px(22), P.px(22))
	logo.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	logo.mouse_filter = Control.MOUSE_FILTER_IGNORE
	row.add_child(logo)
	var spacer := Control.new()
	spacer.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	spacer.mouse_filter = Control.MOUSE_FILTER_IGNORE
	row.add_child(spacer)
	pill = PanelContainer.new()
	pill.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	pill.focus_mode = Control.FOCUS_ALL
	pill.mouse_filter = Control.MOUSE_FILTER_STOP
	pill.gui_input.connect(_on_pill_input)
	row.add_child(pill)
	var inner := HBoxContainer.new()
	inner.add_theme_constant_override("separation", P.px(7))
	pill.add_child(inner)
	_dot = Dot.new()
	_dot.custom_minimum_size = Vector2(P.px(7), P.px(7))
	_dot.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	_dot.mouse_filter = Control.MOUSE_FILTER_IGNORE
	inner.add_child(_dot)
	pill_label = P.label("", 12.0, P.TEXT, true, false)
	pill_label.text_overrun_behavior = TextServer.OVERRUN_TRIM_ELLIPSIS
	pill_label.custom_minimum_size = Vector2(P.px(20), 0)
	inner.add_child(pill_label)
	menu_button = DotsButton.new()
	menu_button.custom_minimum_size = Vector2(P.px(28), P.px(28))
	menu_button.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	menu_button.tooltip_text = ""
	menu_button.pressed.connect(func() -> void: menu_pressed.emit())
	row.add_child(menu_button)
	set_status("muted", "", "", false)


## level : ok (point vert) | warn | error | busy | muted. clickable : la pastille ouvre le menu.
func set_status(new_level: String, text: String, tip: String, can_click: bool) -> void:
	level = new_level
	clickable = can_click
	pill_label.text = text
	# Largeur naturelle du texte (plafonnée) : la pastille ne se réduit à « … » que si la place manque vraiment.
	var font := pill_label.get_theme_font("font")
	var natural := font.get_string_size(text, HORIZONTAL_ALIGNMENT_LEFT, -1, P.px(12)).x if font != null else 0.0
	pill_label.custom_minimum_size = Vector2(minf(natural + 2.0, float(P.px(150))), 0)
	pill.tooltip_text = tip
	var tint := P.MUTED
	match level:
		"ok":
			tint = P.ACCENT
		"warn":
			tint = P.WARN
		"error":
			tint = P.ERR
		"busy":
			tint = P.SOFT
	_dot.tint = tint
	_dot.visible = level != "muted"
	_dot.queue_redraw()
	pill_label.add_theme_color_override("font_color", P.TEXT if level != "muted" else P.MUTED)
	pill.add_theme_stylebox_override("panel", P.flat(P.S1, P.LINE_CTRL2, P.R_ROW, 8.0, 4.0))
	pill.mouse_default_cursor_shape = Control.CURSOR_POINTING_HAND if can_click else Control.CURSOR_ARROW


func set_menu_tip(text: String) -> void:
	menu_button.tooltip_text = text


func _on_pill_input(event: InputEvent) -> void:
	if not clickable:
		return
	if (event is InputEventMouseButton and event.pressed and event.button_index == MOUSE_BUTTON_LEFT) or event.is_action_pressed("ui_accept"):
		pill_pressed.emit()
		pill.accept_event()
