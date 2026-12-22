@tool
extends PanelContainer
## Carte d'information : info (discrète), succès, avertissement ou erreur (fond #1c1313). Les messages temporaires se referment seuls.

const P := preload("res://addons/prefably/ui/palette.gd")
const Icons := preload("res://addons/prefably/icons.gd")

var kind := "info"
var label: Label
var icon: TextureRect
var buttons: HBoxContainer
var _timer: Timer


func _init() -> void:
	var column := VBoxContainer.new()
	column.add_theme_constant_override("separation", P.px(8))
	add_child(column)
	var row := HBoxContainer.new()
	row.add_theme_constant_override("separation", P.px(8))
	column.add_child(row)
	icon = TextureRect.new()
	icon.expand_mode = TextureRect.EXPAND_IGNORE_SIZE
	icon.stretch_mode = TextureRect.STRETCH_KEEP_ASPECT_CENTERED
	icon.custom_minimum_size = Vector2(P.px(14), P.px(14))
	icon.size_flags_vertical = Control.SIZE_SHRINK_BEGIN
	icon.mouse_filter = Control.MOUSE_FILTER_IGNORE
	row.add_child(icon)
	label = P.label("", 12.0, P.MUTED)
	label.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	row.add_child(label)
	buttons = HBoxContainer.new()
	buttons.add_theme_constant_override("separation", P.px(6))
	buttons.visible = false
	column.add_child(buttons)
	_timer = Timer.new()
	_timer.one_shot = true
	_timer.timeout.connect(hide_notice)
	add_child(_timer)
	mouse_filter = Control.MOUSE_FILTER_PASS


## kind : info | success | warn | error. seconds > 0 : se referme seul.
func show_notice(new_kind: String, text: String, seconds: float = 0.0, tip: String = "") -> void:
	kind = new_kind
	label.text = text
	tooltip_text = tip
	var background := P.S2
	var border := P.LINE_CARD
	var ink := P.MUTED
	var icon_name := "link"
	match kind:
		"success":
			ink = P.ACCENT_TEXT
			icon_name = "success"
		"warn":
			ink = P.WARN
			icon_name = "warning"
		"error":
			background = P.ERR_BG
			border = P.ERR_LINE
			ink = P.ERR
			icon_name = "error"
	icon.texture = Icons.get_icon(icon_name)
	icon.visible = icon.texture != null
	label.add_theme_color_override("font_color", ink)
	add_theme_stylebox_override("panel", P.flat(background, border, P.R_ROW, 10.0, 8.0))
	visible = true
	_timer.stop()
	if seconds > 0.0:
		_timer.wait_time = seconds
		if is_inside_tree():
			_timer.start()
		else:
			_timer.autostart = true


func hide_notice() -> void:
	visible = false


func set_buttons(list: Array) -> void:
	for child in buttons.get_children():
		buttons.remove_child(child)
		child.queue_free()
	for button in list:
		buttons.add_child(button)
	buttons.visible = not list.is_empty()
