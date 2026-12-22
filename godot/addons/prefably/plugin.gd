@tool
extends EditorPlugin
## Prefably pour Godot 4 : reçoit les assets (PNG, GLB, sons) et scripts GDScript générés dans l'application.
## Les fichiers vont sous res://prefably/ ; les réglages et le jeton sont dans les EditorSettings, jamais dans le projet.

const Connection := preload("res://addons/prefably/connection.gd")
const Dock := preload("res://addons/prefably/dock.gd")
const EditorStore := preload("res://addons/prefably/editor_token_store.gd")
const Icons := preload("res://addons/prefably/icons.gd")

var _store
var _connection
var _dock
var _editor_dock   # EditorDock (Godot 4.6+) : permet l'icône de l'onglet ; null avec les versions plus anciennes


func _enter_tree() -> void:
	_store = EditorStore.new()
	_connection = Connection.new()
	_connection.name = "PrefablyConnection"
	_connection.setup(_store, _rescan)
	_connection.fs_busy = _fs_busy
	add_child(_connection)
	_connection.restore_history()   # avant le panneau : il affiche tout de suite les arrivées des sessions précédentes
	_dock = Dock.new()
	_dock.setup(_connection, _store)
	_add_dock()
	_connection.restore_history()
	_connection.start()   # sans jeton : aucune requête


func _exit_tree() -> void:
	if _connection:
		_connection.stop()
	_remove_dock()
	if _connection:
		_connection.queue_free()


func _fs_busy() -> bool:
	return EditorInterface.get_resource_filesystem().is_scanning()


func _rescan() -> void:
	EditorInterface.get_resource_filesystem().scan()


func _add_dock() -> void:
	if ClassDB.class_exists("EditorDock") and has_method("add_dock"):
		_editor_dock = ClassDB.instantiate("EditorDock")
		_editor_dock.title = "Prefably"
		_editor_dock.dock_icon = Icons.get_icon("logo")
		_editor_dock.default_slot = DOCK_SLOT_RIGHT_UL
		_editor_dock.add_child(_dock)
		call("add_dock", _editor_dock)
	else:
		add_control_to_dock(DOCK_SLOT_RIGHT_UL, _dock)


func _remove_dock() -> void:
	if _editor_dock:
		call("remove_dock", _editor_dock)
		_editor_dock.queue_free()   # libère aussi le panneau, enfant de ce dock
		_editor_dock = null
		_dock = null
	elif _dock:
		remove_control_from_docks(_dock)
		_dock.queue_free()
		_dock = null
