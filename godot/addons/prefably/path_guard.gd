@tool
extends RefCounted
const Strings := preload("res://addons/prefably/strings.gd")
## Validation de tout ce que le serveur peut demander d'écrire ou de télécharger. Aucune commande n'écrit sur le disque
## sans être passée ici. Tout est strict : en cas de doute, refus. (docs/GODOT_PLAN.md §4, godot-plugin/README.md)

const ROOT := "res://prefably"
const ALLOWED_EXTENSIONS: Array[String] = ["png", "glb", "ogg", "wav", "mp3", "gd"]
const ASSET_EXTENSIONS := {
	"texture": ["png"],
	"model": ["glb"],
	"audio": ["ogg", "wav", "mp3"],
}
## Clés de create_material (noms Godot : metallic, pas metalness ; albedo, pas basecolor).
const MATERIAL_KEYS: Array[String] = ["albedo", "normal", "roughness", "metallic", "ao", "height"]
const MATERIALS_DIR := "materials"
const MAX_BYTES := 50 * 1024 * 1024
const MAX_SCRIPT_BYTES := 1024 * 1024
const MAX_PATH_LENGTH := 240
const FORBIDDEN_CHARS := "<>\"|?*:\\%"


static func ok(value: Variant = null) -> Dictionary:
	return {"ok": true, "value": value}


static func fail(code: String, message: String) -> Dictionary:
	return {"ok": false, "code": code, "message": message}


## Le dossier racine configuré : sous res://, jamais res:// lui-même, ni addons, ni un dossier caché.
static func validate_root(root: String) -> Dictionary:
	var checked := validate_res_path(root, "res://")
	if not checked.ok:
		return checked
	var path: String = checked.value
	if path == "res://":
		return fail("ROOT_TOO_WIDE", Strings.get_text("e_root_wide"))
	if path == "res://addons" or path.begins_with("res://addons/"):
		return fail("ROOT_FORBIDDEN", Strings.get_text("e_root_addons"))
	return ok(path)


## Un chemin res:// sûr, sous `root` (ou égal à root). Renvoie le chemin tel quel (déjà normalisé).
static func validate_res_path(path: Variant, root: String = ROOT) -> Dictionary:
	if typeof(path) != TYPE_STRING:
		return fail("INVALID_PATH", "Chemin invalide.")
	var text: String = path
	if text.is_empty() or text.length() > MAX_PATH_LENGTH:
		return fail("INVALID_PATH", "Chemin vide ou trop long.")
	if not text.begins_with("res://"):
		return fail("NOT_RES_PATH", Strings.get_text("e_not_res"))
	var rest := text.substr(6)
	for i in rest.length():
		var code := rest.unicode_at(i)
		if code < 32 or code == 127:
			return fail("FORBIDDEN_CHARACTER", Strings.get_text("e_char_control"))
		if is_invisible_code(code):
			return fail("FORBIDDEN_CHARACTER", Strings.get_text("e_char_invisible"))
		if FORBIDDEN_CHARS.contains(rest[i]):
			return fail("FORBIDDEN_CHARACTER", Strings.get_text("e_char_forbidden") % rest[i])
	if rest.is_empty():
		return ok("res://") if root == "res://" else fail("OUTSIDE_ROOT", Strings.get_text("e_outside_root") % root)
	for segment in rest.split("/", true):
		if segment.is_empty():
			return fail("INVALID_PATH", "Segment vide dans le chemin.")
		if segment == "." or segment == "..":
			return fail("PATH_TRAVERSAL", Strings.get_text("e_dots"))
		if segment.begins_with("."):
			return fail("HIDDEN_PATH", Strings.get_text("e_hidden"))
		if is_reserved_windows_name(segment):
			return fail("RESERVED_NAME", Strings.get_text("e_reserved") % segment)
		if segment.ends_with(" ") or segment.ends_with("."):
			return fail("INVALID_PATH", "Un segment ne peut pas finir par un espace ou un point.")
	if root != "res://" and text != root and not text.begins_with(root + "/"):
		return fail("OUTSIDE_ROOT", Strings.get_text("e_outside_root") % root)
	return ok(text)


## Caractères invisibles ou qui changent le sens d'écriture (un nom comme « a‮fdp.gd » s'afficherait « adp.gdf ») : jamais dans un chemin.
static func is_invisible_code(code: int) -> bool:
	return code == 0x00AD or code == 0x061C or code == 0x180E or (code >= 0x200B and code <= 0x200F) \
		or (code >= 0x2028 and code <= 0x202E) or (code >= 0x2060 and code <= 0x206F) or code == 0xFEFF or (code >= 0xFFF9 and code <= 0xFFFB)


