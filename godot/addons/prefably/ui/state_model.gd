@tool
extends RefCounted
## État de la liaison -> ce que montre le panneau (écran, couleur et texte de la pastille). Pur calcul : ni réseau, ni fichier.

const STATES := ["unpaired", "idle", "connected", "offline", "stopped_revoked", "stopped_suspended", "stopped_unauthorized"]


## { screen: "unpaired" | "linked", level: "ok" | "warn" | "error" | "muted" | "busy", key: clé de texte de la pastille, tip: clé d'infobulle }
static func describe(state: String, pairing: bool = false) -> Dictionary:
	if pairing:
		return {"screen": "unpaired", "level": "busy", "key": "pill_pairing", "tip": "tip_pairing"}
	match state:
		"connected":
			return {"screen": "linked", "level": "ok", "key": "pill_connected", "tip": "tip_connected"}
		"idle":
			return {"screen": "linked", "level": "muted", "key": "pill_idle", "tip": "tip_idle"}
		"offline":
			return {"screen": "linked", "level": "warn", "key": "pill_offline", "tip": "tip_offline"}
		"stopped_revoked":
			return {"screen": "linked", "level": "error", "key": "pill_revoked", "tip": "tip_revoked"}
		"stopped_suspended":
			return {"screen": "linked", "level": "error", "key": "pill_suspended", "tip": "tip_suspended"}
		"stopped_unauthorized":
			return {"screen": "linked", "level": "error", "key": "pill_unauthorized", "tip": "tip_unauthorized"}
	return {"screen": "unpaired", "level": "muted", "key": "pill_unpaired", "tip": "tip_unpaired"}


## Message d'erreur d'association (clé de texte) selon le code renvoyé par la connexion.
static func pair_error_key(code: String) -> String:
	match code:
		"INVALID_CODE":
			return "err_invalid_code"
		"PAIRING_REFUSED":
			return "err_refused"
		"NETWORK":
			return "err_network"
	return "err_server_url"
