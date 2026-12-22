@tool
extends Node
const Strings := preload("res://addons/prefably/strings.gd")
## Liaison avec le serveur Prefably : association, attente longue des commandes, exécution (validée), compte rendu.
## Aucune requête n'est faite tant que le plugin n'est pas associé. Un jeton refusé (401/403) arrête tout, sans réessayer.
## Erreurs réseau : reprise exponentielle 2 s -> 60 s. Les téléchargements ne vont que vers le serveur associé (sans redirection).

const Guard := preload("res://addons/prefably/path_guard.gd")
const Commands := preload("res://addons/prefably/commands.gd")
const Files := preload("res://addons/prefably/files.gd")
const Builder := preload("res://addons/prefably/material_builder.gd")

const PLUGIN_VERSION := "0.1.0"
const WAIT_SECONDS := 25
const BACKOFF_MIN := 2.0
const BACKOFF_MAX := 60.0
const MAX_HISTORY := 200

signal state_changed(state: String, message: String)
signal history_changed
## La langue de l'application Prefably a changé ("fr" ou "en") : le panneau se retraduit.
signal language_changed(lang: String)
## Émis quand une commande a été exécutée ET son compte rendu envoyé (utile aux tests).
signal command_done(command_id: String, ok: bool)

## unpaired | idle | connected | offline | stopped_revoked | stopped_suspended | stopped_unauthorized
var state := "unpaired"
var state_message := ""
var history: Array[Dictionary] = []
## Heure (secondes Unix) de la dernière réponse du serveur ou du dernier import ; 0 tant que rien n'est arrivé. Affichage seulement.
var last_activity_unix := 0
var _seq := 0
var backoff := BACKOFF_MIN
## Nombre de requêtes envoyées (les tests vérifient qu'il reste à 0 tant que rien n'est associé).
var requests_sent := 0

## Attente de l'import des textures avant de construire un matériau (create_material) : limite de temps, puis erreur claire.
var import_timeout_ms := 30000
## Remplaçables par les tests : texture_loader(chemin) -> Texture2D ; import_ready(chemins) -> bool.
var texture_loader: Callable = Callable()
var import_ready: Callable = Callable()
## Fourni par plugin.gd : vrai tant que l'éditeur scanne ou importe des fichiers.
var fs_busy: Callable = Callable()

var store
var rescan: Callable = Callable()
var _running := false
var _loop_active := false


func setup(token_store, rescan_callable: Callable = Callable()) -> void:
	store = token_store
	rescan = rescan_callable
	if is_paired():
		state = "idle"   # associé : le panneau n'affiche jamais l'écran de liaison pendant le premier échange


func is_paired() -> bool:
	return store != null and not String(store.get_token()).is_empty()


func _set_state(new_state: String, message: String = "") -> void:
	state = new_state
	state_message = message
	state_changed.emit(new_state, message)


# ------------------------------------------------------------------ HTTP
func _http(method: int, url: String, body: String = "", token: String = "", timeout: float = 30.0, body_limit: int = 5 * 1024 * 1024) -> Dictionary:
	var request := HTTPRequest.new()
	request.timeout = timeout
	request.max_redirects = 0   # jamais de redirection : on ne quitte pas le serveur associé
	request.body_size_limit = body_limit
	add_child(request)
	var headers := PackedStringArray(["Accept: application/json"])
	if not body.is_empty():
		headers.append("Content-Type: application/json")
	if not token.is_empty():
		headers.append("Authorization: Bearer " + token)
	requests_sent += 1
	var err := request.request(url, headers, method, body)
	if err != OK:
		request.queue_free()
		return {"result": err, "code": 0, "body": PackedByteArray(), "headers": PackedStringArray()}
	var answer: Array = await request.request_completed
	request.queue_free()
	return {"result": answer[0], "code": answer[1], "body": answer[3], "headers": answer[2]}


## Apprend la langue de l'application (réponse du serveur) ; "fr" ou "en" seulement, le reste est ignoré.
func learn_language(value: Variant) -> void:
	var lang := str(value).strip_edges().to_lower().left(2)
	if lang != "fr" and lang != "en":
		return
	if lang == Strings.app_lang:
		return
	Strings.app_lang = lang
	store.set_language(lang)
	language_changed.emit(lang)


static func _header(headers: PackedStringArray, wanted: String) -> String:
	for line in headers:
		var cut := line.find(":")
		if cut > 0 and line.left(cut).strip_edges().to_lower() == wanted:
			return line.substr(cut + 1).strip_edges()
	return ""


static func _json(bytes: PackedByteArray) -> Variant:
	var parser := JSON.new()
	if parser.parse(bytes.get_string_from_utf8()) != OK:
		return null
	return parser.data


