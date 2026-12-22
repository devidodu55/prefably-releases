@tool
extends PanelContainer
## Composeur (maquette C1) : carte en bas du panneau, avec la zone de texte, la rangée des types, le stepper −×1+ et le bouton vert.
## Comme dans le plugin Unity, il ne génère rien lui-même : il émet `generate_requested(type, quantité, description)` et le
## panneau ouvre l'Atelier de Prefably (style verrouillé, coût affiché, remboursement en cas d'échec). Aucun réseau ni fichier ici.

const P := preload("res://addons/prefably/ui/palette.gd")
const Icons := preload("res://addons/prefably/icons.gd")
const Strings := preload("res://addons/prefably/strings.gd")
const Solid := preload("res://addons/prefably/ui/solid_button.gd")

signal generate_requested(type_id: String, count: int, prompt: String)

const MAX_COUNT := 4
const MAX_PROMPT := 600
## Les types que Prefably sait livrer à Godot, dans l'ordre d'affichage (identifiants de l'Atelier).
const TYPES := [
	{"id": "texture", "icon": "texture"}, {"id": "model3d", "icon": "model"}, {"id": "sound", "icon": "sound"},
	{"id": "music", "icon": "music"}, {"id": "voice", "icon": "voice"}, {"id": "script", "icon": "script"},
	{"id": "icon", "icon": "icon_type"},
]

var french := true
var type_id := "texture"
var count := 1
var edit: TextEdit
var type_buttons: Dictionary = {}
var less_button: Button
var more_button: Button
var count_label: Label
var go_button: Button
var message: Label


func _init() -> void:
	add_theme_stylebox_override("panel", P.flat(P.SURFACE, P.LINE_CTRL2, P.R_SHEET, 10.0, 10.0))
	var column := VBoxContainer.new()
	column.add_theme_constant_override("separation", P.px(6))
	add_child(column)
	edit = TextEdit.new()
	edit.wrap_mode = TextEdit.LINE_WRAPPING_BOUNDARY
	edit.scroll_fit_content_height = false
	edit.custom_minimum_size = Vector2(0, P.px(46))
	edit.add_theme_stylebox_override("normal", P.flat(Color(0, 0, 0, 0)))
	edit.add_theme_stylebox_override("focus", P.flat(Color(0, 0, 0, 0)))
	edit.add_theme_stylebox_override("read_only", P.flat(Color(0, 0, 0, 0)))
	edit.add_theme_color_override("font_color", Color("#e6e9e7"))
	edit.add_theme_color_override("font_placeholder_color", P.MUTED)
	edit.add_theme_color_override("caret_color", P.ACCENT)
	edit.add_theme_font_size_override("font_size", P.px(13))
	edit.text_changed.connect(_on_text_changed)
	edit.gui_input.connect(_on_edit_input)
	column.add_child(edit)
	var types := HBoxContainer.new()
	types.add_theme_constant_override("separation", P.px(4))
	column.add_child(types)
	for item in TYPES:
		var button := Button.new()
		button.icon = Icons.get_icon(str(item.icon))
		button.expand_icon = true
		button.icon_alignment = HORIZONTAL_ALIGNMENT_CENTER
		button.focus_mode = Control.FOCUS_ALL
		button.mouse_default_cursor_shape = Control.CURSOR_POINTING_HAND
		button.custom_minimum_size = Vector2(P.px(30), P.px(32))
		button.size_flags_horizontal = Control.SIZE_EXPAND_FILL
		button.add_theme_constant_override("icon_max_width", P.px(16))
		button.pressed.connect(_on_type.bind(str(item.id)))
		types.add_child(button)
		type_buttons[str(item.id)] = button
	message = P.label("", 11.5, P.ERR)
	message.visible = false
	column.add_child(message)
	var go_row := HBoxContainer.new()
	go_row.add_theme_constant_override("separation", P.px(6))
	column.add_child(go_row)
	var stepper := PanelContainer.new()
	stepper.add_theme_stylebox_override("panel", P.flat(P.S1, P.LINE_CTRL2, P.R_ROW))
	go_row.add_child(stepper)
	var stepper_row := HBoxContainer.new()
	stepper_row.add_theme_constant_override("separation", 0)
	stepper.add_child(stepper_row)
	less_button = _step_button("−")
	less_button.pressed.connect(_on_step.bind(-1))
	stepper_row.add_child(less_button)
	count_label = P.label("×1", 12.0, P.SOFT, false, false)
	count_label.custom_minimum_size = Vector2(P.px(26), 0)
	count_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	count_label.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
	stepper_row.add_child(count_label)
	more_button = _step_button("+")
	more_button.pressed.connect(_on_step.bind(1))
	stepper_row.add_child(more_button)
	go_button = Solid.make("primary", "", "")
	go_button.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	go_button.custom_minimum_size = Vector2(0, P.px(40))
	go_button.pressed.connect(_on_go)
	go_row.add_child(go_button)
	_restyle()


