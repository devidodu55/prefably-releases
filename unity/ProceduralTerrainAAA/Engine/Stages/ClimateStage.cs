using System;
using System.Threading.Tasks;

namespace TerrainEngine
{
    /// <summary>
    /// Étape 4 — Climat. Température (latitude, altitude, océan, régions), puis précipitations par transport d'humidité :
    /// l'air se charge au-dessus de la mer, est poussé par le vent dominant, se vide sur les versants qu'il gravit et
    /// redescend sec de l'autre côté (ombre pluviométrique). Viennent ensuite la neige et les glaciers.
    /// </summary>
    public static class ClimateStage
    {
        public static void Run(World w)
        {
            WorldConfig c = w.Config;
            ClimateSettings C = c.Climate;
            int n = w.N;
            int seed = Hash.Seed(c.Seed, "climate");
            Field h = w.Relief1;

            // --- Grille climatique basse résolution : le climat varie lentement dans l'espace.
            int m = Math.Min(n, 193);
            float toSim = (n - 1f) / (m - 1f);
            Field hLow = h.Resample(m, m);
            hLow.Blur(1f, 1);
            var seaLow = new bool[m * m];
            for (int y = 0; y < m; y++)
            for (int x = 0; x < m; x++)
                seaLow[y * m + x] = w.Ocean[Math.Min(n - 1, (int)Math.Round(y * toSim)) * n + Math.Min(n - 1, (int)Math.Round(x * toSim))];

            Field rainLow = Advect(w, hLow, seaLow, m);
            var ctx = new MaskContext(w, h, "climat");
            Field rainMod = MaskEngine.Modifier(ctx, "rainfall");
            Field tempMod = MaskEngine.Modifier(ctx, "temperature");

            var temp = new Field(n, n);
            var rain = new Field(n, n);
            float variation = MathU.Clamp01(C.Variation);
            float ocean = MathU.Clamp01(C.OceanInfluence);
            float back = (m - 1f) / (n - 1f);
            Parallel.For(0, n, y =>
            {
                float v = y / (float)(n - 1);
                for (int x = 0; x < n; x++)
                {
                    int i = y * n + x;
                    float u = x / (float)(n - 1);
                    float px = x * w.Cell, py = y * w.Cell;
                    float elev = Math.Max(0f, h.D[i]);

                    float t = C.Temperature + C.LatitudeGradient * (0.5f - v);
                    float noiseT = Noise.Fbm(NoiseBasis.Simplex, u * 2.3f + 5f, v * 2.3f - 3f, seed, 3, 2f, 0.5f);
                    t += noiseT * 2.6f * variation;
                    float p = rainLow.SampleGrid(x * back, y * back);
                    float noiseP = Noise.Fbm(NoiseBasis.Simplex, u * 3.1f - 17f, v * 3.1f + 23f, seed + 31, 3, 2f, 0.5f);
                    p *= 1f + noiseP * 0.45f * variation;

                    for (int r = 0; r < w.Regions.Count; r++)
                    {
                        RegionSpec spec = w.Regions[r].Spec;
                        if (spec.Temperature == 0f && spec.Moisture == 1f) continue;
                        float inf = w.RegionInfluence(r, x, y);
                        if (inf <= 0f) continue;
                        t += spec.Temperature * inf;
                        p *= 1f + (spec.Moisture - 1f) * inf;
                    }

                    // L'océan tempère : il réchauffe les climats froids et rafraîchit les climats chauds près des côtes.
                    float coastal = 1f - MathU.Smooth(0f, 0.35f * w.Size, Math.Abs(w.SeaDist.D[i]));
                    t += ocean * coastal * (t < 12f ? 1.5f : -1.5f) * (w.HasSea ? 1f : 0f);
                    t -= C.LapseRate * elev / 1000f;

                    if (tempMod != null) t += tempMod.D[i];
                    if (rainMod != null) p *= Math.Max(0f, 1f + rainMod.D[i]);
                    temp.D[i] = t;
                    rain.D[i] = MathU.Clamp(p, 5f, 8000f);
                }
            });

            w.Temperature = temp;
            w.Rainfall = rain;
            Field slope = Algo.SlopeDegrees(h, w.Cell);
            Field curv = Algo.Curvature(h, w.Cell);
            w.Snow = c.Erosion.Snow ? SnowCover(w, h, slope, curv) : new Field(n, n);
            w.Relief2 = h;
            w.Ice = new Field(n, n);
            if (c.Erosion.Glaciers && c.Erosion.Snow) Glaciers(w, slope);
        }

