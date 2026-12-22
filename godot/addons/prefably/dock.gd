@tool
extends VBoxContainer
## Panneau Prefably, au design du plugin Unity (docs/refonte-design/07-PLUGIN-UNITY.md) : barre du haut avec pastille et ⋯,
## écran de liaison (C0) ou arrivées (C1), feuille ⋯ (C4). Ce fichier relie l'interface à la connexion ; les écrans et composants
## (ui/, screens/) n'ont ni réseau ni accès fichier. Textes : strings.gd (français / anglais). Couleurs : ui/palette.gd.

const P := preload("res://addons/prefably/ui/palette.gd")
const TopBar := preload("res://addons/prefably/ui/top_bar.gd")
const Sheet := preload("res://addons/prefably/ui/sheet.gd")
const StateModel := preload("res://addons/prefably/ui/state_model.gd")
const PairView := preload("res://addons/prefably/screens/pair_view.gd")
const ArrivalsView := preload("res://addons/prefably/screens/arrivals_view.gd")
const Strings := preload("res://addons/prefably/strings.gd")
const Guard := preload("res://addons/prefably/path_guard.gd")
const Files := preload("res://addons/prefably/files.gd")
const Connection := preload("res://addons/prefably/connection.gd")

const TOAST_OK_SECONDS := 4.0
const TOAST_ERROR_SECONDS := 7.0
const TIME_REFRESH_SECONDS := 30.0
const DELIVERY_FOLDER := "res://prefably"

## Remplaçables par les tests et l'aperçu : navigate(chemin), exists(chemin) -> bool, now() -> secondes Unix.
var navigate: Callable = Callable()
var path_exists: Callable = Callable()
var now_unix: Callable = Callable()
## open_url(adresse) : ouvre le navigateur ; remplaçable par les tests.
var open_url: Callable = Callable()
## preview_request(chemin, rappel) : demande l'aperçu d'un asset ; rappel(texture ou null). Par défaut : l'aperçu de l'éditeur.
var preview_request: Callable = Callable()
var french := Strings.editor_is_french()
var project_name := ""
var bias_minutes := int(Time.get_time_zone_from_system().bias)

var top_bar
var body: PanelContainer
var pair
var arrivals
var sheet
var pairing := false

var _connection
var _store
var _seen_seq := 0
var _thumbs: Dictionary = {}      # chemin -> Texture2D
var _asked: Dictionary = {}       # chemin -> nombre de demandes
var _timer: Timer


func setup(connection, store) -> void:
	_connection = connection
	_store = store
	var saved_lang: String = store.get_language()   # langue de l'application connue d'une session précédente
	if not saved_lang.is_empty():
		Strings.app_lang = saved_lang
		french = Strings.editor_is_french()
	name = "Prefably"
	if project_name.is_empty():
		project_name = str(ProjectSettings.get_setting("application/config/name", ""))
		if project_name.is_empty():
			project_name = "Godot"
	_build()
	connection.state_changed.connect(_on_state)
	connection.language_changed.connect(_on_language)
	connection.history_changed.connect(_on_history)
	_seen_seq = _latest_seq()
	_on_state(connection.state, connection.state_message)
	_on_history_silent()


func _exit_tree() -> void:
	if _connection != null and is_instance_valid(_connection):
		if _connection.state_changed.is_connected(_on_state):
			_connection.state_changed.disconnect(_on_state)
		if _connection.language_changed.is_connected(_on_language):
			_connection.language_changed.disconnect(_on_language)
		if _connection.history_changed.is_connected(_on_history):
			_connection.history_changed.disconnect(_on_history)


func _build() -> void:
	size_flags_horizontal = Control.SIZE_EXPAND_FILL
	size_flags_vertical = Control.SIZE_EXPAND_FILL
	custom_minimum_size = Vector2(P.px(200), 0)
	add_theme_constant_override("separation", 0)
	top_bar = TopBar.new()
	top_bar.set_menu_tip(Strings.get_text("menu_tip", french))
	top_bar.pill_pressed.connect(_toggle_sheet)
	top_bar.menu_pressed.connect(_toggle_sheet)
	add_child(top_bar)
	body = PanelContainer.new()
	body.size_flags_vertical = Control.SIZE_EXPAND_FILL
	body.add_theme_stylebox_override("panel", P.flat(P.BG))
	add_child(body)
	pair = PairView.new()
	pair.set_texts(french, project_name)
	pair.set_server(_store.get_server_url())
	pair.pair_requested.connect(_on_pair_requested)
	body.add_child(pair)
	arrivals = ArrivalsView.new()
	arrivals.set_texts(french)
	arrivals.row_activated.connect(_on_row_activated)
	arrivals.clear_requested.connect(_on_clear)
	arrivals.generate_requested.connect(_on_generate)
	arrivals.reconnect_requested.connect(_on_reconnect)
	arrivals.repair_requested.connect(_on_repair)
	body.add_child(arrivals)
	sheet = Sheet.new()
	sheet.show_folder_requested.connect(_on_show_folder)
	sheet.repair_requested.connect(_on_repair)
	sheet.unlink_confirmed.connect(_on_unpair_confirmed)
	body.add_child(sheet)
	_timer = Timer.new()
	_timer.wait_time = TIME_REFRESH_SECONDS
	_timer.timeout.connect(_on_tick)
	_timer.autostart = true   # démarre quand le panneau entre dans l'arbre (setup() est appelé avant)
	add_child(_timer)


