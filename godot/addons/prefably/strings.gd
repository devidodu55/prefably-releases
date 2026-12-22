@tool
extends RefCounted
## Tous les textes du panneau, en français et en anglais (langue de l'éditeur). Phrases courtes.
## {nom} dans un texte est remplacé par la valeur donnée à get_text().

const FR := {
	"pill_unpaired": "Non connecté", "pill_pairing": "Connexion…", "pill_idle": "Connexion…", "pill_connected": "Connecté",
	"pill_offline": "Hors ligne", "pill_revoked": "Liaison révoquée", "pill_suspended": "Liaison suspendue", "pill_unauthorized": "Jeton refusé",
	"tip_unpaired": "Ce Godot n'est pas relié à Prefably.", "tip_pairing": "Échange du code en cours.", "tip_idle": "Associé, connexion en cours.",
	"tip_connected": "Prefably peut livrer des assets dans ce projet. Ouvrir le menu.", "tip_offline": "Le serveur ne répond pas. Nouvel essai automatique.",
	"tip_revoked": "La liaison a été révoquée dans Prefably.", "tip_suspended": "La liaison est suspendue.", "tip_unauthorized": "Le serveur a refusé le jeton.",
	"menu_tip": "Menu",
	"connect_title": "Connecter {project}", "connect_sub": "à votre compte Prefably",
	"eyebrow_code": "Code d'association", "code_tip": "Le code affiché dans Prefably, page Godot. Entrée pour connecter.",
	"code_help": "Dans Prefably, ouvrez Godot et copiez le code. Collez-le ici : il remplit toutes les cases.",
	"code_hint": "Le code vaut 15 minutes et ne sert qu'une fois.",
	"eyebrow_server": "Serveur", "server_tip": "Adresse du serveur Prefably (à changer seulement pour un test).",
	"help_title": "Le plugin ne se connecte pas ?", "help_tag": "AIDE",
	"help_text": "Vérifiez l'adresse du serveur et que Prefably est ouvert, puis générez un nouveau code. Fonctionne avec Godot 4.",
	"connect": "Connecter", "connect_free": "gratuit", "connecting": "Connexion…", "connect_tip": "Relier ce projet Godot à votre compte Prefably.",
	"err_empty_code": "Collez d'abord le code.", "err_invalid_code": "Code invalide. Vérifiez-le dans Prefably.",
	"err_refused": "Code invalide ou expiré. Générez-en un nouveau.", "err_network": "Serveur injoignable. Vérifiez l'adresse et la connexion.",
	"err_server_url": "Adresse du serveur invalide.",
	"arrivals": "Arrivées", "clear": "Effacer", "clear_tip": "Vide la liste affichée (rien n'est supprimé sur le disque).",
	"chip_all": "Tout", "chip_model": "3D", "chip_texture": "Textures", "chip_sound": "Sons", "chip_script": "Scripts", "chip_material": "Matériaux",
	"group_today": "Aujourd'hui", "group_yesterday": "Hier", "new": "nouveau",
	"history_empty": "Les assets livrés depuis Prefably apparaîtront ici.", "filter_empty": "Aucune arrivée de ce type.",
	"type_texture": "Texture", "type_model": "3D", "type_sound": "Son", "type_script": "Script", "type_material": "Matériau", "type_other": "Fichier", "type_folder": "Dossier",
	"row_tip": "Afficher dans le dock Système de fichiers.", "row_tool_warning": "S'exécutera dans l'éditeur, relisez-le.", "status_error": "Erreur",
	"missing": "Fichier introuvable : {path}", "toast_ok": "Importé : {name}", "toast_error": "Échec : {name}",
	"composer_placeholder": "Décrivez ce que vous voulez générer…", "composer_empty": "Décrivez d'abord ce que vous voulez générer.", "composer_empty_voice": "Écrivez d'abord la phrase à dire.",
	"composer_less": "Moins de variantes", "composer_more": "Plus de variantes",
	"composer_go_tip": "Ouvre l'Atelier Prefably avec votre demande : le coût y est affiché avant de lancer. Ctrl+Entrée dans le texte fait pareil.",
	"composer_type_texture": "Texture", "composer_type_model3d": "Modèle 3D", "composer_type_sound": "Effet sonore", "composer_type_music": "Musique", "composer_type_voice": "Voix", "composer_type_script": "Script", "composer_type_icon": "Icône",
	"composer_go_texture": "Générer une texture", "composer_go_model3d": "Générer un modèle 3D", "composer_go_sound": "Générer un son", "composer_go_music": "Générer une musique", "composer_go_voice": "Générer une voix", "composer_go_script": "Générer un script", "composer_go_icon": "Générer une icône",
	"composer_opened": "Atelier ouvert dans le navigateur. L'asset arrivera ici.", "composer_open_error": "Impossible d'ouvrir le navigateur.",
	"ai_note": "Les scripts reçus sont générés par IA : relisez-les.",
	"offline_text": "Le serveur ne répond pas. Nouvel essai automatique.", "reconnect": "Reconnecter", "reconnect_tip": "Réessayer tout de suite.",
	"revoked_text": "Prefably a révoqué cette liaison. Associez-la de nouveau avec un nouveau code.",
	"suspended_text": "La liaison est suspendue. Reconnectez-vous dans l'application, puis cliquez sur Reconnecter.",
	"unauthorized_text": "Le serveur a refusé le jeton. Associez de nouveau avec un nouveau code.",
	"repair": "Associer à nouveau", "repair_tip": "Supprime l'ancienne liaison et demande un nouveau code.",
	"sheet_linked": "Lié à {server}", "sheet_not_linked": "Pas encore relié à Prefably",
	"row_folder": "Dossier de livraison", "row_folder_sub": "Les assets arrivent ici", "act_show": "Afficher",
	"row_advanced": "Avancé", "row_advanced_sub": "Adresse du serveur",
	"btn_repair": "Nouveau code", "btn_unlink": "Dissocier le projet",
	"confirm_title": "Dissocier ce projet ?", "confirm_text": "Les livraisons s'arrêtent. Vous pourrez réassocier avec un nouveau code.",
	"confirm_yes": "Dissocier", "cancel": "Annuler",
	"version_line": "Godot {godot} · plugin {plugin}",
	"e_cmd_payload": "La charge utile doit être un objet.",
	"e_cmd_ext_gd": "Seul un fichier .gd peut être enregistré par cette commande.",
	"e_cmd_no_maps": "Aucune carte donnée pour le matériau.",
	"e_cmd_uv": "uv_scale doit être un nombre entre 0,01 et 1000.",
	"e_conn_pair_refused": "Association refusée (code invalide, expiré ou d'un autre moteur).",
	"e_conn_paired": "Associé.",
	"e_conn_suspended": "Liaison suspendue (compte déconnecté de l'application). Reconnectez-vous puis cliquez sur Reconnecter.",
	"e_conn_revoked": "Liaison révoquée depuis l'application. Associez de nouveau le plugin avec un nouveau code.",
	"e_conn_unauthorized": "Jeton refusé (%s). Associez de nouveau le plugin.",
	"e_conn_tool_warning": "Script IA contenant @tool / EditorScript : il s'exécutera dans l'éditeur. Relisez-le avant de l'ouvrir ou de l'activer.",
	"e_conn_download": "Téléchargement impossible (HTTP %d).",
	"e_conn_bad_content": "Le contenu ne correspond pas à l'extension du fichier.",
	"e_conn_folder_missing": "Le dossier du matériau n'existe pas : %s",
	"e_link_refused": "Un lien est présent dans le chemin : refusé.",
	"e_conn_import_timeout": "Godot n'a pas fini d'importer les textures (%d s). Réessayez quand l'import est terminé.",
	"e_mkdir_failed": "Création du dossier impossible (erreur %d).",
	"e_folder_same_name": "Un dossier porte déjà ce nom.",
	"e_too_many_same": "Trop de fichiers du même nom.",
	"e_write_failed": "Écriture impossible (erreur %d).",
	"e_mat_no_maps": "Aucune carte à brancher sur le matériau.",
	"e_mat_texture": "Texture non importée ou illisible : %s",
	"e_mat_save": "Enregistrement du matériau impossible (erreur %d).",
	"e_root_wide": "Le dossier racine ne peut pas être res:// lui-même.",
	"e_root_addons": "Le dossier racine ne peut pas être dans res://addons.",
	"e_not_res": "Seuls les chemins res:// sont acceptés (pas de chemin absolu).",
	"e_char_control": "Caractère de contrôle interdit dans le chemin.",
	"e_char_invisible": "Caractère invisible ou de changement de sens d'écriture interdit dans le chemin.",
	"e_char_forbidden": "Caractère interdit dans le chemin : %s",
	"e_outside_root": "Chemin hors du dossier prévu (%s).",
	"e_dots": "« . » et « .. » sont interdits dans le chemin.",
	"e_hidden": "Les dossiers et fichiers cachés sont interdits.",
	"e_reserved": "Nom réservé par Windows : %s",
	"e_ext_forbidden_list": "Extension interdite (autorisées : %s).",
	"e_mat_path": "Le matériau doit être <racine>/materials/<dossier>/<nom>.tres.",
	"e_mat_tres": "Un matériau doit se terminer par .tres.",
	"e_mat_name": "Nom de dossier ou de matériau invalide (lettres, chiffres, tiret, souligné).",
	"e_map_png": "Une carte est un fichier .png (lettres, chiffres, point, tiret, souligné).",
	"e_file_name_bad": "Nom de fichier vide, trop long ou caché.",
	"e_file_name_chars": "Le nom de fichier ne peut contenir que des lettres, chiffres, point, tiret et souligné.",
	"e_ext_forbidden_type": "Extension interdite pour %s (autorisées : %s).",
	"e_insecure": "HTTPS est obligatoire (HTTP n'est accepté que vers localhost).",
	"e_url_invalid": "Adresse de téléchargement invalide.",
	"e_foreign_host": "Téléchargement refusé : l'adresse n'est pas celle du serveur associé.",
	"months": ["janv.", "févr.", "mars", "avr.", "mai", "juin", "juil.", "août", "sept.", "oct.", "nov.", "déc."],
}

