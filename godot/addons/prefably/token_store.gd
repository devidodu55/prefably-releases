@tool
extends RefCounted
## Où vivent l'adresse du serveur, le dossier racine et le jeton d'installation. Cette version garde tout en mémoire (tests) ;
## editor_token_store.gd la remplace dans l'éditeur par les EditorSettings : le jeton n'est JAMAIS écrit dans le projet.

const Guard := preload("res://addons/prefably/path_guard.gd")

var _server_url := "https://app.prefably.app"
var _root := Guard.ROOT
var _token := ""
var _cleared_at := 0
var _language := ""


func get_server_url() -> String:
	return _server_url


func set_server_url(url: String) -> Dictionary:
	var checked := Guard.validate_server_url(url)
	if checked.ok:
		_server_url = checked.value
	return checked


func get_root() -> String:
	return _root


func set_root(root: String) -> Dictionary:
	var checked := Guard.validate_root(root)
	if checked.ok:
		_root = checked.value
	return checked


func get_token() -> String:
	return _token


func set_token(token: String) -> void:
	_token = token


func clear_token() -> void:
	_token = ""


## Heure (secondes Unix) du dernier « Effacer » : la liste des arrivées reconstruite au démarrage ne montre que ce qui est plus récent.
## Langue de l'application Prefably ("fr" / "en"), gardée pour le prochain démarrage de l'éditeur.
func get_language() -> String:
	return _language


func set_language(lang: String) -> void:
	_language = lang


func get_cleared_at() -> int:
	return _cleared_at


func set_cleared_at(unix: int) -> void:
	_cleared_at = unix
