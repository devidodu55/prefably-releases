using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace TerrainEngine
{
    /// <summary>
    /// Filtres procéduraux réutilisables appliqués à la hauteur, sur toute la carte ou dans la zone d'un masque.
    /// Pour en ajouter un : <c>FilterLibrary.Register("nom", (ctx, height, spec, mask) => { … })</c>.
    /// </summary>
    public delegate void FilterFunc(MaskContext ctx, Field height, FilterSpec spec, Field mask);

    public static class FilterLibrary
    {
        private static readonly Dictionary<string, FilterFunc> Filters = new Dictionary<string, FilterFunc>(StringComparer.OrdinalIgnoreCase);
        public static readonly Dictionary<string, string> Descriptions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        static FilterLibrary()
        {
            Register("terrace", "Découpe le relief en terrasses (paramètres : steps, sharpness).", Terrace);
            Register("smooth", "Adoucit le relief (paramètre : radius, en mètres).", Smooth);
            Register("sharpen", "Accentue arêtes et talwegs (paramètre : radius, en mètres).", Sharpen);
            Register("flatten", "Aplanit vers une altitude (paramètre : level, en mètres ; par défaut la moyenne de la zone).", Flatten);
            Register("raise", "Élève ou abaisse le terrain (paramètre : amount, en mètres ; négatif pour creuser).", Raise);
            Register("canyon", "Creuse un réseau de gorges sinueuses (paramètres : depth, wavelength).", Canyon);
            Register("ridge", "Ajoute des crêtes rocheuses (paramètres : amplitude, wavelength).", Ridge);
            Register("noise", "Ajoute un relief de bruit fractal (paramètres : amplitude, wavelength, octaves).", AddNoise);
            Register("plateau", "Écrête le relief au-dessus d'une altitude pour former un plateau (paramètres : level, softness).", Plateau);
            Register("thermal", "Fait s'ébouler les pentes trop raides de la zone (paramètres : angle, iterations).", Thermal);
        }

        public static void Register(string name, string description, FilterFunc func)
        {
            Filters[name] = func;
            Descriptions[name] = description;
        }

        public static IEnumerable<string> Names { get { return Filters.Keys; } }

        /// <summary>Applique, dans l'ordre, tous les filtres prévus pour ce moment du pipeline (« relief » ou « erosion »).</summary>
        public static void Apply(MaskContext ctx, Field height, string when)
        {
            foreach (FilterSpec spec in ctx.World.Config.Filters)
            {
                if (!spec.Enabled || !string.Equals(spec.When ?? "erosion", when, StringComparison.OrdinalIgnoreCase)) continue;
                FilterFunc func;
                if (!Filters.TryGetValue(spec.Type ?? "", out func))
                {
                    ctx.World.Report(Severity.Error, "filter." + when + "." + spec.Type, "Filtre inconnu : « " + spec.Type + " ». Filtres disponibles : " + string.Join(", ", Filters.Keys) + ".");
                    continue;
                }
                Field mask = MaskEngine.Evaluate(ctx, spec.Mask);
                func(ctx, height, spec, mask);
            }
        }

        public static string Key(WorldConfig c, string when)
        {
            var list = new List<object>();
            foreach (FilterSpec f in c.Filters)
                if (f.Enabled && string.Equals(f.When ?? "erosion", when, StringComparison.OrdinalIgnoreCase)) list.Add(JsonMapper.ToJson(f));
            return Json.Write(list);
        }

        private static float P(FilterSpec s, string name, float fallback)
        {
            float v;
            return s.Params != null && s.Params.TryGetValue(name, out v) ? v : fallback;
        }

        /// <summary>Mélange le résultat d'un filtre avec l'original selon le masque et la force. Seules les terres émergées sont modifiées.</summary>
        private static void Blend(Field height, Field mask, float strength, Func<int, float, float> compute)
        {
            int n = height.W;
            Parallel.For(0, height.H, y =>
            {
                for (int x = 0; x < n; x++)
                {
                    int i = y * n + x;
                    float h = height.D[i];
                    if (h <= 0f) continue;
                    float m = (mask == null ? 1f : mask.D[i]) * strength;
                    if (m <= 0f) continue;
                    float target = compute(i, h);
                    height.D[i] = Math.Max(0.05f, h + (target - h) * MathU.Clamp01(m));
                }
            });
        }

        private static void Terrace(MaskContext ctx, Field height, FilterSpec s, Field mask)
        {
            float min, max;
            height.MinMax(out min, out max);
            min = Math.Max(0f, min);
            float steps = Math.Max(2f, P(s, "steps", 6f));
            float sharp = MathU.Clamp01(P(s, "sharpness", 0.7f));
            float stepH = (max - min) / steps;
            if (stepH <= 0f) return;
            Blend(height, mask, s.Strength, (i, h) =>
            {
                float t = (h - min) / stepH;
                float k = (float)Math.Floor(t), f = t - k;
                // Replat large puis ressaut : la netteté règle la part du palier occupée par le ressaut.
                float edge = MathU.Lerp(0.5f, 0.08f, sharp);
                float shaped = f < 1f - edge ? f * 0.15f / (1f - edge) : 0.15f + (f - (1f - edge)) / edge * 0.85f;
                return min + (k + shaped) * stepH;
            });
        }

        private static void Smooth(MaskContext ctx, Field height, FilterSpec s, Field mask)
        {
            Field blurred = height.Clone();
            blurred.Blur(Math.Max(1f, P(s, "radius", 40f) / ctx.World.Cell), 2);
            Blend(height, mask, s.Strength, (i, h) => blurred.D[i]);
        }

        private static void Sharpen(MaskContext ctx, Field height, FilterSpec s, Field mask)
        {
            Field blurred = height.Clone();
            blurred.Blur(Math.Max(1f, P(s, "radius", 30f) / ctx.World.Cell), 2);
            Blend(height, mask, 1f, (i, h) => h + (h - blurred.D[i]) * s.Strength);
        }

        private static void Flatten(MaskContext ctx, Field height, FilterSpec s, Field mask)
        {
            float level = P(s, "level", float.NaN);
            if (float.IsNaN(level))
            {
                double sum = 0, weight = 0;
                for (int i = 0; i < height.D.Length; i++)
                {
                    float m = mask == null ? 1f : mask.D[i];
                    if (height.D[i] <= 0f || m <= 0f) continue;
                    sum += height.D[i] * m;
                    weight += m;
                }
                level = weight > 0 ? (float)(sum / weight) : 0f;
            }
            Blend(height, mask, s.Strength, (i, h) => level);
        }

        private static void Raise(MaskContext ctx, Field height, FilterSpec s, Field mask)
        {
            float amount = P(s, "amount", 20f);
            Blend(height, mask, 1f, (i, h) => h + amount * s.Strength);
        }

        private static void Canyon(MaskContext ctx, Field height, FilterSpec s, Field mask)
        {
            World w = ctx.World;
            float depth = P(s, "depth", 60f), f = 1f / Math.Max(10f, P(s, "wavelength", 900f));
            int seed = Hash.Seed(w.Config.Seed, "filter.canyon");
            int n = w.N;
            Blend(height, mask, 1f, (i, h) =>
            {
                float px = (i % n) * w.Cell, py = (i / n) * w.Cell;
                Noise.Warp(ref px, ref py, seed, f * 1.7f, 0.18f / f, 2);
                // Les gorges suivent les lignes où le bruit s'annule : un réseau continu et sinueux.
                float v = Math.Abs(Noise.Fbm(NoiseBasis.Simplex, px * f, py * f, seed, 3, 2f, 0.5f));
                float channel = 1f - MathU.Smooth(0.02f, 0.16f, v);
                float walls = 1f - MathU.Smooth(0.16f, 0.4f, v);
                return h - depth * s.Strength * (channel * 0.75f + walls * 0.25f);
            });
        }

        private static void Ridge(MaskContext ctx, Field height, FilterSpec s, Field mask)
        {
            World w = ctx.World;
            float amp = P(s, "amplitude", 40f), f = 1f / Math.Max(10f, P(s, "wavelength", 500f));
            int seed = Hash.Seed(w.Config.Seed, "filter.ridge");
            int n = w.N;
            Blend(height, mask, 1f, (i, h) =>
                h + amp * s.Strength * Noise.Ridged(NoiseBasis.Perlin, (i % n) * w.Cell * f, (i / n) * w.Cell * f, seed, 5, 2.1f, 0.5f, 1.8f));
        }

        private static void AddNoise(MaskContext ctx, Field height, FilterSpec s, Field mask)
        {
            World w = ctx.World;
            float amp = P(s, "amplitude", 20f), f = 1f / Math.Max(5f, P(s, "wavelength", 300f));
            int oct = MathU.Clamp((int)P(s, "octaves", 5f), 1, 10);
            int seed = Hash.Seed(w.Config.Seed, "filter.noise");
            int n = w.N;
            Blend(height, mask, 1f, (i, h) =>
                h + amp * s.Strength * Noise.Fbm(NoiseBasis.Simplex, (i % n) * w.Cell * f, (i / n) * w.Cell * f, seed, oct, 2f, 0.5f));
        }

        private static void Plateau(MaskContext ctx, Field height, FilterSpec s, Field mask)
        {
            float min, max;
            height.MinMax(out min, out max);
            float level = P(s, "level", max * 0.6f);
            float soft = Math.Max(1f, P(s, "softness", 25f));
            Blend(height, mask, s.Strength, (i, h) => h <= level ? h : level + soft * (1f - (float)Math.Exp(-(h - level) / soft)) * 0.35f);
        }

        private static void Thermal(MaskContext ctx, Field height, FilterSpec s, Field mask)
        {
            int iterations = MathU.Clamp((int)P(s, "iterations", 12f), 1, 200);
            ErosionStage.ThermalPass(height, ctx.World.Cell, P(s, "angle", 34f), MathU.Clamp01(s.Strength) * 0.5f, iterations, mask, null, null);
        }
    }
}