const EN := {
	"pill_unpaired": "Not connected", "pill_pairing": "Connecting…", "pill_idle": "Connecting…", "pill_connected": "Connected",
	"pill_offline": "Offline", "pill_revoked": "Link revoked", "pill_suspended": "Link suspended", "pill_unauthorized": "Token refused",
	"tip_unpaired": "This Godot is not linked to Prefably.", "tip_pairing": "Exchanging the code.", "tip_idle": "Paired, connecting.",
	"tip_connected": "Prefably can deliver assets to this project. Open the menu.", "tip_offline": "The server is not answering. Retrying automatically.",
	"tip_revoked": "The link was revoked in Prefably.", "tip_suspended": "The link is suspended.", "tip_unauthorized": "The server refused the token.",
	"menu_tip": "Menu",
	"connect_title": "Connect {project}", "connect_sub": "to your Prefably account",
	"eyebrow_code": "Pairing code", "code_tip": "The code shown in Prefably, Godot page. Enter to connect.",
	"code_help": "In Prefably, open Godot and copy the code. Paste it here: it fills every box.",
	"code_hint": "The code lasts 15 minutes and works once.",
	"eyebrow_server": "Server", "server_tip": "Prefably server address (change it only for a test).",
	"help_title": "Plugin won't connect?", "help_tag": "HELP",
	"help_text": "Check the server address and that Prefably is open, then generate a new code. Works with Godot 4.",
	"connect": "Connect", "connect_free": "free", "connecting": "Connecting…", "connect_tip": "Link this Godot project to your Prefably account.",
	"err_empty_code": "Paste the code first.", "err_invalid_code": "Invalid code. Check it in Prefably.",
	"err_refused": "Invalid or expired code. Generate a new one.", "err_network": "Server unreachable. Check the address and your connection.",
	"err_server_url": "Invalid server address.",
	"arrivals": "Arrivals", "clear": "Clear", "clear_tip": "Empties the list shown (nothing is deleted on disk).",
	"chip_all": "All", "chip_model": "3D", "chip_texture": "Textures", "chip_sound": "Sounds", "chip_script": "Scripts", "chip_material": "Materials",
	"group_today": "Today", "group_yesterday": "Yesterday", "new": "new",
	"history_empty": "Assets delivered from Prefably will appear here.", "filter_empty": "No arrivals of this type.",
	"type_texture": "Texture", "type_model": "3D", "type_sound": "Sound", "type_script": "Script", "type_material": "Material", "type_other": "File", "type_folder": "Folder",
	"row_tip": "Show in the FileSystem dock.", "row_tool_warning": "Will run in the editor, review it.", "status_error": "Error",
	"missing": "File not found: {path}", "toast_ok": "Imported: {name}", "toast_error": "Failed: {name}",
	"composer_placeholder": "Describe what you want to generate…", "composer_empty": "Describe what you want to generate first.", "composer_empty_voice": "Write the line to speak first.",
	"composer_less": "Fewer variants", "composer_more": "More variants",
	"composer_go_tip": "Opens the Prefably Studio with your request: the cost is shown there before you start. Ctrl+Enter in the text does the same.",
	"composer_type_texture": "Texture", "composer_type_model3d": "3D model", "composer_type_sound": "Sound effect", "composer_type_music": "Music", "composer_type_voice": "Voice", "composer_type_script": "Script", "composer_type_icon": "Icon",
	"composer_go_texture": "Generate texture", "composer_go_model3d": "Generate 3D model", "composer_go_sound": "Generate sound", "composer_go_music": "Generate music", "composer_go_voice": "Generate voice", "composer_go_script": "Generate script", "composer_go_icon": "Generate icon",
	"composer_opened": "Studio opened in your browser. The asset will arrive here.", "composer_open_error": "Could not open the browser.",
	"ai_note": "Received scripts are AI-generated: review them.",
	"offline_text": "The server is not answering. Retrying automatically.", "reconnect": "Reconnect", "reconnect_tip": "Try again now.",
	"revoked_text": "Prefably revoked this link. Pair again with a new code.",
	"suspended_text": "The link is suspended. Sign in again in the app, then click Reconnect.",
	"unauthorized_text": "The server refused the token. Pair again with a new code.",
	"repair": "Pair again", "repair_tip": "Removes the old link and asks for a new code.",
	"sheet_linked": "Linked to {server}", "sheet_not_linked": "Not linked to Prefably yet",
	"row_folder": "Delivery folder", "row_folder_sub": "Assets arrive here", "act_show": "Show",
	"row_advanced": "Advanced", "row_advanced_sub": "Server address",
	"btn_repair": "Renew code", "btn_unlink": "Unlink project",
	"confirm_title": "Unlink this project?", "confirm_text": "Deliveries stop. You can pair again with a new code.",
	"confirm_yes": "Unlink", "cancel": "Cancel",
	"version_line": "Godot {godot} · plugin {plugin}",
	"e_cmd_payload": "The payload must be an object.",
	"e_cmd_ext_gd": "Only a .gd file can be saved by this command.",
	"e_cmd_no_maps": "No map given for the material.",
	"e_cmd_uv": "uv_scale must be a number between 0.01 and 1000.",
	"e_conn_pair_refused": "Pairing refused (invalid or expired code, or from another engine).",
	"e_conn_paired": "Paired.",
	"e_conn_suspended": "Link suspended (account signed out of the app). Sign in again, then click Reconnect.",
	"e_conn_revoked": "Link revoked from the app. Pair the plugin again with a new code.",
	"e_conn_unauthorized": "Token refused (%s). Pair the plugin again.",
	"e_conn_tool_warning": "AI script containing @tool / EditorScript: it will run in the editor. Review it before opening or enabling it.",
	"e_conn_download": "Download failed (HTTP %d).",
	"e_conn_bad_content": "The content does not match the file extension.",
	"e_conn_folder_missing": "The material folder does not exist: %s",
	"e_link_refused": "A link is present in the path: refused.",
	"e_conn_import_timeout": "Godot has not finished importing the textures (%d s). Try again when the import is done.",
	"e_mkdir_failed": "Could not create the folder (error %d).",
	"e_folder_same_name": "A folder already has this name.",
	"e_too_many_same": "Too many files with the same name.",
	"e_write_failed": "Could not write the file (error %d).",
	"e_mat_no_maps": "No map to plug into the material.",
	"e_mat_texture": "Texture not imported or unreadable: %s",
	"e_mat_save": "Could not save the material (error %d).",
	"e_root_wide": "The root folder cannot be res:// itself.",
	"e_root_addons": "The root folder cannot be inside res://addons.",
	"e_not_res": "Only res:// paths are accepted (no absolute path).",
	"e_char_control": "Control character not allowed in the path.",
	"e_char_invisible": "Invisible or text-direction character not allowed in the path.",
	"e_char_forbidden": "Character not allowed in the path: %s",
	"e_outside_root": "Path outside the expected folder (%s).",
	"e_dots": "\".\" and \"..\" are not allowed in the path.",
	"e_hidden": "Hidden folders and files are not allowed.",
	"e_reserved": "Name reserved by Windows: %s",
	"e_ext_forbidden_list": "Extension not allowed (allowed: %s).",
	"e_mat_path": "The material must be <root>/materials/<folder>/<name>.tres.",
	"e_mat_tres": "A material must end with .tres.",
	"e_mat_name": "Invalid folder or material name (letters, digits, dash, underscore).",
	"e_map_png": "A map is a .png file (letters, digits, dot, dash, underscore).",
	"e_file_name_bad": "File name empty, too long or hidden.",
	"e_file_name_chars": "The file name can only contain letters, digits, dot, dash and underscore.",
	"e_ext_forbidden_type": "Extension not allowed for %s (allowed: %s).",
	"e_insecure": "HTTPS is required (HTTP is only accepted towards localhost).",
	"e_url_invalid": "Invalid download address.",
	"e_foreign_host": "Download refused: the address is not the paired server's.",
	"months": ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"],
}


