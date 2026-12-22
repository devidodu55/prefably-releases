@tool
extends RefCounted
const Strings := preload("res://addons/prefably/strings.gd")
## Écriture sur le disque. N'accepte que des chemins déjà validés par path_guard.gd ; refuse en plus tout lien symbolique
## dans la chaîne de dossiers et ne remplace jamais un fichier sans que la politique le dise.

const Guard := preload("res://addons/prefably/path_guard.gd")


## Vrai si un élément existant de la chaîne res://a/b/c est un lien (symbolique ou jonction).
static func has_link_in_chain(path: String) -> bool:
	var dir := DirAccess.open("res://")
	if dir == null:
		return true
	var current := ""
	for segment in path.substr(6).split("/", false):
		current = segment if current.is_empty() else current + "/" + segment
		if (dir.dir_exists(current) or dir.file_exists(current)) and dir.is_link(current):
			return true
	return false


static func exists(path: String) -> bool:
	return FileAccess.file_exists(path)


## « fichier.png » existe déjà -> « fichier_1.png », « fichier_2.png »…
static func unique_path(path: String) -> String:
	if not exists(path):
		return path
	var base := path.get_basename()
	var extension := path.get_extension()
	for i in range(1, 1000):
		var candidate := "%s_%d.%s" % [base, i, extension]
		if not exists(candidate):
			return candidate
	return ""


static func make_dir(path: String, root: String = Guard.ROOT) -> Dictionary:
	var checked := Guard.validate_res_path(path, root)
	if not checked.ok:
		return checked
	if has_link_in_chain(path):
		return Guard.fail("LINK_REFUSED", Strings.get_text("e_link_refused"))
	var err := DirAccess.make_dir_recursive_absolute(path)
	if err != OK:
		return Guard.fail("MKDIR_FAILED", Strings.get_text("e_mkdir_failed") % err)
	return Guard.ok(path)


## `policy` : "rename" (défaut : jamais d'écrasement) ou "overwrite" (seulement sous la racine, déjà garanti par le chemin).
static func write(path: String, bytes: PackedByteArray, policy: String = "rename", root: String = Guard.ROOT) -> Dictionary:
	var checked := Guard.validate_file_path(path, root)
	if not checked.ok:
		return checked
	if bytes.size() > Guard.MAX_BYTES:
		return Guard.fail("TOO_LARGE", "Fichier trop volumineux.")
	if has_link_in_chain(path):
		return Guard.fail("LINK_REFUSED", Strings.get_text("e_link_refused"))
	var made := make_dir(path.get_base_dir(), root)
	if not made.ok:
		return made
	var final := path
	if exists(path):
		if DirAccess.dir_exists_absolute(path):
			return Guard.fail("INVALID_PATH", Strings.get_text("e_folder_same_name"))
		if policy != "overwrite":
			final = unique_path(path)
			if final.is_empty():
				return Guard.fail("COLLISION", Strings.get_text("e_too_many_same"))
	var file := FileAccess.open(final, FileAccess.WRITE)
	if file == null:
		return Guard.fail("WRITE_FAILED", Strings.get_text("e_write_failed") % FileAccess.get_open_error())
	file.store_buffer(bytes)
	file.close()
	return Guard.ok(final)


## Lecture seule : les fichiers déjà livrés sous la racine, du plus récent au plus ancien, [{ path, time_unix }].
## Extensions de la liste blanche (+ .tres sous materials/), ni fichiers cachés ni liens, profondeur et nombre plafonnés.
static func list_delivered(root: String = Guard.ROOT, limit: int = 400) -> Array[Dictionary]:
	var found: Array[Dictionary] = []
	if has_link_in_chain(root):
		return found
	_walk(root, root, 0, found, limit * 4)
	found.sort_custom(func(a: Dictionary, b: Dictionary) -> bool:
		return int(a.time_unix) > int(b.time_unix) or (int(a.time_unix) == int(b.time_unix) and String(a.path) < String(b.path)))
	if found.size() > limit:
		found.resize(limit)
	return found


static func _walk(folder: String, root: String, depth: int, found: Array[Dictionary], cap: int) -> void:
	if depth > 6 or found.size() >= cap:
		return
	var dir := DirAccess.open(folder)
	if dir == null:
		return
	for entry in dir.get_directories():
		if not entry.begins_with(".") and not dir.is_link(entry):
			_walk(folder + "/" + entry, root, depth + 1, found, cap)
	for entry in dir.get_files():
		if entry.begins_with(".") or dir.is_link(entry):
			continue
		var path := folder + "/" + entry
		var extension := Guard.extension_of(path)
		var is_material: bool = extension == "tres" and Guard.validate_material_path(path, root).ok
		if not Guard.ALLOWED_EXTENSIONS.has(extension) and not is_material:
			continue
		found.append({"path": path, "time_unix": int(FileAccess.get_modified_time(path))})
