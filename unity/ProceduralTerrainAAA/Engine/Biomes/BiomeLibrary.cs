using System;
using System.Collections.Generic;

namespace TerrainEngine
{
    /// <summary>
    /// Définition d'un biome. Un biome « zonal » découle du climat (forêt, steppe, toundra…). Une caractéristique
    /// « locale » (<see cref="Local"/>) découle de la forme du terrain (plage, falaise, éboulis…) et se superpose au
    /// biome zonal sans le remplacer.
    ///
    /// Chaque condition est une plage [Min, Max] ; hors de la plage, l'aptitude décroît progressivement. Laisser une
    /// plage à ses valeurs par défaut revient à ne pas poser de condition.
    /// </summary>
    [Serializable]
    public class BiomeDef
    {
        public string Id = "";
        public string Name = "";
        public string Family = "";      // forest | grass | arid | mountain | cold | wet | coast
        public bool Local = false;
        public string Color = "#808080";

        public float TempMin = -60f, TempMax = 60f;        // °C, moyenne annuelle
        public float RainMin = 0f, RainMax = 20000f;       // mm/an
        public float MoistMin = 0f, MoistMax = 1f;         // humidité du sol 0..1
        public float AltMin = 0f, AltMax = 1f;             // fraction de l'altitude maximale de la carte
        public float SlopeMin = 0f, SlopeMax = 90f;        // degrés
        public float CoastMax = 0f;                        // m : distance maximale à la mer (0 = sans condition)
        public float WaterMax = 0f;                        // m : distance maximale à l'eau douce (0 = sans condition)
        public float ElevMax = 0f;                         // m : altitude absolue maximale (0 = sans condition)
        public float ElevMin = 0f;                         // m : altitude absolue minimale (0 = sans condition)

        public float Prevalence = 1f;   // fréquence naturelle : un biome rare ne s'impose que là où il est très adapté
        public float Vegetation = 0.5f; // densité de végétation basse 0..1
        public float Trees = 0f;        // densité d'arbres 0..1

        public string Ground = "grass";     // matériau du sol plat
        public string GroundAlt = "";       // matériau secondaire, en taches
        public float AltMix = 0.3f;         // part du matériau secondaire
        public string Steep = "rock";       // matériau des pentes raides
        public float Detail = 1f;           // multiplicateur du micro-relief
        public string DetailKind = "";      // "" | dunes | hummocks | rocky
    }

    /// <summary>
    /// Bibliothèque des biomes. Extensible sans toucher au moteur : <c>BiomeLibrary.Register(def)</c> en code, ou la
    /// liste <c>biomes.custom</c> de la configuration (un identifiant existant remplace le biome intégré).
    /// </summary>
    public static class BiomeLibrary
    {
        private static readonly List<BiomeDef> Defs = new List<BiomeDef>();

        public static IReadOnlyList<BiomeDef> All { get { return Defs; } }

        public static void Register(BiomeDef def)
        {
            for (int i = 0; i < Defs.Count; i++)
                if (string.Equals(Defs[i].Id, def.Id, StringComparison.OrdinalIgnoreCase)) { Defs[i] = def; return; }
            Defs.Add(def);
        }

        public static BiomeDef Find(string id)
        {
            foreach (BiomeDef d in Defs) if (string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase)) return d;
            return null;
        }

        /// <summary>Table effective pour une configuration : bibliothèque intégrée, plus les biomes personnalisés.</summary>
        public static List<BiomeDef> Resolve(WorldConfig c)
        {
            var list = new List<BiomeDef>(Defs);
            foreach (BiomeDef custom in c.Biomes.Custom)
            {
                if (custom == null || string.IsNullOrEmpty(custom.Id)) continue;
                int at = list.FindIndex(d => string.Equals(d.Id, custom.Id, StringComparison.OrdinalIgnoreCase));
                if (at >= 0) list[at] = custom; else list.Add(custom);
            }
            return list;
        }

        private static BiomeDef B(string id, string name, string family, string color, float tMin, float tMax, float rMin, float rMax,
            float prevalence, float vegetation, float trees, string ground, string groundAlt, float altMix, string steep)
        {
            var d = new BiomeDef
            {
                Id = id, Name = name, Family = family, Color = color, TempMin = tMin, TempMax = tMax, RainMin = rMin, RainMax = rMax,
                Prevalence = prevalence, Vegetation = vegetation, Trees = trees, Ground = ground, GroundAlt = groundAlt, AltMix = altMix, Steep = steep
            };
            Defs.Add(d);
            return d;
        }

