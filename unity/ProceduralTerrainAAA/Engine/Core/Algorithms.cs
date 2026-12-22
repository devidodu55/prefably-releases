using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace TerrainEngine
{
    /// <summary>Tas binaire minimal (clé flottante, valeur entière), sans allocation par opération.</summary>
    public sealed class MinHeap
    {
        private float[] _keys;
        private int[] _vals;
        private int _count;

        public MinHeap(int capacity)
        {
            _keys = new float[Math.Max(16, capacity)];
            _vals = new int[_keys.Length];
        }

        public int Count { get { return _count; } }

        public void Push(float key, int val)
        {
            if (_count == _keys.Length)
            {
                Array.Resize(ref _keys, _count * 2);
                Array.Resize(ref _vals, _count * 2);
            }
            int i = _count++;
            while (i > 0)
            {
                int p = (i - 1) >> 1;
                if (_keys[p] <= key) break;
                _keys[i] = _keys[p];
                _vals[i] = _vals[p];
                i = p;
            }
            _keys[i] = key;
            _vals[i] = val;
        }

        public int Pop(out float key)
        {
            key = _keys[0];
            int result = _vals[0];
            _count--;
            if (_count > 0)
            {
                float k = _keys[_count];
                int v = _vals[_count];
                int i = 0;
                while (true)
                {
                    int c = i * 2 + 1;
                    if (c >= _count) break;
                    if (c + 1 < _count && _keys[c + 1] < _keys[c]) c++;
                    if (_keys[c] >= k) break;
                    _keys[i] = _keys[c];
                    _vals[i] = _vals[c];
                    i = c;
                }
                _keys[i] = k;
                _vals[i] = v;
            }
            return result;
        }
    }

    /// <summary>
    /// Résultat du routage des écoulements : ordre de traitement (du niveau de base vers l'amont), receveur de chaque
    /// cellule (-1 pour un exutoire) et surface « remplie » (dépressions comblées jusqu'à leur seuil de débordement).
    /// </summary>
    public sealed class FlowGraph
    {
        public int[] Order;      // cellules dans l'ordre de traitement (exutoires d'abord)
        public int Count;        // nombre de cellules ordonnées
        public int[] Receiver;   // cellule aval, -1 si exutoire ou hors domaine
        public float[] Filled;   // altitude après remplissage des dépressions
    }

    public static class Algo
    {
        public static readonly int[] Dx8 = { 1, 1, 0, -1, -1, -1, 0, 1 };
        public static readonly int[] Dy8 = { 0, 1, 1, 1, 0, -1, -1, -1 };
        public static readonly float[] Dist8 = { 1f, 1.41421356f, 1f, 1.41421356f, 1f, 1.41421356f, 1f, 1.41421356f };

        /// <summary>
        /// Remplissage par inondation prioritaire (Barnes et al. 2014) qui fournit en un seul passage l'ordre topologique,
        /// la surface remplie et un receveur par cellule. Les receveurs suivent la plus forte pente sur la surface remplie ;
        /// dans les replats et les dépressions, ils suivent l'ordre d'inondation, ce qui garantit un graphe sans cycle
        /// où toute cellule rejoint un exutoire : l'eau ne remonte jamais.
        /// </summary>
        /// <param name="outlet">Cellules de niveau de base (océan, bord de carte) : elles ne sont pas routées.</param>
        public static FlowGraph Route(float[] h, int w, int hgt, bool[] outlet)
        {
            int n = w * hgt;
            var g = new FlowGraph { Order = new int[n], Receiver = new int[n], Filled = new float[n] };
            var rank = new int[n];
            var state = new byte[n]; // 0 : non vu, 1 : dans le tas, 2 : traité
            var heap = new MinHeap(n / 4);
            for (int i = 0; i < n; i++)
            {
                g.Receiver[i] = -1;
                rank[i] = -1;
            }

            // Graines : cellules de niveau de base qui touchent le domaine à router.
            for (int y = 0; y < hgt; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                if (!outlet[i]) continue;
                state[i] = 2;
                g.Filled[i] = h[i];
                bool border = false;
                for (int k = 0; k < 8 && !border; k++)
                {
                    int nx = x + Dx8[k], ny = y + Dy8[k];
                    if (nx < 0 || ny < 0 || nx >= w || ny >= hgt) continue;
                    if (!outlet[ny * w + nx]) border = true;
                }
                if (border) heap.Push(h[i], i);
            }

            int count = 0;
            while (heap.Count > 0)
            {
                float key;
                int i = heap.Pop(out key);
                if (!outlet[i])
                {
                    if (state[i] == 2) continue;
                    state[i] = 2;
                    rank[i] = count;
                    g.Order[count++] = i;
                }
                int x = i % w, y = i / w;
                float fi = g.Filled[i];
                for (int k = 0; k < 8; k++)
                {
                    int nx = x + Dx8[k], ny = y + Dy8[k];
                    if (nx < 0 || ny < 0 || nx >= w || ny >= hgt) continue;
                    int j = ny * w + nx;
                    if (state[j] != 0) continue;
                    state[j] = 1;
                    float fj = h[j] > fi ? h[j] : fi + 1e-4f;
                    g.Filled[j] = fj;
                    g.Receiver[j] = i;
                    heap.Push(fj, j);
                }
            }
            g.Count = count;

            // Affinage : plus forte pente sur la surface remplie (les receveurs d'inondation restent le repli sûr).
            for (int c = 0; c < count; c++)
            {
                int i = g.Order[c];
                int x = i % w, y = i / w;
                float fi = g.Filled[i];
                float best = 0f;
                int bestJ = -1;
                for (int k = 0; k < 8; k++)
                {
                    int nx = x + Dx8[k], ny = y + Dy8[k];
                    if (nx < 0 || ny < 0 || nx >= w || ny >= hgt) continue;
                    int j = ny * w + nx;
                    if (!outlet[j] && rank[j] >= rank[i]) continue; // uniquement vers une cellule déjà traitée : pas de cycle
                    float drop = (fi - g.Filled[j]) / Dist8[k];
                    if (drop > best)
                    {
                        best = drop;
                        bestJ = j;
                    }
                }
                if (bestJ >= 0 && best > 1e-3f) g.Receiver[i] = bestJ;
            }
            return g;
        }

        /// <summary>Bassin versant de chaque cellule (en cellules) : chaque cellule verse tout à son receveur.</summary>
        public static void AccumulateSingleFlow(FlowGraph g, bool[] outlet, float[] area)
        {
            for (int i = 0; i < area.Length; i++) area[i] = 1f;
            for (int c = g.Count - 1; c >= 0; c--)
            {
                int i = g.Order[c];
                int r = g.Receiver[i];
                if (r >= 0 && !outlet[r]) area[r] += area[i];
            }
        }

        /// <summary>
        /// Bassin versant à écoulements multiples : chaque cellule répartit son eau entre tous ses voisins plus bas, en
        /// proportion de la pente (puissance 1,5). Sur un versant régulier, l'eau s'étale au lieu de se ranger en files
        /// parallèles le long des 8 directions de la grille ; elle ne se concentre que là où le relief converge
        /// réellement. Les ravins naissent donc dans les creux du terrain, pas sur les axes de la grille.
        /// </summary>
        public static void AccumulateMultiFlow(FlowGraph g, int w, int hgt, bool[] outlet, float[] area)
        {
            for (int i = 0; i < area.Length; i++) area[i] = 1f;
            float[] filled = g.Filled;
            var share = new float[8];
            // L'ordre d'inondation est croissant en altitude remplie : parcouru à l'envers, toute cellule est traitée
            // avant ses voisines plus basses.
            for (int c = g.Count - 1; c >= 0; c--)
            {
                int i = g.Order[c];
                int x = i % w, y = i / w;
                float fi = filled[i], a = area[i], sum = 0f;
                for (int k = 0; k < 8; k++)
                {
                    share[k] = 0f;
                    int nx = x + Dx8[k], ny = y + Dy8[k];
                    if (nx < 0 || ny < 0 || nx >= w || ny >= hgt) continue;
                    float drop = (fi - filled[ny * w + nx]) / Dist8[k];
                    if (drop <= 0f) continue;
                    share[k] = drop * (float)Math.Sqrt(drop);
                    sum += share[k];
                }
                if (sum <= 0f)
                {
                    int r = g.Receiver[i];
                    if (r >= 0 && !outlet[r]) area[r] += a;
                    continue;
                }
                float inv = a / sum;
                for (int k = 0; k < 8; k++)
                {
                    if (share[k] <= 0f) continue;
                    int j = (y + Dy8[k]) * w + x + Dx8[k];
                    if (!outlet[j]) area[j] += share[k] * inv;
                }
            }
        }

        /// <summary>
        /// Transformée de distance euclidienne exacte (Felzenszwalb et Huttenlocher) : distance, en cellules, de chaque
        /// cellule à la cellule « source » la plus proche.
        /// </summary>
        public static Field Distance(bool[] source, int w, int h)
        {
            const float Inf = 1e12f;
            var f = new Field(w, h);
            var tmp = new float[w * h];
            for (int i = 0; i < tmp.Length; i++) tmp[i] = source[i] ? 0f : Inf;

            // Colonnes puis lignes.
            Parallel.For(0, w, () => new DtBuffers(Math.Max(w, h)), (x, _, b) =>
            {
                for (int y = 0; y < h; y++) b.F[y] = tmp[y * w + x];
                Dt1D(b, h);
                for (int y = 0; y < h; y++) tmp[y * w + x] = b.D[y];
                return b;
            }, _ => { });
            Parallel.For(0, h, () => new DtBuffers(Math.Max(w, h)), (y, _, b) =>
            {
                for (int x = 0; x < w; x++) b.F[x] = tmp[y * w + x];
                Dt1D(b, w);
                for (int x = 0; x < w; x++) f.D[y * w + x] = (float)Math.Sqrt(b.D[x]);
                return b;
            }, _ => { });
            return f;
        }

        private sealed class DtBuffers
        {
            public readonly float[] F, D, Z;
            public readonly int[] V;
            public DtBuffers(int n)
            {
                F = new float[n];
                D = new float[n];
                Z = new float[n + 1];
                V = new int[n];
            }
        }

        private static void Dt1D(DtBuffers b, int n)
        {
            float[] f = b.F, d = b.D, z = b.Z;
            int[] v = b.V;
            int k = 0;
            v[0] = 0;
            z[0] = float.NegativeInfinity;
            z[1] = float.PositiveInfinity;
            for (int q = 1; q < n; q++)
            {
                int p = v[k];
                float s = ((f[q] + (float)q * q) - (f[p] + (float)p * p)) / (2f * q - 2f * p);
                while (k > 0 && s <= z[k])
                {
                    k--;
                    p = v[k];
                    s = ((f[q] + (float)q * q) - (f[p] + (float)p * p)) / (2f * q - 2f * p);
                }
                k++;
                v[k] = q;
                z[k] = s;
                z[k + 1] = float.PositiveInfinity;
            }
            k = 0;
            for (int q = 0; q < n; q++)
            {
                while (z[k + 1] < q) k++;
                int p = v[k];
                d[q] = (float)(q - p) * (q - p) + f[p];
            }
        }

        /// <summary>Étiquette les composantes connexes (4-voisinage) des cellules partageant la même valeur de <paramref name="cls"/>.</summary>
        /// <returns>Nombre de composantes ; <paramref name="label"/> reçoit l'indice de composante, <paramref name="sizes"/> leur taille.</returns>
        public static int Components(int[] cls, int w, int h, out int[] label, out List<int> sizes)
        {
            int n = w * h;
            label = new int[n];
            for (int i = 0; i < n; i++) label[i] = -1;
            sizes = new List<int>();
            var stack = new int[n];
            int count = 0;
            for (int s = 0; s < n; s++)
            {
                if (label[s] >= 0) continue;
                int c = cls[s];
                int top = 0, size = 0;
                stack[top++] = s;
                label[s] = count;
                while (top > 0)
                {
                    int i = stack[--top];
                    size++;
                    int x = i % w, y = i / w;
                    if (x > 0 && label[i - 1] < 0 && cls[i - 1] == c) { label[i - 1] = count; stack[top++] = i - 1; }
                    if (x < w - 1 && label[i + 1] < 0 && cls[i + 1] == c) { label[i + 1] = count; stack[top++] = i + 1; }
                    if (y > 0 && label[i - w] < 0 && cls[i - w] == c) { label[i - w] = count; stack[top++] = i - w; }
                    if (y < h - 1 && label[i + w] < 0 && cls[i + w] == c) { label[i + w] = count; stack[top++] = i + w; }
                }
                sizes.Add(size);
                count++;
            }
            return count;
        }

        /// <summary>Pente en degrés (différences centrées), pour une hauteur en mètres et une taille de cellule en mètres.</summary>
        public static Field SlopeDegrees(Field h, float cell)
        {
            var s = new Field(h.W, h.H);
            float inv = 1f / (2f * cell);
            Parallel.For(0, h.H, y =>
            {
                for (int x = 0; x < h.W; x++)
                {
                    float dx = (h.GetClamped(x + 1, y) - h.GetClamped(x - 1, y)) * inv;
                    float dy = (h.GetClamped(x, y + 1) - h.GetClamped(x, y - 1)) * inv;
                    s.D[y * h.W + x] = (float)Math.Atan(Math.Sqrt(dx * dx + dy * dy)) * MathU.Rad2Deg;
                }
            });
            return s;
        }

        /// <summary>
        /// Courbure (laplacien de la hauteur, en m par cellule normalisée) : positive sur les crêtes et bosses (convexe),
        /// négative dans les creux et talwegs (concave).
        /// </summary>
        public static Field Curvature(Field h, float cell)
        {
            var c = new Field(h.W, h.H);
            Parallel.For(0, h.H, y =>
            {
                for (int x = 0; x < h.W; x++)
                {
                    float v = h.D[y * h.W + x];
                    float lap = h.GetClamped(x + 1, y) + h.GetClamped(x - 1, y) + h.GetClamped(x, y + 1) + h.GetClamped(x, y - 1) - 4f * v;
                    c.D[y * h.W + x] = -lap / cell;
                }
            });
            c.Blur(1f, 1);
            return c;
        }
    }
}
