using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;

namespace TerrainEngine
{
    /// <summary>Image RGBA 8 bits, première ligne en haut (nord).</summary>
    public sealed class Image
    {
        public readonly int W, H;
        public readonly byte[] Rgba;

        public Image(int w, int h)
        {
            W = w;
            H = h;
            Rgba = new byte[w * h * 4];
        }

        public void Set(int x, int y, float r, float g, float b)
        {
            int i = (y * W + x) * 4;
            Rgba[i] = (byte)(MathU.Clamp01(r) * 255f + 0.5f);
            Rgba[i + 1] = (byte)(MathU.Clamp01(g) * 255f + 0.5f);
            Rgba[i + 2] = (byte)(MathU.Clamp01(b) * 255f + 0.5f);
            Rgba[i + 3] = 255;
        }

        /// <summary>Encode en PNG (sans dépendance externe : zlib par DeflateStream, CRC32 et Adler-32 calculés ici).</summary>
        public byte[] ToPng()
        {
            using (var ms = new MemoryStream())
            {
                ms.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);
                var header = new byte[13];
                WriteInt(header, 0, W);
                WriteInt(header, 4, H);
                header[8] = 8;  // 8 bits par canal
                header[9] = 6;  // RGBA
                Chunk(ms, "IHDR", header);

                int stride = W * 4;
                var raw = new byte[(stride + 1) * H];
                for (int y = 0; y < H; y++) Buffer.BlockCopy(Rgba, y * stride, raw, y * (stride + 1) + 1, stride);
                using (var z = new MemoryStream())
                {
                    z.WriteByte(0x78);
                    z.WriteByte(0x9C);
                    using (var deflate = new DeflateStream(z, CompressionLevel.Fastest, true)) deflate.Write(raw, 0, raw.Length);
                    uint a = 1, b = 0;
                    for (int i = 0; i < raw.Length; i++)
                    {
                        a = (a + raw[i]) % 65521;
                        b = (b + a) % 65521;
                    }
                    var adler = new byte[4];
                    WriteInt(adler, 0, (int)((b << 16) | a));
                    z.Write(adler, 0, 4);
                    Chunk(ms, "IDAT", z.ToArray());
                }
                Chunk(ms, "IEND", new byte[0]);
                return ms.ToArray();
            }
        }

        private static void WriteInt(byte[] b, int at, int v)
        {
            b[at] = (byte)(v >> 24);
            b[at + 1] = (byte)(v >> 16);
            b[at + 2] = (byte)(v >> 8);
            b[at + 3] = (byte)v;
        }

        private static uint[] _crcTable;