static func _error_code(parsed: Variant) -> String:
	if typeof(parsed) == TYPE_DICTIONARY and typeof(parsed.get("error")) == TYPE_DICTIONARY:
		return str(parsed.error.get("code", ""))
	return ""


# ------------------------------------------------------------------ association
## Échange le code d'association contre le jeton (rangé dans le magasin, jamais affiché ni écrit dans le projet).
func pair(code: String) -> Dictionary:
	var clean := code.strip_edges().to_upper()
	if clean.length() < 4 or clean.length() > 32:
		return Guard.fail("INVALID_CODE", "Code d'association invalide.")
	var server := Guard.validate_server_url(store.get_server_url())
	if not server.ok:
		return server
	var body := JSON.stringify({"pairingCode": clean, "godotVersion": Engine.get_version_info().get("string", ""), "pluginVersion": PLUGIN_VERSION})
	var answer := await _http(HTTPClient.METHOD_POST, server.value + "/api/godot/pair", body)
	var parsed = _json(answer.body)
	if answer.result != HTTPRequest.RESULT_SUCCESS:
		return Guard.fail("NETWORK", "Serveur injoignable.")
	if answer.code != 200 or typeof(parsed) != TYPE_DICTIONARY or str(parsed.get("installationToken", "")).is_empty():
		var message := Strings.get_text("e_conn_pair_refused")
		if typeof(parsed) == TYPE_DICTIONARY and typeof(parsed.get("error")) == TYPE_STRING:
			message = parsed.error
		return Guard.fail("PAIRING_REFUSED", message)
	store.set_token(str(parsed.installationToken))
	learn_language(parsed.get("language", ""))
	_set_state("idle", Strings.get_text("e_conn_paired"))
	start()
	return Guard.ok()


func unpair() -> void:
	stop()
	store.clear_token()
	_set_state("unpaired", "")


# ------------------------------------------------------------------ boucle
func start() -> void:
	if not is_paired():
		_set_state("unpaired", "")   # aucune requête sans association
		return
	if state == "unpaired":
		_set_state("idle", "")   # associé, premier échange en cours
	if _loop_active:
		return
	_running = true
	_loop_active = true
	backoff = BACKOFF_MIN
	_loop()


func stop() -> void:
	_running = false


## L'état et le message affichés quand le serveur refuse le jeton (401 / 403), d'après le code d'erreur (TOKEN_ERROR_CODES du serveur).
static func refusal_state(code: String) -> Dictionary:
	if code == "INSTALLATION_SUSPENDED" or code == "SUSPENDED":
		return {"state": "stopped_suspended", "message": Strings.get_text("e_conn_suspended")}
	if code == "TOKEN_REVOKED" or code == "REVOKED" or code == "INSTALLATION_REVOKED":
		return {"state": "stopped_revoked", "message": Strings.get_text("e_conn_revoked")}
	return {"state": "stopped_unauthorized", "message": Strings.get_text("e_conn_unauthorized") % code}


func _loop() -> void:
	while _running and is_inside_tree():
		var server := Guard.validate_server_url(store.get_server_url())
		if not server.ok:
			_set_state("offline", String(server.message))
			await get_tree().create_timer(backoff).timeout
			backoff = minf(backoff * 2.0, BACKOFF_MAX)
			continue
		var answer := await _http(HTTPClient.METHOD_GET, "%s/api/godot/commands/pending?wait=%d" % [server.value, WAIT_SECONDS], "", store.get_token(), WAIT_SECONDS + 15.0)
		if not _running:
			break
		if answer.result == HTTPRequest.RESULT_SUCCESS and answer.code == 200:
			var list = _json(answer.body)
			learn_language(_header(answer.headers, "x-ash-app-lang"))
			backoff = BACKOFF_MIN
			last_activity_unix = int(Time.get_unix_time_from_system())
			_set_state("connected", "")
			if typeof(list) == TYPE_ARRAY:
				for raw in list:
					if not _running:
						break
					await process(raw)
			continue
		if answer.result == HTTPRequest.RESULT_SUCCESS and (answer.code == 401 or answer.code == 403):
			var refusal := refusal_state(_error_code(_json(answer.body)))
			_set_state(refusal.state, String(refusal.message))
			break
		# erreur réseau ou serveur : on attend de plus en plus longtemps
		_set_state("offline", "Serveur injoignable ou en erreur (nouvel essai dans %d s)." % int(backoff))
		await get_tree().create_timer(backoff).timeout
		backoff = minf(backoff * 2.0, BACKOFF_MAX)
	_loop_active = false


