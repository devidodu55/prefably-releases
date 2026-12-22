using System;

namespace TerrainEngine
{
    public enum NoiseBasis { Perlin, Simplex, OpenSimplex, Worley, WorleyEdge }
    public enum FractalKind { Fbm, Ridged, Billow, Eroded }

    /// <summary>
    /// Bruits de base 2D, tous déterministes (hachage entier, aucune table globale) et sans état :
    /// on peut les appeler depuis plusieurs threads. Sortie dans [-1, 1] sauf mention contraire.
    /// </summary>
    public static class Noise
    {
        private static int FastFloor(float v) { int i = (int)v; return v < i ? i - 1 : i; }

        // Gradients unitaires répartis sur le cercle : 8 directions (Perlin/Simplex) ou 24 (OpenSimplex).
        private static readonly float[] Grad24 = BuildGradients(24, 0.130899694f);
        private static readonly float[] Grad8 = BuildGradients(8, 0.39269908f);

        private static float[] BuildGradients(int count, float phase)
        {
            var g = new float[count * 2];
            for (int i = 0; i < count; i++)
            {
                double a = phase + i * (Math.PI * 2.0 / count);
                g[i * 2] = (float)Math.Cos(a);
                g[i * 2 + 1] = (float)Math.Sin(a);
            }
            return g;
        }

        // ---------------------------------------------------------------- Perlin (avec dérivées analytiques)

        /// <summary>Bruit de Perlin à interpolation quintique. Renvoie aussi le gradient (dx, dy).</summary>
        public static float Perlin(float x, float y, int seed, out float dx, out float dy)
        {
            int x0 = FastFloor(x), y0 = FastFloor(y);
            float fx = x - x0, fy = y - y0;
            float u = fx * fx * fx * (fx * (fx * 6f - 15f) + 10f);
            float v = fy * fy * fy * (fy * (fy * 6f - 15f) + 10f);
            float du = 30f * fx * fx * (fx * (fx - 2f) + 1f);
            float dv = 30f * fy * fy * (fy * (fy - 2f) + 1f);

            int g00 = (int)(Hash.Cell(x0, y0, seed) & 7) * 2, g10 = (int)(Hash.Cell(x0 + 1, y0, seed) & 7) * 2;
            int g01 = (int)(Hash.Cell(x0, y0 + 1, seed) & 7) * 2, g11 = (int)(Hash.Cell(x0 + 1, y0 + 1, seed) & 7) * 2;
            float ax = Grad8[g00], ay = Grad8[g00 + 1], bx = Grad8[g10], by = Grad8[g10 + 1];
            float cx = Grad8[g01], cy = Grad8[g01 + 1], ex = Grad8[g11], ey = Grad8[g11 + 1];

            float a = ax * fx + ay * fy;
            float b = bx * (fx - 1f) + by * fy;
            float c = cx * fx + cy * (fy - 1f);
            float d = ex * (fx - 1f) + ey * (fy - 1f);

            float k1 = b - a, k2 = c - a, k3 = a - b - c + d;
            dx = (ax + (bx - ax) * u + (cx - ax) * v + (ax - bx - cx + ex) * u * v + du * (k1 + k3 * v)) * 1.41421356f;
            dy = (ay + (by - ay) * u + (cy - ay) * v + (ay - by - cy + ey) * u * v + dv * (k2 + k3 * u)) * 1.41421356f;
            return (a + k1 * u + k2 * v + k3 * u * v) * 1.41421356f;
        }

        public static float Perlin(float x, float y, int seed)
        {
            float dx, dy;
            return Perlin(x, y, seed, out dx, out dy);
        }

        // ---------------------------------------------------------------- Simplex / OpenSimplex

        private const float F2 = 0.36602540378f, G2 = 0.21132486540f;

