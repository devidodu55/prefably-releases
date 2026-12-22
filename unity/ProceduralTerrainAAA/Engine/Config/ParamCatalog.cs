using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;

namespace TerrainEngine
{
    /// <summary>Un paramètre exposé : identifiant (« relief.amplitude »), libellé, description, type, bornes, unité, niveau.</summary>
    public sealed class ParamInfo
    {
        public string Id;
        public string Section;       // identifiant de section (« relief »)
        public string SectionLabel;  // libellé de la section (« Relief »)
        public string Label;
        public string Help;
        public string Type;          // number | integer | boolean | enum
        public float Min = float.NaN, Max = float.NaN;
        public string Unit = "";
        public ParamLevel Level;
        public string[] Options;     // valeurs possibles d'un enum
        public object Default;
        internal FieldInfo SectionField, Field;
    }

    /// <summary>
    /// Catalogue de tous les paramètres scalaires du moteur, construit par réflexion à partir des attributs
    /// <see cref="ParamAttribute"/> de <see cref="WorldConfig"/>. C'est la source unique utilisée par la fenêtre Unity,
    /// par le nœud de l'éditeur de workflow (schéma exporté en JSON) et par les tests qui vérifient que chaque
    /// paramètre modifie réellement la génération.
    /// </summary>
    public static class ParamCatalog
    {
        private static List<ParamInfo> _all;
        private static Dictionary<string, ParamInfo> _byId;

        public static IReadOnlyList<ParamInfo> All
        {
            get
            {
                if (_all == null) Build();
                return _all;
            }
        }

        private static void Build()
        {
            var list = new List<ParamInfo>();
            var byId = new Dictionary<string, ParamInfo>(StringComparer.OrdinalIgnoreCase);
            var defaults = new WorldConfig();
            foreach (FieldInfo sf in typeof(WorldConfig).GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                var section = (SectionAttribute)Attribute.GetCustomAttribute(sf, typeof(SectionAttribute));
                if (section == null) continue;
                object sectionValue = sf.GetValue(defaults);
                foreach (FieldInfo f in sf.FieldType.GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    var p = (ParamAttribute)Attribute.GetCustomAttribute(f, typeof(ParamAttribute));
                    if (p == null) continue;
                    var info = new ParamInfo
                    {
                        Id = JsonMapper.Key(sf.Name) + "." + JsonMapper.Key(f.Name),
                        Section = JsonMapper.Key(sf.Name), SectionLabel = section.Label, Label = p.Label, Help = p.Help,
                        Min = p.Min, Max = p.Max, Unit = p.Unit, Level = p.Level, SectionField = sf, Field = f
                    };
                    if (f.FieldType == typeof(bool)) info.Type = "boolean";
                    else if (f.FieldType == typeof(int)) info.Type = "integer";
                    else if (f.FieldType.IsEnum) { info.Type = "enum"; info.Options = Enum.GetNames(f.FieldType); }
                    else info.Type = "number";
                    object def = f.GetValue(sectionValue);
                    info.Default = f.FieldType.IsEnum ? (object)def.ToString() : def;
                    list.Add(info);
                    byId[info.Id] = info;
                }
            }
            _all = list;
            _byId = byId;
        }

        public static ParamInfo Find(string id)
        {
            if (_all == null) Build();
            ParamInfo p;
            return id != null && _byId.TryGetValue(id, out p) ? p : null;
        }

        public static object Get(WorldConfig c, ParamInfo p)
        {
            object v = p.Field.GetValue(p.SectionField.GetValue(c));
            return p.Type == "enum" ? v.ToString() : v;
        }