## Noms réservés Windows (CON, PRN, AUX, NUL, COM1-9, LPT1-9), avec ou sans extension, sans tenir compte de la casse.
## Windows réserve aussi COM¹, COM², COM³ (et LPT…) : les exposants sont ramenés à 1, 2, 3.
static func is_reserved_windows_name(segment: String) -> bool:
	var stem := segment.split(".", true)[0].strip_edges().to_upper().replace("\u00B9", "1").replace("\u00B2", "2").replace("\u00B3", "3")
	if stem in ["CON", "PRN", "AUX", "NUL"]:
		return true
	return stem.length() == 4 and (stem.begins_with("COM") or stem.begins_with("LPT")) and stem[3] >= "1" and stem[3] <= "9"


static func extension_of(path: String) -> String:
	return path.get_extension().to_lower()


## Un fichier : chemin sûr sous root, extension dans la liste blanche.
static func validate_file_path(path: Variant, root: String = ROOT) -> Dictionary:
	var checked := validate_res_path(path, root)
	if not checked.ok:
		return checked
	var text: String = checked.value
	if text == root or text.ends_with("/"):
		return fail("INVALID_PATH", "Un nom de fichier est attendu.")
	if not ALLOWED_EXTENSIONS.has(extension_of(text)):
		return fail("EXTENSION_FORBIDDEN", Strings.get_text("e_ext_forbidden_list") % ", ".join(ALLOWED_EXTENSIONS))
	return ok(text)


## Le .tres d'un matériau : res://<racine>/materials/<dossier>/<nom>.tres, exactement. SEUL create_material l'écrit :
## « tres » n'est pas dans ALLOWED_EXTENSIONS, donc import_file et write_script ne peuvent jamais en poser un.
static func validate_material_path(path: Variant, root: String = ROOT) -> Dictionary:
	var checked := validate_res_path(path, root + "/" + MATERIALS_DIR)
	if not checked.ok:
		return checked
	var text: String = checked.value
	var parts := text.substr(root.length() + 1 + MATERIALS_DIR.length() + 1).split("/", true)
	if parts.size() != 2:
		return fail("INVALID_PATH", Strings.get_text("e_mat_path"))
	if extension_of(text) != "tres":
		return fail("EXTENSION_FORBIDDEN", Strings.get_text("e_mat_tres"))
	var regex := RegEx.new()
	regex.compile("^[A-Za-z0-9_][A-Za-z0-9_-]*$")
	if regex.search(parts[0]) == null or regex.search(parts[1].get_basename()) == null:
		return fail("INVALID_FILENAME", Strings.get_text("e_mat_name"))
	return ok(text)


## Le nom d'une carte, relatif au dossier du matériau : un PNG, jamais de dossier, de « .. » ni de nom réservé Windows.
static func validate_map_filename(filename: Variant) -> Dictionary:
	if typeof(filename) != TYPE_STRING:
		return fail("INVALID_FILENAME", "Nom de carte invalide.")
	var name: String = filename
	if name.is_empty() or name.length() > 100 or name.contains("/") or name.contains("\\") or name.contains(".."):
		return fail("INVALID_FILENAME", "Nom de carte vide, trop long ou avec un chemin.")
	var regex := RegEx.new()
	regex.compile("^[A-Za-z0-9_][A-Za-z0-9._-]*\\.png$")
	if regex.search(name) == null:
		return fail("INVALID_FILENAME", Strings.get_text("e_map_png"))
	if is_reserved_windows_name(name):
		return fail("RESERVED_NAME", Strings.get_text("e_reserved") % name)
	return ok(name)


## Un nom de fichier seul (sans dossier), cohérent avec le type d'asset.
static func validate_filename(filename: Variant, asset_type: String) -> Dictionary:
	if typeof(filename) != TYPE_STRING:
		return fail("INVALID_FILENAME", "Nom de fichier invalide.")
	var name: String = filename
	if name.is_empty() or name.length() > 100 or name.begins_with("."):
		return fail("INVALID_FILENAME", Strings.get_text("e_file_name_bad"))
	var regex := RegEx.new()
	regex.compile("^[A-Za-z0-9_][A-Za-z0-9._-]*$")
	if regex.search(name) == null:
		return fail("INVALID_FILENAME", Strings.get_text("e_file_name_chars"))
	var allowed: Array = ASSET_EXTENSIONS.get(asset_type, [])
	if allowed.is_empty():
		return fail("INVALID_ASSET_TYPE", "Type d'asset inconnu : %s" % asset_type)
	if not allowed.has(extension_of(name)):
		return fail("EXTENSION_FORBIDDEN", Strings.get_text("e_ext_forbidden_type") % [asset_type, ", ".join(allowed)])
	return ok(name)


