using System;
using System.Threading.Tasks;

namespace TerrainEngine
{
    /// <summary>
    /// Champ scalaire 2D (hauteur en mètres, masque 0..1, température…). Stockage ligne par ligne : index = y * W + x.
    /// C'est le seul conteneur de données raster du moteur ; il ne dépend d'aucune API Unity.
    /// </summary>
    public sealed class Field
    {
        public readonly int W;
        public readonly int H;
        public readonly float[] D;

        public Field(int w, int h)
        {
            W = w;
            H = h;
            D = new float[w * h];
        }

        public Field(int w, int h, float fill) : this(w, h)
        {
            if (fill != 0f) for (int i = 0; i < D.Length; i++) D[i] = fill;
        }

        public float this[int x, int y]
        {
            get { return D[y * W + x]; }
            set { D[y * W + x] = value; }
        }

        public Field Clone()
        {
            var f = new Field(W, H);
            Buffer.BlockCopy(D, 0, f.D, 0, D.Length * sizeof(float));
            return f;
        }

        public void CopyFrom(Field other)
        {
            Buffer.BlockCopy(other.D, 0, D, 0, D.Length * sizeof(float));
        }

        public float GetClamped(int x, int y)
        {
            if (x < 0) x = 0; else if (x >= W) x = W - 1;
            if (y < 0) y = 0; else if (y >= H) y = H - 1;
            return D[y * W + x];
        }

        /// <summary>Échantillon bilinéaire en coordonnées normalisées (0..1 sur toute l'étendue du champ).</summary>
        public float Sample01(float u, float v)
        {
            return SampleGrid(u * (W - 1), v * (H - 1));
        }

        /// <summary>Échantillon bilinéaire en coordonnées de grille (flottantes).</summary>
        public float SampleGrid(float fx, float fy)
        {
            if (fx < 0f) fx = 0f; else if (fx > W - 1) fx = W - 1;
            if (fy < 0f) fy = 0f; else if (fy > H - 1) fy = H - 1;
            int x0 = (int)fx, y0 = (int)fy;
            int x1 = x0 + 1 < W ? x0 + 1 : x0;
            int y1 = y0 + 1 < H ? y0 + 1 : y0;
            float tx = fx - x0, ty = fy - y0;
            float a = D[y0 * W + x0], b = D[y0 * W + x1], c = D[y1 * W + x0], d = D[y1 * W + x1];
            return (a + (b - a) * tx) * (1f - ty) + (c + (d - c) * tx) * ty;
        }

        /// <summary>Échantillon bicubique (Catmull-Rom) en coordonnées de grille : sert au suréchantillonnage du relief.</summary>
        public float SampleCubic(float fx, float fy)
        {
            if (fx < 0f) fx = 0f; else if (fx > W - 1) fx = W - 1;
            if (fy < 0f) fy = 0f; else if (fy > H - 1) fy = H - 1;
            int x1 = (int)fx, y1 = (int)fy;
            float tx = fx - x1, ty = fy - y1;
            float r0 = CubicRow(x1, y1 - 1, tx), r1 = CubicRow(x1, y1, tx), r2 = CubicRow(x1, y1 + 1, tx), r3 = CubicRow(x1, y1 + 2, tx);
            return Cubic(r0, r1, r2, r3, ty);
        }

        private float CubicRow(int x, int y, float t)
        {
            return Cubic(GetClamped(x - 1, y), GetClamped(x, y), GetClamped(x + 1, y), GetClamped(x + 2, y), t);
        }

        private static float Cubic(float p0, float p1, float p2, float p3, float t)
        {
            return p1 + 0.5f * t * (p2 - p0 + t * (2f * p0 - 5f * p1 + 4f * p2 - p3 + t * (3f * (p1 - p2) + p3 - p0)));
        }

        public void MinMax(out float min, out float max)
        {
            min = float.MaxValue;
            max = float.MinValue;
            for (int i = 0; i < D.Length; i++)
            {
                float v = D[i];
                if (v < min) min = v;
                if (v > max) max = v;
            }
        }