        private static void Chunk(Stream s, string type, byte[] data)
        {
            if (_crcTable == null)
            {
                var t = new uint[256];
                for (uint n = 0; n < 256; n++)
                {
                    uint c = n;
                    for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                    t[n] = c;
                }
                _crcTable = t;
            }
            var len = new byte[4];
            WriteInt(len, 0, data.Length);
            s.Write(len, 0, 4);
            var typeBytes = new[] { (byte)type[0], (byte)type[1], (byte)type[2], (byte)type[3] };
            s.Write(typeBytes, 0, 4);
            s.Write(data, 0, data.Length);
            uint crc = 0xFFFFFFFFu;
            foreach (byte b in typeBytes) crc = _crcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
            foreach (byte b in data) crc = _crcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
            var crcBytes = new byte[4];
            WriteInt(crcBytes, 0, (int)(crc ^ 0xFFFFFFFFu));
            s.Write(crcBytes, 0, 4);
        }
    }

    /// <summary>
    /// Vues de prévisualisation et de diagnostic : chaque vue montre une donnée du monde (relief, biomes, humidité,
    /// réseau hydrographique…) pour comprendre ce que le générateur a produit et pourquoi.
    /// </summary>
    public static class Views
    {
        public static readonly string[] Names =
        {
            "final", "relief", "height", "biomes", "altitude", "slope", "moisture", "temperature", "rainfall", "erosion", "hydrology",
            "materials", "regions", "vegetation", "features", "snow"
        };

        public static readonly Dictionary<string, string> Labels = new Dictionary<string, string>
        {
            { "final", "Terrain final" }, { "relief", "Relief ombré" }, { "height", "Heightmap" }, { "biomes", "Répartition des biomes" }, { "altitude", "Carte d'altitude" },
            { "slope", "Carte des pentes" }, { "moisture", "Carte d'humidité" }, { "temperature", "Carte de température" },
            { "rainfall", "Carte des précipitations" }, { "erosion", "Carte d'érosion" }, { "hydrology", "Réseau hydrologique" },
            { "materials", "Répartition des matériaux" }, { "regions", "Régions géographiques" }, { "vegetation", "Densité de végétation" },
            { "features", "Caractéristiques locales" }, { "snow", "Neige et glace" }
        };

        public static void Rgb(string hex, out float r, out float g, out float b)
        {
            r = g = b = 0.5f;
            if (string.IsNullOrEmpty(hex)) return;
            string h = hex.TrimStart('#');
            if (h.Length < 6) return;
            try
            {
                r = Convert.ToInt32(h.Substring(0, 2), 16) / 255f;
                g = Convert.ToInt32(h.Substring(2, 2), 16) / 255f;
                b = Convert.ToInt32(h.Substring(4, 2), 16) / 255f;
            }
            catch (FormatException) { }
        }

        public static string Hex(float r, float g, float b)
        {
            return "#" + ((int)(MathU.Clamp01(r) * 255f + 0.5f)).ToString("x2") + ((int)(MathU.Clamp01(g) * 255f + 0.5f)).ToString("x2") + ((int)(MathU.Clamp01(b) * 255f + 0.5f)).ToString("x2");
        }

        /// <summary>Rend une vue. « mask:nom » affiche un masque peint ou importé.</summary>
        public static Image Render(World w, string view)
        {
            int n = w.N;
            var img = new Image(n, n);
            string v = (view ?? "final").Trim().ToLowerInvariant();
            Field shade = Hillshade(w);
            Field data = null;
            float lo = 0f, hi = 1f;

            switch (v)
            {
                case "height": data = w.Final; data.MinMax(out lo, out hi); break;
                case "slope": data = w.Slope; hi = 55f; break;
                case "moisture": data = w.Moisture; break;
                case "temperature": data = w.Temperature; data.MinMax(out lo, out hi); break;
                case "rainfall": data = w.Rainfall; hi = 2600f; break;
                case "vegetation": data = w.Vegetation; break;
                case "snow": data = w.Snow; break;
                default:
                    if (v.StartsWith("mask:"))
                    {
                        string name = view.Substring(5).Trim();
                        if (!w.PaintedMasks.TryGetValue(name, out data) && !w.Inputs.TryGetValue(name, out data)) data = new Field(n, n);
                        else if (data.W != n) data = data.Resample(n, n);
                        v = "mask";
                    }
                    break;
            }

            // Couleurs des tables.
            float[] biomeRgb = Palette(w.BiomeTable.ConvertAll(d => d.Color));
            float[] featureRgb = Palette(w.FeatureTable.ConvertAll(d => d.Color));
            float[] matRgb = Palette(w.MaterialTable.ConvertAll(d => d.Color));
            float[] matRgb2 = Palette(w.MaterialTable.ConvertAll(d => d.Color2));
            float maxElev = Math.Max(1f, w.Config.Map.MaxElevation);
            float flowMax = 0f;
            for (int i = 0; i < w.Flow.D.Length; i++) if (w.Flow.D[i] > flowMax) flowMax = w.Flow.D[i];
            int seed = Hash.Seed(w.Config.Seed, "view");
            Field dataF = data;
            string mode = v;

            Parallel.For(0, n, y =>
            {
                int row = n - 1 - y; // le nord en haut
                for (int x = 0; x < n; x++)
                {
                    int i = y * n + x;
                    float r, g, b;
                    float s = shade.D[i];
                    bool sea = w.Sea[i];
                    float h = w.Final.D[i];
                    switch (mode)
                    {
                        case "height":
                        {
                            float t = (dataF.D[i] - lo) / Math.Max(1e-6f, hi - lo);
                            r = g = b = t;
                            break;
                        }
                        case "relief":
                        {
                            // Géométrie seule, sans couleur de matériau : c'est la vue pour juger le détail du terrain.
                            r = 0.66f; g = 0.65f; b = 0.62f;
                            Shade(ref r, ref g, ref b, s, 0.95f);
                            if (sea) { r = 0.16f + 0.1f * s; g = 0.24f + 0.12f * s; b = 0.36f + 0.14f * s; }
                            else if (w.LakeDepth.D[i] > 0f || w.RiverMask.D[i] > 0.6f) { r = 0.2f; g = 0.42f; b = 0.66f; }
                            break;
                        }
                        case "altitude": Hypsometric(h, maxElev, w.Config.Map.OceanDepth, out r, out g, out b); Shade(ref r, ref g, ref b, s, 0.55f); break;
                        case "slope": Ramp(dataF.D[i] / hi, 0.95f, 0.95f, 0.9f, 0.85f, 0.75f, 0.2f, 0.6f, 0.1f, 0.1f, out r, out g, out b); if (sea) { r = 0.2f; g = 0.3f; b = 0.45f; } break;
                        case "moisture": Ramp(dataF.D[i], 0.82f, 0.68f, 0.42f, 0.55f, 0.75f, 0.4f, 0.1f, 0.35f, 0.75f, out r, out g, out b); Shade(ref r, ref g, ref b, s, 0.3f); if (sea) { r = 0.12f; g = 0.2f; b = 0.38f; } break;
                        case "temperature": Ramp((dataF.D[i] - lo) / Math.Max(1e-6f, hi - lo), 0.2f, 0.35f, 0.85f, 0.95f, 0.92f, 0.6f, 0.85f, 0.15f, 0.1f, out r, out g, out b); Shade(ref r, ref g, ref b, s, 0.3f); break;
                        case "rainfall": Ramp(dataF.D[i] / hi, 0.9f, 0.8f, 0.55f, 0.45f, 0.75f, 0.5f, 0.08f, 0.25f, 0.7f, out r, out g, out b); Shade(ref r, ref g, ref b, s, 0.3f); if (sea) { r *= 0.6f; g *= 0.6f; b *= 0.7f; } break;
                        case "vegetation": Ramp(dataF.D[i], 0.8f, 0.74f, 0.6f, 0.5f, 0.7f, 0.3f, 0.05f, 0.35f, 0.1f, out r, out g, out b); { float f = w.Forest.D[i]; r *= 1f - 0.4f * f; g *= 1f - 0.2f * f; b *= 1f - 0.4f * f; } Shade(ref r, ref g, ref b, s, 0.3f); if (sea) { r = 0.12f; g = 0.2f; b = 0.38f; } break;
                        case "snow":
                        {
                            float sn = dataF.D[i], ice = w.Ice.D[i];
                            r = MathU.Lerp(0.35f, 0.97f, sn); g = MathU.Lerp(0.33f, 0.98f, sn); b = MathU.Lerp(0.3f, 1f, sn);
                            r = MathU.Lerp(r, 0.45f, ice); g = MathU.Lerp(g, 0.8f, ice); b = MathU.Lerp(b, 0.95f, ice);
                            Shade(ref r, ref g, ref b, s, 0.5f);
                            if (sea) { r = 0.12f; g = 0.2f; b = 0.38f; }
                            break;
                        }
                        case "mask": r = g = b = MathU.Clamp01(dataF.D[i]); r = MathU.Lerp(0.15f, 1f, r); g = MathU.Lerp(0.1f, 0.85f, g); b = MathU.Lerp(0.2f, 0.3f, b); Shade(ref r, ref g, ref b, s, 0.35f); break;
                        case "erosion":
                        {
                            float e = MathU.Clamp01(w.ErosionMap.D[i] / 14f), d = MathU.Clamp01(w.DepositMap.D[i] / 8f);
                            r = 0.86f - 0.1f * e - 0.7f * d; g = 0.84f - 0.62f * e - 0.3f * d; b = 0.8f - 0.68f * e + 0.05f * d;
                            Shade(ref r, ref g, ref b, s, 0.35f);
                            if (sea) { r = 0.15f; g = 0.22f; b = 0.36f; }
                            break;
                        }
                        case "hydrology":
                        {
                            r = 0.83f; g = 0.81f; b = 0.76f;
                            Shade(ref r, ref g, ref b, s, 0.5f);
                            float f = flowMax > 0f ? (float)Math.Pow(MathU.Clamp01(w.Flow.D[i] / flowMax), 0.33f) : 0f;
                            r = MathU.Lerp(r, 0.35f, f * 0.55f); g = MathU.Lerp(g, 0.6f, f * 0.55f); b = MathU.Lerp(b, 0.85f, f * 0.55f);
                            float rm = w.RiverMask.D[i];
                            r = MathU.Lerp(r, 0.05f, rm); g = MathU.Lerp(g, 0.3f, rm); b = MathU.Lerp(b, 0.85f, rm);
                            if (w.LakeDepth.D[i] > 0f) { r = 0.1f; g = 0.45f; b = 0.9f; }
                            if (w.DeltaMask.D[i] > 0.2f && !sea) { r = MathU.Lerp(r, 0.9f, 0.4f); g = MathU.Lerp(g, 0.7f, 0.4f); }
                            if (sea) { r = 0.1f; g = 0.16f; b = 0.3f; }
                            break;
                        }
                        case "biomes":
                        {
                            if (sea) { r = 0.1f; g = 0.18f; b = 0.34f; break; }
                            int id = w.BiomeMap[i];
                            r = biomeRgb[id * 3]; g = biomeRgb[id * 3 + 1]; b = biomeRgb[id * 3 + 2];
                            Shade(ref r, ref g, ref b, s, 0.28f);
                            if (w.LakeDepth.D[i] > 0f || w.RiverMask.D[i] > 0.5f) { r = 0.15f; g = 0.45f; b = 0.85f; }
                            break;
                        }
                        case "features":
                        {
                            if (sea) { r = 0.1f; g = 0.18f; b = 0.34f; break; }
                            r = g = b = 0.72f;
                            int f = w.FeatureMap[i];
                            if (f > 0) { r = featureRgb[(f - 1) * 3]; g = featureRgb[(f - 1) * 3 + 1]; b = featureRgb[(f - 1) * 3 + 2]; }
                            Shade(ref r, ref g, ref b, s, 0.35f);
                            break;
                        }
                        case "regions":
                        {
                            r = g = b = sea ? 0.2f : 0.78f;
                            for (int k = 0; k < w.Regions.Count; k++)
                            {
                                float inf = w.RegionInfluence(k, x, y);
                                if (inf <= 0f) continue;
                                float hue = (k * 0.618034f) % 1f;
                                float cr, cg, cb;
                                Hue(hue, out cr, out cg, out cb);
                                float a = inf * (sea ? 0.2f : 0.6f);
                                r = MathU.Lerp(r, cr, a); g = MathU.Lerp(g, cg, a); b = MathU.Lerp(b, cb, a);
                            }
                            Shade(ref r, ref g, ref b, s, 0.3f);
                            if (sea) { r *= 0.6f; g *= 0.7f; b *= 0.95f; }
                            break;
                        }
                        default:
                        {
                            // Terrain final (et « materials », sans eau).
                            r = g = b = 0f;
                            float px = x * w.Cell, py = y * w.Cell;
                            float tone = 0.5f + 0.5f * Noise.Fbm(NoiseBasis.Simplex, px / 55f, py / 55f, seed, 3, 2.2f, 0.55f);
                            for (int m = 0; m < w.MaterialTable.Count; m++)
                            {
                                Field mw = w.MaterialWeights[m];
                                if (mw == null) continue;
                                float k = mw.D[i];
                                if (k <= 0f) continue;
                                r += k * MathU.Lerp(matRgb[m * 3], matRgb2[m * 3], tone);
                                g += k * MathU.Lerp(matRgb[m * 3 + 1], matRgb2[m * 3 + 1], tone);
                                b += k * MathU.Lerp(matRgb[m * 3 + 2], matRgb2[m * 3 + 2], tone);
                            }
                            if (mode == "materials")
                            {
                                Shade(ref r, ref g, ref b, s, 0.25f);
                                if (sea) { r *= 0.55f; g *= 0.65f; b *= 0.85f; }
                                break;
                            }
                            // Le couvert forestier fait partie des matériaux (« canopy_<biome> ») : la vue montre exactement les
                            // couleurs que porte le terrain produit.
                            Shade(ref r, ref g, ref b, s, 0.62f);
                            if (sea)
                            {
                                float depth = MathU.Clamp01(-h / Math.Max(10f, w.Config.Map.OceanDepth * 0.6f));
                                float shallow = (float)Math.Exp(-(-h) / 9f);
                                float wr = MathU.Lerp(0.09f, 0.03f, depth), wg = MathU.Lerp(0.36f, 0.12f, depth), wb = MathU.Lerp(0.55f, 0.3f, depth);
                                wr = MathU.Lerp(wr, 0.35f, shallow * 0.55f); wg = MathU.Lerp(wg, 0.72f, shallow * 0.55f); wb = MathU.Lerp(wb, 0.7f, shallow * 0.55f);
                                float a = MathU.Clamp01(0.55f + depth) * (1f - shallow * 0.35f);
                                r = MathU.Lerp(r, wr, a); g = MathU.Lerp(g, wg, a); b = MathU.Lerp(b, wb, a);
                            }
                            else
                            {
                                float lake = w.LakeDepth.D[i];
                                if (lake > 0f)
                                {
                                    float a = MathU.Clamp01(0.6f + lake / 12f);
                                    r = MathU.Lerp(r, 0.07f, a); g = MathU.Lerp(g, 0.27f, a); b = MathU.Lerp(b, 0.45f, a);
                                }
                                float rm = w.RiverMask.D[i];
                                if (rm > 0f) { r = MathU.Lerp(r, 0.12f, rm * 0.9f); g = MathU.Lerp(g, 0.36f, rm * 0.9f); b = MathU.Lerp(b, 0.55f, rm * 0.9f); }
                            }
                            break;
                        }
                    }
                    img.Set(x, row, r, g, b);
                }
            });
            return img;
        }

        private static float[] Palette(List<string> colors)
        {
            var p = new float[Math.Max(1, colors.Count) * 3];
            for (int i = 0; i < colors.Count; i++) Rgb(colors[i], out p[i * 3], out p[i * 3 + 1], out p[i * 3 + 2]);
            return p;
        }

        private static void Shade(ref float r, ref float g, ref float b, float shade, float amount)
        {
            float k = 1f + (shade - 0.72f) * amount * 1.9f;
            r *= k;
            g *= k;
            b *= k;
        }

        private static void Ramp(float t, float r0, float g0, float b0, float r1, float g1, float b1, float r2, float g2, float b2, out float r, out float g, out float b)
        {
            t = MathU.Clamp01(t);
            if (t < 0.5f) { float k = t * 2f; r = MathU.Lerp(r0, r1, k); g = MathU.Lerp(g0, g1, k); b = MathU.Lerp(b0, b1, k); }
            else { float k = (t - 0.5f) * 2f; r = MathU.Lerp(r1, r2, k); g = MathU.Lerp(g1, g2, k); b = MathU.Lerp(b1, b2, k); }
        }

        private static void Hue(float h, out float r, out float g, out float b)
        {
            float x = h * 6f;
            r = MathU.Clamp01(Math.Abs(x - 3f) - 1f);
            g = MathU.Clamp01(2f - Math.Abs(x - 2f));
            b = MathU.Clamp01(2f - Math.Abs(x - 4f));
        }

        private static void Hypsometric(float h, float maxElev, float oceanDepth, out float r, out float g, out float b)
        {
            if (h <= 0f)
            {
                float d = MathU.Clamp01(-h / Math.Max(5f, oceanDepth));
                r = MathU.Lerp(0.55f, 0.08f, d); g = MathU.Lerp(0.78f, 0.2f, d); b = MathU.Lerp(0.9f, 0.45f, d);
                return;
            }
            float t = MathU.Clamp01(h / maxElev);
            float[] stops = { 0f, 0.08f, 0.25f, 0.5f, 0.75f, 1f };
            float[] cr = { 0.35f, 0.55f, 0.85f, 0.72f, 0.55f, 0.97f };
            float[] cg = { 0.6f, 0.75f, 0.8f, 0.55f, 0.45f, 0.97f };
            float[] cb = { 0.3f, 0.4f, 0.5f, 0.35f, 0.4f, 0.97f };
            int k = 0;
            while (k < stops.Length - 2 && t > stops[k + 1]) k++;
            float u = (t - stops[k]) / (stops[k + 1] - stops[k]);
            r = MathU.Lerp(cr[k], cr[k + 1], u); g = MathU.Lerp(cg[k], cg[k + 1], u); b = MathU.Lerp(cb[k], cb[k + 1], u);
        }

        /// <summary>Ombrage du relief : soleil au nord-ouest, à 42° au-dessus de l'horizon. Renvoie ≈ 0,3 à 1.</summary>
        public static Field Hillshade(World w)
        {
            int n = w.N;
            var s = new Field(n, n);
            Field h = w.Final;
            float inv = 1f / (2f * w.Cell);
            const float lx = -0.5257f, ly = 0.5257f, lz = 0.669f;
            // Exagération verticale modérée pour les cartes à faible relief.
            float exaggeration = MathU.Clamp(260f / Math.Max(40f, w.Config.Map.MaxElevation), 1f, 3.5f);
            Parallel.For(0, n, y =>
            {
                for (int x = 0; x < n; x++)
                {
                    float dx = (h.GetClamped(x + 1, y) - h.GetClamped(x - 1, y)) * inv * exaggeration;
                    float dy = (h.GetClamped(x, y + 1) - h.GetClamped(x, y - 1)) * inv * exaggeration;
                    if (h.D[y * n + x] <= 0f && w.Sea[y * n + x]) { dx *= 0.15f; dy *= 0.15f; }
                    float len = (float)Math.Sqrt(dx * dx + dy * dy + 1f);
                    float d = (-dx * lx - dy * ly + lz) / len;
                    s.D[y * n + x] = 0.3f + 0.7f * MathU.Clamp01(d);
                }
            });
            return s;
        }
    }
}
