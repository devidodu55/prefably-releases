@tool
extends RefCounted
## Historique de la connexion -> lignes à afficher, filtres et groupes par jour. Pur calcul : ni réseau, ni fichier.

const Icons := preload("res://addons/prefably/icons.gd")

const LIMIT := 200
const NEW_SECONDS := 600
const FILTERS := ["all", "model", "texture", "sound", "script", "material"]


## Entrées de la connexion (la plus récente d'abord) -> lignes { kind, type, ok, level, name, path, message, time_unix, tool_warning }.
## Une entrée « warning » juste après son script (même chemin) est fondue dans la ligne du script.
static func build(entries: Array, limit: int = LIMIT) -> Array[Dictionary]:
	var rows: Array[Dictionary] = []
	var merged := {}      # index d'une alerte fondue dans son script
	var warned := {}      # index d'un script qui porte l'alerte
	for i in entries.size():
		var entry: Dictionary = entries[i]
		if str(entry.get("kind", "")) != "warning":
			continue
		var path := str(entry.get("path", ""))
		for j in range(i + 1, entries.size()):
			var older: Dictionary = entries[j]
			if str(older.get("kind", "")) == "script" and str(older.get("path", "")) == path and not warned.has(j):
				merged[i] = true
				warned[j] = true
				break
	for i in entries.size():
		if merged.has(i):
			continue
		var entry: Dictionary = entries[i]
		var kind := str(entry.get("kind", ""))
		var path := str(entry.get("path", ""))
		var ok := bool(entry.get("ok", false))
		var alert: bool = warned.has(i) or kind == "warning"
		var level := "ok" if ok else "error"
		if alert:
			level = "warn"
		var shown_kind := "script" if kind == "warning" else kind
		rows.append({
			"kind": shown_kind, "type": type_of(shown_kind, path), "ok": ok, "level": level,
			"name": path.get_file(), "path": path, "message": str(entry.get("message", "")),
			"time_unix": int(entry.get("time_unix", 0)), "tool_warning": alert,
		})
		if rows.size() >= limit:
			break
	return rows


## Type d'affichage : model, texture, sound, script, material ou other.
static func type_of(kind: String, path: String) -> String:
	match Icons.for_entry(kind, path):
		"model", "texture", "sound", "script", "material":
			return Icons.for_entry(kind, path)
	return "other"


static func filter_rows(rows: Array, filter: String) -> Array[Dictionary]:
	var out: Array[Dictionary] = []
	for row in rows:
		if filter == "all" or str(row.get("type", "")) == filter:
			out.append(row)
	return out


## Jour local (numéro) d'un instant Unix.
static func day_of(unix: int, bias_minutes: int) -> int:
	return int(floor(float(unix + bias_minutes * 60) / 86400.0))


## Groupes { day_offset (0 = aujourd'hui, 1 = hier, sinon écart), month, day, rows } dans l'ordre des lignes.
static func group_by_day(rows: Array, now_unix: int, bias_minutes: int) -> Array[Dictionary]:
	var groups: Array[Dictionary] = []
	var today := day_of(now_unix, bias_minutes)
	for row in rows:
		var when := int(row.get("time_unix", 0))
		var day := today if when <= 0 else day_of(when, bias_minutes)
		var offset := maxi(0, today - day)
		if groups.is_empty() or int(groups[groups.size() - 1].day_number) != day:
			var stamp := Time.get_datetime_dict_from_unix_time((when if when > 0 else now_unix) + bias_minutes * 60)
			groups.append({"day_number": day, "day_offset": offset, "month": int(stamp.month), "day": int(stamp.day), "rows": []})
		groups[groups.size() - 1].rows.append(row)
	return groups


static func is_new(row: Dictionary, now_unix: int) -> bool:
	var when := int(row.get("time_unix", 0))
	return when > 0 and now_unix - when < NEW_SECONDS and bool(row.get("ok", false))