        private static float SimplexCore(float x, float y, int seed, float[] grads, int mask, bool mod24)
        {
            float s = (x + y) * F2;
            int i = FastFloor(x + s), j = FastFloor(y + s);
            float t = (i + j) * G2;
            float x0 = x - (i - t), y0 = y - (j - t);
            int i1 = x0 > y0 ? 1 : 0, j1 = 1 - i1;
            float x1 = x0 - i1 + G2, y1 = y0 - j1 + G2;
            float x2 = x0 - 1f + 2f * G2, y2 = y0 - 1f + 2f * G2;

            float n = 0f;
            float t0 = 0.5f - x0 * x0 - y0 * y0;
            if (t0 > 0f)
            {
                uint h = Hash.Cell(i, j, seed);
                int g = (int)(mod24 ? h % 24u : h & (uint)mask) * 2;
                t0 *= t0;
                n += t0 * t0 * (grads[g] * x0 + grads[g + 1] * y0);
            }
            float t1 = 0.5f - x1 * x1 - y1 * y1;
            if (t1 > 0f)
            {
                uint h = Hash.Cell(i + i1, j + j1, seed);
                int g = (int)(mod24 ? h % 24u : h & (uint)mask) * 2;
                t1 *= t1;
                n += t1 * t1 * (grads[g] * x1 + grads[g + 1] * y1);
            }
            float t2 = 0.5f - x2 * x2 - y2 * y2;
            if (t2 > 0f)
            {
                uint h = Hash.Cell(i + 1, j + 1, seed);
                int g = (int)(mod24 ? h % 24u : h & (uint)mask) * 2;
                t2 *= t2;
                n += t2 * t2 * (grads[g] * x2 + grads[g + 1] * y2);
            }
            return n * 99.2f;
        }

        /// <summary>Bruit simplex 2D classique (8 gradients).</summary>
        public static float Simplex(float x, float y, int seed) { return SimplexCore(x, y, seed, Grad8, 7, false); }

        /// <summary>
        /// Variante OpenSimplex2 : même réseau simplex, mais 24 gradients et un domaine tourné de 45°,
        /// ce qui supprime l'alignement visible sur les axes X/Y.
        /// </summary>
        public static float OpenSimplex(float x, float y, int seed)
        {
            const float r = 0.70710678f;
            return SimplexCore((x + y) * r, (y - x) * r, seed, Grad24, 0, true);
        }

        // ---------------------------------------------------------------- Worley (cellulaire)

        /// <summary>Distances F1 et F2 au point caractéristique le plus proche (unité : cellule).</summary>
        public static void Worley(float x, float y, int seed, out float f1, out float f2)
        {
            int cx = FastFloor(x), cy = FastFloor(y);
            f1 = 9f;
            f2 = 9f;
            for (int oy = -1; oy <= 1; oy++)
            for (int ox = -1; ox <= 1; ox++)
            {
                int ix = cx + ox, iy = cy + oy;
                uint h = Hash.Cell(ix, iy, seed);
                float px = ix + (h & 0xFFFF) * (1f / 65536f);
                float py = iy + (h >> 16) * (1f / 65536f);
                float dx = px - x, dy = py - y;
                float d = dx * dx + dy * dy;
                if (d < f1) { f2 = f1; f1 = d; }
                else if (d < f2) f2 = d;
            }
            f1 = (float)Math.Sqrt(f1);
            f2 = (float)Math.Sqrt(f2);
        }

        /// <summary>Échantillon d'une base, ramené dans [-1, 1].</summary>
        public static float Sample(NoiseBasis basis, float x, float y, int seed)
        {
            switch (basis)
            {
                case NoiseBasis.Simplex: return Simplex(x, y, seed);
                case NoiseBasis.OpenSimplex: return OpenSimplex(x, y, seed);
                case NoiseBasis.Worley:
                {
                    float f1, f2;
                    Worley(x, y, seed, out f1, out f2);
                    return MathU.Clamp(f1 * 1.7f - 1f, -1f, 1f);
                }
                case NoiseBasis.WorleyEdge:
                {
                    float f1, f2;
                    Worley(x, y, seed, out f1, out f2);
                    return MathU.Clamp((f2 - f1) * 2.2f - 1f, -1f, 1f);
                }
                default: return Perlin(x, y, seed);
            }
        }

        // ---------------------------------------------------------------- Fractales

        /// <summary>Mouvement brownien fractionnaire, normalisé dans [-1, 1].</summary>
        public static float Fbm(NoiseBasis basis, float x, float y, int seed, int octaves, float lacunarity, float gain)
        {
            float sum = 0f, amp = 1f, norm = 0f;
            for (int o = 0; o < octaves; o++)
            {
                sum += Sample(basis, x, y, seed + o * 1013) * amp;
                norm += amp;
                amp *= gain;
                x = x * lacunarity + 17.3f;
                y = y * lacunarity - 9.1f;
            }
            return sum / norm;
        }