## Dossier + nom de fichier -> chemin res:// final, sous root.
static func validate_destination(folder: Variant, filename: Variant, asset_type: String, root: String = ROOT) -> Dictionary:
	var named := validate_filename(filename, asset_type)
	if not named.ok:
		return named
	var dir := validate_res_path(folder, root)
	if not dir.ok:
		return dir
	return validate_file_path(String(dir.value) + "/" + String(named.value), root)


## L'adresse du serveur associé : https, ou http seulement vers localhost (tests). Sans identifiants, sans chemin.
static func parse_url(url: String) -> Dictionary:
	var regex := RegEx.new()
	regex.compile("^(https?)://([A-Za-z0-9.\\-]+|\\[[0-9A-Fa-f:]+\\])(?::([0-9]{1,5}))?(/[^\\s\\\\]*)?$")
	var found := regex.search(url)
	if found == null:
		return fail("INVALID_URL", "Adresse invalide.")
	var scheme := found.get_string(1)
	var host := found.get_string(2).to_lower()
	var port := found.get_string(3)
	var path := found.get_string(4)
	var local := host == "localhost" or host == "127.0.0.1" or host == "[::1]"
	if scheme == "http" and not local:
		return fail("INSECURE_URL", Strings.get_text("e_insecure"))
	var default_port := "443" if scheme == "https" else "80"
	return ok({"scheme": scheme, "host": host, "port": port if not port.is_empty() else default_port, "path": path, "origin": "%s://%s%s" % [scheme, host, (":" + port) if not port.is_empty() else ""]})


static func validate_server_url(url: Variant) -> Dictionary:
	if typeof(url) != TYPE_STRING:
		return fail("INVALID_URL", "Adresse invalide.")
	var text: String = url
	text = text.strip_edges().rstrip("/")
	var parsed := parse_url(text)
	if not parsed.ok:
		return parsed
	if not String(parsed.value.path).is_empty():
		return fail("INVALID_URL", "L'adresse du serveur ne doit pas contenir de chemin.")
	return ok(parsed.value.origin)


## Une adresse de téléchargement : un chemin absolu du serveur ("/api/...") ou une adresse complète du MÊME serveur.
## Renvoie l'adresse complète. Jamais un autre hôte, jamais un autre port, jamais "//hote".
static func validate_source_url(source: Variant, server_url: String) -> Dictionary:
	var server := validate_server_url(server_url)
	if not server.ok:
		return server
	if typeof(source) != TYPE_STRING:
		return fail("INVALID_URL", Strings.get_text("e_url_invalid"))
	var text: String = source
	if text.is_empty() or text.length() > 2000 or text.contains("\\") or text.contains(" ") or text.contains("..") or text.contains("@"):
		return fail("INVALID_URL", Strings.get_text("e_url_invalid"))
	if text.begins_with("/") and not text.begins_with("//"):
		return ok(String(server.value) + text)
	var parsed := parse_url(text)
	if not parsed.ok:
		return parsed
	var base := parse_url(String(server.value))
	if parsed.value.scheme != base.value.scheme or parsed.value.host != base.value.host or parsed.value.port != base.value.port:
		return fail("FOREIGN_HOST", Strings.get_text("e_foreign_host"))
	return ok(text)


## Les premiers octets doivent correspondre à l'extension (un .png qui n'est pas un PNG est refusé).
static func check_magic(bytes: PackedByteArray, extension: String) -> bool:
	match extension:
		"png":
			return bytes.size() >= 8 and bytes[0] == 0x89 and bytes[1] == 0x50 and bytes[2] == 0x4E and bytes[3] == 0x47
		"glb":
			return bytes.size() >= 12 and bytes[0] == 0x67 and bytes[1] == 0x6C and bytes[2] == 0x54 and bytes[3] == 0x46
		"ogg":
			return bytes.size() >= 4 and bytes[0] == 0x4F and bytes[1] == 0x67 and bytes[2] == 0x67 and bytes[3] == 0x53
		"wav":
			return bytes.size() >= 12 and bytes[0] == 0x52 and bytes[1] == 0x49 and bytes[2] == 0x46 and bytes[3] == 0x46
		"mp3":
			return bytes.size() >= 3 and ((bytes[0] == 0x49 and bytes[1] == 0x44 and bytes[2] == 0x33) or (bytes[0] == 0xFF and (bytes[1] & 0xE0) == 0xE0))
	return false