func _now() -> int:
	return int(now_unix.call()) if now_unix.is_valid() else int(Time.get_unix_time_from_system())


# ------------------------------------------------------------------ état
func _on_state(state: String, _message: String) -> void:
	var view := StateModel.describe(state, pairing)
	var text := Strings.get_text(view.key, french)
	if state == "connected" and not pairing:
		text = project_name
	var paired: bool = view.screen == "linked"
	top_bar.set_status(view.level, text, Strings.get_text(view.tip, french), paired)
	pair.visible = not paired
	arrivals.visible = paired
	arrivals.set_link_state(state)
	if not paired and sheet.visible and sheet.linked:
		sheet.close()


## La langue de l'application a changé : tous les textes du panneau sont reposés dans la nouvelle langue.
func _on_language(_lang: String) -> void:
	french = Strings.editor_is_french()
	top_bar.set_menu_tip(Strings.get_text("menu_tip", french))
	pair.set_texts(french, project_name)
	arrivals.set_texts(french)
	_on_state(_connection.state, _connection.state_message)
	_on_history_silent()
	if sheet.visible:
		_toggle_sheet()
		_toggle_sheet()


func _on_pair_requested(code: String, server: String) -> void:
	var checked: Dictionary = _store.set_server_url(server)
	if not checked.ok:
		pair.show_error(Strings.get_text("err_server_url", french))
		return
	pair.set_server(_store.get_server_url())
	_set_pairing(true)
	var result: Dictionary = await _connection.pair(code)
	if not is_instance_valid(self) or not is_inside_tree():
		return
	_set_pairing(false)
	if result.ok:
		pair.clear_code()
		pair.clear_error()
	else:
		pair.show_error(Strings.get_text(StateModel.pair_error_key(str(result.get("code", ""))), french))


func _set_pairing(value: bool) -> void:
	pairing = value
	pair.set_busy(value)
	_on_state(_connection.state, _connection.state_message)


func _on_unpair_confirmed() -> void:
	_connection.unpair()


func _on_reconnect() -> void:
	_connection.start()


func _on_repair() -> void:
	_connection.unpair()   # supprime l'ancien jeton : l'écran de liaison demande un nouveau code


# ------------------------------------------------------------------ feuille ⋯
func _toggle_sheet() -> void:
	if sheet.visible:
		sheet.close()
		return
	var paired: bool = _connection.is_paired()
	sheet.open({
		"french": french, "linked": paired, "project": project_name, "server": _store.get_server_url(),
		"folder": DELIVERY_FOLDER, "godot": _godot_version(), "plugin": Connection.PLUGIN_VERSION,
	})


func _godot_version() -> String:
	var info := Engine.get_version_info()
	var text := "%d.%d" % [int(info.get("major", 4)), int(info.get("minor", 0))]
	if int(info.get("patch", 0)) > 0:
		text += ".%d" % int(info.patch)
	return text


func _on_show_folder() -> void:
	sheet.close()
	_navigate(DELIVERY_FOLDER)


# ------------------------------------------------------------------ composeur
## Les générations se lancent dans l'Atelier de Prefably (comme dans le plugin Unity) : le seul geste du plugin est d'ouvrir,
## dans le navigateur, une adresse du serveur déjà associé (adresse validée par path_guard), avec le type, la quantité et la description.
func _on_generate(type_id: String, count: int, prompt: String) -> void:
	var checked: Dictionary = Guard.validate_server_url(_store.get_server_url())
	if not checked.ok:
		arrivals.composer.show_message(Strings.get_text("err_server_url", french))
		return
	var url := "%s/#/?type=%s&count=%d&prompt=%s" % [checked.value, type_id.uri_encode(), count, prompt.uri_encode()]
	var result: int = OK
	if open_url.is_valid():
		result = int(open_url.call(url))
	else:
		result = OS.shell_open(url)
	if result != OK:
		arrivals.composer.show_message(Strings.get_text("composer_open_error", french))
		return
	arrivals.composer.clear_prompt()
	arrivals.notice.show_notice("info", Strings.get_text("composer_opened", french), TOAST_OK_SECONDS)


