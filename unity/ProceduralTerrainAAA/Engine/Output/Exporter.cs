using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace TerrainEngine
{
    /// <summary>
    /// Échantillonnage du monde à la résolution des tuiles de sortie. La simulation tourne sur une grille N × N ; une
    /// tuile peut être plus fine. La hauteur est alors interpolée (bicubique) et complétée par les longueurs d'onde que
    /// la grille de simulation ne pouvait pas porter. Ce complément est une fonction des coordonnées du monde : deux
    /// tuiles voisines obtiennent exactement les mêmes valeurs sur leur bord commun, donc aucune fissure.
    /// </summary>
    public sealed class TerrainSampler
    {
        private readonly World _w;
        private readonly int _seed;
        public readonly float MinHeight, MaxHeight;

        public TerrainSampler(World w)
        {
            _w = w;
            _seed = Hash.Seed(w.Config.Seed, "tile-detail");
            float min, max;
            w.Final.MinMax(out min, out max);
            // Marge : le détail fin ajouté aux tuiles peut dépasser légèrement les extrêmes de la simulation.
            MinHeight = (float)Math.Floor(min - 3f);
            MaxHeight = (float)Math.Ceiling(max + 6f);
        }

        /// <summary>Hauteur (m) en un point du monde, pour une tuile dont les cellules mesurent <paramref name="tileCell"/> mètres.</summary>
        public float Height(float x, float y, float tileCell)
        {
            World w = _w;
            float gx = x / w.Cell, gy = y / w.Cell;
            float h = w.Final.SampleCubic(gx, gy);
            if (tileCell >= w.Cell * 0.75f) return h;
            float amp = w.DetailAmp.SampleGrid(gx, gy);
            if (amp <= 0.001f) return h;
            // Spectre du micro-relief : octaves à partir de la « taille des détails ». La grille de simulation porte
            // celles d'au moins 5 cellules ; on ajoute ici les plus fines, jusqu'à la limite de la tuile (2 cellules).
            float lambda = Math.Max(1f, w.Config.Detail.Wavelength);
            float limit = 5f * w.Cell;
            float sum = 0f, a = 1f;
            for (int o = 0; o < 10 && lambda >= 2f * tileCell; o++)
            {
                if (lambda < limit) sum += a * Noise.Perlin(x / lambda, y / lambda, _seed + o * 101);
                lambda *= 0.5f;
                a *= 0.6f;
            }
            return h + amp * sum;
        }

        /// <summary>
        /// Hauteurs normalisées 0..1 (entre <see cref="MinHeight"/> et <see cref="MaxHeight"/>) d'une tuile, ligne par ligne
        /// du sud vers le nord : le format attendu par TerrainData.SetHeights (indices [y, x]).
        /// </summary>
        public float[,] TileHeights(int tileX, int tileY, int tiles, int resolution)
        {
            var result = new float[resolution, resolution];
            float tileSize = _w.Size / tiles;
            float cell = tileSize / (resolution - 1);
            float range = MaxHeight - MinHeight;
            Parallel.For(0, resolution, y =>
            {
                float py = Math.Min(_w.Size, tileY * tileSize + y * cell);
                for (int x = 0; x < resolution; x++)
                {
                    float px = Math.Min(_w.Size, tileX * tileSize + x * cell);
                    result[y, x] = MathU.Clamp01((Height(px, py, cell) - MinHeight) / range);
                }
            });
            return result;
        }

        /// <summary>Poids des matériaux d'une tuile : [y, x, couche], somme = 1 (format de TerrainData.SetAlphamaps).</summary>
        public float[,,] TileSplat(int tileX, int tileY, int tiles, int resolution, List<int> layers)
        {
            var result = new float[resolution, resolution, layers.Count];
            float tileSize = _w.Size / tiles;
            World w = _w;
            Parallel.For(0, resolution, y =>
            {
                // Les alphamaps de Unity sont centrées sur les cellules.
                float py = tileY * tileSize + (y + 0.5f) / resolution * tileSize;
                for (int x = 0; x < resolution; x++)
                {
                    float px = tileX * tileSize + (x + 0.5f) / resolution * tileSize;
                    float gx = px / w.Cell, gy = py / w.Cell;
                    float sum = 0f;
                    for (int l = 0; l < layers.Count; l++)
                    {
                        float v = w.MaterialWeights[layers[l]].SampleGrid(gx, gy);
                        result[y, x, l] = v;
                        sum += v;
                    }
                    if (sum <= 1e-5f) { result[y, x, 0] = 1f; continue; }
                    for (int l = 0; l < layers.Count; l++) result[y, x, l] /= sum;
                }
            });
            return result;
        }
    }

    /// <summary>Formats d'échange produits par le moteur : heightmap RAW 16 bits, cartes PNG, métadonnées JSON.</summary>
    public static class Exporter
    {
        /// <summary>Heightmap RAW 16 bits little-endian, première ligne au sud : importable directement comme terrain Unity.</summary>
        public static byte[] HeightRaw16(World w, out float minHeight, out float maxHeight)
        {
            var sampler = new TerrainSampler(w);
            minHeight = sampler.MinHeight;
            maxHeight = sampler.MaxHeight;
            int n = w.N;
            var bytes = new byte[n * n * 2];
            float range = maxHeight - minHeight;
            for (int i = 0; i < n * n; i++)
            {
                int v = (int)(MathU.Clamp01((w.Final.D[i] - minHeight) / range) * 65535f + 0.5f);
                bytes[i * 2] = (byte)(v & 0xFF);
                bytes[i * 2 + 1] = (byte)(v >> 8);
            }
            return bytes;
        }

        /// <summary>Masque 0..1 en PNG niveaux de gris (nord en haut).</summary>
        public static byte[] MaskPng(Field f, float lo = 0f, float hi = 1f)
        {
            var img = new Image(f.W, f.H);
            for (int y = 0; y < f.H; y++)
            for (int x = 0; x < f.W; x++)
            {
                float v = (f.D[y * f.W + x] - lo) / Math.Max(1e-6f, hi - lo);
                img.Set(x, f.H - 1 - y, v, v, v);
            }
            return img.ToPng();
        }

        /// <summary>Carte d'indices : le canal rouge porte l'indice (0 = aucun / mer), le reste la couleur de légende.</summary>
        public static byte[] IndexPng(World w, bool features)
        {
            int n = w.N;
            var img = new Image(n, n);
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                int i = y * n + x;
                int id = features ? w.FeatureMap[i] : (w.BiomeMap[i] == BiomeStage.None ? 0 : w.BiomeMap[i] + 1);
                int o = ((n - 1 - y) * n + x) * 4;
                img.Rgba[o] = (byte)id;
                img.Rgba[o + 1] = (byte)id;
                img.Rgba[o + 2] = (byte)id;
                img.Rgba[o + 3] = 255;
            }
            return img.ToPng();
        }

        private static List<object> Floats(float[] values, int decimals = 2)
        {
            var l = new List<object>(values.Length);
            foreach (float v in values) l.Add(Math.Round(v, decimals));
            return l;
        }

        /// <summary>
        /// Métadonnées complètes d'une génération : configuration (pour la reproduire à l'identique), statistiques,
        /// diagnostics, régions, rivières, lacs, légendes des biomes et des matériaux.
        /// </summary>
        public static Dictionary<string, object> Metadata(World w, bool includeGeometry = true)
        {
            var sampler = new TerrainSampler(w);
            var meta = new Dictionary<string, object>
            {
                { "engine", "TerrainEngine 2.0" },
                { "profile", w.Config.Profile },
                { "seed", (double)w.Config.Seed },
                { "size", (double)w.Size },
                { "resolution", (double)w.N },
                { "heightRange", new List<object> { (double)sampler.MinHeight, (double)sampler.MaxHeight } },
                { "seaLevel", 0.0 },
                { "stats", w.Stats },
                { "config", JsonMapper.ToJson(w.Config) }
            };

            var diags = new List<object>();
            foreach (Diagnostic d in w.Diagnostics)
                diags.Add(new Dictionary<string, object> { { "level", d.Level.ToString().ToLowerInvariant() }, { "code", d.Code }, { "message", d.Message } });
            meta["diagnostics"] = diags;

            var regions = new List<object>();
            foreach (Region r in w.Regions)
                regions.Add(new Dictionary<string, object>
                {
                    { "name", r.Name }, { "kind", r.Kind.ToString() }, { "x", Math.Round(r.X, 1) }, { "y", Math.Round(r.Y, 1) },
                    { "radiusX", Math.Round(r.Rx, 1) }, { "radiusY", Math.Round(r.Ry, 1) }, { "angle", Math.Round(Math.Atan2(r.Sin, r.Cos) * MathU.Rad2Deg, 1) },
                    { "height", Math.Round(r.Height, 1) }
                });
            meta["regions"] = regions;

            var biomes = new List<object>();
            for (int b = 0; b < w.BiomeTable.Count; b++)
            {
                if (w.BiomeWeights[b] == null) continue;
                BiomeDef d = w.BiomeTable[b];
                biomes.Add(new Dictionary<string, object> { { "index", (double)(b + 1) }, { "id", d.Id }, { "name", d.Name }, { "family", d.Family }, { "color", d.Color } });
            }
            meta["biomes"] = biomes;
            var features = new List<object>();
            for (int f = 0; f < w.FeatureTable.Count; f++)
            {
                if (w.FeatureWeights[f] == null) continue;
                BiomeDef d = w.FeatureTable[f];
                features.Add(new Dictionary<string, object> { { "index", (double)(f + 1) }, { "id", d.Id }, { "name", d.Name }, { "color", d.Color } });
            }
            meta["features"] = features;
            var materials = new List<object>();
            for (int m = 0; m < w.MaterialTable.Count; m++)
            {
                if (w.MaterialWeights[m] == null) continue;
                MaterialDef d = w.MaterialTable[m];
                materials.Add(new Dictionary<string, object> { { "id", d.Id }, { "name", d.Name }, { "color", d.Color } });
            }
            meta["materials"] = materials;

            var rivers = new List<object>();
            foreach (River r in w.Rivers)
            {
                var o = new Dictionary<string, object>
                {
                    { "id", (double)r.Id }, { "order", (double)r.Order }, { "length", Math.Round(r.Length) }, { "mouth", r.Mouth },
                    { "discharge", Math.Round(r.Discharge, 5) }, { "sourceElevation", Math.Round(r.SourceElevation, 1) },
                    { "width", Math.Round(r.Width[r.Width.Length - 1], 1) }, { "manual", r.Manual }
                };
                if (includeGeometry)
                {
                    o["points"] = Floats(r.Points, 1);
                    o["surface"] = Floats(r.Surface);
                    o["widths"] = Floats(r.Width, 1);
                }
                rivers.Add(o);
            }
            meta["rivers"] = rivers;
            var lakes = new List<object>();
            foreach (Lake l in w.Lakes)
                lakes.Add(new Dictionary<string, object>
                {
                    { "id", (double)l.Id }, { "x", Math.Round(l.X, 1) }, { "y", Math.Round(l.Y, 1) }, { "level", Math.Round(l.Level, 2) },
                    { "area", Math.Round(l.Area) }, { "maxDepth", Math.Round(l.MaxDepth, 1) }, { "volume", Math.Round(l.Volume) }, { "hasOutlet", l.HasOutlet }
                });
            meta["lakes"] = lakes;
            return meta;
        }

        /// <summary>Résumé court (une ligne) d'une génération, pour les journaux et les messages de retour.</summary>
        public static string Summary(World w)
        {
            object biomeCount, land, total;
            w.Stats.TryGetValue("biomeCount", out biomeCount);
            w.Stats.TryGetValue("landPercent", out land);
            w.Stats.TryGetValue("totalMs", out total);
            return w.N + "×" + w.N + ", " + land + " % de terres, " + biomeCount + " biomes, " + w.Rivers.Count + " rivières, " + w.Lakes.Count + " lacs, " + total + " ms";
        }
    }
}