        static BiomeLibrary()
        {
            BiomeDef d;

            // ---------------------------------------------------------------- Forêts
            d = B("temperate_forest", "Forêt tempérée", "forest", "#3f7d3a", 6, 16, 650, 1700, 1.0f, 0.85f, 0.70f, "forest_floor", "grass", 0.30f, "rock"); d.SlopeMax = 38;
            d = B("conifer_forest", "Forêt de conifères", "forest", "#2f5f44", 1, 9, 520, 2000, 0.85f, 0.75f, 0.80f, "forest_floor", "dirt", 0.25f, "rock"); d.SlopeMax = 42;
            d = B("deciduous_forest", "Forêt de feuillus", "forest", "#5c9440", 9, 18, 750, 1500, 0.7f, 0.85f, 0.65f, "forest_floor", "grass", 0.40f, "rock"); d.SlopeMax = 32; d.MoistMin = 0.4f;
            d = B("dense_forest", "Forêt dense", "forest", "#245c2c", 8, 21, 1350, 2800, 0.6f, 1.0f, 0.95f, "forest_floor", "mud", 0.15f, "rock"); d.SlopeMax = 34; d.MoistMin = 0.55f;
            d = B("tropical_forest", "Forêt tropicale", "forest", "#1f7a3c", 21, 34, 1700, 9000, 1.0f, 1.0f, 0.95f, "forest_floor", "mud", 0.20f, "rock"); d.SlopeMax = 40;
            d = B("taiga", "Taïga", "forest", "#4a6b5a", -5, 3, 300, 1100, 0.85f, 0.6f, 0.60f, "forest_floor", "tundra_soil", 0.35f, "rock"); d.SlopeMax = 36;
            d = B("boreal_forest", "Forêt boréale", "forest", "#3a6652", -2, 5, 480, 1400, 0.65f, 0.7f, 0.75f, "forest_floor", "dirt", 0.25f, "rock"); d.SlopeMax = 36; d.MoistMin = 0.42f;

            // ---------------------------------------------------------------- Milieux herbeux
            d = B("prairie", "Prairie", "grass", "#8fbf55", 5, 19, 380, 1000, 0.8f, 0.7f, 0.04f, "grass", "dry_grass", 0.25f, "rock"); d.SlopeMax = 22;
            d = B("temperate_plain", "Plaine tempérée", "grass", "#a3c96a", 6, 17, 480, 1250, 0.9f, 0.6f, 0.08f, "grass", "dirt", 0.12f, "rock"); d.SlopeMax = 9;
            d = B("savanna", "Savane", "grass", "#c7b85a", 19, 33, 450, 1350, 0.9f, 0.55f, 0.12f, "dry_grass", "desert_soil", 0.25f, "rock"); d.SlopeMax = 25;
            d = B("steppe", "Steppe", "grass", "#b9b77a", 0, 17, 220, 480, 0.8f, 0.4f, 0.01f, "dry_grass", "dirt", 0.30f, "rock"); d.SlopeMax = 26;
            d = B("alpine_meadow", "Prairie alpine", "grass", "#9cc08a", -1, 5.5f, 500, 3000, 0.8f, 0.55f, 0.02f, "grass", "gravel", 0.20f, "mountain_rock"); d.AltMin = 0.32f; d.AltMax = 0.82f; d.ElevMin = 400; d.SlopeMax = 33;
            d = B("moor", "Landes", "grass", "#8a9a5b", 4, 12, 800, 2200, 0.45f, 0.5f, 0.02f, "dry_grass", "dirt", 0.35f, "rock"); d.SlopeMax = 26; d.MoistMin = 0.38f; d.MoistMax = 0.78f; d.AltMin = 0.12f; d.AltMax = 0.55f;

            // ---------------------------------------------------------------- Milieux arides
            d = B("sand_desert", "Désert de sable", "arid", "#e6cf8f", 16, 40, 0, 160, 0.9f, 0.02f, 0f, "sand", "desert_soil", 0.12f, "rock"); d.SlopeMax = 20; d.DetailKind = "dunes"; d.Detail = 1.4f;
            d = B("rocky_desert", "Désert rocheux", "arid", "#b08d6a", 12, 40, 0, 240, 0.7f, 0.04f, 0f, "desert_soil", "gravel", 0.40f, "rock"); d.SlopeMin = 7; d.DetailKind = "rocky"; d.Detail = 1.5f;
            d = B("arid_desert", "Désert aride", "arid", "#cfae7c", 10, 40, 0, 200, 0.6f, 0.03f, 0f, "desert_soil", "gravel", 0.30f, "rock"); d.SlopeMax = 10;
            d = B("semi_desert", "Région semi-désertique", "arid", "#c9b27f", 10, 34, 170, 420, 0.8f, 0.2f, 0.01f, "desert_soil", "dry_grass", 0.35f, "rock"); d.SlopeMax = 30;
            d = B("canyon", "Canyon", "arid", "#b5673f", 8, 36, 0, 330, 0.3f, 0.06f, 0f, "desert_soil", "gravel", 0.30f, "rock"); d.SlopeMin = 24; d.DetailKind = "rocky"; d.Detail = 1.6f;
            d = B("badlands", "Badlands", "arid", "#c0805a", 6, 34, 90, 340, 0.22f, 0.05f, 0f, "desert_soil", "dirt", 0.40f, "rock"); d.SlopeMin = 6; d.DetailKind = "rocky"; d.Detail = 1.3f;

            // ---------------------------------------------------------------- Montagne
            d = B("rocky_mountain", "Montagne rocheuse", "mountain", "#8c8880", -4, 11, 0, 20000, 0.8f, 0.15f, 0.03f, "mountain_rock", "gravel", 0.30f, "mountain_rock"); d.AltMin = 0.38f; d.ElevMin = 300; d.SlopeMin = 22; d.DetailKind = "rocky"; d.Detail = 1.6f;
            d = B("high_mountain", "Haute montagne", "mountain", "#77736f", -9, 3, 0, 20000, 0.9f, 0.05f, 0f, "mountain_rock", "gravel", 0.25f, "mountain_rock"); d.AltMin = 0.62f; d.ElevMin = 700; d.DetailKind = "rocky"; d.Detail = 1.8f;
            d = B("snowy_mountain", "Montagne enneigée", "mountain", "#e8eef5", -40, -3.5f, 0, 20000, 1.0f, 0f, 0f, "snow", "mountain_rock", 0.15f, "mountain_rock"); d.AltMin = 0.5f; d.Detail = 0.8f;
            d = B("alpine", "Région alpine", "mountain", "#a2ad94", -4, 2.5f, 0, 20000, 0.6f, 0.25f, 0f, "gravel", "grass", 0.40f, "mountain_rock"); d.AltMin = 0.45f; d.AltMax = 0.9f; d.ElevMin = 500; d.SlopeMax = 40; d.DetailKind = "rocky";
            d = B("glacial", "Région glaciaire", "mountain", "#cfe6f2", -60, -8, 0, 20000, 1.0f, 0f, 0f, "ice", "snow", 0.40f, "mountain_rock"); d.SlopeMax = 30; d.Detail = 0.5f;
            d = B("mountain_plateau", "Plateau montagneux", "mountain", "#9a9c7c", -3, 9, 0, 20000, 0.6f, 0.35f, 0.02f, "dry_grass", "gravel", 0.35f, "mountain_rock"); d.AltMin = 0.33f; d.AltMax = 0.86f; d.ElevMin = 350; d.SlopeMax = 9;

            // ---------------------------------------------------------------- Milieux froids
            d = B("tundra", "Toundra", "cold", "#a9a98a", -8, 0, 150, 750, 0.8f, 0.35f, 0f, "tundra_soil", "gravel", 0.25f, "rock"); d.SlopeMax = 26; d.DetailKind = "hummocks";
            d = B("arctic_tundra", "Toundra arctique", "cold", "#c2c4b2", -15, -7, 0, 460, 0.8f, 0.15f, 0f, "tundra_soil", "snow", 0.35f, "rock"); d.SlopeMax = 26; d.DetailKind = "hummocks";
            d = B("snowfield", "Région enneigée", "cold", "#f1f5f9", -60, -9, 0, 20000, 0.8f, 0f, 0f, "snow", "ice", 0.10f, "rock"); d.SlopeMax = 30; d.AltMax = 0.55f; d.Detail = 0.5f;
            d = B("periglacial", "Région périglaciaire", "cold", "#b4b8a6", -6, -1, 0, 20000, 0.45f, 0.2f, 0f, "gravel", "tundra_soil", 0.45f, "rock"); d.SlopeMax = 16; d.MoistMin = 0.45f; d.DetailKind = "hummocks";

            // ---------------------------------------------------------------- Milieux humides
            d = B("marsh", "Marécage", "wet", "#5f7f5a", 4, 32, 0, 20000, 0.8f, 0.8f, 0.25f, "mud", "grass", 0.35f, "dirt"); d.MoistMin = 0.8f; d.SlopeMax = 3.5f; d.WaterMax = 190; d.AltMax = 0.25f; d.Detail = 0.4f;
            d = B("wetland", "Zone humide", "wet", "#74936b", 2, 32, 0, 20000, 0.6f, 0.75f, 0.10f, "grass", "mud", 0.45f, "dirt"); d.MoistMin = 0.7f; d.SlopeMax = 5f; d.WaterMax = 270; d.AltMax = 0.35f; d.Detail = 0.5f;
            d = B("peat_bog", "Tourbière", "wet", "#6b6a4c", -2, 9, 420, 20000, 0.6f, 0.55f, 0.03f, "mud", "tundra_soil", 0.40f, "dirt"); d.MoistMin = 0.72f; d.SlopeMax = 4f; d.Detail = 0.5f; d.DetailKind = "hummocks";
            d = B("mangrove", "Mangrove", "wet", "#3f6b55", 20, 36, 0, 20000, 0.45f, 0.9f, 0.70f, "mud", "sand", 0.20f, "dirt"); d.SlopeMax = 3f; d.CoastMax = 150; d.ElevMax = 1.7f; d.MoistMin = 0.6f; d.Detail = 0.3f;
            d = B("floodplain", "Plaine inondable", "wet", "#86a96c", 3, 34, 0, 20000, 0.7f, 0.7f, 0.12f, "grass", "mud", 0.30f, "dirt"); d.MoistMin = 0.6f; d.SlopeMax = 2.6f; d.WaterMax = 210; d.Detail = 0.4f;

            // ---------------------------------------------------------------- Littoral et caractéristiques locales
            // Leur aptitude est calculée par des règles géomorphologiques (BiomeStage.Features) ; les plages ci-dessous ne servent que de description.
            d = B("sand_beach", "Plage de sable", "coast", "#efe1a8", -5, 40, 0, 20000, 1f, 0.02f, 0f, "sand", "", 0f, "rock"); d.Local = true; d.Detail = 0.3f;
            d = B("rocky_beach", "Plage rocheuse", "coast", "#a8a294", -30, 40, 0, 20000, 1f, 0.02f, 0f, "gravel", "rock", 0.35f, "rock"); d.Local = true; d.DetailKind = "rocky";
            d = B("steep_coast", "Côte escarpée", "coast", "#8a8478", -30, 40, 0, 20000, 1f, 0.1f, 0f, "rock", "grass", 0.25f, "rock"); d.Local = true; d.DetailKind = "rocky";
            d = B("cliffs", "Falaises", "coast", "#6f6a62", -60, 60, 0, 20000, 1f, 0f, 0f, "rock", "", 0f, "rock"); d.Local = true; d.DetailKind = "rocky"; d.Detail = 1.8f;
            d = B("coastal_dunes", "Dunes côtières", "coast", "#e2d39a", 2, 40, 0, 20000, 1f, 0.2f, 0f, "sand", "dry_grass", 0.30f, "sand"); d.Local = true; d.DetailKind = "dunes";
            d = B("estuary", "Estuaire", "coast", "#8fa58f", -5, 40, 0, 20000, 1f, 0.5f, 0.02f, "mud", "sand", 0.40f, "dirt"); d.Local = true; d.Detail = 0.3f;
            d = B("rock_face", "Paroi rocheuse", "mountain", "#77706a", -60, 60, 0, 20000, 1f, 0f, 0f, "mountain_rock", "", 0f, "mountain_rock"); d.Local = true; d.DetailKind = "rocky"; d.Detail = 2f;
            d = B("scree", "Éboulis", "mountain", "#9d968c", -60, 60, 0, 20000, 1f, 0.03f, 0f, "gravel", "rock", 0.25f, "rock"); d.Local = true; d.DetailKind = "rocky";
            d = B("riverbank", "Berge", "wet", "#9aa07a", -10, 40, 0, 20000, 1f, 0.5f, 0.05f, "gravel", "mud", 0.45f, "dirt"); d.Local = true; d.Detail = 0.4f;
        }
    }
}
