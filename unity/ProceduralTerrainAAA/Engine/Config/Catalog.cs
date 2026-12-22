using System;
using System.Collections.Generic;

namespace TerrainEngine
{
    /// <summary>
    /// Description complète de ce que le moteur sait faire (profils, paramètres, biomes, matériaux, filtres, vues), en JSON.
    /// Le backend en garde une copie (backend/resources/terrain-catalog.json) pour construire le nœud de workflow ;
    /// un test vérifie que la copie est à jour.
    /// </summary>
    public static class Catalog
    {
        public const string Version = "2.0";

        public static Dictionary<string, object> Build()
        {
            var profiles = new List<object>();
            foreach (Profiles.Info p in Profiles.All)
            {
                WorldConfig c = p.Build();
                profiles.Add(new Dictionary<string, object>
                {
                    { "id", p.Id }, { "name", p.Name }, { "description", p.Description }, { "mapKind", c.Map.Kind.ToString() },
                    { "size", (double)c.Map.Size }, { "maxElevation", (double)c.Map.MaxElevation }
                });
            }
            var biomes = new List<object>();
            foreach (BiomeDef d in BiomeLibrary.All)
                biomes.Add(new Dictionary<string, object> { { "id", d.Id }, { "name", d.Name }, { "family", d.Family }, { "local", d.Local }, { "color", d.Color } });
            var materials = new List<object>();
            foreach (MaterialDef d in MaterialLibrary.All)
                materials.Add(new Dictionary<string, object> { { "id", d.Id }, { "name", d.Name }, { "color", d.Color } });
            var filters = new List<object>();
            foreach (string name in FilterLibrary.Names)
                filters.Add(new Dictionary<string, object> { { "id", name }, { "description", FilterLibrary.Descriptions[name] } });
            var views = new List<object>();
            foreach (string v in Views.Names) views.Add(new Dictionary<string, object> { { "id", v }, { "name", Views.Labels[v] } });
            var simple = new Dictionary<string, object>();
            foreach (var kv in ConfigResolver.SimpleKeys) simple[kv.Key] = kv.Value;

            return new Dictionary<string, object>
            {
                { "version", Version },
                { "profiles", profiles },
                { "simpleKeys", simple },
                { "parameters", ParamCatalog.ToJson() },
                { "biomes", biomes },
                { "materials", materials },
                { "filters", filters },
                { "views", views },
                { "regionKinds", new List<object>(Enum.GetNames(typeof(RegionKind))) },
                { "maskSources", new List<object> { "altitude", "slope", "curvature", "oceanDistance", "moisture", "temperature", "rainfall", "waterDistance", "flow", "erosion", "deposit", "snow", "biome", "region", "noise", "shape", "painted", "image", "constant" } },
                { "modifierTargets", new List<object> { "height", "erosion", "rainfall", "temperature", "detail", "vegetation", "biome:<id>", "material:<id>" } }
            };
        }
    }
}