        /// <summary>
        /// Multifractal à crêtes (Musgrave) : chaque octave est pondérée par la précédente, ce qui concentre
        /// le détail sur les crêtes et laisse les vallées lisses. Sortie dans [0, 1].
        /// </summary>
        public static float Ridged(NoiseBasis basis, float x, float y, int seed, int octaves, float lacunarity, float gain, float sharpness)
        {
            float sum = 0f, amp = 1f, norm = 0f, weight = 1f;
            for (int o = 0; o < octaves; o++)
            {
                float n = 1f - Math.Abs(Sample(basis, x, y, seed + o * 1013));
                n = (float)Math.Pow(n, sharpness);
                float c = n * weight;
                sum += c * amp;
                norm += amp;
                weight = MathU.Clamp01(n * 1.6f);
                amp *= gain;
                x = x * lacunarity + 31.7f;
                y = y * lacunarity + 11.9f;
            }
            return sum / norm;
        }

        /// <summary>Bruit « billow » (valeur absolue) : formes bombées, utile pour collines et dunes. Sortie [-1, 1].</summary>
        public static float Billow(NoiseBasis basis, float x, float y, int seed, int octaves, float lacunarity, float gain)
        {
            float sum = 0f, amp = 1f, norm = 0f;
            for (int o = 0; o < octaves; o++)
            {
                sum += (Math.Abs(Sample(basis, x, y, seed + o * 1013)) * 2f - 1f) * amp;
                norm += amp;
                amp *= gain;
                x = x * lacunarity + 5.2f;
                y = y * lacunarity + 23.4f;
            }
            return sum / norm;
        }

        /// <summary>
        /// fBm amorti par les dérivées (Quilez) : les octaves fines s'effacent sur les fortes pentes, ce qui imite
        /// un relief déjà travaillé par l'érosion (versants lisses, fonds et replats détaillés). Sortie ≈ [-1, 1].
        /// </summary>
        public static float Eroded(float x, float y, int seed, int octaves, float lacunarity, float gain, float damping)
        {
            float sum = 0f, amp = 1f, norm = 0f, sdx = 0f, sdy = 0f;
            for (int o = 0; o < octaves; o++)
            {
                float dx, dy;
                float n = Perlin(x, y, seed + o * 1013, out dx, out dy);
                sdx += dx;
                sdy += dy;
                sum += amp * n / (1f + damping * (sdx * sdx + sdy * sdy));
                norm += amp;
                amp *= gain;
                // Rotation entre octaves pour casser l'alignement des gradients.
                float nx = (0.8f * x - 0.6f * y) * lacunarity, ny = (0.6f * x + 0.8f * y) * lacunarity;
                x = nx;
                y = ny;
            }
            return sum / norm;
        }

        public static float Fractal(FractalKind kind, NoiseBasis basis, float x, float y, int seed, int octaves, float lacunarity, float gain, float sharpness)
        {
            switch (kind)
            {
                case FractalKind.Ridged: return Ridged(basis, x, y, seed, octaves, lacunarity, gain, sharpness) * 2f - 1f;
                case FractalKind.Billow: return Billow(basis, x, y, seed, octaves, lacunarity, gain);
                case FractalKind.Eroded: return Eroded(x, y, seed, octaves, lacunarity, gain, sharpness);
                default: return Fbm(basis, x, y, seed, octaves, lacunarity, gain);
            }
        }

        /// <summary>Déformation de domaine : décale (x, y) par un champ de bruit vectoriel. Amplitude dans l'unité de x/y.</summary>
        public static void Warp(ref float x, ref float y, int seed, float frequency, float amplitude, int octaves)
        {
            if (amplitude == 0f) return;
            float wx = Fbm(NoiseBasis.Simplex, x * frequency, y * frequency, seed + 7919, octaves, 2f, 0.5f);
            float wy = Fbm(NoiseBasis.Simplex, x * frequency + 53.1f, y * frequency - 27.7f, seed + 104729, octaves, 2f, 0.5f);
            x += wx * amplitude;
            y += wy * amplitude;
        }
    }
}
