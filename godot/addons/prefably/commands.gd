@tool
extends RefCounted
const Strings := preload("res://addons/prefably/strings.gd")
## Analyse des commandes reçues du serveur : rien ici n'écrit ni ne télécharge. Une commande est lue, validée, puis transformée
## en « plan » ; le plan seul est exécuté par connection.gd. Un script reçu n'est jamais exécuté : seulement enregistré.

const Guard := preload("res://addons/prefably/path_guard.gd")

const TYPES: Array[String] = ["ping", "capabilities", "import_file", "create_folder", "write_script", "create_material", "check_delivery"]


## Une commande de l'API : { id, type, payloadJson, … } -> { ok, id, type, payload }.
static func parse(raw: Variant) -> Dictionary:
	if typeof(raw) != TYPE_DICTIONARY:
		return Guard.fail("INVALID_COMMAND", "Commande illisible.")
	var command: Dictionary = raw
	var id = command.get("id", "")
	if typeof(id) != TYPE_STRING or String(id).is_empty() or String(id).length() > 64:
		return Guard.fail("INVALID_COMMAND", "Identifiant de commande invalide.")
	var type = command.get("type", "")
	if typeof(type) != TYPE_STRING or not TYPES.has(type):
		return {"ok": false, "code": "UNKNOWN_COMMAND", "message": "Commande inconnue : %s" % str(type), "id": id}
	var payload: Variant = {}
	var json_text = command.get("payloadJson", "{}")
	if typeof(json_text) == TYPE_STRING and not String(json_text).is_empty():
		if String(json_text).length() > 200 * 1024:
			return {"ok": false, "code": "INVALID_COMMAND", "message": "Charge utile trop grande.", "id": id}
		var parser := JSON.new()
		if parser.parse(json_text) != OK:
			return {"ok": false, "code": "INVALID_COMMAND", "message": "Charge utile illisible.", "id": id}
		payload = parser.data
	if typeof(payload) != TYPE_DICTIONARY:
		return {"ok": false, "code": "INVALID_COMMAND", "message": Strings.get_text("e_cmd_payload"), "id": id}
	return {"ok": true, "id": id, "type": type, "payload": payload}


## import_file -> { ok, assetType, url, path, policy } (rien n'est encore téléchargé).
static func plan_import(payload: Dictionary, root: String, server_url: String) -> Dictionary:
	var asset_type = payload.get("assetType", "")
	if typeof(asset_type) != TYPE_STRING or not Guard.ASSET_EXTENSIONS.has(asset_type):
		return Guard.fail("INVALID_ASSET_TYPE", "Type d'asset non pris en charge (texture, model, audio).")
	var destination := Guard.validate_destination(payload.get("destinationFolder", ""), payload.get("originalFilename", ""), asset_type, root)
	if not destination.ok:
		return destination
	var url := Guard.validate_source_url(payload.get("sourceUrl", ""), server_url)
	if not url.ok:
		return url
	var policy := "overwrite" if payload.get("collisionPolicy", "rename") == "overwrite" else "rename"
	return {"ok": true, "assetType": asset_type, "url": url.value, "path": destination.value, "policy": policy}


## S3 : un script reçu qui s'exécute dans l'éditeur (@tool, EditorScript) mérite un avertissement dans l'historique.
static func script_runs_in_editor(content: String) -> bool:
	return content.contains("@tool") or content.contains("EditorScript")


## write_script -> { ok, path, bytes, policy }. Le contenu est du texte, jamais exécuté.
static func plan_write_script(payload: Dictionary, root: String) -> Dictionary:
	var checked := Guard.validate_file_path(payload.get("path", ""), root)
	if not checked.ok:
		return checked
	if Guard.extension_of(checked.value) != "gd":
		return Guard.fail("EXTENSION_FORBIDDEN", Strings.get_text("e_cmd_ext_gd"))
	var content = payload.get("content", null)
	if typeof(content) != TYPE_STRING or String(content).is_empty():
		return Guard.fail("INVALID_CONTENT", "Contenu du script vide ou invalide.")
	var bytes := String(content).to_utf8_buffer()
	if bytes.size() > Guard.MAX_SCRIPT_BYTES:
		return Guard.fail("TOO_LARGE", "Script trop volumineux (1 Mo maximum).")
	var policy := "overwrite" if payload.get("overwrite", false) == true else "rename"
	return {"ok": true, "path": checked.value, "bytes": bytes, "policy": policy}


## create_material -> { ok, path, folder, maps, uv_scale, policy }. Paramètres structurés seulement : le plugin construit lui-même
## le matériau (voir material_builder.gd). Les cartes sont des PNG déjà présents dans le même dossier que le .tres.
static func plan_create_material(payload: Dictionary, root: String) -> Dictionary:
	var checked := Guard.validate_material_path(payload.get("path", ""), root)
	if not checked.ok:
		return checked
	var maps = payload.get("maps", null)
	if typeof(maps) != TYPE_DICTIONARY or (maps as Dictionary).is_empty():
		return Guard.fail("INVALID_MAPS", Strings.get_text("e_cmd_no_maps"))
	var folder: String = String(checked.value).get_base_dir()
	var clean := {}
	for key in maps:
		if typeof(key) != TYPE_STRING or not Guard.MATERIAL_KEYS.has(key):
			return Guard.fail("INVALID_MAP_KEY", "Carte inconnue : %s (attendues : %s)." % [str(key), ", ".join(Guard.MATERIAL_KEYS)])
		var named := Guard.validate_map_filename(maps[key])
		if not named.ok:
			return named
		var inside := Guard.validate_file_path(folder + "/" + String(named.value), root)
		if not inside.ok:
			return inside
		clean[key] = String(named.value)
	var settings = payload.get("settings", {})
	var uv_scale := 1.0
	if typeof(settings) == TYPE_DICTIONARY and (settings as Dictionary).has("uv_scale"):
		var raw = settings["uv_scale"]
		if (typeof(raw) != TYPE_FLOAT and typeof(raw) != TYPE_INT) or float(raw) < 0.01 or float(raw) > 1000.0:
			return Guard.fail("INVALID_SETTINGS", Strings.get_text("e_cmd_uv"))
		uv_scale = float(raw)
	var policy := "overwrite" if payload.get("overwrite", false) == true else "rename"
	return {"ok": true, "path": checked.value, "folder": folder, "maps": clean, "uv_scale": uv_scale, "policy": policy}


## create_folder -> { ok, path }.
static func plan_create_folder(payload: Dictionary, root: String) -> Dictionary:
	var checked := Guard.validate_res_path(payload.get("path", ""), root)
	if not checked.ok:
		return checked
	return {"ok": true, "path": checked.value}


## check_delivery -> { ok, paths } : seuls les chemins valides sont interrogés ; les autres sont rendus « absents ».
static func plan_check_delivery(payload: Dictionary, root: String) -> Dictionary:
	var paths = payload.get("paths", [])
	if typeof(paths) != TYPE_ARRAY or paths.size() > 200:
		return Guard.fail("INVALID_PAYLOAD", "Liste de chemins invalide.")
	var valid: Array = []
	var rejected: Array = []
	for item in paths:
		var checked := Guard.validate_file_path(item, root)
		if checked.ok:
			valid.append(checked.value)
		else:
			rejected.append(str(item))
	return {"ok": true, "paths": valid, "rejected": rejected}