        /// <summary>Affecte un paramètre (valeur ramenée dans ses bornes). Renvoie false si la valeur n'est pas convertible.</summary>
        public static bool Set(WorldConfig c, ParamInfo p, object value)
        {
            try
            {
                object v = JsonMapper.Convert(value is float ? (double)(float)value : value is int ? (double)(int)value : value, p.Field.FieldType, null, null, "");
                if (v is float && !float.IsNaN(p.Min)) v = MathU.Clamp((float)v, p.Min, p.Max);
                if (v is int && !float.IsNaN(p.Min)) v = MathU.Clamp((int)v, (int)p.Min, (int)p.Max);
                p.Field.SetValue(p.SectionField.GetValue(c), v);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Schéma JSON du catalogue : sert à garder le nœud de workflow synchronisé avec le moteur.</summary>
        public static List<object> ToJson()
        {
            var list = new List<object>();
            foreach (ParamInfo p in All)
            {
                var o = new Dictionary<string, object>
                {
                    { "id", p.Id }, { "section", p.Section }, { "sectionLabel", p.SectionLabel }, { "label", p.Label }, { "help", p.Help },
                    { "type", p.Type }, { "level", p.Level == ParamLevel.Simple ? "simple" : "advanced" }, { "unit", p.Unit },
                    { "default", p.Default is float ? (object)(double)Math.Round((float)p.Default, 5) : p.Default is int ? (object)(double)(int)p.Default : p.Default }
                };
                if (!float.IsNaN(p.Min)) { o["min"] = (double)p.Min; o["max"] = (double)p.Max; }
                if (p.Options != null) o["options"] = new List<object>(p.Options);
                list.Add(o);
            }
            return list;
        }
    }

    /// <summary>
    /// Construit une configuration complète à partir d'une demande : profil, quelques réglages simples, puis réglages
    /// avancés facultatifs. Accepte aussi les paramètres de l'ancien générateur (mode, biome, worldType…) pour que les
    /// workflows déjà enregistrés continuent de fonctionner.
    /// </summary>
    public static class ConfigResolver
    {
        /// <summary>Réglages simples acceptés à la racine de la demande → paramètre du catalogue.</summary>
        public static readonly Dictionary<string, string> SimpleKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "size", "map.size" }, { "maxElevation", "map.maxElevation" }, { "quality", "output.quality" }, { "relief", "relief.amplitude" },
            { "mountains", "relief.mountainAmount" }, { "erosion", "erosion.strength" }, { "water", "hydrology.waterAmount" },
            { "temperature", "climate.temperature" }, { "rainfall", "climate.rainfall" }, { "biomeVariety", "biomes.variety" },
            { "forests", "biomes.forestAmount" }, { "tiles", "output.tiles" }, { "tileResolution", "output.tileResolution" },
            { "simResolution", "output.resolution" }, { "resolution", "output.resolution" }, { "rivers", "hydrology.rivers" }, { "lakes", "hydrology.lakes" },
            { "riverAmount", "hydrology.riverDensity" }, { "lakeAmount", "hydrology.lakeAmount" }, { "detail", "detail.amount" }
        };

        public static WorldConfig FromJson(string json, List<string> warnings = null)
        {
            return FromRequest(Json.Obj(Json.Parse(json)) ?? new Dictionary<string, object>(), warnings);
        }

