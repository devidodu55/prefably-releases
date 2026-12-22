using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Prefably
{
    [Serializable]
    public class CatalogTag
    {
        public string id;
        public string name;
        public Color color = Color.white;

        public CatalogTag()
        {
            id = Guid.NewGuid().ToString("N");
        }

        public CatalogTag(string tagName, Color tagColor)
        {
            id = Guid.NewGuid().ToString("N");
            name = tagName;
            color = tagColor;
        }
    }

    [CreateAssetMenu(menuName = "Prefably/Asset Tag Database")]
    public class AssetTagDatabase : ScriptableObject
    {
        public const string DefaultAssetPath = "Assets/Prefably/Data/AssetTagDatabase.asset";

        [SerializeField]
        private List<CatalogTag> tags = new List<CatalogTag>();

        public List<CatalogTag> Tags
        {
            get
            {
                EnsureDefaultTags();
                return tags;
            }
        }

        public static AssetTagDatabase GetOrCreate()
        {
#if UNITY_EDITOR
            var existing = AssetDatabase.LoadAssetAtPath<AssetTagDatabase>(DefaultAssetPath);
            if (existing != null)
            {
                existing.EnsureDefaultTags();
                return existing;
            }

            var directory = System.IO.Path.GetDirectoryName(DefaultAssetPath);
            if (!string.IsNullOrEmpty(directory) && !System.IO.Directory.Exists(directory))
            {
                System.IO.Directory.CreateDirectory(directory);
            }

            var database = CreateInstance<AssetTagDatabase>();
            AssetDatabase.CreateAsset(database, DefaultAssetPath);
            database.EnsureDefaultTags();
            EditorUtility.SetDirty(database);
            AssetDatabase.SaveAssets();
            return database;
#else
            var asset = Resources.Load<AssetTagDatabase>("AssetTagDatabase");
            if (asset == null)
            {
                Debug.LogWarning("AssetTagDatabase not found in Resources. Create it via the Editor menu or include it in Resources.");
            }
            return asset;
#endif
        }

        [ContextMenu("Ensure Default Tags")]
        public void EnsureDefaultTags()
        {
            if (tags == null)
            {
                tags = new List<CatalogTag>();
            }

            var defaults = GetDefaultEnglishTagList();
            var existingNames = new HashSet<string>(tags.Where(t => t != null && !string.IsNullOrWhiteSpace(t.name)).Select(t => t.name), StringComparer.OrdinalIgnoreCase);

            foreach (var tagName in defaults)
            {
                if (!existingNames.Contains(tagName))
                {
                    tags.Add(new CatalogTag(tagName, GetTagColor(tagName)));
                    existingNames.Add(tagName);
                }
            }

            for (int i = 0; i < tags.Count; i++)
            {
                if (tags[i] == null)
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(tags[i].id))
                {
                    tags[i].id = Guid.NewGuid().ToString("N");
                }
            }

#if UNITY_EDITOR
            EditorUtility.SetDirty(this);
#endif
        }

        public bool ContainsTag(string tagName)
        {
            var clean = NormalizeTag(tagName);
            if (string.IsNullOrEmpty(clean))
            {
                return false;
            }

            return tags.Any(t => t != null && t.name.Equals(clean, StringComparison.OrdinalIgnoreCase));
        }

        public CatalogTag GetTag(string tagName)
        {
            var clean = NormalizeTag(tagName);
            if (string.IsNullOrEmpty(clean))
            {
                return null;
            }

            return tags.FirstOrDefault(t => t != null && t.name.Equals(clean, StringComparison.OrdinalIgnoreCase));
        }

        public void AddTag(string tagName)
        {
            var clean = NormalizeTag(tagName);
            if (string.IsNullOrEmpty(clean) || ContainsTag(clean))
            {
                return;
            }

            tags.Add(new CatalogTag(clean, GetTagColor(clean)));

#if UNITY_EDITOR
            EditorUtility.SetDirty(this);
#endif
        }

        public void RemoveTag(string tagName)
        {
            var clean = NormalizeTag(tagName);
            if (string.IsNullOrEmpty(clean))
            {
                return;
            }

            tags.RemoveAll(t => t != null && t.name.Equals(clean, StringComparison.OrdinalIgnoreCase));

#if UNITY_EDITOR
            EditorUtility.SetDirty(this);
#endif
        }

        public void RenameTag(string oldName, string newName)
        {
            var oldClean = NormalizeTag(oldName);
            var newClean = NormalizeTag(newName);

            if (string.IsNullOrEmpty(oldClean) || string.IsNullOrEmpty(newClean) || oldClean.Equals(newClean, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var tag = GetTag(oldClean);
            if (tag == null)
            {
                return;
            }

            tag.name = newClean;

#if UNITY_EDITOR
            EditorUtility.SetDirty(this);
#endif
        }

        public List<string> GetTagNames()
        {
            return tags
                .Where(t => t != null && !string.IsNullOrWhiteSpace(t.name))
                .Select(t => t.name)
                .OrderBy(t => t, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public string[] GetTagNamesArray()
        {
            return GetTagNames().ToArray();
        }

        public static string NormalizeTag(string input)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                return string.Empty;
            }

            var value = input.Trim();
            value = value.Replace("_", " ");
            value = System.Text.RegularExpressions.Regex.Replace(value, @"\s+", " ");
            return value;
        }

        public static Color GetTagColor(string tagName)
        {
            if (string.IsNullOrWhiteSpace(tagName))
            {
                return new Color(0.75f, 0.75f, 0.75f);
            }

            var hash = tagName.GetHashCode();
            var hue = (Mathf.Abs(hash) % 360) / 360f;
            return Color.HSVToRGB(hue, 0.58f, 0.9f);
        }

        public static List<string> GetDefaultEnglishTagList()
        {
            return new List<string>
            {
                "nature", "sci-fi", "medieval", "military", "urban", "magic", "weapon", "foliage", "forest", "desert",
                "cavern", "ruin", "village", "castle", "city", "space", "mech", "robot", "organic", "industrial",
                "ancient", "fantasy", "modern", "retro", "cyberpunk", "steampunk", "mythic", "arcane", "wild", "coastal",
                "tropical", "snow", "mountain", "volcanic", "swamp", "jungle", "plains", "dungeon", "temple", "market",
                "laboratory", "apartment", "warehouse", "bunker", "meadow", "garden", "deserted", "storm", "sunset", "dawn",
                "night", "midnight", "crystal", "stone", "wood", "metal", "glass", "fabric", "leather", "rubber", "plastic",
                "concrete", "brick", "sand", "mud", "ice", "lava", "water", "fire", "wind", "earth", "sky", "cloud",
                "fog", "mist", "dust", "smoke", "ash", "ember", "light", "shadow", "gloom", "glow", "neon", "pixel",
                "vintage", "rustic", "clean", "rough", "grainy", "smooth", "sharp", "soft", "heavy", "lightweight",
                "fragile", "durable", "dangerous", "safe", "elite", "common", "rare", "epic", "legendary", "heroic",
                "enemy", "ally", "civilian", "guard", "merchant", "explorer", "adventurer", "knight", "mage", "ranger",
                "samurai", "pirate", "ninja", "engineer", "scientist", "doctor", "soldier", "survivor", "thief", "hunter",
                "farmer", "builder", "craftsman", "artisan", "drone", "vehicle", "aircraft", "ship", "tank", "horse",
                "monster", "beast", "creature", "boss", "miniature", "props", "environment", "prop", "furniture",
                "decoration", "plant", "tree", "flower", "grass", "rock", "cliff", "bridge", "road", "street", "corridor",
                "hall", "room", "door", "window", "wall", "floor", "ceiling", "pillar", "arch", "portal", "gate", "trap",
                "puzzle", "key", "loot", "treasure", "artifact", "relic", "tool", "toolbox", "device", "circuit", "cable",
                "battery", "power", "energy", "shield", "armor", "helmet", "boot", "glove", "sword", "axe", "bow", "staff",
                "gun", "rifle", "pistol", "rocket", "grenade", "explosive", "ammo", "projectile", "magazine", "supply",
                "camp", "campfire", "tent", "crypt", "grave", "cemetery", "undead", "zombie", "vampire", "witch", "dragon",
                "wyvern", "phoenix", "wolf", "bear", "fox", "eagle", "falcon", "snake", "spider", "rat", "bat", "ogre",
                "goblin", "elf", "dwarf", "human", "robotic", "alien", "cosmic", "void", "star", "planet", "moon",
                "saturn", "asteroid", "nebula", "comet", "meteor", "galaxy", "orbit", "signal", "terminal", "console",
                "screen", "hud", "button", "lever", "switch", "dial", "meter", "panel", "antenna", "pipe", "valve",
                "pump", "fan", "motor", "engine", "exhaust", "turret", "camera", "sensor", "scanner", "radar", "computer",
                "server", "network", "database", "archive", "index", "folder", "collection", "library", "catalog", "resource",
                "prototype", "concept", "final", "draft", "sketch", "study", "render", "layout", "composition", "frame",
                "cadence", "rhythm", "pattern", "texture", "noise", "grain", "detail", "contrast", "balance", "focus",
                "depth", "atmosphere", "mood", "tone", "story", "quest", "mission", "objective", "reward", "score",
                "combo", "rank", "status", "goal", "progress", "difficulty", "arena", "battle", "combat", "melee",
                "ranged", "summon", "dash", "jump", "sprint", "stealth", "hide", "alert", "panic", "calm", "danger",
                "friend", "npc", "dialogue", "cutscene", "cinematic", "intro", "outro", "loading", "pause", "menu",
                "inventory", "equipment", "upgrade", "currency", "gold", "silver", "bronze", "crystal", "gem", "coin",
                "chest", "crate", "barrel", "vase", "lamp", "torch", "banner", "flag", "emblem", "crest", "symbol",
                "icon", "badge", "seal", "map", "mini-map", "radial", "grid", "tile", "hex", "isometric",
                "orthographic", "perspective", "wireframe", "lowpoly", "highpoly", "stylized", "realistic", "cartoon",
                "toon", "semi-realistic", "procedural", "modular", "scenic", "stage", "set", "backdrop", "foreground",
                "background", "skybox", "lighting", "shadowmap", "bloom", "specular", "metallic", "roughness", "normal",
                "height", "detail", "mask", "alpha", "transparency", "opaque", "transparent", "refraction", "reflection",
                "flare", "sun", "moon", "starfield", "horizon", "terrain", "ground", "dirt", "grass", "sand", "stone",
                "rock", "mud", "water", "river", "lake", "ocean", "current", "ripple", "foam", "beach", "cliff", "ridge",
                "peak", "valley", "crater", "canyon", "arch", "bridge", "path", "trail", "road", "junction", "overpass",
                "station", "platform", "docks", "harbor", "dock", "port", "quay", "square", "plaza", "fountain", "park",
                "garden", "court", "stadium", "tunnel", "stairs", "elevator", "lift", "rail", "train", "car", "truck",
                "bike", "motorbike", "bicycle", "spaceship", "satellite", "drone", "pod", "capsule", "base", "outpost",
                "camp", "fort", "keep", "tower", "wall", "doorway", "window", "facade", "roof", "ceiling", "floor",
                "staircase", "archway", "gate", "framed", "ornamental", "decorative", "ornament", "pattern", "motif",
                "emblem", "crest", "symbol", "icon", "badge", "seal"
            };
        }
    }
}
