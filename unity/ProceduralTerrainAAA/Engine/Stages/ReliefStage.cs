using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace TerrainEngine
{
    /// <summary>
    /// Étape 2 — Relief. Construit la hauteur brute en combinant trois échelles :
    ///   grande : altitude de base de chaque région, enveloppes des massifs et des chaînes, profil des côtes ;
    ///   intermédiaire : collines, crêtes secondaires, canyons, dunes, cratères ;
    ///   petite : rugosité (le micro-relief final est ajouté à l'étape « Détail »).
    /// Les paramètres de relief sont mélangés entre régions avant d'évaluer le bruit : il n'y a donc jamais de couture
    /// entre deux régions, seulement un terrain dont le caractère change progressivement.
    /// </summary>
    public static class ReliefStage
    {
        private struct KindParams { public float Base, Hill, Rough, Dune, Canyon, Badland, Rock; }

        private static KindParams ParamsFor(Region r, float mean, float scale)
        {
            float e = r.Spec.Elevation;
            var p = new KindParams();
            switch (r.Kind)
            {
                case RegionKind.Plain: p.Base = e > 0 ? e : mean; p.Hill = 7f; p.Rough = 0.35f; break;
                case RegionKind.Hills: p.Base = e > 0 ? e : mean + 22f * scale; p.Hill = 62f; p.Rough = 1f; break;
                case RegionKind.Plateau: p.Base = e > 0 ? e : mean + 200f * scale; p.Hill = 14f; p.Rough = 0.6f; break;
                case RegionKind.Basin: p.Base = e > 0 ? e : Math.Max(3f, mean * 0.25f); p.Hill = 4f; p.Rough = 0.25f; break;
                case RegionKind.Wetland: p.Base = e > 0 ? e : 1.6f; p.Hill = 1.2f; p.Rough = 0.1f; break;
                case RegionKind.Dunes: p.Base = e > 0 ? e : mean + 6f; p.Hill = 5f; p.Rough = 0.12f; p.Dune = 1f; break;
                case RegionKind.Canyons: p.Base = e > 0 ? e : mean + 180f * scale; p.Hill = 18f; p.Rough = 0.7f; p.Canyon = 1f; break;
                case RegionKind.Badlands: p.Base = e > 0 ? e : mean + 35f * scale; p.Hill = 30f; p.Rough = 1f; p.Badland = 1f; break;
                case RegionKind.RockField: p.Base = e > 0 ? e : mean + 18f * scale; p.Hill = 30f; p.Rough = 1.6f; p.Rock = 1f; break;
                default: p.Base = mean; p.Hill = 26f; p.Rough = 0.8f; break;
            }
            float relief = Math.Max(0f, r.Spec.Relief);
            p.Hill *= relief;
            p.Rough *= relief;
            p.Dune *= relief;
            p.Canyon *= relief;
            p.Badland *= relief;
            p.Rock *= relief;
            return p;
        }

        public static void Run(World w)
        {
            WorldConfig c = w.Config;
            ReliefSettings R = c.Relief;
            int n = w.N;
            float cell = w.Cell, size = w.Size;
            int seed = Hash.Seed(c.Seed, "relief"), layoutSeed = Hash.Seed(c.Seed, "layout");
            float maxElev = Math.Max(10f, c.Map.MaxElevation);
            float scale = maxElev / 900f;                    // échelle verticale du monde
            float amp = Math.Max(0f, R.Amplitude) * scale;
            float fs = MathU.Clamp(R.FeatureScale, 0.2f, 4f);
            float hillF = 1f / (850f * fs), roughF = 1f / (190f * fs);
            float damping = MathU.Lerp(1.1f, 0.1f, MathU.Clamp01(R.Steepness));
            int hillOct = Octaves(850f * fs, 2.02f, cell, 7), roughOct = Octaves(190f * fs, 2.1f, cell, 5);
            float sharp = MathU.Clamp01(R.PeakSharpness);
            float valleyMix = 0.3f + 0.55f * MathU.Clamp01(R.ValleyDepth);
            float mean = Math.Max(0.5f, R.MeanElevation);
            float windA = c.Climate.WindDirection * MathU.Deg2Rad;
            float windX = -(float)Math.Sin(windA), windY = -(float)Math.Cos(windA); // sens de déplacement du vent

            var regions = w.Regions;
            var kp = new KindParams[regions.Count];
            for (int i = 0; i < regions.Count; i++) kp[i] = ParamsFor(regions[i], mean, scale);
            var bg = new KindParams { Base = mean, Hill = 26f, Rough = 0.8f };

            var h = new Field(n, n);
            var mountainEnv = new Field(n, n);
            Parallel.For(0, n, y =>
            {
                for (int x = 0; x < n; x++)
                {
                    int i = y * n + x;
                    float px = x * cell, py = y * cell;
                    float cd = w.CoastDist.D[i];
                    float cliff = w.Cliffness.D[i];
                    if (cd <= 0f)
                    {
                        h.D[i] = -OceanDepth(c, -cd, cliff, px, py, seed, size);
                        continue;
                    }

                    float wx = px, wy = py;
                    LayoutStage.WarpPoint(w, layoutSeed, ref wx, ref wy);

                    // --- Mélange des paramètres des régions de base.
                    float total = 0.3f, baseE = bg.Base * 0.3f, hill = bg.Hill * 0.3f, rough = bg.Rough * 0.3f;
                    float dune = 0f, canyon = 0f, badland = 0f, rock = 0f, valley = 0f, valleyFloor = 0f, extra = 0f;
                    for (int r = 0; r < regions.Count; r++)
                    {
                        Region reg = regions[r];
                        if (reg.IsMountain) continue;
                        float inf = reg.Influence(wx, wy);
                        if (inf <= 0f) continue;
                        if (reg.Kind == RegionKind.Valley)
                        {
                            if (inf > valley) { valley = inf; valleyFloor = reg.Spec.Elevation > 0 ? reg.Spec.Elevation : Math.Max(4f, mean * 0.5f); }
                            continue;
                        }
                        if (reg.Kind == RegionKind.Crater)
                        {
                            extra += Crater(reg, wx, wy, scale);
                            continue;
                        }
                        // Plateaux et canyons : bords francs (escarpements) plutôt qu'une pente douce.
                        float wgt = reg.Kind == RegionKind.Plateau || reg.Kind == RegionKind.Canyons ? MathU.Smooth(0.3f, 0.7f, inf) : inf;
                        wgt *= 2.5f;
                        total += wgt;
                        baseE += kp[r].Base * wgt;
                        hill += kp[r].Hill * wgt;
                        rough += kp[r].Rough * wgt;
                        dune += kp[r].Dune * wgt;
                        canyon += kp[r].Canyon * wgt;
                        badland += kp[r].Badland * wgt;
                        rock += kp[r].Rock * wgt;
                    }
                    float inv = 1f / total;
                    baseE *= inv; hill *= inv; rough *= inv; dune *= inv; canyon *= inv; badland *= inv; rock *= inv;

                    // --- Montagnes : enveloppe des lignes de crête, modulée par un bruit à crêtes.
                    float mtn = 0f, env = 0f, foot = 0f;
                    for (int r = 0; r < regions.Count; r++)
                    {
                        Region reg = regions[r];
                        if (!reg.IsMountain) continue;
                        float e, f, lambda;
                        MountainEnvelope(reg, wx, wy, sharp, out e, out f, out lambda);
                        if (f > foot) foot = f;
                        if (e <= 0f) continue;
                        if (reg.Kind == RegionKind.Volcano)
                        {
                            float nd = reg.NormDist(wx, wy);
                            float cone = reg.Height * e;
                            if (nd < 0.14f) cone -= reg.Height * 0.16f * (1f - nd / 0.14f) * (1f - nd / 0.14f);
                            float gullies = Noise.Ridged(NoiseBasis.Perlin, wx / (reg.Rx * 0.35f), wy / (reg.Rx * 0.35f), reg.Seed, 4, 2.2f, 0.5f, 1.4f);
                            cone *= 0.9f + 0.1f * gullies;
                            mtn = SmoothMax(mtn, cone);
                        }
                        else
                        {
                            float lx = wx / (lambda * fs), ly = wy / (lambda * fs);
                            float ridge = Noise.Ridged(NoiseBasis.Perlin, lx, ly, reg.Seed, Octaves(lambda * fs, 2.05f, cell, 7), 2.05f, 0.52f, MathU.Lerp(1f, 2.3f, sharp));
                            float mid = Noise.Fbm(NoiseBasis.Simplex, lx * 4.3f, ly * 4.3f, reg.Seed + 17, 3, 2f, 0.5f);
                            float body = reg.Height * e * (MathU.Lerp(1f, 0.22f + 0.78f * ridge, valleyMix) + 0.07f * mid * R.Roughness * 2f);
                            mtn = SmoothMax(mtn, Math.Max(0f, body));
                        }
                        if (e > env) env = e;
                    }
                    mtn *= 1f - 0.88f * valley;

                    // --- Collines et rugosité.
                    float hills = Noise.Eroded(wx * hillF, wy * hillF, seed, hillOct, 2.02f, 0.5f, damping);
                    float broad = Noise.Fbm(NoiseBasis.Simplex, wx * hillF * 0.31f + 40f, wy * hillF * 0.31f - 12f, seed + 5, 3, 2f, 0.5f);
                    float hillAmp = (hill + 58f * foot * (1f - env)) * R.HillAmount * amp * (1f - 0.6f * valley);
                    float roughAmp = (9f + 0.05f * mtn / Math.Max(0.2f, scale)) * rough * R.Roughness * 2f * amp;
                    float land = baseE + hillAmp * (0.62f * hills + 0.38f * broad + 0.35f)
                               + roughAmp * Noise.Fbm(NoiseBasis.Perlin, px * roughF, py * roughF, seed + 91, roughOct, 2.1f, 0.5f)
                               + 0.10f * maxElev * foot * foot * (1f - valley);
                    land = MathU.Lerp(land, valleyFloor + (land - baseE) * 0.35f, valley);
                    land += mtn + extra;

                    // --- Formes particulières des régions.
                    if (canyon > 0.01f)
                    {
                        float cx = px, cy = py;
                        Noise.Warp(ref cx, ref cy, seed + 301, 1f / 700f, 130f, 2);
                        float v = Math.Abs(Noise.Fbm(NoiseBasis.Simplex, cx / (950f * fs), cy / (950f * fs), seed + 303, 3, 2f, 0.5f));
                        float channel = 1f - MathU.Smooth(0.02f, 0.16f, v), walls = 1f - MathU.Smooth(0.16f, 0.4f, v);
                        float depth = Math.Min((land - mean) * 0.85f, 170f * scale);
                        if (depth > 0f) land -= canyon * depth * (0.72f * channel + 0.28f * walls);
                        land = MathU.Lerp(land, Strata(land, 16f * scale), 0.55f * canyon);
                    }
                    if (badland > 0.01f)
                    {
                        float bl = Noise.Ridged(NoiseBasis.Perlin, px / 240f, py / 240f, seed + 401, Octaves(240f, 2.2f, cell, 5), 2.2f, 0.55f, 2.2f);
                        land += badland * (30f * bl - 11f) * amp;
                        land = MathU.Lerp(land, Strata(land, 6.5f * scale), 0.45f * badland);
                    }
                    if (rock > 0.01f)
                    {
                        float f1, f2;
                        Noise.Worley(px / 62f, py / 62f, seed + 501, out f1, out f2);
                        float tor = Math.Max(0f, 0.5f - f1) * 2f;
                        land += rock * tor * tor * 16f * amp;
                    }
                    if (land < 0.5f) land = 0.5f;

                    // --- Profil du littoral : plage en pente douce ou falaise.
                    cliff = MathU.Clamp01(cliff + MathU.Smooth(0.2f, 0.55f, env) * 0.75f);
                    float bw = Math.Max(cell, R.BeachWidth);
                    float plainW = bw * 5f + 0.03f * size;
                    float floor = cd < bw ? 0.15f + 2.2f * (cd / bw) : 2.35f + Math.Min(6f, (cd - bw) * 0.012f);
                    float low = floor + Math.Max(0f, land - floor) * MathU.Smooth(bw * 0.7f, plainW, cd);
                    float cliffH = Math.Max(1f, R.CliffHeight) * (0.55f + 0.9f * (0.5f + 0.5f * Noise.Perlin(px / 320f, py / 320f, seed + 601)));
                    float high = Math.Min(land + cliffH * 0.2f, cliffH) * MathU.Smooth(0f, Math.Max(1.6f * cell, 12f), cd)
                               + Math.Max(0f, land - cliffH) * MathU.Smooth(0f, plainW * 0.5f, cd);
                    h.D[i] = Math.Max(0.1f, MathU.Lerp(low, high, cliff));
                    mountainEnv.D[i] = env;
                }
            });

            ApplyNoiseLayers(w, h);

            var ctx = new MaskContext(w, h, "relief");
            Field mod = MaskEngine.Modifier(ctx, "height");
            if (mod != null)
                for (int i = 0; i < h.D.Length; i++)
                    if (h.D[i] > 0f) h.D[i] = Math.Max(0.1f, h.D[i] + mod.D[i]);
            FilterLibrary.Apply(ctx, h, "relief");

            Normalize(h, maxElev + c.Map.SeaLevel);
            if (c.Map.SeaLevel != 0f)
                for (int i = 0; i < h.D.Length; i++) h.D[i] -= c.Map.SeaLevel;

            w.Relief0 = h;
            w.MountainEnv = mountainEnv;
            BuildSea(w, h);
        }

        /// <summary>Met le relief à l'échelle pour que le point culminant soit exactement à l'altitude maximale demandée.</summary>
        public static void Normalize(Field h, float maxElev)
        {
            const float Pivot = 5f;
            float min, max;
            h.MinMax(out min, out max);
            if (max <= Pivot + 0.5f) return;
            float s = (maxElev - Pivot) / (max - Pivot);
            if (Math.Abs(s - 1f) < 1e-4f) return;
            for (int i = 0; i < h.D.Length; i++)
                if (h.D[i] > Pivot) h.D[i] = Pivot + (h.D[i] - Pivot) * s;
        }

        /// <summary>Mer = cellules sous le niveau 0 reliées au bord de la carte. Recalcule la distance signée au rivage.</summary>
        private static void BuildSea(World w, Field h)
        {
            int n = w.N;
            var ocean = new bool[n * n];
            w.SeaDist = new Field(n, n);
            bool any = false;
            if (w.HasSea)
            {
                var stack = new int[n * n];
                int top = 0;
                for (int i = 0; i < n; i++)
                {
                    foreach (int b in new[] { i, (n - 1) * n + i, i * n, i * n + n - 1 })
                        if (!ocean[b] && h.D[b] <= 0f) { ocean[b] = true; stack[top++] = b; }
                }
                while (top > 0)
                {
                    int i = stack[--top];
                    any = true;
                    int x = i % n, y = i / n;
                    if (x > 0 && !ocean[i - 1] && h.D[i - 1] <= 0f) { ocean[i - 1] = true; stack[top++] = i - 1; }
                    if (x < n - 1 && !ocean[i + 1] && h.D[i + 1] <= 0f) { ocean[i + 1] = true; stack[top++] = i + 1; }
                    if (y > 0 && !ocean[i - n] && h.D[i - n] <= 0f) { ocean[i - n] = true; stack[top++] = i - n; }
                    if (y < n - 1 && !ocean[i + n] && h.D[i + n] <= 0f) { ocean[i + n] = true; stack[top++] = i + n; }
                }
            }
            w.Ocean = ocean;
            if (!any)
            {
                for (int i = 0; i < w.SeaDist.D.Length; i++) w.SeaDist.D[i] = 1e6f;
                return;
            }
            var land = new bool[ocean.Length];
            bool anyLand = false;
            for (int i = 0; i < ocean.Length; i++) { land[i] = !ocean[i]; anyLand |= land[i]; }
            Field toOcean = Algo.Distance(ocean, n, n);
            Field toLand = anyLand ? Algo.Distance(land, n, n) : new Field(n, n, 1e6f);
            for (int i = 0; i < ocean.Length; i++)
                w.SeaDist.D[i] = ocean[i] ? -(toLand.D[i] - 0.5f) * w.Cell : (toOcean.D[i] - 0.5f) * w.Cell;
        }

        /// <summary>
        /// Nombre d'octaves utiles : on s'arrête avant que la longueur d'onde passe sous 4 cellules. En dessous, la grille
        /// ne peut plus représenter le bruit, qui se transforme en moucheté cellule par cellule.
        /// </summary>
        public static int Octaves(float wavelength, float lacunarity, float cell, int max)
        {
            int o = 1;
            float l = wavelength;
            while (o < max && l / lacunarity >= 4f * cell) { l /= lacunarity; o++; }
            return o;
        }

        private static float SmoothMax(float a, float b)
        {
            if (a <= 0f) return b;
            if (b <= 0f) return a;
            double p = a * (double)a * a * a + b * (double)b * b * b;
            return (float)Math.Sqrt(Math.Sqrt(p));
        }

        /// <summary>Enveloppe d'un relief en un point : e (0..1, hauteur relative), f (0..1, emprise élargie des contreforts), lambda (échelle du bruit).</summary>
        private static void MountainEnvelope(Region reg, float px, float py, float sharp, out float e, out float f, out float lambda)
        {
            e = 0f;
            f = 0f;
            lambda = Math.Max(reg.Rx, reg.Ry);
            if (reg.Spines.Count == 0)
            {
                float nd = reg.NormDist(px, py);
                float t = MathU.Clamp01(1f - nd);
                e = MathU.Lerp(t * t * (3f - 2f * t), (float)Math.Pow(t, reg.Kind == RegionKind.Volcano ? 1.35f : 2.1f), reg.Kind == RegionKind.Volcano ? 1f : sharp);
                f = MathU.Clamp01(1f - nd / 1.9f);
                lambda = Math.Min(reg.Rx, reg.Ry) * 1.1f;
                return;
            }
            double sum = 0;
            float widest = 0f;
            for (int s = 0; s < reg.Spines.Count; s++)
            {
                float along;
                float d = Region.SpineDistance(reg.Spines[s], px, py, out along);
                float width = reg.SpineWidth[s];
                float t = 1f - d / (width * 1.75f);
                float ft = 1f - d / (width * 3.4f);
                if (ft > f) f = ft;
                if (t <= 0f) continue;
                float shape = MathU.Lerp(t * t * (3f - 2f * t), (float)Math.Pow(t, 2.1f), sharp);
                // Les crêtes s'abaissent vers leurs extrémités ; la crête principale d'une chaîne aussi à son origine.
                float taper = 1f - 0.5f * MathU.Smooth(0.5f, 1f, along);
                if (reg.Kind == RegionKind.Range && s == 0) taper *= 1f - 0.5f * MathU.Smooth(0.5f, 0f, along);
                float saddle = 0.8f + 0.2f * Noise.Perlin(along * 3.7f + s * 9.1f, reg.Seed * 0.001f, reg.Seed);
                float v = shape * reg.SpineHeight[s] * taper * saddle;
                sum += v * (double)v * v;
                if (width > widest) widest = width;
            }
            e = MathU.Clamp01((float)Math.Pow(sum, 1.0 / 3.0));
            f = MathU.Clamp01(f);
            lambda = Math.Max(widest, 1f) * 3.3f;
        }

        private static float Crater(Region reg, float px, float py, float scale)
        {
            float nd = reg.NormDist(px, py);
            if (nd >= 1.5f) return 0f;
            float depth = (reg.Spec.Elevation > 0 ? reg.Spec.Elevation : 70f * scale) * Math.Max(0f, reg.Spec.Relief);
            float bowl = nd < 0.8f ? -(1f - (nd / 0.8f) * (nd / 0.8f)) : 0f;
            float rim = (float)Math.Exp(-(nd - 0.85f) * (nd - 0.85f) / 0.03f) * 0.42f;
            return depth * (bowl + rim);
        }

        /// <summary>Champ de dunes transversales : crêtes sinueuses perpendiculaires au vent, versant au vent doux, versant sous le vent raide.</summary>
        public static float Dunes(float px, float py, float windX, float windY, int seed, float lambda = 115f)
        {
            float Lambda = lambda;
            float s = px * windX + py * windY;
            float bend = Noise.Fbm(NoiseBasis.Simplex, px / (Lambda * 3.2f), py / (Lambda * 3.2f), seed + 701, 2, 2f, 0.5f);
            float size = 0.45f + 0.55f * (0.5f + 0.5f * Noise.Perlin(px / (Lambda * 6f), py / (Lambda * 6f), seed + 703));
            float big = Saw((s + bend * Lambda * 0.9f) / Lambda) * size;
            float small = Saw((s + bend * Lambda * 0.5f) / (Lambda * 0.27f) + 0.37f) * 0.22f;
            return big + small;
        }

        private static float Saw(float t)
        {
            float x = t - (float)Math.Floor(t);
            float v = x < 0.8f ? x / 0.8f : (1f - x) / 0.2f;
            return v * v * (3f - 2f * v);
        }

        /// <summary>Strates : paliers adoucis, comme des couches de roche plus ou moins résistantes.</summary>
        private static float Strata(float h, float step)
        {
            float t = h / step;
            float k = (float)Math.Floor(t), f = t - k;
            float shaped = f < 0.7f ? f * 0.25f / 0.7f : 0.25f + (f - 0.7f) / 0.3f * 0.75f;
            return (k + shaped) * step;
        }

        private static float OceanDepth(WorldConfig c, float d, float cliff, float px, float py, int seed, float size)
        {
            float maxDepth = Math.Max(2f, c.Map.OceanDepth);
            float shelfDepth = Math.Min(maxDepth * 0.35f, 30f);
            float shelfW = Math.Max(10f, c.Relief.ShelfWidth) / (1f + cliff * 1.5f);
            float near = d / shelfW;
            float depth = near < 1f
                ? 0.4f + shelfDepth * (float)Math.Pow(near, 1.25f)
                : shelfDepth + (maxDepth - shelfDepth) * MathU.Smooth(0f, 1f, (d - shelfW) / (shelfW * 2.5f + 0.05f * size));
            depth *= 1f + 0.07f * Noise.Fbm(NoiseBasis.Simplex, px / 260f, py / 260f, seed + 801, 3, 2f, 0.5f);
            return Math.Max(0.3f, depth);
        }

        /// <summary>Pile de bruit de l'utilisateur : couches ajoutées, multipliées ou combinées au relief des régions.</summary>
        private static void ApplyNoiseLayers(World w, Field h)
        {
            List<NoiseLayer> layers = w.Config.Noise;
            if (layers == null || layers.Count == 0) return;
            int n = w.N;
            float cell = w.Cell;
            for (int l = 0; l < layers.Count; l++)
            {
                NoiseLayer layer = layers[l];
                if (!layer.Enabled) continue;
                Field mask = MaskEngine.Evaluate(new MaskContext(w, h, "relief"), layer.Mask);
                int seed = Hash.Seed(w.Config.Seed, "noise" + l) + layer.SeedOffset * 7919;
                float f = 1f / Math.Max(1f, layer.Wavelength);
                int oct = MathU.Clamp(layer.Octaves, 1, 12);
                Parallel.For(0, n, y =>
                {
                    for (int x = 0; x < n; x++)
                    {
                        int i = y * n + x;
                        float cur = h.D[i];
                        if (layer.LandOnly && cur <= 0f) continue;
                        float px = x * cell, py = y * cell;
                        if (layer.Warp > 0f) Noise.Warp(ref px, ref py, seed + 3, f * 0.6f, layer.Warp, 2);
                        float v = Noise.Fractal(layer.Fractal, layer.Basis, px * f, py * f, seed, oct, layer.Lacunarity, layer.Gain, layer.Sharpness) * layer.Amplitude;
                        float m = mask == null ? 1f : mask.D[i];
                        if (layer.LandOnly) m *= MathU.Smooth(0f, cell * 3f, w.CoastDist.D[i]);
                        float r;
                        switch (layer.Blend)
                        {
                            case BlendOp.Subtract: r = cur - v; break;
                            case BlendOp.Multiply: r = cur * (1f + v / Math.Max(1f, Math.Abs(layer.Amplitude))); break;
                            case BlendOp.Max: r = Math.Max(cur, v); break;
                            case BlendOp.Min: r = Math.Min(cur, v); break;
                            case BlendOp.Replace: r = v; break;
                            default: r = cur + v; break;
                        }
                        r = cur + (r - cur) * m;
                        h.D[i] = layer.LandOnly ? Math.Max(0.1f, r) : r;
                    }
                });
            }
        }
    }
}