        public static WorldConfig FromRequest(Dictionary<string, object> request, List<string> warnings = null)
        {
            var req = new Dictionary<string, object>(request, StringComparer.OrdinalIgnoreCase);
            object raw;

            // Une configuration complète (reproduction exacte d'une génération) est reprise telle quelle.
            if (req.TryGetValue("fullConfig", out raw) && Json.Obj(raw) != null)
            {
                var full = new WorldConfig();
                JsonMapper.Apply(Json.Obj(raw), full, warnings);
                return full;
            }

            bool legacy = !req.ContainsKey("profile") && (req.ContainsKey("mode") || req.ContainsKey("biome") || req.ContainsKey("worldType"));
            string profile = req.TryGetValue("profile", out raw) && raw != null ? Convert.ToString(raw, CultureInfo.InvariantCulture) : null;
            if (legacy) profile = LegacyProfile(req);
            if (string.IsNullOrWhiteSpace(profile)) profile = "mountain_island";
            if (!Profiles.Exists(profile))
            {
                if (warnings != null) warnings.Add("Profil inconnu « " + profile + " » : profil « mountain_island » utilisé. Profils disponibles : " + string.Join(", ", Profiles.Ids) + ".");
                profile = "mountain_island";
            }
            WorldConfig c = Profiles.Create(profile);

            if (req.TryGetValue("seed", out raw) && raw != null)
            {
                int seed = (int)ToDouble(raw, c.Seed);
                c.Seed = seed == 0 ? 1337 : seed;
            }
            if (legacy) ApplyLegacy(req, c);

            foreach (var kv in SimpleKeys)
            {
                if (!req.TryGetValue(kv.Key, out raw) || raw == null) continue;
                if (raw is string && ((string)raw).Length == 0) continue;
                ParamInfo p = ParamCatalog.Find(kv.Value);
                if (!ParamCatalog.Set(c, p, raw) && warnings != null) warnings.Add("Valeur invalide pour « " + kv.Key + " » : " + raw + ".");
            }

            // Réglages avancés : objet JSON partiel, ou identifiants du catalogue (« relief.roughness »).
            if (req.TryGetValue("config", out raw) && raw != null)
            {
                Dictionary<string, object> adv = raw is string ? Json.Obj(SafeParse((string)raw, warnings)) : Json.Obj(raw);
                if (adv != null) ApplyAdvanced(adv, c, warnings);
                else if (!(raw is string) || ((string)raw).Trim().Length > 0)
                    if (warnings != null) warnings.Add("« config » doit être un objet JSON.");
            }
            return c;
        }

        private static object SafeParse(string text, List<string> warnings)
        {
            try { return Json.Parse(text); }
            catch (FormatException e)
            {
                if (warnings != null) warnings.Add("Réglages avancés illisibles : " + e.Message);
                return null;
            }
        }

        public static void ApplyAdvanced(Dictionary<string, object> adv, WorldConfig c, List<string> warnings)
        {
            var nested = new Dictionary<string, object>();
            foreach (var kv in adv)
            {
                if (kv.Key.IndexOf('.') > 0)
                {
                    ParamInfo p = ParamCatalog.Find(kv.Key);
                    if (p == null) { if (warnings != null) warnings.Add("Paramètre avancé inconnu : « " + kv.Key + " »."); }
                    else if (!ParamCatalog.Set(c, p, kv.Value) && warnings != null) warnings.Add("Valeur invalide pour « " + kv.Key + " » : " + kv.Value + ".");
                }
                else nested[kv.Key] = kv.Value;
            }
            var unknown = new List<string>();
            JsonMapper.Apply(nested, c, unknown);
            if (warnings != null) foreach (string u in unknown) warnings.Add("Réglage avancé ignoré : « " + u + " ».");
        }

        private static double ToDouble(object v, double fallback)
        {
            if (v is double) return (double)v;
            if (v is bool) return (bool)v ? 1 : 0;
            double d;
            return double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : fallback;
        }

        // ------------------------------------------------------------------------------------------ Ancien générateur

        private static string Text(Dictionary<string, object> req, string key, string fallback)
        {
            object v;
            return req.TryGetValue(key, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture).Trim().ToLowerInvariant() : fallback;
        }

        private static string LegacyProfile(Dictionary<string, object> req)
        {
            if (Text(req, "mode", "preset") != "world") return Text(req, "biome", "mountain") == "desert" ? "desert" : "mountain_range";
            switch (Text(req, "worldType", "continent"))
            {
                case "island": return "mountain_island";
                case "archipelago": return "archipelago";
                default: return "temperate_world";
            }
        }