# ------------------------------------------------------------------ exécution
func _complete(command_id: String, ok: bool, message: String) -> void:
	var server := Guard.validate_server_url(store.get_server_url())
	if not server.ok:
		return
	var body := JSON.stringify({"status": "success" if ok else "error", "message": message})
	for attempt in 2:
		var answer := await _http(HTTPClient.METHOD_POST, "%s/api/godot/commands/%s/complete" % [server.value, command_id.uri_encode()], body, store.get_token())
		if answer.result == HTTPRequest.RESULT_SUCCESS and answer.code < 500:
			return


func _remember(kind: String, path: String, ok: bool, message: String) -> void:
	_seq += 1
	last_activity_unix = int(Time.get_unix_time_from_system())
	history.push_front({"seq": _seq, "kind": kind, "path": path, "ok": ok, "message": message, "time": Time.get_datetime_string_from_system(), "time_unix": last_activity_unix})
	if history.size() > MAX_HISTORY:
		history.resize(MAX_HISTORY)
	history_changed.emit()


## Vide la liste affichée (en mémoire seulement : aucun fichier n'est touché).
func clear_history() -> void:
	history.clear()
	if store != null:
		store.set_cleared_at(int(Time.get_unix_time_from_system()))   # ne revient pas au prochain démarrage
	history_changed.emit()


## Au démarrage : reconstruit la liste des arrivées depuis le dossier de livraison (lecture seule), comme le plugin Unity.
## N'écrase rien : sans effet si la liste contient déjà des entrées.
func restore_history() -> void:
	if not history.is_empty() or store == null:
		return
	var cleared: int = int(store.get_cleared_at())
	var root: String = store.get_root()
	var items := Files.list_delivered(root, MAX_HISTORY)
	var rows: Array[Dictionary] = []
	for item in items:
		var when := int(item.time_unix)
		if when <= cleared:
			continue
		var path := String(item.path)
		var extension := Guard.extension_of(path)
		var kind := "import"
		var warn := false
		if extension == "gd":
			kind = "script"
			warn = Commands.script_runs_in_editor(FileAccess.get_file_as_string(path).left(65536))
		elif extension == "tres":
			kind = "material"
		rows.append({"kind": kind, "path": path, "time_unix": when, "warn": warn})
	_seq += rows.size()
	var seq := _seq
	for item in rows:
		var stamp := Time.get_datetime_string_from_unix_time(int(item.time_unix))
		if bool(item.warn):   # l'alerte précède (est plus récente que) son script
			history.append({"seq": seq, "kind": "warning", "path": item.path, "ok": false, "message": Strings.get_text("e_conn_tool_warning"), "time": stamp, "time_unix": item.time_unix})
		history.append({"seq": seq, "kind": item.kind, "path": item.path, "ok": true, "message": "", "time": stamp, "time_unix": item.time_unix})
		seq -= 1
	if history.size() > MAX_HISTORY:
		history.resize(MAX_HISTORY)
	history_changed.emit()


## Exécute une commande déjà reçue (public pour les tests). Répond toujours au serveur, succès ou erreur.
func process(raw: Variant) -> void:
	var parsed := Commands.parse(raw)
	if not parsed.ok:
		if parsed.has("id") and not String(parsed.id).is_empty():
			await _complete(String(parsed.id), false, String(parsed.message))
			command_done.emit(String(parsed.id), false)
		return
	var result: Dictionary = await execute(parsed.type, parsed.payload)
	await _complete(String(parsed.id), bool(result.ok), String(result.message))
	command_done.emit(String(parsed.id), bool(result.ok))


## Exécute un type de commande validé. Renvoie { ok, message } (message = JSON pour le serveur).
func execute(type: String, payload: Dictionary) -> Dictionary:
	var root: String = store.get_root()
	match type:
		"ping":
			return {"ok": true, "message": "pong"}
		"capabilities":
			return {"ok": true, "message": JSON.stringify({"plugin": "prefably-godot", "pluginVersion": PLUGIN_VERSION, "godotVersion": Engine.get_version_info().get("string", ""), "types": Commands.TYPES, "root": root})}
		"create_folder":
			var plan := Commands.plan_create_folder(payload, root)
			if not plan.ok:
				return _refused("folder", plan)
			var made := Files.make_dir(plan.path, root)
			if not made.ok:
				return _refused("folder", made)
			_rescan()
			_remember("folder", plan.path, true, "")
			return {"ok": true, "message": JSON.stringify({"path": plan.path})}
		"write_script":
			var plan := Commands.plan_write_script(payload, root)
			if not plan.ok:
				return _refused("script", plan)
			var written := Files.write(plan.path, plan.bytes, plan.policy, root)   # enregistré seulement, jamais exécuté
			if not written.ok:
				return _refused("script", written)
			_rescan()
			_remember("script", written.value, true, "")
			if Commands.script_runs_in_editor(String(payload.get("content", ""))):
				_remember("warning", written.value, false, Strings.get_text("e_conn_tool_warning"))
			return {"ok": true, "message": JSON.stringify({"path": written.value})}
		"create_material":
			return await _create_material(payload, root)
		"check_delivery":
			var plan := Commands.plan_check_delivery(payload, root)
			var present: Array = []
			var missing: Array = plan.rejected.duplicate()
			for path in plan.paths:
				if Files.exists(path):
					present.append(path)
				else:
					missing.append(path)
			return {"ok": true, "message": JSON.stringify({"present": present, "missing": missing})}
		"import_file":
			return await _import(payload, root)
	return {"ok": false, "message": "Commande inconnue : " + type}