        /// <summary>Rééchantillonne vers une autre résolution (bilinéaire ou bicubique).</summary>
        public Field Resample(int w, int h, bool cubic = false)
        {
            if (w == W && h == H) return Clone();
            var f = new Field(w, h);
            float sx = (W - 1) / (float)Math.Max(1, w - 1), sy = (H - 1) / (float)Math.Max(1, h - 1);
            Parallel.For(0, h, y =>
            {
                for (int x = 0; x < w; x++)
                    f.D[y * w + x] = cubic ? SampleCubic(x * sx, y * sy) : SampleGrid(x * sx, y * sy);
            });
            return f;
        }

        /// <summary>
        /// Réduit vers une grille plus grossière en filtrant (noyau 1-2-1 à chaque division par deux), pour que le
        /// détail fin ne se replie pas en bruit sur la grille grossière. Les deux grilles sont de la forme 2^k + 1 et
        /// partagent leurs points ; sinon, repli sur un rééchantillonnage bilinéaire.
        /// </summary>
        public Field Downsample(int size)
        {
            if (size >= W || W != H) return Resample(size, size);
            int ratio = (W - 1) / (size - 1);
            if (ratio * (size - 1) != W - 1 || (ratio & (ratio - 1)) != 0) return Resample(size, size);
            Field cur = this;
            while (cur.W > size)
            {
                int m = (cur.W - 1) / 2 + 1;
                var next = new Field(m, m);
                Field src = cur;
                Parallel.For(0, m, y =>
                {
                    int sy = y * 2;
                    for (int x = 0; x < m; x++)
                    {
                        int sx = x * 2;
                        float sum = 0f;
                        for (int oy = -1; oy <= 1; oy++)
                        {
                            float wy = oy == 0 ? 2f : 1f;
                            for (int ox = -1; ox <= 1; ox++)
                                sum += src.GetClamped(sx + ox, sy + oy) * wy * (ox == 0 ? 2f : 1f);
                        }
                        next.D[y * m + x] = sum * (1f / 16f);
                    }
                });
                cur = next;
            }
            return cur;
        }

        /// <summary>Flou « boîte » séparable répété (3 passes ≈ gaussien). Rayon en cellules.</summary>
        public void Blur(float radius, int passes = 3)
        {
            int r = (int)Math.Round(radius);
            if (r < 1) return;
            var tmp = new float[D.Length];
            for (int p = 0; p < passes; p++)
            {
                BoxPass(D, tmp, W, H, r, true);
                BoxPass(tmp, D, W, H, r, false);
            }
        }

        private static void BoxPass(float[] src, float[] dst, int w, int h, int r, bool horizontal)
        {
            int outer = horizontal ? h : w, inner = horizontal ? w : h;
            float inv = 1f / (2 * r + 1);
            Parallel.For(0, outer, o =>
            {
                int stride = horizontal ? 1 : w;
                int start = horizontal ? o * w : o;
                float sum = 0f;
                for (int k = -r; k <= r; k++)
                {
                    int c = k < 0 ? 0 : (k >= inner ? inner - 1 : k);
                    sum += src[start + c * stride];
                }
                for (int i = 0; i < inner; i++)
                {
                    dst[start + i * stride] = sum * inv;
                    int add = i + r + 1; if (add >= inner) add = inner - 1;
                    int rem = i - r; if (rem < 0) rem = 0;
                    sum += src[start + add * stride] - src[start + rem * stride];
                }
            });
        }

        /// <summary>Empreinte déterministe du contenu (tests de reproductibilité et clés de cache).</summary>
        public ulong ContentHash()
        {
            ulong h = 1469598103934665603UL;
            for (int i = 0; i < D.Length; i++)
            {
                uint bits = (uint)BitConverter.SingleToInt32Bits(D[i]);
                h = (h ^ bits) * 1099511628211UL;
            }
            return h;
        }
    }
}
