using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace TerrainEngine
{
    /// <summary>Matériau de surface (une couche de terrain). La texture est générée par le moteur à partir de ces réglages.</summary>
    [Serializable]
    public class MaterialDef
    {
        public string Id = "";
        public string Name = "";
        public string Color = "#808080";    // teinte dominante
        public string Color2 = "#707070";   // teinte de variation
        public string Pattern = "soil";     // grass | soil | sand | rock | snow | gravel | mud | ice
        public float TileSize = 6f;         // m : taille d'une répétition de la texture
        public float Smoothness = 0.1f;
    }

    /// <summary>
    /// Bibliothèque des matériaux. Extensible : <c>MaterialLibrary.Register(def)</c> ou la liste <c>materials.custom</c>
    /// de la configuration. Un biome désigne ses matériaux par identifiant (sol, sol secondaire, pentes).
    /// </summary>
    public static class MaterialLibrary
    {
        private static readonly List<MaterialDef> Defs = new List<MaterialDef>();
        public static IReadOnlyList<MaterialDef> All { get { return Defs; } }

        public static void Register(MaterialDef def)
        {
            for (int i = 0; i < Defs.Count; i++)
                if (string.Equals(Defs[i].Id, def.Id, StringComparison.OrdinalIgnoreCase)) { Defs[i] = def; return; }
            Defs.Add(def);
        }

        public static List<MaterialDef> Resolve(WorldConfig c)
        {
            var list = new List<MaterialDef>(Defs);
            foreach (MaterialDef custom in c.Materials.Custom)
            {
                if (custom == null || string.IsNullOrEmpty(custom.Id)) continue;
                int at = list.FindIndex(d => string.Equals(d.Id, custom.Id, StringComparison.OrdinalIgnoreCase));
                if (at >= 0) list[at] = custom; else list.Add(custom);
            }
            return list;
        }

        private static void M(string id, string name, string color, string color2, string pattern, float tile, float smooth)
        {
            Defs.Add(new MaterialDef { Id = id, Name = name, Color = color, Color2 = color2, Pattern = pattern, TileSize = tile, Smoothness = smooth });
        }

        static MaterialLibrary()
        {
            M("grass", "Herbe", "#5f8f3a", "#7aa14a", "grass", 5f, 0.08f);
            M("dry_grass", "Herbe sèche", "#a89a55", "#bfae6a", "grass", 5f, 0.06f);
            M("dirt", "Terre", "#7a5c40", "#8f6e4e", "soil", 6f, 0.08f);
            M("sand", "Sable", "#e2cf98", "#d3bd82", "sand", 7f, 0.12f);
            M("rock", "Roche", "#807a72", "#6b665f", "rock", 9f, 0.18f);
            M("mountain_rock", "Roche montagneuse", "#6e6b68", "#57544f", "rock", 12f, 0.2f);
            M("snow", "Neige", "#f2f5f8", "#dfe7ee", "snow", 8f, 0.45f);
            M("ice", "Glace", "#bcdcea", "#9cc7dc", "ice", 10f, 0.75f);
            M("mud", "Boue", "#5b4a39", "#6a5746", "mud", 5f, 0.4f);
            M("gravel", "Gravier", "#9a948a", "#847e74", "gravel", 4f, 0.1f);
            M("forest_floor", "Sol forestier", "#4d4a2c", "#5d5733", "soil", 5f, 0.07f);
            M("desert_soil", "Sol désertique", "#c39a6b", "#b08656", "soil", 7f, 0.07f);
            M("tundra_soil", "Sol de toundra", "#857f5f", "#958f72", "soil", 6f, 0.08f);
        }
    }

    /// <summary>
    /// Étape 8 — Matériaux. Système distinct des biomes : un biome propose une palette (sol, sol secondaire, pentes),
    /// puis des règles physiques s'appliquent par-dessus quel que soit le biome : la roche affleure sur les pentes raides,
    /// les sédiments se déposent dans les replats, la boue borde l'eau, le sable couvre les plages, la neige et la glace
    /// suivent le climat. Le résultat est un jeu de cartes de poids (splatmaps) dont la somme vaut 1 en chaque point.
    /// </summary>
    public static class MaterialStage
    {
        public static void Run(World w)
        {
            WorldConfig c = w.Config;
            MaterialSettings M = c.Materials;
            int n = w.N;
            float cell = w.Cell;
            int seed = Hash.Seed(c.Seed, "materials");
            List<MaterialDef> table = MaterialLibrary.Resolve(c);
            int nb = w.BiomeTable.Count, nf = w.FeatureTable.Count;

            // Couvert forestier : un matériau par biome boisé, à la couleur de son feuillage. C'est lui qui donne aux
            // forêts leur teinte sur le terrain (splatmaps), comme sur la vue « terrain final ».
            float canopyAmount = MathU.Clamp01(M.Canopy);
            var canopyOf = new int[nb];
            for (int b = 0; b < nb; b++) canopyOf[b] = -1;
            if (canopyAmount > 0f)
            {
                var wooded = new double[nb];
                for (int i = 0; i < w.Forest.D.Length; i++)
                {
                    int b = w.BiomeMap[i];
                    if (b < nb && w.Forest.D[i] > 0.05f && !w.Sea[i]) wooded[b] += w.Forest.D[i];
                }
                // Un biome à peine boisé n'a pas son propre matériau (une couche de terrain de plus pour presque rien) :
                // ses quelques arbres prennent la teinte du couvert dominant.
                double woodedTotal = 0;
                int main = -1;
                for (int b = 0; b < nb; b++)
                {
                    woodedTotal += wooded[b];
                    if (wooded[b] > 0 && (main < 0 || wooded[b] > wooded[main])) main = b;
                }
                for (int pass = 0; pass < 2 && main >= 0; pass++)
                for (int b = 0; b < nb; b++)
                {
                    bool own = b == main || wooded[b] >= woodedTotal * 0.06;
                    if (pass == 1) { if (!own && wooded[b] > 0) canopyOf[b] = canopyOf[main]; continue; }
                    if (!own) continue;
                    float r, g, bl;
                    Views.Rgb(w.BiomeTable[b].Color, out r, out g, out bl);
                    canopyOf[b] = table.Count;
                    table.Add(new MaterialDef
                    {
                        Id = "canopy_" + w.BiomeTable[b].Id, Name = "Couvert · " + w.BiomeTable[b].Name, Pattern = "canopy", TileSize = 14f, Smoothness = 0.05f,
                        Color = Views.Hex(r * 0.55f, g * 0.62f, bl * 0.5f), Color2 = Views.Hex(r * 0.68f, g * 0.76f, bl * 0.6f)
                    });
                }
            }
            int nm = table.Count;
            var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int m = 0; m < nm; m++) index[table[m].Id] = m;

            int fallback = Lookup(w, index, "dirt", 0, null);
            var bGround = new int[nb]; var bAlt = new int[nb]; var bSteep = new int[nb];
            for (int b = 0; b < nb; b++)
            {
                BiomeDef d = w.BiomeTable[b];
                bGround[b] = Lookup(w, index, d.Ground, fallback, d);
                bAlt[b] = string.IsNullOrEmpty(d.GroundAlt) ? bGround[b] : Lookup(w, index, d.GroundAlt, bGround[b], d);
                bSteep[b] = Lookup(w, index, d.Steep, fallback, d);
            }
            var fGround = new int[nf]; var fAlt = new int[nf];
            for (int f = 0; f < nf; f++)
            {
                BiomeDef d = w.FeatureTable[f];
                fGround[f] = Lookup(w, index, d.Ground, fallback, d);
                fAlt[f] = string.IsNullOrEmpty(d.GroundAlt) ? fGround[f] : Lookup(w, index, d.GroundAlt, fGround[f], d);
            }
            int iSand = Lookup(w, index, "sand", fallback, null), iMud = Lookup(w, index, "mud", fallback, null), iGravel = Lookup(w, index, "gravel", fallback, null);
            int iDirt = fallback, iRock = Lookup(w, index, "rock", fallback, null), iSnow = Lookup(w, index, "snow", fallback, null), iIce = Lookup(w, index, "ice", iSnow, null);

            var amount = new float[nm];
            for (int m = 0; m < nm; m++)
            {
                float v;
                amount[m] = M.Amounts.TryGetValue(table[m].Id, out v) ? Math.Max(0f, v) : 1f;
            }
            var ctx = new MaskContext(w, w.Final, "matériaux");
            var mods = new Field[nm];
            Dictionary<string, Field> painted = Brush.Rasterize(c.Edits.Materials, n, cell);
            var paint = new Field[nm];
            for (int m = 0; m < nm; m++)
            {
                mods[m] = MaskEngine.Modifier(ctx, "material:" + table[m].Id);
                painted.TryGetValue(table[m].Id, out paint[m]);
            }

            var weights = new Field[nm];
            for (int m = 0; m < nm; m++) weights[m] = new Field(n, n);
            float soft = MathU.Clamp(M.Softness, 0.1f, 4f);
            float breakup = MathU.Clamp01(M.Breakup);
            float rockSlope = M.RockSlope;
            float snowAmount = Math.Max(0f, M.SnowAmount), wetness = Math.Max(0f, M.Wetness);

            Parallel.For(0, n, () => new float[nm], (y, _, wt) =>
            {
                for (int x = 0; x < n; x++)
                {
                    int i = y * n + x;
                    Array.Clear(wt, 0, nm);
                    float px = x * cell, py = y * cell;
                    if (w.Sea[i])
                    {
                        // Fonds marins : sable sur le plateau, graviers et vase au large.
                        float depth = -w.Final.D[i];
                        float deep = MathU.Smooth(8f, 40f, depth);
                        wt[iSand] = 1f - deep;
                        wt[iGravel] = deep * 0.5f;
                        wt[iMud] = deep * 0.5f;
                    }
                    else
                    {
                        float n1 = Noise.Fbm(NoiseBasis.Simplex, px / 38f, py / 38f, seed, 3, 2f, 0.5f);
                        float n2 = Noise.Perlin(px / 85f + 31f, py / 85f - 17f, seed + 3);
                        float slope = w.Slope.D[i] + breakup * 7f * n1;
                        float steep = MathU.Smooth(rockSlope - 7f * soft, rockSlope + 6f * soft, slope);

                        // --- Palette des biomes.
                        for (int b = 0; b < nb; b++)
                        {
                            Field bw = w.BiomeWeights[b];
                            if (bw == null) continue;
                            float k = bw.D[i];
                            if (k <= 0f) continue;
                            float mix = w.BiomeTable[b].AltMix;
                            float patch = mix <= 0f ? 0f : MathU.Smooth(1f - mix - 0.14f * soft, 1f - mix + 0.14f * soft, 0.5f + 0.5f * (n2 * 0.7f + n1 * 0.3f * breakup));
                            wt[bGround[b]] += k * (1f - steep) * (1f - patch);
                            wt[bAlt[b]] += k * (1f - steep) * patch;
                            wt[bSteep[b]] += k * steep;
                        }

                        // --- Caractéristiques locales : elles recouvrent la palette du biome.
                        for (int f = 0; f < nf; f++)
                        {
                            Field fwt = w.FeatureWeights[f];
                            if (fwt == null) continue;
                            float k = MathU.Smooth(0.25f, 0.25f + 0.5f * soft, fwt.D[i] + breakup * 0.12f * n1);
                            if (k <= 0f) continue;
                            float mix = w.FeatureTable[f].AltMix;
                            float patch = mix <= 0f ? 0f : MathU.Smooth(1f - mix - 0.14f, 1f - mix + 0.14f, 0.5f + 0.5f * n2);
                            Over(wt, nm, k);
                            wt[fGround[f]] += k * (1f - patch);
                            wt[fAlt[f]] += k * patch;
                        }

                        // --- Règles physiques, indépendantes du biome.
                        float flat = 1f - MathU.Smooth(8f, 20f, slope);
                        float sediment = MathU.Smooth(1.5f, 6f, w.DepositMap.D[i]) * flat * 0.45f;
                        if (sediment > 0f) { Over(wt, nm, sediment); wt[iDirt] += sediment; }
                        float scoured = MathU.Smooth(2.5f, 11f, w.ErosionMap.D[i]) * 0.4f;
                        if (scoured > 0f) { Over(wt, nm, scoured); wt[slope > rockSlope - 8f ? iRock : iDirt] += scoured; }
                        float shore = wetness * 0.65f * (float)Math.Exp(-w.WaterDist.D[i] / Math.Max(7f, cell * 0.6f)) * (1f - MathU.Smooth(6f, 16f, slope));
                        if (shore > 0.01f) { shore = Math.Min(shore, 0.9f); Over(wt, nm, shore); wt[iMud] += shore; }
                        if (w.RiverMask.D[i] > 0.01f) { float k = w.RiverMask.D[i]; Over(wt, nm, k); wt[iGravel] += k; }
                        if (w.LakeDepth.D[i] > 0f) { Over(wt, nm, 1f); wt[iMud] += 0.6f; wt[iGravel] += 0.4f; }

                        float snow = MathU.Smooth(0.42f - 0.2f * soft, 0.42f + 0.2f * soft, w.Snow.D[i] * snowAmount + breakup * 0.14f * n1);
                        if (snow > 0f) { Over(wt, nm, snow); wt[iSnow] += snow; }
                        float ice = MathU.Smooth(0.3f, 0.6f, w.Ice.D[i]) * Math.Min(1f, snowAmount);
                        if (ice > 0f) { Over(wt, nm, ice); wt[iIce] += ice; }

                        // --- Couvert forestier, par bouquets ; la neige le blanchit, l'eau reste dégagée.
                        int canopy = canopyAmount > 0f && w.BiomeMap[i] < nb ? canopyOf[w.BiomeMap[i]] : -1;
                        if (canopy >= 0 && w.Forest.D[i] > 0f && w.LakeDepth.D[i] <= 0f)
                        {
                            float cover = w.Forest.D[i] * (0.65f + 0.35f * Noise.Perlin(px / 14f, py / 14f, seed + 9));
                            float k = MathU.Clamp01(cover * 1.15f) * (1f - w.Snow.D[i] * 0.6f) * (1f - MathU.Clamp01(w.RiverMask.D[i])) * canopyAmount;
                            if (k > 0f) { Over(wt, nm, k); wt[canopy] += k; }
                        }
                    }

                    // --- Réglages de l'utilisateur : quantités, modificateurs par masque, peinture.
                    for (int m = 0; m < nm; m++)
                    {
                        if (amount[m] != 1f) wt[m] *= amount[m];
                        if (mods[m] != null)
                        {
                            float v = mods[m].D[i];
                            if (v > 0f) { float k = Math.Min(1f, v); Over(wt, nm, k); wt[m] += k; }
                            else wt[m] *= Math.Max(0f, 1f + v);
                        }
                    }
                    for (int m = 0; m < nm; m++)
                        if (paint[m] != null && paint[m].D[i] > 0f) { float k = paint[m].D[i]; Over(wt, nm, k); wt[m] += k; }

                    float sum = 0f;
                    for (int m = 0; m < nm; m++) sum += wt[m];
                    if (sum <= 1e-6f) { wt[fallback] = 1f; sum = 1f; }
                    float inv = 1f / sum;
                    for (int m = 0; m < nm; m++) weights[m].D[i] = wt[m] * inv;
                }
                return wt;
            }, _ => { });

            // Les matériaux absents ne produisent pas de couche.
            var coverage = new Dictionary<string, object>();
            long total = n * (long)n;
            for (int m = 0; m < nm; m++)
            {
                double sum = 0;
                for (int i = 0; i < weights[m].D.Length; i++) sum += weights[m].D[i];
                double pct = 100.0 * sum / total;
                if (pct < 0.02) weights[m] = null;
                else coverage[table[m].Id] = Math.Round(pct, 2);
            }
            w.MaterialTable = table;
            w.MaterialWeights = weights;
            w.Stats["materials"] = coverage;
        }

        /// <summary>Recouvrement : réduit tous les poids pour laisser la place k à la couche qui vient par-dessus.</summary>
        private static void Over(float[] wt, int nm, float k)
        {
            float keep = 1f - MathU.Clamp01(k);
            for (int m = 0; m < nm; m++) wt[m] *= keep;
        }

        private static int Lookup(World w, Dictionary<string, int> index, string id, int fallback, BiomeDef owner)
        {
            int m;
            if (!string.IsNullOrEmpty(id) && index.TryGetValue(id, out m)) return m;
            if (owner != null && !string.IsNullOrEmpty(id))
                w.Report(Severity.Warning, "materials.unknown." + id, "Le biome « " + owner.Name + " » utilise le matériau « " + id + " », qui n'existe pas : un matériau de remplacement est employé.");
            return fallback;
        }
    }

    /// <summary>
    /// Étape 7 — Détail. Ajoute le micro-relief propre à chaque milieu (dunes d'un désert de sable, bosses de toundra,
    /// strates et fractures des pentes rocheuses) et s'efface près de l'eau pour ne pas déformer berges et rivages.
    /// </summary>
    public static class DetailStage
    {
        public static void Run(World w)
        {
            WorldConfig c = w.Config;
            DetailSettings D = c.Detail;
            int n = w.N;
            float cell = w.Cell;
            int seed = Hash.Seed(c.Seed, "detail");
            Field h = w.Height.Clone();
            var ampField = new Field(n, n);
            float amount = Math.Max(0f, D.Amount);
            if (amount <= 0f)
            {
                w.Final = h;
                w.DetailAmp = ampField;
                return;
            }
            // Sur la grille de simulation, on ne représente que les longueurs d'onde qu'elle peut porter ;
            // les plus fines sont ajoutées au suréchantillonnage des tuiles (TerrainSampler).
            float lambda = Math.Max(D.Wavelength, 5f * cell);
            float rockDetail = Math.Max(0f, D.RockDetail);
            Field mod = MaskEngine.Modifier(new MaskContext(w, h, "détail"), "detail");
            int nb = w.BiomeTable.Count, nf = w.FeatureTable.Count;
            float windA = c.Climate.WindDirection * MathU.Deg2Rad;
            float windX = -(float)Math.Sin(windA), windY = -(float)Math.Cos(windA);

            // À partir de la qualité Medium, le micro-relief n'est plus un simple bruit : il suit la géologie.
            //   Bancs rocheux : sur les pentes raides, le profil se découpe en ressauts le long des strates (les mêmes
            //   que celles qui ont guidé l'érosion), à deux échelles emboîtées.
            //   Fractures (Ultra) : réseau de diaclases qui entaille la roche à nu.
            //   Sols : davantage d'octaves quand la cellule est petite — une grille fine porte de plus petites bosses.
            Quality q = c.Output.Quality;
            Geology geo = q == Quality.Low ? null : w.Geology;
            bool layered = geo != null && geo.Layered && rockDetail > 0f;
            bool fractures = q == Quality.Ultra && rockDetail > 0f;
            int soilOctaves = q == Quality.Low ? 2 : ReliefStage.Octaves(lambda, 2.1f, cell, q == Quality.Ultra ? 5 : 3);
            float bedBig = layered ? geo.Thickness / 3f : 0f, bedSmall = bedBig / 3.2f;
            float crackSize = Math.Max(26f, 9f * cell);

            Parallel.For(0, n, y =>
            {
                for (int x = 0; x < n; x++)
                {
                    int i = y * n + x;
                    if (w.Sea[i] || w.LakeDepth.D[i] > 0f || w.RiverMask.D[i] > 0.2f) continue;
                    float detail = 0f, dunes = 0f, hummocks = 0f, rocky = 0f;
                    for (int b = 0; b < nb; b++)
                    {
                        if (w.BiomeWeights[b] == null) continue;
                        float k = w.BiomeWeights[b].D[i];
                        if (k <= 0f) continue;
                        Accumulate(w.BiomeTable[b], k, ref detail, ref dunes, ref hummocks, ref rocky);
                    }
                    for (int f = 0; f < nf; f++)
                    {
                        if (w.FeatureWeights[f] == null) continue;
                        float k = MathU.Clamp01(w.FeatureWeights[f].D[i]);
                        if (k <= 0f) continue;
                        detail *= 1f - k; dunes *= 1f - k; hummocks *= 1f - k; rocky *= 1f - k;
                        Accumulate(w.FeatureTable[f], k, ref detail, ref dunes, ref hummocks, ref rocky);
                    }
                    float fade = MathU.Smooth(0f, 2.5f * cell, Math.Min(w.WaterDist.D[i], w.HasSea ? w.SeaDist.D[i] : 1e6f));
                    float m = amount * fade * (mod == null ? 1f : Math.Max(0f, 1f + mod.D[i]));
                    float px = x * cell, py = y * cell;
                    float slope = w.Slope.D[i];
                    float amp = 0.55f * detail * m;
                    float add = amp * Noise.Fbm(NoiseBasis.Perlin, px / lambda, py / lambda, seed, soilOctaves, 2.1f, 0.5f);
                    if (dunes > 0.01f) add += dunes * m * 2.4f * ReliefStage.Dunes(px * 2.6f, py * 2.6f, windX, windY, seed + 3) * (1f - MathU.Smooth(10f, 22f, slope));
                    if (hummocks > 0.01f) add += hummocks * m * 0.5f * Noise.Billow(NoiseBasis.Perlin, px / Math.Max(9f, 5f * cell), py / Math.Max(9f, 5f * cell), seed + 5, 1, 2f, 0.5f);
                    if (rocky > 0.01f)
                    {
                        float k = rocky * m * rockDetail * MathU.Smooth(12f, 36f, slope);
                        if (k > 0f) add += k * 1.7f * (Noise.Ridged(NoiseBasis.Perlin, px / Math.Max(24f, 6f * cell), py / Math.Max(24f, 6f * cell), seed + 7, 2, 2.2f, 0.5f, 1.6f) - 0.45f);
                    }
                    if (q != Quality.Low && slope < 7f)
                    {
                        // Une plaine n'est jamais une table : larges ondulations et anciens chenaux à peine marqués.
                        float flat = (1f - MathU.Smooth(2f, 7f, slope)) * m * (q == Quality.Ultra ? 1.5f : 1f);
                        float swell = Noise.Fbm(NoiseBasis.Simplex, px / 310f, py / 310f, seed + 21, 3, 2.1f, 0.5f);
                        float scar = Math.Abs(Noise.Fbm(NoiseBasis.Simplex, px / 520f + 9.3f, py / 520f - 4.1f, seed + 23, 2, 2f, 0.5f));
                        add += flat * (1.1f * swell - 0.6f * (1f - MathU.Smooth(0f, 0.14f, scar)));
                    }
                    if (layered || fractures)
                    {
                        // La roche affleure sur les pentes raides, quel que soit le biome, davantage dans les milieux rocheux.
                        float bare = MathU.Smooth(24f, 42f, slope) * (0.45f + 0.55f * MathU.Clamp01(rocky)) * m * Math.Min(1.5f, rockDetail);
                        if (bare > 0.01f)
                        {
                            float run = 1f / Math.Max(0.2f, (float)Math.Tan(slope * MathU.Deg2Rad)); // mètres parcourus par mètre de dénivelé
                            if (layered)
                            {
                                float kw = geo.Weight.D[i] * bare, z = h.D[i] + geo.Offset.D[i];
                                // Un ressaut n'existe que si la grille peut le porter : sa marche doit couvrir quelques cellules.
                                float big = kw * MathU.Smooth(1.5f * cell, 3.5f * cell, bedBig * run);
                                if (big > 0f) add += big * 0.8f * (Ledge(z, bedBig) - z);
                                float small = kw * MathU.Smooth(1.5f * cell, 3.5f * cell, bedSmall * run);
                                if (small > 0f) add += small * 0.7f * (Ledge(z + 0.37f * bedBig, bedSmall) - (z + 0.37f * bedBig));
                            }
                            if (fractures)
                            {
                                float f1, f2;
                                Noise.Worley(px / crackSize + 0.35f * Noise.Perlin(px / (crackSize * 2.7f), py / (crackSize * 2.7f), seed + 13), py / crackSize, seed + 11, out f1, out f2);
                                float crack = 1f - MathU.Smooth(0.02f, 0.2f, f2 - f1);
                                add -= bare * crack * Math.Min(3.2f, 0.09f * crackSize);
                            }
                        }
                    }
                    h.D[i] = Math.Max(0.05f, h.D[i] + add);
                    ampField.D[i] = amp + rocky * m * rockDetail * MathU.Smooth(12f, 36f, slope) * 0.6f;
                }
            });
            w.Final = h;
            w.DetailAmp = ampField;
        }

        /// <summary>Profil en marches d'un versant rocheux : replat sur la couche tendre (70 % du cycle), ressaut raide dans le banc dur.</summary>
        private static float Ledge(float z, float step)
        {
            float t = z / step;
            float k = (float)Math.Floor(t), f = t - k;
            float shaped = f < 0.7f ? f * 0.3f / 0.7f : 0.3f + (f - 0.7f) / 0.3f * 0.7f;
            return (k + shaped) * step;
        }

        private static void Accumulate(BiomeDef d, float k, ref float detail, ref float dunes, ref float hummocks, ref float rocky)
        {
            detail += k * d.Detail;
            switch (d.DetailKind)
            {
                case "dunes": dunes += k; break;
                case "hummocks": hummocks += k; break;
                case "rocky": rocky += k; break;
            }
        }
    }
}