func _step_button(text: String) -> Button:
	var button := Button.new()
	button.text = text
	button.flat = true
	button.focus_mode = Control.FOCUS_ALL
	button.mouse_default_cursor_shape = Control.CURSOR_POINTING_HAND
	button.custom_minimum_size = Vector2(P.px(26), P.px(32))
	button.add_theme_color_override("font_color", P.MUTED)
	button.add_theme_color_override("font_hover_color", P.TEXT)
	button.add_theme_color_override("font_disabled_color", P.LINE_CTRL)
	return button


func set_texts(is_french: bool) -> void:
	french = is_french
	edit.placeholder_text = Strings.get_text("composer_placeholder", french)
	for item in TYPES:
		type_buttons[str(item.id)].tooltip_text = Strings.get_text("composer_type_" + str(item.id), french)
	less_button.tooltip_text = Strings.get_text("composer_less", french)
	more_button.tooltip_text = Strings.get_text("composer_more", french)
	_update_go()


func set_type(id: String) -> void:
	for item in TYPES:
		if str(item.id) == id:
			type_id = id
			break
	_restyle()
	_update_go()


func set_count(value: int) -> void:
	count = clampi(value, 1, MAX_COUNT)
	count_label.text = "×%d" % count
	less_button.disabled = count <= 1
	more_button.disabled = count >= MAX_COUNT


func show_message(text: String) -> void:
	message.text = text
	message.visible = not text.is_empty()


func clear_prompt() -> void:
	edit.text = ""
	show_message("")


## Demande de génération : la description est obligatoire (avec une voix, c'est la phrase à dire).
func request() -> void:
	var prompt := edit.text.strip_edges()
	if prompt.length() > MAX_PROMPT:
		prompt = prompt.substr(0, MAX_PROMPT)
	if prompt.is_empty():
		show_message(Strings.get_text("composer_empty_voice" if type_id == "voice" else "composer_empty", french))
		if edit.is_inside_tree():
			edit.grab_focus()
		return
	show_message("")
	generate_requested.emit(type_id, count, prompt)


func _update_go() -> void:
	set_count(count)
	go_button.set_texts(Strings.get_text("composer_go_" + type_id, french))
	go_button.tooltip_text = Strings.get_text("composer_go_tip", french)


func _restyle() -> void:
	for id in type_buttons:
		var button: Button = type_buttons[id]
		var on: bool = id == type_id
		var background := P.S3 if on else P.S1
		var border := P.ACTIVE_LINE if on else P.LINE_CARD
		button.add_theme_stylebox_override("normal", P.flat(background, border, P.R_CONTROL))
		button.add_theme_stylebox_override("hover", P.flat(background.lightened(0.05), border, P.R_CONTROL))
		button.add_theme_stylebox_override("pressed", P.flat(background, border, P.R_CONTROL))
		button.add_theme_stylebox_override("focus", P.flat(Color(0, 0, 0, 0), P.ACTIVE_LINE, P.R_CONTROL))
		button.modulate = Color(1, 1, 1, 1) if on else Color(1, 1, 1, 0.65)


func _on_type(id: String) -> void:
	set_type(id)


func _on_step(delta: int) -> void:
	set_count(count + delta)


func _on_go() -> void:
	request()


func _on_text_changed() -> void:
	if edit.text.length() > MAX_PROMPT:
		var column := edit.get_caret_column()
		edit.text = edit.text.substr(0, MAX_PROMPT)
		edit.set_caret_column(mini(column, edit.get_line(0).length()))
	if message.visible:
		show_message("")


## Ctrl+Entrée lance la demande, comme le bouton.
func _on_edit_input(event: InputEvent) -> void:
	if event is InputEventKey and event.pressed and event.keycode in [KEY_ENTER, KEY_KP_ENTER] and (event.ctrl_pressed or event.meta_pressed):
		request()
		edit.accept_event()
