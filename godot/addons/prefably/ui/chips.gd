@tool
extends ScrollContainer
## Puces de filtre de 26 px (la puce active en clair). Elles débordent en coupant à droite ; la molette les fait défiler.

const P := preload("res://addons/prefably/ui/palette.gd")

signal selected(filter: String)

var buttons: Dictionary = {}
var current := "all"
var _row: HBoxContainer


func _init() -> void:
	horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_SHOW_NEVER
	vertical_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	custom_minimum_size = Vector2(0, P.px(26))
	_row = HBoxContainer.new()
	_row.add_theme_constant_override("separation", P.px(5))
	add_child(_row)


## items = [{ "id": "texture", "text": "Textures" }, ...]
func set_items(items: Array, active: String) -> void:
	for child in _row.get_children():
		_row.remove_child(child)
		child.queue_free()
	buttons.clear()
	current = active
	for item in items:
		var chip := Button.new()
		chip.text = str(item.text)
		chip.toggle_mode = false
		chip.focus_mode = Control.FOCUS_ALL
		chip.custom_minimum_size = Vector2(0, P.px(26))
		chip.add_theme_font_size_override("font_size", P.px(11.5))
		chip.pressed.connect(_on_pressed.bind(str(item.id)))
		_row.add_child(chip)
		buttons[str(item.id)] = chip
	_restyle()


func _on_pressed(filter: String) -> void:
	current = filter
	_restyle()
	selected.emit(filter)


func _restyle() -> void:
	for id in buttons:
		var chip: Button = buttons[id]
		var on: bool = id == current
		var background := P.CHIP_ON if on else P.S1
		var border := P.ACTIVE_LINE if on else P.LINE_CTRL2
		var ink := Color("#f6f8f7") if on else P.MUTED
		chip.add_theme_stylebox_override("normal", P.flat(background, border, P.R_CONTROL, 10.0, 0.0))
		chip.add_theme_stylebox_override("hover", P.flat(background.lightened(0.05), border, P.R_CONTROL, 10.0, 0.0))
		chip.add_theme_stylebox_override("pressed", P.flat(background, border, P.R_CONTROL, 10.0, 0.0))
		chip.add_theme_stylebox_override("focus", P.flat(Color(0, 0, 0, 0), P.ACTIVE_LINE, P.R_CONTROL, 10.0, 0.0))
		for color_name in ["font_color", "font_hover_color", "font_pressed_color", "font_focus_color"]:
			chip.add_theme_color_override(color_name, ink)
