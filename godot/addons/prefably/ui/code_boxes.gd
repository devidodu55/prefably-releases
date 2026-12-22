@tool
extends Control
## Code d'association en 8 cases (4 - 4), comme dans le plugin Unity. Le collage (Ctrl+V) remplit tout ; Entrée valide.
## La case active a une bordure claire. Le texte ne garde que lettres et chiffres, en majuscules.

const P := preload("res://addons/prefably/ui/palette.gd")

signal text_changed(text: String)
signal submitted(text: String)

const CELLS := 8

var text := "":
	set(value):
		var clean := clean_code(value)
		if clean == text:
			return
		text = clean
		queue_redraw()
		text_changed.emit(text)
var editable := true:
	set(value):
		editable = value
		queue_redraw()


func _init() -> void:
	focus_mode = Control.FOCUS_ALL
	mouse_filter = Control.MOUSE_FILTER_STOP
	custom_minimum_size = Vector2(0, P.px(38))
	mouse_default_cursor_shape = Control.CURSOR_IBEAM


static func clean_code(raw: String) -> String:
	var out := ""
	for character in raw.to_upper():
		var code := character.unicode_at(0)
		if (code >= 48 and code <= 57) or (code >= 65 and code <= 90):
			out += character
		if out.length() >= CELLS:
			break
	return out


func _gui_input(event: InputEvent) -> void:
	if not editable:
		return
	if event is InputEventMouseButton and event.pressed and event.button_index == MOUSE_BUTTON_LEFT:
		grab_focus()
		accept_event()
	elif event is InputEventKey and event.pressed:
		var key := event as InputEventKey
		if (key.ctrl_pressed or key.meta_pressed) and key.keycode == KEY_V:
			text = DisplayServer.clipboard_get()   # seulement sur geste de l'utilisateur ; rien n'est envoyé
		elif key.keycode == KEY_BACKSPACE:
			text = text.substr(0, text.length() - 1)
		elif key.keycode == KEY_ENTER or key.keycode == KEY_KP_ENTER:
			submitted.emit(text)
		elif key.keycode == KEY_TAB or key.keycode == KEY_ESCAPE:
			return
		elif key.unicode > 0 and not key.ctrl_pressed and not key.meta_pressed:
			text = text + char(key.unicode)
		accept_event()


func _draw() -> void:
	var gap := float(P.px(4))
	var dash := float(P.px(10))
	var cell_w := minf(float(P.px(30)), (size.x - dash - gap * 8.0) / float(CELLS))
	cell_w = maxf(cell_w, 8.0)
	var total := cell_w * CELLS + gap * 8.0 + dash
	var x := (size.x - total) * 0.5 if size.x > total else 0.0
	var font := get_theme_font("source", "EditorFonts") if has_theme_font("source", "EditorFonts") else get_theme_default_font()
	var font_size := P.px(15)
	var active := mini(text.length(), CELLS - 1) if has_focus() and editable else -1
	for i in CELLS:
		var rect := Rect2(x, 0, cell_w, size.y)
		var border := P.ACTIVE_LINE if i == active else P.LINE_CTRL
		draw_style_box(P.flat(P.S1, border, P.R_CONTROL), rect)
		if i < text.length():
			var baseline := (size.y + font.get_ascent(font_size) - font.get_descent(font_size)) * 0.5
			draw_string(font, Vector2(x, baseline), text[i], HORIZONTAL_ALIGNMENT_CENTER, cell_w, font_size, P.TEXT if editable else P.MUTED)
		x += cell_w + gap
		if i == 3:
			draw_string(get_theme_default_font(), Vector2(x, (size.y + get_theme_default_font().get_ascent(P.px(13))) * 0.5), "-", HORIZONTAL_ALIGNMENT_CENTER, dash, P.px(13), P.MUTED)
			x += dash + gap * 0.0


func _notification(what: int) -> void:
	if what == NOTIFICATION_FOCUS_ENTER or what == NOTIFICATION_FOCUS_EXIT:
		queue_redraw()