        // ------------------------------------------------------------------------------------------ Transport d'humidité

        /// <summary>Précipitations annuelles (mm) sur la grille climatique, par advection de l'humidité le long du vent dominant.</summary>
        private static Field Advect(World w, Field h, bool[] sea, int m)
        {
            ClimateSettings C = w.Config.Climate;
            float a = C.WindDirection * MathU.Deg2Rad;
            float dx = -(float)Math.Sin(a), dy = -(float)Math.Cos(a); // sens de déplacement de l'air
            float cellM = w.Size / (m - 1);
            const float Step = 1.5f; // cellules : assez pour que l'amont soit toujours déjà calculé
            float stepM = Step * cellM;
            float shadow = MathU.Clamp01(C.RainShadow);
            float oceanInf = MathU.Clamp01(C.OceanInfluence);

            // Longueurs caractéristiques proportionnelles à la carte : l'effet reste lisible quelle que soit sa taille.
            float flatLen = 6f * w.Size, oroLen = 0.7f * w.Size, seaLen = 0.12f * w.Size, landLen = 3f * w.Size;
            float boundary = w.HasSea ? 0.55f + 0.4f * oceanInf : 0.6f;

            // Ordre de balayage : de l'amont vers l'aval du vent.
            var order = new int[m * m];
            var key = new float[m * m];
            for (int i = 0; i < order.Length; i++)
            {
                order[i] = i;
                key[i] = (i % m) * dx + (i / m) * dy;
            }
            Array.Sort(key, order);

            var humidity = new Field(m, m);
            var rain = new Field(m, m);
            for (int k = 0; k < order.Length; k++)
            {
                int i = order[k];
                int x = i % m, y = i / m;
                float ux = x - dx * Step, uy = y - dy * Step;
                bool outside = ux < 0f || uy < 0f || ux > m - 1 || uy > m - 1;
                float qIn = outside ? boundary : humidity.SampleGrid(ux, uy);
                float hUp = outside ? h.D[i] : h.SampleGrid(ux, uy);
                float climb = (Math.Max(0f, h.D[i]) - Math.Max(0f, hUp)) / stepM; // pente le long du vent
                float up = MathU.Clamp(climb / 0.22f, 0f, 1.6f);
                float down = MathU.Clamp(-climb / 0.22f, 0f, 1f);

                float q = qIn;
                float intensity;
                if (sea[i])
                {
                    q += (1f - q) * (1f - (float)Math.Exp(-stepM / seaLen)) * (0.5f + 0.5f * oceanInf);
                    intensity = q;
                }
                else
                {
                    q += (0.6f - q) * (1f - (float)Math.Exp(-stepM / landLen)); // évapotranspiration des terres
                    intensity = q * (1f + 2.2f * shadow * up) * (1f - 0.4f * shadow * down);
                    float loss = 1f - (float)Math.Exp(-stepM / flatLen - shadow * up * stepM / oroLen);
                    q -= q * loss;
                }
                humidity.D[i] = MathU.Clamp01(q);
                rain.D[i] = intensity;
            }
            rain.Blur(2f, 2);
            float baseMm = 1000f * Math.Max(0f, C.Rainfall);
            for (int i = 0; i < rain.D.Length; i++) rain.D[i] *= baseMm;
            return rain;
        }

        // ------------------------------------------------------------------------------------------ Neige et glace

