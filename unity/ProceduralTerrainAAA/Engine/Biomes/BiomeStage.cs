using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace TerrainEngine
{
    /// <summary>
    /// Étape 6 — Biomes. Chaque biome reçoit en chaque point une note d'aptitude : produit de ses conditions de climat
    /// (température, pluie), de sol (humidité), de terrain (altitude, pente), de voisinage (mer, eau douce), des préférences
    /// de la région et des poids fixés par l'utilisateur. Le mieux noté l'emporte. Les limites sont ensuite nettoyées
    /// (pas de confettis) et élargies en zones de transition. Les caractéristiques locales (plage, falaise, éboulis…) sont
    /// calculées à part, par des règles de forme du terrain, et se superposent au biome.
    /// </summary>
    public static class BiomeStage
    {
        public const byte None = 255;

        public static void Run(World w)
        {
            WorldConfig c = w.Config;
            BiomeSettings B = c.Biomes;
            int n = w.N;
            float cell = w.Cell;
            Field h = w.Height;
            int seed = Hash.Seed(c.Seed, "biomes");

            w.Slope = Algo.SlopeDegrees(h, cell);
            w.Curvature = Algo.Curvature(h, cell);
            w.Moisture = SoilMoisture(w);

            List<BiomeDef> all = BiomeLibrary.Resolve(c);
            var zonal = new List<BiomeDef>();
            var local = new List<BiomeDef>();
            foreach (BiomeDef d in all) (d.Local ? local : zonal).Add(d);
            if (zonal.Count > 250) zonal.RemoveRange(250, zonal.Count - 250);
            w.BiomeTable = zonal;
            w.FeatureTable = local;
            int nb = zonal.Count;

            // --- Poids globaux : fréquence naturelle, réglages de l'utilisateur, familles.
            float variety = MathU.Clamp01(B.Variety);
            var weight = new float[nb];
            for (int b = 0; b < nb; b++)
            {
                BiomeDef d = zonal[b];
                float prev = Math.Max(0.01f, d.Prevalence);
                float eff = MathU.Lerp((float)Math.Pow(prev, 2.4), (float)Math.Pow(prev, 0.2), variety);
                // Le poids d'un biome et celui de sa famille se cumulent : famille à 0 = toute la famille interdite.
                float user = 1f, own, fam;
                if (B.Weights.TryGetValue(d.Id, out own)) user *= own;
                if (B.Weights.TryGetValue(d.Family, out fam)) user *= fam;
                if (d.Family == "forest") user *= Math.Max(0f, B.ForestAmount);
                weight[b] = eff * Math.Max(0f, user);
            }

            // --- Préférences des régions et modificateurs par masque.
            var biasRegions = new List<int>();
            var biasMul = new List<float[]>();
            for (int r = 0; r < w.Regions.Count; r++)
            {
                Dictionary<string, float> prefs = w.Regions[r].Spec.Biomes;
                if (prefs == null || prefs.Count == 0) continue;
                var mul = new float[nb];
                bool any = false;
                for (int b = 0; b < nb; b++)
                {
                    float v = 1f, own, fam;
                    if (prefs.TryGetValue(zonal[b].Id, out own)) v *= own;
                    if (prefs.TryGetValue(zonal[b].Family, out fam)) v *= fam;
                    mul[b] = Math.Max(0f, v);
                    any |= v != 1f;
                }
                if (!any) continue;
                biasRegions.Add(r);
                biasMul.Add(mul);
            }
            var ctx = new MaskContext(w, h, "biomes");
            var mods = new Field[nb];
            for (int b = 0; b < nb; b++) mods[b] = MaskEngine.Modifier(ctx, "biome:" + zonal[b].Id);
            Dictionary<string, Field> painted = Brush.Rasterize(c.Edits.Biomes, n, cell);
            var paint = new Field[nb];
            for (int b = 0; b < nb; b++) painted.TryGetValue(zonal[b].Id, out paint[b]);

            // --- Classement.
            float maxElev = Math.Max(1f, c.Map.MaxElevation);
            float edge = MathU.Clamp01(B.EdgeNoise);
            var map = new byte[n * n];
            Parallel.For(0, n, () => new float[biasRegions.Count], (y, _, inf) =>
            {
                for (int x = 0; x < n; x++)
                {
                    int i = y * n + x;
                    if (w.Sea[i]) { map[i] = None; continue; }
                    float px = x * cell, py = y * cell;
                    float n1 = Noise.Fbm(NoiseBasis.Simplex, px / 520f, py / 520f, seed, 3, 2f, 0.5f);
                    float n2 = Noise.Fbm(NoiseBasis.Simplex, px / 95f + 7f, py / 95f - 3f, seed + 11, 2, 2f, 0.5f);
                    float t = w.Temperature.D[i] + edge * (1.7f * n1 + 0.35f * n2);
                    float rain = w.Rainfall.D[i] * (1f + edge * (0.24f * n1 + 0.05f * n2));
                    float moist = w.Moisture.D[i] + edge * (0.08f * n1 + 0.04f * n2);
                    float elev = h.D[i];
                    float alt = elev / maxElev + edge * 0.03f * n1;
                    float slope = w.Slope.D[i];
                    float sea = w.SeaDist.D[i], fresh = w.WaterDist.D[i];
                    float ice = w.Ice.D[i];
                    for (int k = 0; k < inf.Length; k++) inf[k] = w.RegionInfluence(biasRegions[k], x, y);

                    float best = 0f, bestClimate = -1f;
                    int bestB = 0, bestClimateB = 0;
                    for (int b = 0; b < nb; b++)
                    {
                        float wgt = weight[b];
                        if (wgt <= 0f) continue;
                        BiomeDef d = zonal[b];
                        float climate = wgt * MathU.Band(t, d.TempMin, d.TempMax, 2.6f)
                                      * MathU.Band(rain, d.RainMin, d.RainMax, 60f + 0.18f * Math.Min(d.RainMax, 3000f));
                        // Un biome est d'autant plus compétitif que le climat est proche du cœur de sa plage : c'est ce qui
                        // étage naturellement feuillus, forêt tempérée et conifères le long d'un versant.
                        climate *= 0.55f + 0.45f * Optimum(t, d.TempMin, d.TempMax) * Optimum(rain, d.RainMin, Math.Min(d.RainMax, 3200f));
                        for (int k = 0; k < inf.Length; k++) climate *= 1f + (biasMul[k][b] - 1f) * inf[k];
                        if (mods[b] != null) climate *= Math.Max(0f, 1f + mods[b].D[i]);
                        if (d.Id == "glacial") climate = Math.Max(climate, wgt * ice * 3f);
                        if (climate > bestClimate) { bestClimate = climate; bestClimateB = b; }
                        if (climate <= 0f) continue;
                        float s = climate * MathU.Band(moist, d.MoistMin, d.MoistMax, 0.1f)
                                * MathU.Band(alt, d.AltMin, d.AltMax, 0.07f)
                                * MathU.Band(slope, d.SlopeMin, d.SlopeMax, 6f);
                        if (d.CoastMax > 0f) s *= 1f - MathU.Smooth(d.CoastMax * 0.7f, d.CoastMax * 1.3f, sea);
                        if (d.WaterMax > 0f) s *= 1f - MathU.Smooth(d.WaterMax * 0.7f, d.WaterMax * 1.3f, fresh);
                        if (d.ElevMax > 0f) s *= 1f - MathU.Smooth(d.ElevMax, d.ElevMax * 1.6f + 1f, elev);
                        if (d.ElevMin > 0f) s *= MathU.Smooth(d.ElevMin * 0.8f, d.ElevMin * 1.1f, elev);
                        if (s > best) { best = s; bestB = b; }
                    }
                    // Aucun biome pleinement adapté (pente extrême, par exemple) : on retient le mieux accordé au climat.
                    int chosen = best > 1e-5f ? bestB : bestClimateB;
                    float strongest = 0.5f;
                    for (int b = 0; b < nb; b++)
                        if (paint[b] != null && paint[b].D[i] > strongest) { strongest = paint[b].D[i]; chosen = b; }
                    map[i] = (byte)chosen;
                }
                return inf;
            }, _ => { });

            Majority(map, n);
            int minCells = Math.Max(6, (int)(B.MinPatch * 10000f / (cell * cell)));
            for (int pass = 0; pass < 8; pass++)
                if (!AbsorbSmallPatches(map, n, minCells)) break;

            w.BiomeMap = map;
            BuildWeights(w, nb, B.TransitionWidth / cell * 0.5f);
            BuildFeatures(w, local, seed);
            BuildVegetation(w, ctx);
            Report(w, weight, biasRegions, biasMul);
        }

        /// <summary>1 au centre de la plage, 0,35 à ses bornes : préférence pour le cœur des conditions du biome.</summary>
        private static float Optimum(float x, float lo, float hi)
        {
            if (hi - lo > 5000f || hi <= lo) return 1f; // plage ouverte : pas de préférence
            float mid = (lo + hi) * 0.5f, half = (hi - lo) * 0.5f;
            float d = Math.Abs(x - mid) / half;
            return d >= 1f ? 0.35f : 1f - 0.65f * d * d;
        }

        // ------------------------------------------------------------------------------------------ Humidité du sol

        /// <summary>Humidité du sol 0..1 : pluie, proximité de l'eau douce, accumulation dans les fonds plats, drainage des pentes.</summary>
        private static Field SoilMoisture(World w)
        {
            int n = w.N;
            var m = new Field(n, n);
            Parallel.For(0, n, y =>
            {
                for (int x = 0; x < n; x++)
                {
                    int i = y * n + x;
                    if (w.Sea[i]) { m.D[i] = 1f; continue; }
                    float rain = 1f - (float)Math.Exp(-w.Rainfall.D[i] / 1000f);
                    float near = (float)Math.Exp(-w.WaterDist.D[i] / 130f);
                    float slope = w.Slope.D[i];
                    float flat = 1f - MathU.Smooth(1f, 8f, slope);
                    // Les fonds plats qui reçoivent beaucoup d'eau de l'amont restent humides (indice topographique).
                    float wetIndex = flat * MathU.Smooth(0.0004f, 0.02f, w.Flow.D[i]);
                    float lowCoast = w.HasSea ? flat * (1f - MathU.Smooth(0.8f, 4f, w.Height.D[i])) * 0.25f : 0f;
                    float v = rain * 0.78f + near * 0.34f * (0.4f + 0.6f * rain) + wetIndex * 0.3f + lowCoast;
                    v *= 1f - 0.28f * MathU.Smooth(14f, 45f, slope);
                    v -= Math.Max(0f, w.Curvature.D[i]) * 0.05f; // les bosses sèchent
                    if (w.LakeDepth.D[i] > 0f || w.RiverMask.D[i] > 0.5f) v = 1f;
                    m.D[i] = MathU.Clamp01(v);
                }
            });
            return m;
        }

        // ------------------------------------------------------------------------------------------ Nettoyage des limites

        /// <summary>Filtre majoritaire 3 × 3 : supprime les cellules isolées le long des limites.</summary>
        private static void Majority(byte[] map, int n)
        {
            var src = (byte[])map.Clone();
            Parallel.For(1, n - 1, () => new int[256], (y, _, counts) =>
            {
                for (int x = 1; x < n - 1; x++)
                {
                    int i = y * n + x;
                    byte own = src[i];
                    if (own == None) continue;
                    int bestCount = 0;
                    byte bestV = own;
                    for (int oy = -1; oy <= 1; oy++)
                    for (int ox = -1; ox <= 1; ox++)
                    {
                        byte v = src[i + oy * n + ox];
                        if (v == None) continue;
                        int cnt = ++counts[v];
                        if (cnt > bestCount || (cnt == bestCount && v == own)) { bestCount = cnt; bestV = v; }
                    }
                    for (int oy = -1; oy <= 1; oy++)
                    for (int ox = -1; ox <= 1; ox++) counts[src[i + oy * n + ox]] = 0;
                    if (bestCount >= 5) map[i] = bestV;
                }
                return counts;
            }, _ => { });
        }

        /// <summary>Les fragments plus petits que la taille minimale sont absorbés par le voisin avec lequel ils partagent la plus longue limite.</summary>
        private static bool AbsorbSmallPatches(byte[] map, int n, int minCells)
        {
            var cls = new int[map.Length];
            for (int i = 0; i < cls.Length; i++) cls[i] = map[i];
            int[] label;
            List<int> sizes;
            int count = Algo.Components(cls, n, n, out label, out sizes);
            var tally = new Dictionary<long, int>();
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                int i = y * n + x;
                int comp = label[i];
                if (map[i] == None || sizes[comp] >= minCells) continue;
                for (int k = 0; k < 8; k += 2)
                {
                    int nx = x + Algo.Dx8[k], ny = y + Algo.Dy8[k];
                    if (nx < 0 || ny < 0 || nx >= n || ny >= n) continue;
                    int j = ny * n + nx;
                    if (label[j] == comp || map[j] == None) continue;
                    // On ne se fond que dans plus grand que soi : deux fragments voisins ne peuvent pas s'échanger.
                    int other = label[j];
                    if (sizes[other] < sizes[comp] || (sizes[other] == sizes[comp] && other > comp)) continue;
                    long key = ((long)comp << 8) | map[j];
                    int cur;
                    tally.TryGetValue(key, out cur);
                    tally[key] = cur + 1;
                }
            }
            if (tally.Count == 0) return false;
            var target = new Dictionary<int, int>();
            var bestCount = new Dictionary<int, int>();
            foreach (var kv in tally)
            {
                int comp = (int)(kv.Key >> 8), b = (int)(kv.Key & 255);
                int cur;
                if (!bestCount.TryGetValue(comp, out cur) || kv.Value > cur || (kv.Value == cur && b < target[comp]))
                {
                    bestCount[comp] = kv.Value;
                    target[comp] = b;
                }
            }
            for (int i = 0; i < map.Length; i++)
            {
                int b;
                if (map[i] != None && target.TryGetValue(label[i], out b)) map[i] = (byte)b;
            }
            return true;
        }

        // ------------------------------------------------------------------------------------------ Transitions

        /// <summary>Poids par biome : la carte nette est élargie en zones de transition où deux biomes voisins se mélangent.</summary>
        private static void BuildWeights(World w, int nb, float radius)
        {
            int n = w.N;
            var present = new int[nb];
            for (int i = 0; i < w.BiomeMap.Length; i++) if (w.BiomeMap[i] != None) present[w.BiomeMap[i]]++;
            var weights = new Field[nb];
            for (int b = 0; b < nb; b++)
            {
                if (present[b] == 0) continue;
                var f = new Field(n, n);
                for (int i = 0; i < f.D.Length; i++) if (w.BiomeMap[i] == b) f.D[i] = 1f;
                if (radius >= 0.5f) f.Blur(radius, 2);
                weights[b] = f;
            }
            // Normalisation : la somme vaut 1 sur les terres, 0 en mer.
            Parallel.For(0, n, y =>
            {
                for (int x = 0; x < n; x++)
                {
                    int i = y * n + x;
                    if (w.BiomeMap[i] == None)
                    {
                        for (int b = 0; b < nb; b++) if (weights[b] != null) weights[b].D[i] = 0f;
                        continue;
                    }
                    float sum = 0f;
                    for (int b = 0; b < nb; b++) if (weights[b] != null) sum += weights[b].D[i];
                    if (sum <= 1e-6f) { weights[w.BiomeMap[i]].D[i] = 1f; continue; }
                    float inv = 1f / sum;
                    for (int b = 0; b < nb; b++) if (weights[b] != null) weights[b].D[i] *= inv;
                }
            });
            w.BiomeWeights = weights;
        }

        // ------------------------------------------------------------------------------------------ Caractéristiques locales

        private static void BuildFeatures(World w, List<BiomeDef> local, int seed)
        {
            int n = w.N;
            float cell = w.Cell;
            float bw = Math.Max(cell * 1.5f, w.Config.Relief.BeachWidth);
            float maxElev = Math.Max(1f, w.Config.Map.MaxElevation);
            // Largeur de la frange littorale où une pente raide compte comme falaise côtière.
            float coastBand = Math.Max(3f * cell, 70f);
            int nf = local.Count;
            var fw = new Field[nf];
            for (int f = 0; f < nf; f++) fw[f] = new Field(n, n);
            var map = new byte[n * n];
            var used = new bool[nf];
            Parallel.For(0, n, () => new float[nf], (y, _, s) =>
            {
                for (int x = 0; x < n; x++)
                {
                    int i = y * n + x;
                    if (w.Sea[i]) continue;
                    float sd = w.HasSea ? w.SeaDist.D[i] : 1e6f;
                    float slope = w.Slope.D[i], elev = w.Height.D[i];
                    float rocky = MathU.Smooth(0.35f, 0.65f, w.Cliffness.D[i]);
                    float temp = w.Temperature.D[i];
                    float fresh = w.WaterDist.D[i];
                    float wet = Math.Max(w.RiverMask.D[i], w.LakeDepth.D[i] > 0f ? 1f : 0f);
                    float best = 0.3f;
                    int bestF = -1;
                    for (int f = 0; f < nf; f++)
                    {
                        float v;
                        switch (local[f].Id)
                        {
                            case "sand_beach":
                                v = (1f - MathU.Smooth(bw * 0.9f, bw * 1.5f, sd)) * (1f - MathU.Smooth(2.6f, 5.5f, elev)) * (1f - MathU.Smooth(7f, 14f, slope)) * (1f - rocky);
                                break;
                            case "rocky_beach":
                                v = (1f - MathU.Smooth(bw * 0.7f, bw * 1.25f, sd)) * (1f - MathU.Smooth(4f, 10f, elev))
                                  * Math.Max(rocky, MathU.Smooth(8f, 14f, slope)) * (1f - MathU.Smooth(24f, 36f, slope));
                                break;
                            case "steep_coast": v = (1f - MathU.Smooth(coastBand, coastBand * 2.2f, sd)) * MathU.Band(slope, 22f, 39f, 5f); break;
                            case "cliffs": v = (1f - MathU.Smooth(coastBand, coastBand * 2.2f, sd)) * MathU.Smooth(37f, 47f, slope); break;
                            case "coastal_dunes":
                                v = MathU.Band(sd, bw * 0.9f, bw * 0.9f + 230f, 40f) * (1f - MathU.Smooth(8f, 16f, elev)) * (1f - MathU.Smooth(8f, 14f, slope)) * (1f - rocky)
                                  * MathU.Smooth(-0.1f, 0.3f, Noise.Perlin(x * cell / 270f, y * cell / 270f, seed + 5)) * MathU.Smooth(2f, 6f, temp);
                                break;
                            case "estuary":
                                v = Math.Max(w.DeltaMask.D[i], (1f - MathU.Smooth(0f, 190f, sd)) * (1f - MathU.Smooth(0f, 130f, fresh)) * (1f - MathU.Smooth(2f, 5f, elev)));
                                break;
                            case "rock_face": v = MathU.Smooth(40f, 50f, slope) * MathU.Smooth(coastBand, coastBand * 2.2f, sd); break;
                            case "scree": v = MathU.Band(slope, 24f, 37f, 4f) * MathU.Smooth(0.8f, 3.5f, w.DepositMap.D[i]) * MathU.Smooth(0.2f, 0.36f, elev / maxElev); break;
                            case "riverbank": v = (1f - MathU.Smooth(Math.Max(cell, 5f), Math.Max(cell * 2f, 16f), fresh)) * (1f - wet); break;
                            default: v = 0f; break; // caractéristique personnalisée sans règle : jamais attribuée automatiquement
                        }
                        s[f] = v;
                        fw[f].D[i] = v;
                        if (v > best) { best = v; bestF = f; }
                    }
                    if (bestF >= 0) { map[i] = (byte)(bestF + 1); used[bestF] = true; }
                }
                return s;
            }, _ => { });
            for (int f = 0; f < nf; f++) if (!used[f]) fw[f] = null;
            w.FeatureMap = map;
            w.FeatureWeights = fw;
        }

        // ------------------------------------------------------------------------------------------ Végétation

        private static void BuildVegetation(World w, MaskContext ctx)
        {
            int n = w.N;
            int nb = w.BiomeTable.Count, nf = w.FeatureTable.Count;
            float density = Math.Max(0f, w.Config.Biomes.VegetationDensity);
            Field mod = MaskEngine.Modifier(ctx, "vegetation");
            var veg = new Field(n, n);
            var forest = new Field(n, n);
            Parallel.For(0, n, y =>
            {
                for (int x = 0; x < n; x++)
                {
                    int i = y * n + x;
                    if (w.Sea[i]) continue;
                    float v = 0f, t = 0f;
                    for (int b = 0; b < nb; b++)
                    {
                        if (w.BiomeWeights[b] == null) continue;
                        float k = w.BiomeWeights[b].D[i];
                        v += k * w.BiomeTable[b].Vegetation;
                        t += k * w.BiomeTable[b].Trees;
                    }
                    // Une caractéristique locale impose sa propre végétation (une plage reste nue).
                    for (int f = 0; f < nf; f++)
                    {
                        if (w.FeatureWeights[f] == null) continue;
                        float k = MathU.Clamp01(w.FeatureWeights[f].D[i]);
                        v = MathU.Lerp(v, w.FeatureTable[f].Vegetation, k);
                        t = MathU.Lerp(t, w.FeatureTable[f].Trees, k);
                    }
                    float slope = w.Slope.D[i];
                    float open = (1f - w.RiverMask.D[i]) * (w.LakeDepth.D[i] > 0f ? 0f : 1f) * (1f - w.Snow.D[i] * 0.9f) * (1f - w.Ice.D[i]);
                    float m = mod == null ? 1f : Math.Max(0f, 1f + mod.D[i]);
                    veg.D[i] = MathU.Clamp01(v * (1f - MathU.Smooth(32f, 52f, slope)) * open * density * m);
                    forest.D[i] = MathU.Clamp01(t * (1f - MathU.Smooth(25f, 42f, slope)) * (0.55f + 0.6f * w.Moisture.D[i]) * open * density * m);
                }
            });
            w.Vegetation = veg;
            w.Forest = forest;
        }

        // ------------------------------------------------------------------------------------------ Diagnostic

        private static void Report(World w, float[] weight, List<int> biasRegions, List<float[]> biasMul)
        {
            int nb = w.BiomeTable.Count;
            var count = new int[nb];
            int land = 0;
            for (int i = 0; i < w.BiomeMap.Length; i++)
            {
                if (w.BiomeMap[i] == None) continue;
                count[w.BiomeMap[i]]++;
                land++;
            }
            var coverage = new Dictionary<string, object>();
            int present = 0;
            for (int b = 0; b < nb; b++)
            {
                if (count[b] == 0) continue;
                present++;
                coverage[w.BiomeTable[b].Id] = Math.Round(100.0 * count[b] / Math.Max(1, land), 2);
                if (land > 0 && count[b] > land * 0.9f)
                    w.Report(Severity.Warning, "biomes.single", "Le biome « " + w.BiomeTable[b].Name + " » couvre plus de 90 % des terres. Augmente la variété des biomes, la variabilité du climat ou le relief pour diversifier la carte.");
            }
            w.Stats["biomes"] = coverage;
            w.Stats["biomeCount"] = (double)present;

            // Biome explicitement favorisé mais absent : on explique pourquoi.
            for (int b = 0; b < nb; b++)
            {
                if (count[b] > 0) continue;
                BiomeDef d = w.BiomeTable[b];
                float user;
                bool favoured = (w.Config.Biomes.Weights.TryGetValue(d.Id, out user) && user > 1f);
                for (int k = 0; k < biasRegions.Count && !favoured; k++)
                {
                    float v;
                    favoured = w.Regions[biasRegions[k]].Spec.Biomes.TryGetValue(d.Id, out v) && v > 1f;
                }
                if (!favoured) continue;
                w.Report(Severity.Warning, "biomes.absent." + d.Id,
                    "Le biome « " + d.Name + " » est favorisé mais n'apparaît nulle part : ses conditions (" + d.TempMin + " à " + d.TempMax + " °C, " + d.RainMin + " à " + d.RainMax + " mm de pluie) ne sont réunies en aucun point de la carte. Ajuste la température ou les précipitations.");
            }
        }
    }
}
