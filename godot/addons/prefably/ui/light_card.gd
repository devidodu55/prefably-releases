@tool
extends PanelContainer
## Carte claire (style « Send to Unity » de la Library) : fond #eff2ef, texte #131513. Sert à l'aide de la liaison.

const P := preload("res://addons/prefably/ui/palette.gd")

var title_label: Label
var tag_label: Label
var body_label: Label


func _init() -> void:
	add_theme_stylebox_override("panel", P.flat(P.LIGHT_BG, Color(0, 0, 0, 0), 8.0, 12.0, 12.0))
	var column := VBoxContainer.new()
	column.add_theme_constant_override("separation", P.px(6))
	add_child(column)
	var row := HBoxContainer.new()
	row.add_theme_constant_override("separation", P.px(6))
	column.add_child(row)
	title_label = P.label("", 13.0, P.LIGHT_INK, true)
	title_label.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	row.add_child(title_label)
	var tag := PanelContainer.new()
	tag.size_flags_vertical = Control.SIZE_SHRINK_BEGIN
	tag.add_theme_stylebox_override("panel", P.flat(P.LIGHT_TAG_BG, Color(0, 0, 0, 0), 4.0, 6.0, 2.0))
	row.add_child(tag)
	tag_label = P.label("", 10.5, P.LIGHT_TAG_INK, true, false)
	tag.add_child(tag_label)
	body_label = P.label("", 12.0, P.LIGHT_SOFT)
	column.add_child(body_label)


func set_texts(title: String, tag: String, body: String) -> void:
	title_label.text = title
	tag_label.text = tag
	body_label.text = body