        /// <summary>Couverture neigeuse 0..1 : froid et précipitations, moins ce qui glisse des pentes raides et ce que le vent arrache aux crêtes.</summary>
        private static Field SnowCover(World w, Field h, Field slope, Field curv)
        {
            int n = w.N;
            var snow = new Field(n, n);
            int seed = Hash.Seed(w.Config.Seed, "snow");
            Parallel.For(0, n, y =>
            {
                for (int x = 0; x < n; x++)
                {
                    int i = y * n + x;
                    if (w.Ocean[i]) continue;
                    float t = w.Temperature.D[i] + 1.2f * Noise.Perlin(x * w.Cell / 240f, y * w.Cell / 240f, seed);
                    float cold = MathU.Smooth(2.5f, -3.5f, t);
                    if (cold <= 0f) continue;
                    float supply = MathU.Smooth(40f, 520f, w.Rainfall.D[i]) * 0.75f + 0.25f;
                    float shed = 1f - MathU.Smooth(36f, 58f, slope.D[i]);
                    float shelter = MathU.Clamp(1f - curv.D[i] * 0.9f, 0.55f, 1.35f); // creux abrités, crêtes soufflées
                    snow.D[i] = MathU.Clamp01(cold * supply * shed * shelter);
                }
            });
            return snow;
        }

        /// <summary>
        /// Glaciers : la neige des hauts bassins s'écoule vers l'aval ; là où ce flux est fort et le climat encore froid,
        /// une langue de glace occupe la vallée et en arrondit le fond (vallée en auge).
        /// </summary>
        private static void Glaciers(World w, Field slope)
        {
            int n = w.N;
            bool anyCold = false;
            for (int i = 0; i < w.Snow.D.Length && !anyCold; i++) anyCold = w.Snow.D[i] > 0.5f;
            if (!anyCold) return;

            Field h = w.Relief1;
            var outlet = new bool[n * n];
            for (int i = 0; i < outlet.Length; i++)
            {
                int x = i % n, y = i / n;
                outlet[i] = w.Ocean[i] || (!w.HasSea && (x == 0 || y == 0 || x == n - 1 || y == n - 1));
            }
            FlowGraph g = Algo.Route(h.D, n, n, outlet);
            var flux = new float[n * n];
            for (int i = 0; i < flux.Length; i++) flux[i] = w.Snow.D[i] > 0.5f ? w.Snow.D[i] : 0f;
            for (int c = g.Count - 1; c >= 0; c--)
            {
                int i = g.Order[c];
                int r = g.Receiver[i];
                if (r >= 0 && !outlet[r]) flux[r] += flux[i];
            }
            // Seuil : un bassin d'accumulation d'environ 0,6 % de la carte alimente une langue glaciaire.
            float threshold = n * (float)n * 0.0022f;
            var ice = new Field(n, n);
            bool any = false;
            for (int i = 0; i < flux.Length; i++)
            {
                if (flux[i] < threshold || w.Temperature.D[i] > 2.5f || slope.D[i] > 40f) continue;
                ice.D[i] = MathU.Smooth(threshold, threshold * 3f, flux[i]) * MathU.Smooth(2.5f, -1.5f, w.Temperature.D[i]);
                any |= ice.D[i] > 0f;
            }
            if (!any) return;
            ice.Blur(Math.Max(1.5f, 45f / w.Cell), 2);
            float max = 0f;
            for (int i = 0; i < ice.D.Length; i++) if (ice.D[i] > max) max = ice.D[i];
            if (max <= 0f) return;
            for (int i = 0; i < ice.D.Length; i++) ice.D[i] = MathU.Clamp01(ice.D[i] / max * 1.6f);

            // Modelé glaciaire : fond de vallée élargi et aplani.
            Field smooth = h.Clone();
            smooth.Blur(Math.Max(2f, 60f / w.Cell), 2);
            Field shaped = h.Clone();
            for (int i = 0; i < shaped.D.Length; i++)
            {
                float k = ice.D[i];
                if (k <= 0f || w.Ocean[i]) continue;
                shaped.D[i] = Math.Max(0.05f, MathU.Lerp(h.D[i], Math.Min(h.D[i], smooth.D[i]) - 2f * k, k * 0.7f));
            }
            w.Ice = ice;
            w.Relief2 = shaped;
        }
    }
}
