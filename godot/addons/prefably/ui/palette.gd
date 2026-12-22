@tool
extends RefCounted
## Charte graphique du plugin Prefably : mêmes valeurs que le plugin Unity (docs/refonte-design/07-PLUGIN-UNITY.md, maquettes C0 à C4).
## Palette fixe (interface sombre comme dans Unity et dans l'application) ; seules les tailles suivent l'échelle de l'éditeur.

const BG := Color("#101211")             # fond du panneau
const NAV := Color("#080909")            # barre du haut
const SURFACE := Color("#111312")        # feuille ⋯, composeur
const S1 := Color("#151716")             # champ, puce, pastille
const S2 := Color("#171918")             # ligne survolée, carte
const S3 := Color("#242725")             # contrôle sélectionné
const CHIP_ON := Color("#292c2a")        # puce active
const TEXT := Color("#e2e5e3")
const TITLE := Color("#f3f4f4")
const SOFT := Color("#c6c9c7")
const MUTED := Color("#868a87")          # petit texte : jamais plus sombre
const ACCENT := Color("#3ecf8e")
const ACCENT_TEXT := Color("#62cf9e")
const ACCENT_INK := Color("#07110d")     # texte sur le vert
const WARN := Color("#d9ad6a")
const ERR := Color("#d98080")
const ERR_BG := Color("#1c1313")
const ERR_LINE := Color("#4a2a2a")
const LINE := Color("#292b2a")           # séparateurs
const LINE_IN := Color("#232624")        # lignes internes
const LINE_CARD := Color("#282b29")      # cartes
const LINE_CTRL := Color("#303330")      # contrôles
const LINE_CTRL2 := Color("#2c2f2d")
const ACTIVE_LINE := Color("#e0e3e1")    # case ou puce active
const SCRIM := Color(5.0 / 255.0, 6.0 / 255.0, 6.0 / 255.0, 0.6)
const LIGHT_BG := Color("#eff2ef")       # carte claire (aide)
const LIGHT_INK := Color("#131513")
const LIGHT_SOFT := Color("#4d524e")
const LIGHT_TAG_BG := Color("#e1e4e1")
const LIGHT_TAG_INK := Color("#6b706b")

## Rayons : 6 px contrôles, 7 px lignes et vignettes, 10 px feuille.
const R_CONTROL := 6.0
const R_ROW := 7.0
const R_SHEET := 10.0


static func scale() -> float:
	if Engine.is_editor_hint() and Engine.has_singleton("EditorInterface"):
		return maxf(0.5, EditorInterface.get_editor_scale())
	return 1.0


## Taille en pixels à l'échelle de l'éditeur.
static func px(value: float) -> int:
	return int(round(value * scale()))


## Boîte pleine : fond, bordure de 1 px (si border est visible), rayon, marges intérieures.
static func flat(background: Color, border: Color = Color(0, 0, 0, 0), radius: float = R_CONTROL, pad_x: float = 0.0, pad_y: float = 0.0) -> StyleBoxFlat:
	var box := StyleBoxFlat.new()
	box.bg_color = background
	box.set_corner_radius_all(px(radius))
	box.content_margin_left = px(pad_x)
	box.content_margin_right = px(pad_x)
	box.content_margin_top = px(pad_y)
	box.content_margin_bottom = px(pad_y)
	if border.a > 0.0:
		box.set_border_width_all(maxi(1, px(1)))
		box.border_color = border
	return box


static func bold_font(control: Control) -> Font:
	if control.has_theme_font("bold", "EditorFonts"):
		return control.get_theme_font("bold", "EditorFonts")
	var variation := FontVariation.new()
	variation.base_font = control.get_theme_default_font()
	variation.variation_embolden = 0.6
	return variation


## Texte : taille (px de maquette), couleur, gras éventuel.
static func style_label(label: Label, size: float, color: Color, bold: bool = false) -> void:
	label.add_theme_font_size_override("font_size", px(size))
	label.add_theme_color_override("font_color", color)
	if bold:
		label.add_theme_font_override("font", bold_font(label))


static func label(text: String, size: float, color: Color, bold: bool = false, wrap: bool = true) -> Label:
	var made := Label.new()
	made.text = text
	made.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART if wrap else TextServer.AUTOWRAP_OFF
	made.mouse_filter = Control.MOUSE_FILTER_IGNORE
	style_label(made, size, color, bold)
	return made


## Libellé de section : majuscules, 11 px, gras.
static func eyebrow(text: String) -> Label:
	return label(text.to_upper(), 11.0, MUTED, true)


## Ligne de 1 px.
static func rule(color: Color = LINE) -> ColorRect:
	var line := ColorRect.new()
	line.color = color
	line.custom_minimum_size = Vector2(0, maxi(1, px(1)))
	line.mouse_filter = Control.MOUSE_FILTER_IGNORE
	return line


static func spacer(height: float) -> Control:
	var gap := Control.new()
	gap.custom_minimum_size = Vector2(0, px(height))
	gap.mouse_filter = Control.MOUSE_FILTER_IGNORE
	return gap
