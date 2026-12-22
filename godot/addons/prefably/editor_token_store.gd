@tool
extends "res://addons/prefably/token_store.gd"
## Magasin de l'éditeur : adresse, dossier racine et jeton vivent dans les EditorSettings (réglages de l'utilisateur, hors du
## projet et hors de Git). Le jeton est rangé par projet : un autre projet Godot demande sa propre association.

const SERVER_KEY := "prefably/server_url"
const ROOT_KEY := "prefably/root_folder"
const TOKEN_KEY_PREFIX := "prefably/installation_token/"
const CLEARED_KEY_PREFIX := "prefably/history_cleared/"
const LANGUAGE_KEY := "prefably/app_language"


func _settings() -> EditorSettings:
	return EditorInterface.get_editor_settings()


func _token_key() -> String:
	return TOKEN_KEY_PREFIX + ProjectSettings.globalize_path("res://").md5_text()


func get_server_url() -> String:
	var settings := _settings()
	if settings.has_setting(SERVER_KEY):
		var checked := Guard.validate_server_url(settings.get_setting(SERVER_KEY))
		if checked.ok:
			return checked.value
	return super.get_server_url()


func set_server_url(url: String) -> Dictionary:
	var checked := Guard.validate_server_url(url)
	if checked.ok:
		_settings().set_setting(SERVER_KEY, checked.value)
	return checked


func get_root() -> String:
	var settings := _settings()
	if settings.has_setting(ROOT_KEY):
		var checked := Guard.validate_root(str(settings.get_setting(ROOT_KEY)))
		if checked.ok:
			return checked.value
	return Guard.ROOT


func set_root(root: String) -> Dictionary:
	var checked := Guard.validate_root(root)
	if checked.ok:
		_settings().set_setting(ROOT_KEY, checked.value)
	return checked


func get_token() -> String:
	var settings := _settings()
	return str(settings.get_setting(_token_key())) if settings.has_setting(_token_key()) else ""


func set_token(token: String) -> void:
	_settings().set_setting(_token_key(), token)


func clear_token() -> void:
	if _settings().has_setting(_token_key()):
		_settings().erase(_token_key())


func get_language() -> String:
	return str(_settings().get_setting(LANGUAGE_KEY)) if _settings().has_setting(LANGUAGE_KEY) else ""


func set_language(lang: String) -> void:
	_settings().set_setting(LANGUAGE_KEY, lang)


func get_cleared_at() -> int:
	var key := CLEARED_KEY_PREFIX + ProjectSettings.globalize_path("res://").md5_text()
	return int(_settings().get_setting(key)) if _settings().has_setting(key) else 0


func set_cleared_at(unix: int) -> void:
	_settings().set_setting(CLEARED_KEY_PREFIX + ProjectSettings.globalize_path("res://").md5_text(), unix)