## Langue de l'application Prefably, apprise à l'association puis à chaque échange avec le serveur ("fr" ou "en"). Vide : langue de l'éditeur.
static var app_lang := ""


static func editor_is_french() -> bool:
	if app_lang == "fr" or app_lang == "en":
		return app_lang == "fr"
	# Sans langue de l'application connue (avant la première association) : langue de l'interface de l'éditeur.
	return TranslationServer.get_tool_locale().begins_with("fr")


## Texte d'une clé ; values = { "nom": valeur } remplace {nom}. Clé inconnue : la clé elle-même (visible, jamais une erreur).
static func get_text(key: String, french: bool = editor_is_french(), values: Dictionary = {}) -> String:
	var table: Dictionary = FR if french else EN
	var text: String = str(table.get(key, key))
	for name in values:
		text = text.replace("{%s}" % name, str(values[name]))
	return text


## « il y a 2 min » à partir d'un écart en secondes (pour les infobulles).
static func ago(seconds: int, french: bool = editor_is_french()) -> String:
	if seconds < 60:
		return "à l'instant" if french else "just now"
	if seconds < 3600:
		return ("il y a %d min" if french else "%d min ago") % (seconds / 60)
	if seconds < 86400:
		return ("il y a %d h" if french else "%d h ago") % (seconds / 3600)
	return ("il y a %d j" if french else "%d d ago") % (seconds / 86400)


## Date courte : « Dec 8 » / « 8 déc. ».
static func short_date(month: int, day: int, french: bool = editor_is_french()) -> String:
	var table: Dictionary = FR if french else EN
	var name: String = str(table.months[clampi(month, 1, 12) - 1])
	return "%d %s" % [day, name] if french else "%s %d" % [name, day]


## Heure locale « 11:47 » d'un instant Unix, bias_minutes = décalage du fuseau.
static func clock(unix: int, bias_minutes: int) -> String:
	var local := unix + bias_minutes * 60
	var seconds_of_day := ((local % 86400) + 86400) % 86400
	return "%02d:%02d" % [seconds_of_day / 3600, (seconds_of_day % 3600) / 60]
