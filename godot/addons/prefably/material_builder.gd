@tool
extends RefCounted
const Strings := preload("res://addons/prefably/strings.gd")
## create_material : construit un StandardMaterial3D à partir de textures PNG DÉJÀ importées dans le dossier du matériau.
## Aucun .tres ne vient du serveur (un .tres reçu peut embarquer un script, donc du code exécuté dans l'éditeur) : le matériau est
## construit ICI, avec des propriétés fixes, puis enregistré par ResourceSaver. Le chemin est construit et validé par path_guard.gd.

const Guard := preload("res://addons/prefably/path_guard.gd")
const Files := preload("res://addons/prefably/files.gd")


## maps : { clé (albedo, normal, roughness, metallic, ao, height) : nom de fichier dans `folder` }.
## loader : Callable(chemin: String) -> Texture2D (ou null). Renvoie { ok, value: StandardMaterial3D } ou un échec.
static func build(maps: Dictionary, folder: String, loader: Callable, uv_scale: float = 1.0) -> Dictionary:
	if maps.is_empty():
		return Guard.fail("NO_MAPS", Strings.get_text("e_mat_no_maps"))
	var material := StandardMaterial3D.new()
	for key in Guard.MATERIAL_KEYS:
		if not maps.has(key):
			continue
		var path := "%s/%s" % [folder, String(maps[key])]
		var texture = loader.call(path)
		if texture == null or not (texture is Texture2D):
			return Guard.fail("TEXTURE_NOT_LOADED", Strings.get_text("e_mat_texture") % path)
		match key:
			"albedo":
				material.albedo_texture = texture
			"normal":
				material.normal_enabled = true   # convention OpenGL (Y+), celle de Godot et des cartes de Prefably
				material.normal_texture = texture
			"roughness":
				material.roughness = 1.0   # la valeur multiplie la texture
				material.roughness_texture = texture
			"metallic":
				material.metallic = 1.0   # idem : à 0, la texture n'aurait aucun effet
				material.metallic_texture = texture
			"ao":
				material.ao_enabled = true
				material.ao_texture = texture
			"height":
				material.heightmap_enabled = true
				material.heightmap_texture = texture
	if uv_scale > 0.0 and not is_equal_approx(uv_scale, 1.0):
		material.uv1_scale = Vector3(uv_scale, uv_scale, uv_scale)
	return Guard.ok(material)


## Enregistre le matériau à `path` (déjà un chemin de matériau valide) ; jamais d'écrasement sans demande ("rename" par défaut).
static func save(material: Material, path: String, policy: String = "rename", root: String = Guard.ROOT) -> Dictionary:
	var checked := Guard.validate_material_path(path, root)
	if not checked.ok:
		return checked
	if Files.has_link_in_chain(path):
		return Guard.fail("LINK_REFUSED", Strings.get_text("e_link_refused"))
	var final := path
	if Files.exists(path) and policy != "overwrite":
		final = Files.unique_path(path)
		if final.is_empty():
			return Guard.fail("COLLISION", Strings.get_text("e_too_many_same"))
	var err := ResourceSaver.save(material, final)
	if err != OK:
		return Guard.fail("SAVE_FAILED", Strings.get_text("e_mat_save") % err)
	return Guard.ok(final)