# ------------------------------------------------------------------ historique
func _latest_seq() -> int:
	var latest := 0
	for entry in _connection.history:
		latest = maxi(latest, int(entry.get("seq", 0)))
	return latest


func _on_history_silent() -> void:
	arrivals.set_entries(_connection.history, _now(), bias_minutes, french)
	_apply_thumbnails()


func _on_history() -> void:
	arrivals.set_entries(_connection.history, _now(), bias_minutes, french)
	_apply_thumbnails()
	# Bandeau pour le résultat le plus récent non encore vu (un avertissement @tool accompagne déjà la ligne de son script).
	var newest: Dictionary = {}
	for entry in _connection.history:
		if int(entry.get("seq", 0)) > _seen_seq and str(entry.get("kind", "")) != "warning" and newest.is_empty():
			newest = entry
	_seen_seq = maxi(_seen_seq, _latest_seq())
	if newest.is_empty():
		return
	var label: String = str(newest.get("path", "")).get_file()
	if label.is_empty():
		label = Strings.get_text("type_" + str(newest.get("kind", "other")), french)
	if bool(newest.get("ok", false)):
		arrivals.notice.show_notice("success", Strings.get_text("toast_ok", french, {"name": label}), TOAST_OK_SECONDS)
	else:
		arrivals.notice.show_notice("error", Strings.get_text("toast_error", french, {"name": label}), TOAST_ERROR_SECONDS, str(newest.get("message", "")))


func _on_clear() -> void:
	_connection.clear_history()


func _on_row_activated(path: String) -> void:
	# Sélection dans le dock Système de fichiers, rien d'autre : le fichier n'est ni ouvert ni exécuté.
	if not path.begins_with("res://"):
		return
	var present: bool = bool(path_exists.call(path)) if path_exists.is_valid() else Files.exists(path)
	if not present:
		arrivals.notice.show_notice("error", Strings.get_text("missing", french, {"path": path}), TOAST_ERROR_SECONDS)
		return
	_navigate(path)


func _navigate(path: String) -> void:
	if navigate.is_valid():
		navigate.call(path)
	elif Engine.is_editor_hint() and Engine.has_singleton("EditorInterface"):
		EditorInterface.get_file_system_dock().navigate_to_path(path)


func _on_tick() -> void:
	arrivals.refresh_times(_now())
	_apply_thumbnails()


# ------------------------------------------------------------------ vignettes
## Les vignettes sont les aperçus de l'éditeur (image, modèle 3D, matériau, onde du son) : lecture seule, rien n'est écrit.
## Un aperçu qui échoue (fichier pas encore importé) est redemandé quelques secondes plus tard, trois fois au plus.
const PREVIEW_TRIES := 3
const PREVIEW_RETRY_SECONDS := 4.0


func _apply_thumbnails() -> void:
	var retry := false
	for row in arrivals.rows:
		var path: String = row.path
		if path.is_empty() or not path.begins_with("res://") or str(row.entry.get("level", "ok")) == "error":
			continue
		if _thumbs.has(path):
			row.set_thumbnail(_thumbs[path])
		elif int(_asked.get(path, 0)) < PREVIEW_TRIES:
			_asked[path] = int(_asked.get(path, 0)) + 1
			_request_preview(path)
			retry = true
	if retry and is_inside_tree():
		get_tree().create_timer(PREVIEW_RETRY_SECONDS).timeout.connect(_apply_thumbnails, CONNECT_ONE_SHOT)


func _request_preview(path: String) -> void:
	if preview_request.is_valid():
		preview_request.call(path, _on_preview.bind(path))
	elif Engine.is_editor_hint():
		EditorInterface.get_resource_previewer().queue_resource_preview(path, self, "_on_editor_preview", null)


func _on_editor_preview(path: String, preview: Texture2D, _small: Texture2D, _user: Variant) -> void:
	_on_preview(preview, path)


func _on_preview(texture: Texture2D, path: String) -> void:
	if texture == null or not is_instance_valid(self):
		return
	_thumbs[path] = texture
	for row in arrivals.rows:
		if row.path == path:
			row.set_thumbnail(texture)