func _refused(kind: String, failure: Dictionary) -> Dictionary:
	_remember(kind, "", false, String(failure.message))
	return {"ok": false, "message": "%s : %s" % [str(failure.get("code", "REFUSED")), str(failure.message)]}


func _import(payload: Dictionary, root: String) -> Dictionary:
	var plan := Commands.plan_import(payload, root, store.get_server_url())
	if not plan.ok:
		return _refused("import", plan)
	var answer := await _http(HTTPClient.METHOD_GET, plan.url, "", store.get_token(), 120.0, Guard.MAX_BYTES)
	if answer.result != HTTPRequest.RESULT_SUCCESS or answer.code != 200:
		return _refused("import", Guard.fail("DOWNLOAD_FAILED", Strings.get_text("e_conn_download") % answer.code))
	var bytes: PackedByteArray = answer.body
	if bytes.size() == 0 or bytes.size() > Guard.MAX_BYTES:
		return _refused("import", Guard.fail("TOO_LARGE", "Fichier vide ou trop volumineux."))
	if not Guard.check_magic(bytes, Guard.extension_of(plan.path)):
		return _refused("import", Guard.fail("BAD_CONTENT", Strings.get_text("e_conn_bad_content")))
	var written := Files.write(plan.path, bytes, plan.policy, root)
	if not written.ok:
		return _refused("import", written)
	_rescan()
	_remember("import", written.value, true, "")
	return {"ok": true, "message": JSON.stringify({"path": written.value})}


func _load_texture(path: String) -> Variant:
	if texture_loader.is_valid():
		return texture_loader.call(path)
	return ResourceLoader.load(path, "Texture2D")


func _imports_ready(paths: Array) -> bool:
	if import_ready.is_valid():
		return bool(import_ready.call(paths))
	if fs_busy.is_valid() and bool(fs_busy.call()):
		return false
	for path in paths:
		if not ResourceLoader.exists(path, "Texture2D"):
			return false
	return true


## create_material : le dossier et les cartes doivent exister ; on attend l'import de Godot, puis le plugin construit le matériau.
func _create_material(payload: Dictionary, root: String) -> Dictionary:
	var plan := Commands.plan_create_material(payload, root)
	if not plan.ok:
		return _refused("material", plan)
	if not DirAccess.dir_exists_absolute(plan.folder):
		return _refused("material", Guard.fail("FOLDER_MISSING", Strings.get_text("e_conn_folder_missing") % plan.folder))
	if Files.has_link_in_chain(plan.folder):
		return _refused("material", Guard.fail("LINK_REFUSED", Strings.get_text("e_link_refused")))
	var paths: Array = []
	for key in plan.maps:
		var map_path := "%s/%s" % [plan.folder, plan.maps[key]]
		if not Files.exists(map_path):
			return _refused("material", Guard.fail("MAP_MISSING", "Carte absente : %s" % map_path))
		paths.append(map_path)
	_rescan()
	var deadline := Time.get_ticks_msec() + import_timeout_ms
	while not _imports_ready(paths):
		if Time.get_ticks_msec() > deadline:
			return _refused("material", Guard.fail("IMPORT_TIMEOUT", Strings.get_text("e_conn_import_timeout") % int(import_timeout_ms / 1000)))
		await (Engine.get_main_loop() as SceneTree).create_timer(0.25).timeout
	var built := Builder.build(plan.maps, plan.folder, _load_texture, plan.uv_scale)
	if not built.ok:
		return _refused("material", built)
	var saved := Builder.save(built.value, plan.path, plan.policy, root)
	if not saved.ok:
		return _refused("material", saved)
	_rescan()
	_remember("material", saved.value, true, "")
	return {"ok": true, "message": JSON.stringify({"path": saved.value})}


func _rescan() -> void:
	if rescan.is_valid():
		rescan.call()
