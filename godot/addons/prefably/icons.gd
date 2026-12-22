@tool
extends RefCounted
## Icônes du plugin, intégrées au code (SVG en texte, tracées au premier usage) : elles ne dépendent pas de l'import des fichiers par l'éditeur,
## donc toujours présentes, et le plugin ne lit aucun fichier pour les afficher.

const NAMES := ["logo", "texture", "model", "sound", "music", "voice", "script", "material", "icon_type", "success", "error", "warning", "link", "unlink"]

const SVG := {
	"logo": "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 64 64\" role=\"img\" aria-label=\"Prefably\"><rect width=\"64\" height=\"64\" rx=\"14\" fill=\"#0C0D10\"/><rect x=\"20\" y=\"20\" width=\"24\" height=\"24\" fill=\"#3ECF8E\"/></svg>",
	"texture": "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"16\" height=\"16\" viewBox=\"0 0 16 16\"><rect x=\"1.5\" y=\"2.5\" width=\"13\" height=\"11\" rx=\"1.5\" fill=\"none\" stroke=\"#8da2c0\" stroke-width=\"1.3\"/><circle cx=\"5.5\" cy=\"6\" r=\"1.3\" fill=\"#8da2c0\"/><path d=\"M2 12l4-3.5 3 2.5 2-1.5 3 2.5\" fill=\"none\" stroke=\"#8da2c0\" stroke-width=\"1.3\" stroke-linejoin=\"round\"/></svg>",
	"model": "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"16\" height=\"16\" viewBox=\"0 0 16 16\"><path d=\"M8 1.5l5.5 3v7L8 14.5l-5.5-3v-7z\" fill=\"none\" stroke=\"#8da2c0\" stroke-width=\"1.3\" stroke-linejoin=\"round\"/><path d=\"M2.5 4.5L8 7.5l5.5-3M8 7.5v7\" fill=\"none\" stroke=\"#8da2c0\" stroke-width=\"1.3\" stroke-linejoin=\"round\"/></svg>",
	"sound": "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"16\" height=\"16\" viewBox=\"0 0 16 16\"><path d=\"M2 6h2.5L8 3v10L4.5 10H2z\" fill=\"#8da2c0\"/><path d=\"M10.5 5.5a3.5 3.5 0 0 1 0 5M12.3 3.7a6 6 0 0 1 0 8.6\" fill=\"none\" stroke=\"#8da2c0\" stroke-width=\"1.3\" stroke-linecap=\"round\"/></svg>",
	"music": "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"16\" height=\"16\" viewBox=\"0 0 16 16\"><path d=\"M6 11.5V3l7-1.5v8.5\" fill=\"none\" stroke=\"#8da2c0\" stroke-width=\"1.3\" stroke-linejoin=\"round\"/><circle cx=\"4.5\" cy=\"11.5\" r=\"1.8\" fill=\"#8da2c0\"/><circle cx=\"11.5\" cy=\"10\" r=\"1.8\" fill=\"#8da2c0\"/></svg>",
	"voice": "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"16\" height=\"16\" viewBox=\"0 0 16 16\"><rect x=\"5.8\" y=\"1.5\" width=\"4.4\" height=\"7.5\" rx=\"2.2\" fill=\"none\" stroke=\"#8da2c0\" stroke-width=\"1.3\"/><path d=\"M3.5 7.5a4.5 4.5 0 0 0 9 0M8 12v2.5\" fill=\"none\" stroke=\"#8da2c0\" stroke-width=\"1.3\" stroke-linecap=\"round\"/></svg>",
	"script": "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"16\" height=\"16\" viewBox=\"0 0 16 16\"><path d=\"M4 1.5h5.5L13 5v9.5H4z\" fill=\"none\" stroke=\"#8da2c0\" stroke-width=\"1.3\" stroke-linejoin=\"round\"/><path d=\"M6 8h5M6 10.5h5M6 5.5h2\" fill=\"none\" stroke=\"#8da2c0\" stroke-width=\"1.2\" stroke-linecap=\"round\"/></svg>",
	"material": "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"16\" height=\"16\" viewBox=\"0 0 16 16\"><circle cx=\"8\" cy=\"8\" r=\"6.2\" fill=\"none\" stroke=\"#8da2c0\" stroke-width=\"1.3\"/><path d=\"M4.2 6.2a4.2 4.2 0 0 1 3-2\" fill=\"none\" stroke=\"#8da2c0\" stroke-width=\"1.3\" stroke-linecap=\"round\"/><circle cx=\"8\" cy=\"8\" r=\"2.2\" fill=\"#8da2c0\" opacity=\".45\"/></svg>",
	"icon_type": "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"16\" height=\"16\" viewBox=\"0 0 16 16\"><path d=\"M8 1.8l1.7 3.9 4.2.4-3.2 2.8 1 4.1L8 10.8 4.3 13l1-4.1L2.1 6.1l4.2-.4z\" fill=\"none\" stroke=\"#8da2c0\" stroke-width=\"1.3\" stroke-linejoin=\"round\"/></svg>",
	"success": "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"16\" height=\"16\" viewBox=\"0 0 16 16\"><circle cx=\"8\" cy=\"8\" r=\"6.5\" fill=\"#2fb774\"/><path d=\"M5 8.3l2.2 2.2L11.2 6\" fill=\"none\" stroke=\"#ffffff\" stroke-width=\"1.7\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/></svg>",
	"error": "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"16\" height=\"16\" viewBox=\"0 0 16 16\"><circle cx=\"8\" cy=\"8\" r=\"6.5\" fill=\"#e5484d\"/><path d=\"M5.6 5.6l4.8 4.8M10.4 5.6l-4.8 4.8\" fill=\"none\" stroke=\"#ffffff\" stroke-width=\"1.7\" stroke-linecap=\"round\"/></svg>",
	"warning": "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"16\" height=\"16\" viewBox=\"0 0 16 16\"><path d=\"M8 1.8l6.5 11.7h-13z\" fill=\"#e5a00d\" stroke=\"#e5a00d\" stroke-width=\"1.2\" stroke-linejoin=\"round\"/><path d=\"M8 6v3.4\" stroke=\"#1b1b1b\" stroke-width=\"1.6\" stroke-linecap=\"round\"/><circle cx=\"8\" cy=\"11.4\" r=\".95\" fill=\"#1b1b1b\"/></svg>",
	"link": "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"16\" height=\"16\" viewBox=\"0 0 16 16\"><path d=\"M6.8 9.2a2.6 2.6 0 0 0 3.7 0l2.4-2.4a2.6 2.6 0 0 0-3.7-3.7l-.8.8M9.2 6.8a2.6 2.6 0 0 0-3.7 0L3.1 9.2a2.6 2.6 0 0 0 3.7 3.7l.8-.8\" fill=\"none\" stroke=\"#8da2c0\" stroke-width=\"1.4\" stroke-linecap=\"round\"/></svg>",
	"unlink": "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"16\" height=\"16\" viewBox=\"0 0 16 16\"><path d=\"M6.8 9.2a2.6 2.6 0 0 0 3.7 0l.6-.6M9.2 6.8a2.6 2.6 0 0 0-3.7 0L3.1 9.2a2.6 2.6 0 0 0 3.7 3.7l.8-.8M10.8 2.2l-.4 1.6M13.8 5.2l-1.6-.4M2.2 10.8l1.6.4M5.2 13.8l.4-1.6\" fill=\"none\" stroke=\"#8da2c0\" stroke-width=\"1.4\" stroke-linecap=\"round\"/></svg>",
}

static var _cache: Dictionary = {}


static func get_icon(icon_name: String) -> Texture2D:
	if not SVG.has(icon_name):
		return null
	if _cache.has(icon_name):
		return _cache[icon_name]
	var image := Image.new()
	var scale := 4.0 if icon_name == "logo" else 2.0   # le logo est tracé en 64 px, les icônes en 16 px : on les rastérise 2x pour rester nettes
	if image.load_svg_from_string(String(SVG[icon_name]), scale) != OK:
		return null
	var texture := ImageTexture.create_from_image(image)
	_cache[icon_name] = texture
	return texture


## Icône d'un type d'historique (import : selon l'extension du fichier).
static func for_entry(kind: String, path: String) -> String:
	match kind:
		"script", "warning":
			return "script"
		"material":
			return "material"
		"import":
			match path.get_extension().to_lower():
				"png", "jpg", "jpeg", "webp":
					return "texture"
				"glb", "gltf":
					return "model"
				"ogg", "wav", "mp3":
					return "sound"
				"gd":
					return "script"
			return "texture"
	return "link"
