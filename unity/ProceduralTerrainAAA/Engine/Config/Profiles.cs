using System;
using System.Collections.Generic;

namespace TerrainEngine
{
    /// <summary>
    /// Profils de génération prêts à l'emploi. Un profil n'est pas un jeu de couleurs : c'est une configuration complète
    /// (type de carte, climat, organisation des régions, préférences de biomes, réglages d'érosion et d'eau).
    /// Pour en ajouter un : <c>Profiles.Register(id, nom, description, () => configuration)</c>.
    /// </summary>
    public static class Profiles
    {
        public sealed class Info
        {
            public string Id, Name, Description;
            public Func<WorldConfig> Build;
        }

        private static readonly List<Info> List = new List<Info>();

        public static IReadOnlyList<Info> All { get { return List; } }

        public static IEnumerable<string> Ids
        {
            get { foreach (Info i in List) yield return i.Id; }
        }

        public static void Register(string id, string name, string description, Func<WorldConfig> build)
        {
            List.RemoveAll(i => string.Equals(i.Id, id, StringComparison.OrdinalIgnoreCase));
            List.Add(new Info { Id = id, Name = name, Description = description, Build = build });
        }

        public static bool Exists(string id)
        {
            foreach (Info i in List) if (string.Equals(i.Id, id, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public static WorldConfig Create(string id)
        {
            foreach (Info i in List)
                if (string.Equals(i.Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    WorldConfig c = i.Build();
                    c.Profile = i.Id;
                    return c;
                }
            throw new ArgumentException("Profil inconnu : " + id);
        }

        private static RegionSpec R(string name, RegionKind kind, string placement, float size, float aspect = 1f, float elevation = 0f)
        {
            return new RegionSpec { Name = name, Kind = kind, Placement = placement, Size = size, Aspect = aspect, Elevation = elevation };
        }

        private static RegionSpec At(this RegionSpec r, float x, float y, float angle = -1f)
        {
            r.X = x;
            r.Y = y;
            r.Angle = angle;
            return r;
        }

        private static RegionSpec With(this RegionSpec r, int count = 1, float relief = 1f, float temperature = 0f, float moisture = 1f, float rivers = 1f, float lakes = 1f, float softness = 0.5f)
        {
            r.Count = count;
            r.Relief = relief;
            r.Temperature = temperature;
            r.Moisture = moisture;
            r.Rivers = rivers;
            r.Lakes = lakes;
            r.Softness = softness;
            return r;
        }

        private static RegionSpec Prefer(this RegionSpec r, params object[] pairs)
        {
            for (int i = 0; i + 1 < pairs.Length; i += 2) r.Biomes[(string)pairs[i]] = Convert.ToSingle(pairs[i + 1]);
            return r;
        }

        static Profiles()
        {
            Register("mountain_island", "Île montagneuse", "Île tempérée dominée par un massif central, entouré de collines boisées, de plaines, de plages et de côtes à falaises.", () =>
            {
                var c = new WorldConfig();
                c.Map.Kind = MapKind.Island; c.Map.Size = 6000f; c.Map.MaxElevation = 950f; c.Map.LandCoverage = 0.52f; c.Map.CoastComplexity = 0.55f;
                c.Climate.Temperature = 12.5f; c.Climate.Rainfall = 1.1f; c.Climate.WindDirection = 270f;
                c.Relief.CliffCoast = 0.38f;
                c.Biomes.Weights["temperate_forest"] = 1.5f;
                c.Regions.Add(R("Massif central", RegionKind.Massif, "center", 0.19f, 0.82f, 1f));
                c.Regions.Add(R("Chaîne secondaire", RegionKind.Range, "near:Massif central", 0.13f, 0.36f, 0.55f));
                c.Regions.Add(R("Contreforts", RegionKind.Hills, "around:Massif central", 0.12f).With(count: 3, relief: 1.15f).Prefer("forest", 1.5f));
                c.Regions.Add(R("Grande plaine", RegionKind.Plain, "auto", 0.17f).Prefer("temperate_plain", 2f, "prairie", 1.6f, "forest", 0.45f));
                c.Regions.Add(R("Plaine côtière", RegionKind.Plain, "coast", 0.13f).Prefer("temperate_plain", 1.6f, "prairie", 1.5f, "forest", 0.6f));
                c.Regions.Add(R("Collines boisées", RegionKind.Hills, "auto", 0.13f).Prefer("forest", 1.8f));
                c.Regions.Add(R("Chaos rocheux", RegionKind.RockField, "near:Massif central", 0.07f));
                c.Regions.Add(R("Cuvette", RegionKind.Basin, "auto", 0.07f).With(lakes: 2.5f));
                c.Regions.Add(R("Marais", RegionKind.Wetland, "coast", 0.06f).With(moisture: 1.3f));
                return c;
            });

            Register("tropical_island", "Île tropicale", "Île volcanique chaude et humide : cône central, jungle, mangroves, longues plages de sable.", () =>
            {
                var c = new WorldConfig();
                c.Map.Kind = MapKind.Island; c.Map.Size = 5000f; c.Map.MaxElevation = 640f; c.Map.LandCoverage = 0.5f; c.Map.CoastComplexity = 0.45f;
                c.Climate.Temperature = 26.5f; c.Climate.Rainfall = 1.9f; c.Climate.LatitudeGradient = 0.5f; c.Climate.WindDirection = 90f;
                c.Relief.CliffCoast = 0.18f; c.Relief.BeachWidth = 85f; c.Relief.ShelfWidth = 600f;
                c.Erosion.Strength = 0.6f;
                c.Regions.Add(R("Volcan", RegionKind.Volcano, "center", 0.17f, 1f, 1f));
                c.Regions.Add(R("Crêtes", RegionKind.Range, "near:Volcan", 0.12f, 0.4f, 0.5f));
                c.Regions.Add(R("Collines de jungle", RegionKind.Hills, "around:Volcan", 0.12f).With(count: 2).Prefer("tropical_forest", 1.6f));
                c.Regions.Add(R("Plaine littorale", RegionKind.Plain, "coast", 0.14f).With(moisture: 0.6f).Prefer("savanna", 1.6f));
                c.Regions.Add(R("Mangrove", RegionKind.Wetland, "coast", 0.07f).With(moisture: 1.3f).Prefer("mangrove", 2.5f));
                c.Regions.Add(R("Lagune", RegionKind.Basin, "coast", 0.05f).With(lakes: 2f));
                return c;
            });

            Register("archipelago", "Archipel", "Chapelet d'îles de tailles variées : une île principale montagneuse, des îlots à pitons, des plaines basses.", () =>
            {
                var c = new WorldConfig();
                c.Map.Kind = MapKind.Archipelago; c.Map.Size = 6000f; c.Map.MaxElevation = 560f; c.Map.LandCoverage = 0.3f; c.Map.IslandCount = 7; c.Map.CoastComplexity = 0.6f;
                c.Climate.Temperature = 17f; c.Climate.Rainfall = 1.15f;
                c.Relief.CliffCoast = 0.45f; c.Relief.ShelfWidth = 300f;
                c.Hydrology.LakeAmount = 0.3f;
                c.Regions.Add(R("Massif principal", RegionKind.Massif, "inland", 0.09f, 0.8f, 1f));
                c.Regions.Add(R("Piton", RegionKind.Peak, "auto", 0.055f, 1f, 0.6f).With(count: 3));
                c.Regions.Add(R("Collines", RegionKind.Hills, "auto", 0.08f).With(count: 3).Prefer("forest", 1.4f));
                c.Regions.Add(R("Plaine basse", RegionKind.Plain, "coast", 0.08f).With(count: 2));
                return c;
            });

            Register("forest_valley", "Vallée forestière", "Large vallée boisée encadrée par deux chaînes de montagnes, parcourue par une rivière et ses affluents.", () =>
            {
                var c = new WorldConfig();
                c.Map.Kind = MapKind.Inland; c.Map.Size = 7000f; c.Map.MaxElevation = 1150f;
                c.Climate.Temperature = 10.5f; c.Climate.Rainfall = 1.05f; c.Climate.WindDirection = 250f; c.Climate.RainShadow = 0.4f;
                c.Relief.MeanElevation = 120f;
                c.Biomes.ForestAmount = 1.6f;
                c.Hydrology.WaterAmount = 0.6f; c.Hydrology.Meander = 0.7f;
                c.Regions.Add(R("Chaîne ouest", RegionKind.Range, "auto", 0.46f, 0.3f, 1f).At(0.13f, 0.5f, 90f));
                c.Regions.Add(R("Chaîne est", RegionKind.Range, "auto", 0.46f, 0.3f, 0.86f).At(0.87f, 0.5f, 90f));
                c.Regions.Add(R("Grande vallée", RegionKind.Valley, "auto", 0.52f, 0.3f, 60f).At(0.5f, 0.5f, 90f).With(rivers: 1.6f));
                c.Regions.Add(R("Coteaux", RegionKind.Hills, "auto", 0.14f).With(count: 3).Prefer("forest", 1.6f));
                c.Regions.Add(R("Fond de vallée", RegionKind.Plain, "center", 0.16f, 0.6f, 55f).Prefer("temperate_plain", 1.5f, "floodplain", 1.6f));
                c.Regions.Add(R("Cuvette du lac", RegionKind.Basin, "center", 0.07f).With(lakes: 3f));
                return c;
            });

            Register("mountain_range", "Chaîne de montagnes", "Grande chaîne aux arêtes vives traversant la carte, avec ses chaînons, son piémont et ses plaines d'avant-pays.", () =>
            {
                var c = new WorldConfig();
                c.Map.Kind = MapKind.Inland; c.Map.Size = 12000f; c.Map.MaxElevation = 1700f;
                c.Climate.Temperature = 8f; c.Climate.Rainfall = 1.1f; c.Climate.RainShadow = 0.75f;
                c.Relief.MeanElevation = 180f; c.Relief.PeakSharpness = 0.7f;
                c.Erosion.Strength = 0.6f;
                c.Regions.Add(R("Chaîne principale", RegionKind.Range, "auto", 0.5f, 0.36f, 1f).At(0.5f, 0.5f, 22f));
                c.Regions.Add(R("Chaînon", RegionKind.Range, "near:Chaîne principale", 0.2f, 0.32f, 0.6f).With(count: 2));
                c.Regions.Add(R("Piémont", RegionKind.Hills, "around:Chaîne principale", 0.15f).With(count: 3).Prefer("forest", 1.4f));
                c.Regions.Add(R("Avant-pays", RegionKind.Plain, "edge", 0.2f).With(count: 2).Prefer("grass", 1.4f));
                c.Regions.Add(R("Haut plateau", RegionKind.Plateau, "near:Chaîne principale", 0.1f));
                c.Regions.Add(R("Cuvette", RegionKind.Basin, "auto", 0.07f).With(lakes: 2.5f));
                return c;
            });

            Register("desert", "Région désertique", "Désert chaud : grand erg de dunes, hamada rocailleuse, canyons, badlands et une oasis.", () =>
            {
                var c = new WorldConfig();
                c.Map.Kind = MapKind.Inland; c.Map.Size = 5000f; c.Map.MaxElevation = 540f;
                c.Climate.Temperature = 27f; c.Climate.Rainfall = 0.15f; c.Climate.RainShadow = 0.3f; c.Climate.Variation = 0.25f;
                c.Relief.MeanElevation = 60f;
                c.Erosion.Strength = 0.35f; c.Erosion.FluvialStrength = 0.6f;
                c.Hydrology.WaterAmount = 0.25f;
                c.Regions.Add(R("Grand erg", RegionKind.Dunes, "center", 0.27f, 0.8f).Prefer("sand_desert", 2.5f));
                c.Regions.Add(R("Petit erg", RegionKind.Dunes, "auto", 0.13f).Prefer("sand_desert", 2.5f));
                c.Regions.Add(R("Hamada", RegionKind.Plateau, "auto", 0.18f).Prefer("arid_desert", 2f, "rocky_desert", 1.6f));
                c.Regions.Add(R("Canyons", RegionKind.Canyons, "auto", 0.17f).Prefer("canyon", 5f, "rocky_desert", 1.5f));
                c.Regions.Add(R("Badlands", RegionKind.Badlands, "auto", 0.12f).Prefer("badlands", 8f));
                c.Regions.Add(R("Chaos de blocs", RegionKind.RockField, "auto", 0.08f).Prefer("rocky_desert", 2f));
                c.Regions.Add(R("Djebel", RegionKind.Range, "edge", 0.24f, 0.3f, 1f).Prefer("rocky_desert", 2f));
                c.Regions.Add(R("Oasis", RegionKind.Basin, "auto", 0.05f).With(moisture: 4f, lakes: 4f, rivers: 3f).Prefer("savanna", 2f, "wet", 2f));
                return c;
            });

            Register("alpine", "Environnement alpin", "Haute montagne froide : massif englacé, vallées en auge, alpages, lacs d'altitude et forêts de conifères en fond de vallée.", () =>
            {
                var c = new WorldConfig();
                c.Map.Kind = MapKind.Inland; c.Map.Size = 14000f; c.Map.MaxElevation = 2400f;
                c.Climate.Temperature = 6f; c.Climate.Rainfall = 1.45f; c.Climate.RainShadow = 0.5f;
                c.Relief.MeanElevation = 420f; c.Relief.PeakSharpness = 0.8f; c.Relief.ValleyDepth = 0.7f; c.Relief.Steepness = 0.65f;
                c.Erosion.Strength = 0.65f;
                c.Hydrology.LakeAmount = 0.65f;
                c.Regions.Add(R("Massif", RegionKind.Massif, "center", 0.27f, 0.85f, 1f));
                c.Regions.Add(R("Chaîne", RegionKind.Range, "near:Massif", 0.22f, 0.3f, 0.8f).With(count: 2));
                c.Regions.Add(R("Grande vallée", RegionKind.Valley, "auto", 0.4f, 0.22f, 380f).At(0.5f, 0.2f, 8f).With(rivers: 1.5f));
                c.Regions.Add(R("Alpage", RegionKind.Plateau, "near:Massif", 0.09f, 1f, 1300f).Prefer("alpine_meadow", 2.5f));
                c.Regions.Add(R("Versants boisés", RegionKind.Hills, "edge", 0.15f).With(count: 3).Prefer("conifer_forest", 1.8f));
                c.Regions.Add(R("Lac d'altitude", RegionKind.Basin, "near:Massif", 0.06f, 1f, 900f).With(lakes: 4f));
                return c;
            });

            Register("great_plain", "Grande plaine", "Vaste plaine ouverte aux ondulations douces : prairies, rivières à méandres, bosquets, zones humides.", () =>
            {
                var c = new WorldConfig();
                c.Map.Kind = MapKind.Inland; c.Map.Size = 6000f; c.Map.MaxElevation = 170f;
                c.Climate.Temperature = 11f; c.Climate.Rainfall = 0.78f; c.Climate.RainShadow = 0.2f; c.Climate.Variation = 0.6f;
                c.Relief.MeanElevation = 45f; c.Relief.Roughness = 0.3f;
                c.Erosion.Strength = 0.35f;
                c.Hydrology.Meander = 0.9f; c.Hydrology.Floodplain = 0.8f; c.Hydrology.WaterAmount = 0.6f;
                c.Biomes.ForestAmount = 0.6f;
                c.Regions.Add(R("Grande plaine", RegionKind.Plain, "center", 0.46f).Prefer("prairie", 1.6f, "temperate_plain", 1.6f, "steppe", 1.2f));
                c.Regions.Add(R("Coteaux", RegionKind.Hills, "edge", 0.15f).With(count: 2, relief: 1.2f).Prefer("forest", 1.6f));
                c.Regions.Add(R("Butte", RegionKind.Plateau, "auto", 0.06f, 1f, 130f));
                c.Regions.Add(R("Marais", RegionKind.Wetland, "auto", 0.08f).With(moisture: 1.5f, lakes: 2f));
                c.Regions.Add(R("Cuvette", RegionKind.Basin, "auto", 0.07f).With(lakes: 3f));
                return c;
            });

            Register("temperate_world", "Monde tempéré", "Grande région côtière variée : chaîne intérieure, collines, plaines agricoles, plateau, marais littoral et dunes.", () =>
            {
                var c = new WorldConfig();
                c.Map.Kind = MapKind.Coastal; c.Map.Size = 10000f; c.Map.MaxElevation = 1250f; c.Map.LandCoverage = 0.7f; c.Map.SeaSide = 200f; c.Map.CoastComplexity = 0.6f;
                c.Climate.Temperature = 11f; c.Climate.Rainfall = 1f; c.Climate.WindDirection = 215f; c.Climate.LatitudeGradient = 5f;
                c.Regions.Add(R("Chaîne intérieure", RegionKind.Range, "inland", 0.3f, 0.3f, 1f));
                c.Regions.Add(R("Collines", RegionKind.Hills, "auto", 0.14f).With(count: 3).Prefer("forest", 1.5f));
                c.Regions.Add(R("Plaine", RegionKind.Plain, "auto", 0.17f).With(count: 2).Prefer("temperate_plain", 1.6f, "prairie", 1.4f));
                c.Regions.Add(R("Plateau", RegionKind.Plateau, "inland", 0.12f).Prefer("moor", 2.5f));
                c.Regions.Add(R("Marais littoral", RegionKind.Wetland, "coast", 0.07f).With(moisture: 1.4f));
                c.Regions.Add(R("Dunes littorales", RegionKind.Dunes, "coast", 0.06f, 0.4f));
                c.Regions.Add(R("Cuvette", RegionKind.Basin, "auto", 0.07f).With(count: 2, lakes: 2.5f));
                return c;
            });

            Register("canyonlands", "Pays de canyons", "Plateaux semi-arides entaillés de gorges profondes, mesas, badlands et rares rivières encaissées.", () =>
            {
                var c = new WorldConfig();
                c.Map.Kind = MapKind.Inland; c.Map.Size = 5000f; c.Map.MaxElevation = 760f;
                c.Climate.Temperature = 19f; c.Climate.Rainfall = 0.36f; c.Climate.RainShadow = 0.4f;
                c.Relief.MeanElevation = 90f; c.Relief.Steepness = 0.8f;
                c.Erosion.Strength = 0.45f; c.Erosion.ThermalStrength = 0.25f;
                c.Hydrology.WaterAmount = 0.35f;
                c.Regions.Add(R("Grand canyon", RegionKind.Canyons, "center", 0.34f).Prefer("canyon", 5f, "semi_desert", 1.4f));
                c.Regions.Add(R("Mesa", RegionKind.Plateau, "auto", 0.11f).With(count: 3).Prefer("semi_desert", 1.6f, "steppe", 1.4f));
                c.Regions.Add(R("Badlands", RegionKind.Badlands, "auto", 0.13f).Prefer("badlands", 8f));
                c.Regions.Add(R("Sierra", RegionKind.Range, "edge", 0.26f, 0.3f, 1f));
                c.Regions.Add(R("Bassin", RegionKind.Basin, "auto", 0.07f).With(moisture: 2f, lakes: 2f));
                return c;
            });

            Register("arctic_coast", "Côte arctique", "Littoral froid très découpé : fjords, falaises, calotte glaciaire, toundra et tourbières.", () =>
            {
                var c = new WorldConfig();
                c.Map.Kind = MapKind.Coastal; c.Map.Size = 8000f; c.Map.MaxElevation = 1150f; c.Map.LandCoverage = 0.62f; c.Map.CoastComplexity = 0.95f; c.Map.SeaSide = 150f;
                c.Climate.Temperature = -3.5f; c.Climate.Rainfall = 0.8f; c.Climate.WindDirection = 160f; c.Climate.LatitudeGradient = 4f;
                c.Relief.CliffCoast = 0.75f; c.Relief.CliffHeight = 60f; c.Relief.BeachWidth = 30f;
                c.Erosion.Strength = 0.55f;
                c.Regions.Add(R("Massif englacé", RegionKind.Massif, "inland", 0.2f, 0.8f, 1f));
                c.Regions.Add(R("Chaîne côtière", RegionKind.Range, "coast", 0.24f, 0.3f, 0.6f));
                c.Regions.Add(R("Toundra", RegionKind.Plain, "auto", 0.17f).With(count: 2).Prefer("tundra", 1.5f));
                c.Regions.Add(R("Tourbières", RegionKind.Wetland, "auto", 0.08f, 1f, 12f).With(moisture: 1.5f, lakes: 2f).Prefer("peat_bog", 3f));
                c.Regions.Add(R("Collines", RegionKind.Hills, "auto", 0.12f).With(count: 2));
                return c;
            });
        }
    }
}
