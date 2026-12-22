using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace TerrainEngine
{
    /// <summary>
    /// Moteur de masques. Un masque est une pile de couches (altitude, pente, bruit, forme, masque peint…) combinées dans
    /// l'ordre par addition, soustraction, multiplication, minimum, maximum ou remplacement. Les masques pilotent les
    /// filtres, les modificateurs (érosion, pluie, biomes, matériaux, végétation…) et les couches de bruit.
    ///
    /// Une source n'est disponible qu'une fois son étape calculée : un masque d'humidité ne peut pas piloter le relief,
    /// puisque l'humidité découle du relief. Dans ce cas la couche vaut 0 et un diagnostic l'explique.
    /// </summary>
    public sealed class MaskContext
    {
        public readonly World World;
        public readonly Field Height;   // hauteur courante de l'étape qui évalue le masque
        public readonly string Stage;
        private Field _slope, _curv;

        public MaskContext(World world, Field height, string stage)
        {
            World = world;
            Height = height;
            Stage = stage;
        }

        public Field Slope { get { return _slope ?? (_slope = Algo.SlopeDegrees(Height, World.Cell)); } }
        public Field Curvature { get { return _curv ?? (_curv = Algo.Curvature(Height, World.Cell)); } }
    }

    public static class MaskEngine
    {
        /// <summary>Évalue une pile de masques sur la grille de simulation. Renvoie null si la pile est vide (= masque plein).</summary>
        public static Field Evaluate(MaskContext ctx, MaskStack stack)
        {
            if (stack == null || stack.Layers == null || stack.Layers.Count == 0) return null;
            World w = ctx.World;
            int n = w.N;
            var result = new Field(n, n, 1f);
            foreach (MaskLayer layer in stack.Layers)
            {
                Field v = EvaluateLayer(ctx, layer);
                float opacity = MathU.Clamp01(layer.Opacity);
                BlendOp op = layer.Op;
                bool invert = layer.Invert;
                Parallel.For(0, n, y =>
                {
                    for (int x = 0; x < n; x++)
                    {
                        int i = y * n + x;
                        float a = result.D[i], b = v.D[i];
                        if (invert) b = 1f - b;
                        float r;
                        switch (op)
                        {
                            case BlendOp.Add: r = a + b; break;
                            case BlendOp.Subtract: r = a - b; break;
                            case BlendOp.Max: r = a > b ? a : b; break;
                            case BlendOp.Min: r = a < b ? a : b; break;
                            case BlendOp.Replace: r = b; break;
                            default: r = a * b; break;
                        }
                        result.D[i] = MathU.Clamp01(a + (r - a) * opacity);
                    }
                });
            }
            return result;
        }

        private static Field Missing(MaskContext ctx, string source, string needs)
        {
            ctx.World.Report(Severity.Error, "mask." + ctx.Stage + "." + source,
                "Le masque « " + source + " » est utilisé à l'étape « " + ctx.Stage + " », mais cette donnée n'est calculée qu'à l'étape « " + needs + " », plus tard dans le pipeline. La couche est ignorée (valeur 0).");
            return new Field(ctx.World.N, ctx.World.N);
        }

        private static Field EvaluateLayer(MaskContext ctx, MaskLayer l)
        {
            World w = ctx.World;
            int n = w.N;
            string src = (l.Source ?? "noise").Trim().ToLowerInvariant();
            Field data = null;
            bool measure = true; // mesure physique : sélection d'une plage [Min, Max] ; sinon réglage de niveaux
            switch (src)
            {
                case "altitude": case "height": data = ctx.Height; break;
                case "slope": data = ctx.Slope; break;
                case "curvature": data = ctx.Curvature; break;
                case "oceandistance": case "coastdistance": data = w.CoastDist; break;
                case "moisture": data = w.Moisture; if (data == null) return Missing(ctx, src, "biomes"); break;
                case "temperature": data = w.Temperature; if (data == null) return Missing(ctx, src, "climat"); break;
                case "rainfall": data = w.Rainfall; if (data == null) return Missing(ctx, src, "climat"); break;
                case "waterdistance": case "riverdistance": data = w.WaterDist; if (data == null) return Missing(ctx, src, "hydrologie"); break;
                case "flow": data = w.Flow; if (data == null) return Missing(ctx, src, "hydrologie"); break;
                case "erosion": data = w.ErosionMap; if (data == null) return Missing(ctx, src, "érosion"); break;
                case "deposit": data = w.DepositMap; if (data == null) return Missing(ctx, src, "érosion"); break;
                case "snow": data = w.Snow; if (data == null) return Missing(ctx, src, "climat"); break;
                case "biome":
                {
                    measure = false;
                    if (w.BiomeWeights == null) return Missing(ctx, src, "biomes");
                    data = new Field(n, n);
                    for (int b = 0; b < w.BiomeTable.Count; b++)
                    {
                        BiomeDef def = w.BiomeTable[b];
                        if (w.BiomeWeights[b] == null) continue;
                        if (!string.Equals(def.Id, l.Name, StringComparison.OrdinalIgnoreCase) && !string.Equals(def.Family, l.Name, StringComparison.OrdinalIgnoreCase)) continue;
                        for (int i = 0; i < data.D.Length; i++) data.D[i] += w.BiomeWeights[b].D[i];
                    }
                    break;
                }
                case "region":
                {
                    measure = false;
                    int r = w.RegionIndex(l.Name);
                    data = new Field(n, n);
                    if (r < 0)
                    {
                        w.Report(Severity.Warning, "mask." + ctx.Stage + ".region", "Masque de région : la région « " + l.Name + " » n'existe pas.");
                        break;
                    }
                    Parallel.For(0, n, y => { for (int x = 0; x < n; x++) data.D[y * n + x] = w.RegionInfluence(r, x, y); });
                    break;
                }
                case "painted":
                {
                    measure = false;
                    if (!w.PaintedMasks.TryGetValue(l.Name ?? "", out data))
                    {
                        w.Report(Severity.Warning, "mask." + ctx.Stage + ".painted", "Le masque peint « " + l.Name + " » n'existe pas : la couche vaut 0.");
                        data = new Field(n, n);
                    }
                    break;
                }
                case "image":
                {
                    measure = false;
                    Field img;
                    if (!w.Inputs.TryGetValue(l.Name ?? "", out img))
                    {
                        w.Report(Severity.Warning, "mask." + ctx.Stage + ".image", "L'image de masque « " + l.Name + " » n'a pas été fournie : la couche vaut 0.");
                        data = new Field(n, n);
                    }
                    else data = img.W == n && img.H == n ? img : img.Resample(n, n);
                    break;
                }
                case "shape": measure = false; data = Shape(w, l); break;
                case "constant": measure = false; data = new Field(n, n, 1f); break;
                default:
                {
                    measure = false;
                    data = new Field(n, n);
                    int seed = Hash.Seed(w.Config.Seed, "mask") + l.SeedOffset * 7919;
                    float f = 1f / Math.Max(1f, l.Wavelength);
                    int oct = MathU.Clamp(l.Octaves, 1, 10);
                    Field target = data;
                    Parallel.For(0, n, y =>
                    {
                        for (int x = 0; x < n; x++)
                            target.D[y * n + x] = Noise.Fractal(l.Fractal, l.Basis, x * w.Cell * f, y * w.Cell * f, seed, oct, 2f, 0.5f, 1.5f) * 0.5f + 0.5f;
                    });
                    break;
                }
            }

            var result = new Field(n, n);
            float min = l.Min, max = l.Max, fall = Math.Max(0f, l.Falloff);
            Parallel.For(0, n, y =>
            {
                for (int x = 0; x < n; x++)
                {
                    int i = y * n + x;
                    float v = data.D[i];
                    result.D[i] = measure ? MathU.Band(v, min, max, fall) : (max > min ? MathU.Clamp01((v - min) / (max - min)) : (v >= min ? 1f : 0f));
                }
            });
            return result;
        }

        private static Field Shape(World w, MaskLayer l)
        {
            int n = w.N;
            var f = new Field(n, n);
            float ca = (float)Math.Cos(l.Angle * MathU.Deg2Rad), sa = (float)Math.Sin(l.Angle * MathU.Deg2Rad);
            string shape = (l.Shape ?? "circle").ToLowerInvariant();
            float hw = Math.Max(1e-4f, l.Width), hh = Math.Max(1e-4f, l.Height), feather = Math.Max(1e-4f, l.Feather);
            Parallel.For(0, n, y =>
            {
                for (int x = 0; x < n; x++)
                {
                    float du = x / (float)(n - 1) - l.X, dv = y / (float)(n - 1) - l.Y;
                    float qx = du * ca + dv * sa, qy = -du * sa + dv * ca;
                    float v;
                    if (shape == "rect")
                    {
                        float ex = Math.Abs(qx) / hw, ey = Math.Abs(qy) / hh;
                        v = 1f - MathU.Smooth(1f - feather, 1f, Math.Max(ex, ey));
                    }
                    else if (shape == "gradient")
                    {
                        v = MathU.Clamp01(0.5f + qx / (2f * hw));
                    }
                    else
                    {
                        float d = (float)Math.Sqrt(qx * qx / (hw * hw) + qy * qy / (hh * hh));
                        v = 1f - MathU.Smooth(1f - feather, 1f, d);
                    }
                    f.D[y * n + x] = v;
                }
            });
            return f;
        }

        /// <summary>Somme des modificateurs visant une cible, chacun pondéré par son masque : valeur par cellule, ou null s'il n'y en a pas.</summary>
        public static Field Modifier(MaskContext ctx, string target)
        {
            Field sum = null;
            foreach (Modifier m in ctx.World.Config.Modifiers)
            {
                if (!string.Equals(m.Target, target, StringComparison.OrdinalIgnoreCase)) continue;
                Field mask = Evaluate(ctx, m.Mask);
                if (sum == null) sum = new Field(ctx.World.N, ctx.World.N);
                for (int i = 0; i < sum.D.Length; i++) sum.D[i] += m.Amount * (mask == null ? 1f : mask.D[i]);
            }
            return sum;
        }

        /// <summary>Clé de cache : JSON des modificateurs dont la cible commence par l'un des préfixes.</summary>
        public static string ModifierKey(WorldConfig c, params string[] prefixes)
        {
            var list = new List<object>();
            foreach (Modifier m in c.Modifiers)
                foreach (string p in prefixes)
                    if ((m.Target ?? "").StartsWith(p, StringComparison.OrdinalIgnoreCase)) { list.Add(JsonMapper.ToJson(m)); break; }
            return Json.Write(list);
        }
    }

    /// <summary>
    /// Pinceaux : la même fonction sert à l'application immédiate dans l'éditeur et à la relecture des coups de pinceau
    /// lors d'une régénération, ce qui garantit que les deux donnent exactement le même résultat.
    /// </summary>
    public static class Brush
    {
        private static float Falloff(float d, float hardness)
        {
            if (d >= 1f) return 0f;
            float h = MathU.Clamp(hardness, 0f, 0.98f);
            return d <= h ? 1f : 1f - MathU.Smoother((d - h) / (1f - h));
        }

        /// <summary>Applique un coup de pinceau de sculpture sur une hauteur en mètres. Renvoie le rectangle modifié (x0, y0, x1, y1 inclus).</summary>
        public static int[] ApplyHeight(Field h, float cell, Stroke s)
        {
            int x0 = Math.Max(0, (int)((s.X - s.Radius) / cell)), x1 = Math.Min(h.W - 1, (int)((s.X + s.Radius) / cell) + 1);
            int y0 = Math.Max(0, (int)((s.Y - s.Radius) / cell)), y1 = Math.Min(h.H - 1, (int)((s.Y + s.Radius) / cell) + 1);
            if (x1 < x0 || y1 < y0) return new[] { 0, 0, -1, -1 };
            string tool = (s.Tool ?? "raise").ToLowerInvariant();
            float radius = Math.Max(cell, s.Radius);

            float reference = 0f;
            Field source = null;
            if (tool == "flatten") reference = h.SampleGrid(s.X / cell, s.Y / cell);
            if (tool == "smooth" || tool == "erode")
            {
                source = h.Clone();
                if (tool == "smooth") source.Blur(Math.Max(1f, radius / cell * 0.25f), 2);
            }
            int seed = (int)(Hash.Mix((ulong)(s.X * 13.7f) ^ ((ulong)(s.Y * 7.3f) << 20)) & 0xFFFFFF);

            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float px = x * cell, py = y * cell;
                float d = (float)Math.Sqrt((px - s.X) * (px - s.X) + (py - s.Y) * (py - s.Y)) / radius;
                float f = Falloff(d, s.Hardness);
                if (f <= 0f) continue;
                int i = y * h.W + x;
                switch (tool)
                {
                    case "lower": h.D[i] -= s.Strength * f; break;
                    case "smooth": h.D[i] = MathU.Lerp(h.D[i], source.D[i], MathU.Clamp01(s.Strength) * f); break;
                    case "flatten": h.D[i] = MathU.Lerp(h.D[i], reference, MathU.Clamp01(s.Strength) * f); break;
                    case "mountain":
                    {
                        // Sommet conique à arêtes : enveloppe pointue modulée par un bruit à crêtes.
                        float cone = (float)Math.Pow(Math.Max(0f, 1f - d), 1.6f);
                        float ridge = Noise.Ridged(NoiseBasis.Perlin, px / (radius * 0.55f), py / (radius * 0.55f), seed, 5, 2.1f, 0.5f, 1.6f);
                        h.D[i] += s.Strength * cone * (0.55f + 0.45f * ridge);
                        break;
                    }
                    case "valley":
                    {
                        float bowl = (float)Math.Pow(Math.Max(0f, 1f - d * d), 2f);
                        h.D[i] -= s.Strength * bowl;
                        break;
                    }
                    case "erode":
                    {
                        // Érosion locale : fait glisser la matière vers le voisin le plus bas au-delà de l'angle de talus.
                        float talus = 0.75f * cell;
                        float low = source.D[i];
                        for (int k = 0; k < 8; k++)
                        {
                            float nv = source.GetClamped(x + Algo.Dx8[k], y + Algo.Dy8[k]);
                            if (nv < low) low = nv;
                        }
                        float excess = source.D[i] - low - talus;
                        if (excess > 0f) h.D[i] -= excess * 0.5f * MathU.Clamp01(s.Strength) * f;
                        break;
                    }
                    default: h.D[i] += s.Strength * f; break;
                }
            }
            return new[] { x0, y0, x1, y1 };
        }

        /// <summary>Peint dans un masque 0..1 (masques peints, peinture de biomes et de matériaux).</summary>
        public static void Paint(Field mask, float cell, Stroke s)
        {
            float radius = Math.Max(cell, s.Radius);
            int x0 = Math.Max(0, (int)((s.X - radius) / cell)), x1 = Math.Min(mask.W - 1, (int)((s.X + radius) / cell) + 1);
            int y0 = Math.Max(0, (int)((s.Y - radius) / cell)), y1 = Math.Min(mask.H - 1, (int)((s.Y + radius) / cell) + 1);
            float strength = MathU.Clamp01(s.Strength);
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float d = (float)Math.Sqrt((x * cell - s.X) * (x * cell - s.X) + (y * cell - s.Y) * (y * cell - s.Y)) / radius;
                float f = Falloff(d, s.Hardness) * strength;
                if (f <= 0f) continue;
                int i = y * mask.W + x;
                mask.D[i] = s.Erase ? mask.D[i] * (1f - f) : mask.D[i] + (1f - mask.D[i]) * f;
            }
        }

        /// <summary>Regroupe les coups de pinceau par outil (nom de masque, identifiant de biome ou de matériau) et les rastérise.</summary>
        public static Dictionary<string, Field> Rasterize(List<Stroke> strokes, int n, float cell)
        {
            var result = new Dictionary<string, Field>(StringComparer.OrdinalIgnoreCase);
            if (strokes == null) return result;
            foreach (Stroke s in strokes)
            {
                string key = s.Tool ?? "";
                Field f;
                if (!result.TryGetValue(key, out f))
                {
                    f = new Field(n, n);
                    result[key] = f;
                }
                Paint(f, cell, s);
            }
            return result;
        }
    }
}