        /// <summary>Traduit les réglages de l'ancien générateur (curseurs 0..1 du « World Generator ») vers leurs équivalents.</summary>
        private static void ApplyLegacy(Dictionary<string, object> req, WorldConfig c)
        {
            object v;
            bool world = Text(req, "mode", "preset") == "world";
            if (req.TryGetValue("terrainSize", out v)) c.Map.Size = MathU.Clamp((float)ToDouble(v, c.Map.Size), 500f, 32000f);
            if (req.TryGetValue(world ? "maxElevation" : "heightScale", out v)) c.Map.MaxElevation = MathU.Clamp((float)ToDouble(v, c.Map.MaxElevation), 20f, 4000f);
            if (req.TryGetValue("resolution", out v)) c.Output.Resolution = MathU.Clamp((int)ToDouble(v, 513), 129, WorldConfig.MaxResolution);
            if (Text(req, "target", "") == "grid")
            {
                if (req.TryGetValue("tilesPerSide", out v)) c.Output.Tiles = MathU.Clamp((int)ToDouble(v, 1), 1, 8);
                if (req.TryGetValue("tileWorldSize", out v)) c.Map.Size = MathU.Clamp((float)ToDouble(v, 1000) * c.Output.Tiles, 500f, 32000f);
            }
            if (!world) return;

            if (Text(req, "worldType", "") == "peninsula") c.Map.Kind = MapKind.Peninsula;
            if (req.TryGetValue("landCoverage", out v)) c.Map.LandCoverage = MathU.Clamp((float)ToDouble(v, 0.68), 0.1f, 0.95f);
            if (req.TryGetValue("coastComplexity", out v)) c.Map.CoastComplexity = MathU.Clamp01((float)ToDouble(v, 0.45));
            if (req.TryGetValue("beachWidth", out v)) c.Relief.BeachWidth = MathU.Clamp((float)ToDouble(v, 0.08) * 700f, 5f, 400f);
            if (req.TryGetValue("enableMountains", out v) && ToDouble(v, 1) == 0) c.Relief.MountainAmount = 0f;
            else if (req.TryGetValue("mountainAmount", out v)) c.Relief.MountainAmount = MathU.Clamp((float)ToDouble(v, 0.65) / 0.65f, 0f, 2f);
            if (req.TryGetValue("mountainBeltWidth", out v)) c.Relief.MountainSize = MathU.Clamp((float)ToDouble(v, 0.18) / 0.18f, 0.4f, 2.5f);
            if (req.TryGetValue("valleyAmount", out v)) c.Relief.ValleyDepth = MathU.Clamp01((float)ToDouble(v, 0.5));
            if (req.TryGetValue("plainAmount", out v)) c.Relief.HillAmount = MathU.Clamp(1.6f - (float)ToDouble(v, 0.6), 0f, 2f);
            if (req.TryGetValue("riverDensity", out v)) c.Hydrology.RiverDensity = MathU.Clamp01((float)ToDouble(v, 0.55));
            if (req.TryGetValue("lakeDensity", out v)) c.Hydrology.LakeAmount = MathU.Clamp01((float)ToDouble(v, 0.4));
            if (req.TryGetValue("climateVariation", out v)) c.Climate.Variation = MathU.Clamp01((float)ToDouble(v, 0.6));
            if (req.TryGetValue("forestDensity", out v)) c.Biomes.ForestAmount = MathU.Clamp((float)ToDouble(v, 0.5) * 2f, 0f, 3f);
            if (req.TryGetValue("geographicDiversity", out v)) c.Biomes.Variety = MathU.Clamp01((float)ToDouble(v, 0.72));
            if (req.TryGetValue("erosionStrength", out v)) c.Erosion.Strength = MathU.Clamp01((float)ToDouble(v, 0.5));
            if (req.TryGetValue("terrainDetail", out v)) c.Detail.Amount = MathU.Clamp((float)ToDouble(v, 0.5) * 2f, 0f, 2f);
            if (req.TryGetValue("seaLevel", out v)) c.Map.SeaLevel = MathU.Clamp(((float)ToDouble(v, 0.12) - 0.12f) * c.Map.MaxElevation * 0.5f, -100f, 100f);
        }
    }
}
