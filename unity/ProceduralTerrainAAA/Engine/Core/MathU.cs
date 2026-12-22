using System;

namespace TerrainEngine
{
    /// <summary>Petites fonctions mathématiques partagées par tout le moteur.</summary>
    public static class MathU
    {
        public const float Deg2Rad = 0.017453292f;
        public const float Rad2Deg = 57.29578f;

        public static float Clamp(float v, float min, float max) { return v < min ? min : (v > max ? max : v); }
        public static float Clamp01(float v) { return v < 0f ? 0f : (v > 1f ? 1f : v); }
        public static int Clamp(int v, int min, int max) { return v < min ? min : (v > max ? max : v); }
        public static float Lerp(float a, float b, float t) { return a + (b - a) * t; }

        public static float Smooth(float edge0, float edge1, float x)
        {
            if (edge0 == edge1) return x < edge0 ? 0f : 1f;
            float t = Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        public static float Smoother(float t)
        {
            t = Clamp01(t);
            return t * t * t * (t * (t * 6f - 15f) + 10f);
        }

        /// <summary>Appartenance floue trapézoïdale : 0 hors [lo-fall, hi+fall], 1 dans [lo, hi].</summary>
        public static float Band(float x, float lo, float hi, float fall)
        {
            if (fall <= 0f) return x >= lo && x <= hi ? 1f : 0f;
            if (x < lo) return Smooth(lo - fall, lo, x);
            if (x > hi) return 1f - Smooth(hi, hi + fall, x);
            return 1f;
        }

        public static float Bias(float x, float bias)
        {
            return x / ((1f / Math.Max(bias, 1e-4f) - 2f) * (1f - x) + 1f);
        }

        public static float Pow(float x, float p) { return (float)Math.Pow(Math.Max(x, 0f), p); }
        public static float Sqrt(float x) { return (float)Math.Sqrt(Math.Max(x, 0f)); }

        /// <summary>Distance d'un point à un segment (et paramètre t le long du segment).</summary>
        public static float SegmentDistance(float px, float py, float ax, float ay, float bx, float by, out float t)
        {
            float dx = bx - ax, dy = by - ay;
            float len2 = dx * dx + dy * dy;
            t = len2 > 1e-12f ? Clamp01(((px - ax) * dx + (py - ay) * dy) / len2) : 0f;
            float cx = ax + dx * t - px, cy = ay + dy * t - py;
            return (float)Math.Sqrt(cx * cx + cy * cy);
        }
    }

    /// <summary>
    /// Hachage et générateur pseudo-aléatoire déterministes, identiques sur toutes les plateformes
    /// (System.Random n'offre pas cette garantie entre runtimes).
    /// </summary>
    public struct Rng
    {
        private ulong _s;

        public Rng(int seed, string stream)
        {
            _s = Hash.Mix((ulong)(uint)seed * 0x9E3779B97F4A7C15UL ^ Hash.String(stream));
            if (_s == 0) _s = 0x9E3779B97F4A7C15UL;
        }

        public uint NextUInt()
        {
            _s ^= _s << 13;
            _s ^= _s >> 7;
            _s ^= _s << 17;
            return (uint)(_s >> 32);
        }

        /// <summary>Flottant uniforme dans [0, 1).</summary>
        public float Next() { return (NextUInt() >> 8) * (1f / 16777216f); }
        public float Range(float min, float max) { return min + (max - min) * Next(); }
        public int Range(int min, int maxExclusive) { return min + (int)(NextUInt() % (uint)Math.Max(1, maxExclusive - min)); }
    }

    public static class Hash
    {
        public static ulong Mix(ulong z)
        {
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        public static ulong String(string s)
        {
            ulong h = 1469598103934665603UL;
            if (s != null) for (int i = 0; i < s.Length; i++) h = (h ^ s[i]) * 1099511628211UL;
            return h;
        }

        /// <summary>Graine dérivée d'une graine maîtresse et d'un nom de flux : chaque système a son propre flux.</summary>
        public static int Seed(int seed, string stream)
        {
            return (int)(Mix((ulong)(uint)seed * 0x9E3779B97F4A7C15UL ^ String(stream)) & 0x7FFFFFFF);
        }

        public static uint Cell(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)seed;
                h ^= (uint)x * 0x27D4EB2Du;
                h = (h << 15) | (h >> 17);
                h ^= (uint)y * 0x165667B1u;
                h *= 0x85EBCA6Bu;
                h ^= h >> 13;
                h *= 0xC2B2AE35u;
                h ^= h >> 16;
                return h;
            }
        }

        public static float Cell01(int x, int y, int seed) { return (Cell(x, y, seed) >> 8) * (1f / 16777216f); }
    }
}
