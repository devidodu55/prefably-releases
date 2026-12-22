using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace TerrainEngine
{
    /// <summary>
    /// Étape 5 — Hydrologie. L'eau est calculée à partir du relief et du climat, jamais plaquée après coup :
    ///   1. routage des écoulements (toute cellule rejoint la mer ou le bord de la carte, sans jamais remonter) ;
    ///   2. lacs : cuvettes creusées dans les vallées peu pentues, puis remplies jusqu'à leur seuil de débordement ;
    ///   3. débit : cumul des précipitations de l'amont vers l'aval ;
    ///   4. rivières : tronçons extraits du réseau au-delà d'un débit seuil, avec affluents, méandres et largeur liée au débit ;
    ///   5. creusement des lits (profil toujours descendant), plaines alluviales et deltas.
    /// </summary>
    public static class HydrologyStage
    {
        public static void Run(World w)
        {
            WorldConfig c = w.Config;
            HydrologySettings H = c.Hydrology;
            int n = w.N;
            float cell = w.Cell;
            Field h = w.Relief2.Clone();
            float water = MathU.Clamp01(H.WaterAmount);
            int seed = Hash.Seed(c.Seed, "hydrology");

            var outlet = new bool[n * n];
            for (int i = 0; i < outlet.Length; i++)
            {
                int x = i % n, y = i / n;
                outlet[i] = w.Ocean[i] || x == 0 || y == 0 || x == n - 1 || y == n - 1;
            }

            // Multiplicateurs régionaux (rivières, lacs).
            var riverMul = new Field(n, n, 1f);
            var lakeMul = new Field(n, n, 1f);
            for (int r = 0; r < w.Regions.Count; r++)
            {
                RegionSpec spec = w.Regions[r].Spec;
                bool basin = w.Regions[r].Kind == RegionKind.Basin;
                if (spec.Rivers == 1f && spec.Lakes == 1f && !basin) continue;
                int rr = r;
                Parallel.For(0, n, y =>
                {
                    for (int x = 0; x < n; x++)
                    {
                        float inf = w.RegionInfluence(rr, x, y);
                        if (inf <= 0f) continue;
                        riverMul.D[y * n + x] *= 1f + (spec.Rivers - 1f) * inf;
                        lakeMul.D[y * n + x] *= 1f + ((basin ? 4f : 1f) * spec.Lakes - 1f) * inf;
                    }
                });
            }

            // --- 1 et 2 : cuvettes lacustres.
            float lakeAmount = H.Lakes ? MathU.Clamp01(H.LakeAmount) * Math.Min(1f, water * 2f) : 0f;
            if (lakeAmount > 0.001f) CarveLakeBasins(w, h, outlet, lakeMul, lakeAmount, seed);

            BreachLargeDepressions(w, h, outlet);
            w.Step("écoulements", 0.35f);
            // Dans une plaine parfaitement plane (fond comblé par les sédiments), rien ne guide l'eau : elle filerait en
            // ligne droite. Une ondulation de quelques centimètres, propre au lieu, y fait divaguer les cours d'eau ;
            // partout ailleurs elle est négligeable devant la pente.
            var routed = new float[n * n];
            float wander = Math.Max(60f, 10f * cell);
            Parallel.For(0, n, y =>
            {
                for (int x = 0; x < n; x++)
                {
                    int i = y * n + x;
                    routed[i] = outlet[i] ? h.D[i] : h.D[i] + 0.06f * Noise.Fbm(NoiseBasis.Simplex, x * cell / wander, y * cell / wander, seed + 77, 2, 2f, 0.5f);
                }
            });
            FlowGraph g = Algo.Route(routed, n, n, outlet);
            // Le remplissage est exprimé par rapport au relief réel, pas à la surface de routage.
            for (int i = 0; i < routed.Length; i++) g.Filled[i] = Math.Max(h.D[i], g.Filled[i] - 0.06f);

            // --- Lacs : dépressions assez grandes ; les autres sont comblées par les sédiments.
            var lakeDepth = new Field(n, n);
            var waterLevel = new Field(n, n, float.NaN);
            w.Lakes.Clear();
            var lakeId = new int[n * n];
            BuildLakes(w, h, g, outlet, lakeDepth, waterLevel, lakeId, lakeAmount > 0.001f, lakeMul);

            // --- 3 : débit.
            var flow = new Field(n, n);
            float cellArea = cell * cell, mapArea = w.Size * w.Size;
            for (int i = 0; i < flow.D.Length; i++)
                flow.D[i] = outlet[i] ? 0f : w.Rainfall.D[i] / 1000f * riverMul.D[i] * cellArea / mapArea;
            for (int k = g.Count - 1; k >= 0; k--)
            {
                int i = g.Order[k];
                int r = g.Receiver[i];
                if (r >= 0 && !outlet[r]) flow.D[r] += flow.D[i];
            }

            // --- 4 et 5 : rivières.
            w.Rivers.Clear();
            var riverMask = new Field(n, n);
            var deltaMask = new Field(n, n);
            float density = H.Rivers ? MathU.Clamp01(H.RiverDensity * water * 2f) : 0f;
            var reaches = new List<Reach>();
            if (density > 0.001f) ExtractReaches(w, h, g, outlet, flow, lakeId, density, reaches);
            foreach (ManualRiver mr in c.Edits.Rivers) AddManual(w, h, mr, reaches);
            if (reaches.Count > 0) CarveRivers(w, h, reaches, riverMask, waterLevel, lakeDepth, seed);
            if (H.Deltas && water > 0f) BuildDeltas(w, h, reaches, deltaMask, seed);

            if (density > 0.001f && w.Rivers.Count == 0)
                w.Report(Severity.Warning, "hydro.norivers", "Aucune rivière n'a pu se former : le climat est trop sec ou les bassins versants trop petits pour le débit seuil. Augmente les précipitations, la densité des rivières ou la taille de la carte.");
            if (lakeAmount > 0.001f && w.Lakes.Count == 0 && H.Lakes)
                w.Report(Severity.Info, "hydro.nolakes", "Aucun lac : le relief n'offre pas de vallée assez plate pour retenir l'eau.");

            // Mer effective : les bancs de sédiments des deltas sont devenus des terres.
            var sea = new bool[n * n];
            for (int i = 0; i < sea.Length; i++) sea[i] = w.Ocean[i] && h.D[i] <= 0f;

            // Distance à l'eau douce.
            var fresh = new bool[n * n];
            bool anyFresh = false;
            for (int i = 0; i < fresh.Length; i++)
            {
                fresh[i] = riverMask.D[i] > 0.5f || lakeDepth.D[i] > 0f;
                anyFresh |= fresh[i];
            }
            Field dist = anyFresh ? Algo.Distance(fresh, n, n) : new Field(n, n, 1e6f);
            if (anyFresh) for (int i = 0; i < dist.D.Length; i++) dist.D[i] *= cell;

            w.Height = h;
            w.Flow = flow;
            w.Receiver = g.Receiver;
            w.RiverMask = riverMask;
            w.LakeDepth = lakeDepth;
            w.LakeId = lakeId;
            w.WaterLevel = waterLevel;
            w.WaterDist = dist;
            w.DeltaMask = deltaMask;
            w.Sea = sea;
        }

        // ------------------------------------------------------------------------------------------ Lacs

        private struct Candidate { public int Cell; public float Score; }

        /// <summary>
        /// Creuse des cuvettes là où un lac est géographiquement plausible : sur un axe d'écoulement, en terrain peu pentu,
        /// loin de la côte. La cuvette est allongée dans le sens de la vallée ; son seuil aval reste en place et retient l'eau.
        /// </summary>
        private static void CarveLakeBasins(World w, Field h, bool[] outlet, Field lakeMul, float amount, int seed)
        {
            int n = w.N;
            float cell = w.Cell;
            FlowGraph g = Algo.Route(h.D, n, n, outlet);
            var area = new float[n * n];
            int landCells = 0;
            for (int i = 0; i < area.Length; i++) { area[i] = 1f; if (!w.Ocean[i]) landCells++; }
            for (int k = g.Count - 1; k >= 0; k--)
            {
                int i = g.Order[k];
                int r = g.Receiver[i];
                if (r >= 0 && !outlet[r]) area[r] += area[i];
            }
            float landFrac = landCells / (float)(n * n);
            int wanted = MathU.Clamp((int)Math.Round(amount * 11f * landFrac + 0.3f), 0, 24);
            if (wanted == 0) return;

            Field slope = Algo.SlopeDegrees(h, cell);
            float minArea = n * (float)n * 0.0022f;
            float minCoast = Math.Max(3f * cell, 0.035f * w.Size);
            int margin = Math.Max(4, n / 40);
            var cands = new List<Candidate>();
            for (int y = margin; y < n - margin; y += 2)
            for (int x = margin; x < n - margin; x += 2)
            {
                int i = y * n + x;
                if (w.Ocean[i] || h.D[i] < 4f || area[i] < minArea || slope.D[i] > 9f) continue;
                if (w.HasSea && w.SeaDist.D[i] < minCoast) continue;
                float flat = 1f - slope.D[i] / 9f;
                if (w.Rainfall.D[i] * lakeMul.D[i] < 300f) continue; // pas de lac sans apport d'eau
                float score = (0.4f + 0.6f * WorldHash(w, x, y, seed)) * (0.35f + 0.65f * flat) * lakeMul.D[i];
                cands.Add(new Candidate { Cell = i, Score = score });
            }
            cands.Sort((a, b) => b.Score != a.Score ? b.Score.CompareTo(a.Score) : a.Cell.CompareTo(b.Cell));

            float spacing = w.Size * 0.11f;
            var chosen = new List<int>();
            foreach (Candidate cand in cands)
            {
                if (chosen.Count >= wanted) break;
                float cx = (cand.Cell % n) * cell, cy = (cand.Cell / n) * cell;
                bool ok = true;
                foreach (int o in chosen)
                {
                    float dx = (o % n) * cell - cx, dy = (o / n) * cell - cy;
                    if (dx * dx + dy * dy < spacing * spacing) { ok = false; break; }
                }
                if (ok) chosen.Add(cand.Cell);
            }

            float sizeMul = MathU.Clamp(w.Config.Hydrology.LakeSize, 0.2f, 4f);
            foreach (int center in chosen)
            {
                int cxI = center % n, cyI = center / n;
                float cx = cxI * cell, cy = cyI * cell;
                float radius = w.Size * (0.017f + 0.02f * WorldHash(w, cxI, cyI, seed + 9)) * sizeMul;
                float rx = radius * 1.55f, ry = radius * 0.8f;

                // Sens de la vallée : on suit l'écoulement sur la longueur de la cuvette.
                int cur = center;
                float travelled = 0f;
                while (travelled < rx)
                {
                    int r = g.Receiver[cur];
                    if (r < 0 || outlet[r]) break;
                    travelled += cell * ((r % n != cur % n && r / n != cur / n) ? 1.414f : 1f);
                    cur = r;
                }
                float dirX = (cur % n) * cell - cx, dirY = (cur / n) * cell - cy;
                float len = (float)Math.Sqrt(dirX * dirX + dirY * dirY);
                if (len < cell) { dirX = 1f; dirY = 0f; len = 1f; }
                dirX /= len;
                dirY /= len;
                float sill = h.D[cur];
                float depth = MathU.Clamp(radius * 0.075f, 3f, 38f) * MathU.Clamp(w.Config.Hydrology.LakeDepth, 0.2f, 4f);
                // Surcreusement : le terrain est abaissé (et non remplacé par une cuvette lisse), au maximum au centre et
                // plus du tout au bord de l'emprise. Le relief d'origine subsiste au fond et sur les rives : le rivage suit
                // donc les courbes de niveau de la vallée (anses, caps, rétrécissements) au lieu de dessiner une ellipse,
                // et le seuil aval, resté en place, retient l'eau.
                float carve = Math.Max(h.D[center], sill) - Math.Max(0.4f, Math.Min(sill, h.D[center]) - depth);
                float lobe = radius * 0.9f;

                int x0 = Math.Max(1, (int)((cx - rx * 1.5f) / cell)), x1 = Math.Min(n - 2, (int)((cx + rx * 1.5f) / cell));
                int y0 = Math.Max(1, (int)((cy - rx * 1.5f) / cell)), y1 = Math.Min(n - 2, (int)((cy + rx * 1.5f) / cell));
                int pw = x1 - x0 + 1, ph = y1 - y0 + 1;
                if (pw < 3 || ph < 3) continue;
                var lowered = new Field(pw, ph);
                var weight = new float[pw * ph];
                for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    int i = y * n + x, pi = (y - y0) * pw + (x - x0);
                    lowered.D[pi] = h.D[i];
                    if (w.Ocean[i]) continue;
                    float px = x * cell, py = y * cell;
                    // Contour lobé : l'emprise est déformée par un bruit à deux échelles.
                    float wx = px + 0.3f * radius * Noise.Fbm(NoiseBasis.Simplex, px / lobe, py / lobe, seed + 21, 2, 2.2f, 0.5f);
                    float wy = py + 0.3f * radius * Noise.Fbm(NoiseBasis.Simplex, px / lobe + 37.2f, py / lobe - 11.6f, seed + 23, 2, 2.2f, 0.5f);
                    float dx = wx - cx, dy = wy - cy;
                    float qx = (dx * dirX + dy * dirY) / rx, qy = (-dx * dirY + dy * dirX) / ry;
                    float nd2 = qx * qx + qy * qy;
                    if (nd2 >= 1f) continue;
                    float profile = (1f - nd2) * (1f - nd2);
                    weight[pi] = profile;
                    lowered.D[pi] = Math.Max(0.4f, h.D[i] - carve * profile);
                }
                // Les sédiments nivellent le fond d'un lac : le relief noyé est adouci, d'autant plus qu'on est loin des rives.
                Field settled = lowered.Clone();
                settled.Blur(Math.Max(1f, radius / (5f * cell)), 2);
                for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    int i = y * n + x, pi = (y - y0) * pw + (x - x0);
                    if (weight[pi] <= 0f) continue;
                    float v = MathU.Lerp(lowered.D[pi], settled.D[pi], MathU.Smooth(0.05f, 0.45f, weight[pi]));
                    if (v < h.D[i]) h.D[i] = Math.Max(0.4f, v);
                }
            }
        }

        /// <summary>
        /// Valeur pseudo-aléatoire 0..1 attachée à un lieu du monde (maille fixe de 1/256 de carte) et non à une cellule
        /// de la grille : les choix qui en dépendent restent les mêmes quand la résolution change.
        /// </summary>
        private static float WorldHash(World w, int x, int y, int seed)
        {
            float k = 256f / (w.N - 1);
            return Hash.Cell01((int)(x * k), (int)(y * k), seed);
        }

        /// <summary>
        /// Une dépression démesurée ne devient pas un lac géant : son seuil est entaillé par une gorge, comme le fait
        /// une rivière qui déborde d'un bassin, et le bassin se vide vers l'aval.
        /// </summary>
        private static void BreachLargeDepressions(World w, Field h, bool[] outlet)
        {
            int n = w.N;
            int maxCells = (int)(n * (long)n * 0.035f * MathU.Clamp(w.Config.Hydrology.LakeSize, 0.3f, 3f));
            float drop = Math.Max(0.01f, 0.003f * w.Cell);
            for (int pass = 0; pass < 4; pass++)
            {
                FlowGraph g = Algo.Route(h.D, n, n, outlet);
                var cls = new int[n * n];
                for (int i = 0; i < cls.Length; i++) cls[i] = !outlet[i] && g.Filled[i] - h.D[i] > 0.35f ? 1 : 0;
                int[] label;
                List<int> sizes;
                int count = Algo.Components(cls, n, n, out label, out sizes);
                var bottom = new int[count];
                for (int c = 0; c < count; c++) bottom[c] = -1;
                bool any = false;
                for (int i = 0; i < cls.Length; i++)
                {
                    if (cls[i] == 0 || sizes[label[i]] <= maxCells) continue;
                    int c = label[i];
                    if (bottom[c] < 0 || h.D[i] < h.D[bottom[c]]) bottom[c] = i;
                    any = true;
                }
                if (!any) return;
                for (int c = 0; c < count; c++)
                {
                    int cur = bottom[c];
                    if (cur < 0) continue;
                    float level = h.D[cur];
                    for (int guard = 0; guard < n * 4; guard++)
                    {
                        int r = g.Receiver[cur];
                        if (r < 0 || outlet[r]) break;
                        level -= drop;
                        if (h.D[r] <= level) break;
                        h.D[r] = Math.Max(0.05f, level);
                        // Élargit la gorge pour qu'elle ne soit pas une entaille d'une cellule.
                        int x = r % n, y = r / n;
                        for (int k = 0; k < 8; k++)
                        {
                            int nx = x + Algo.Dx8[k], ny = y + Algo.Dy8[k];
                            if (nx < 1 || ny < 1 || nx >= n - 1 || ny >= n - 1) continue;
                            int j = ny * n + nx;
                            if (!outlet[j] && h.D[j] > level + 2.5f) h.D[j] = MathU.Lerp(h.D[j], level + 2.5f, 0.6f);
                        }
                        cur = r;
                    }
                }
            }
        }

        /// <summary>
        /// Regroupe les cellules en eau par plan d'eau : deux cellules voisines appartiennent au même lac si leur niveau
        /// de remplissage est le même. Deux cuvettes en cascade, séparées par un seuil, sont donc deux lacs distincts,
        /// chacun à son niveau (et non un seul lac dont l'eau « pendrait » d'un bassin à l'autre).
        /// </summary>
        private static int LakeComponents(int[] cls, float[] filled, int n, out int[] label, out List<int> sizes)
        {
            label = new int[cls.Length];
            for (int i = 0; i < label.Length; i++) label[i] = -1;
            sizes = new List<int>();
            var stack = new int[cls.Length];
            int count = 0;
            for (int s = 0; s < cls.Length; s++)
            {
                if (cls[s] == 0 || label[s] >= 0) continue;
                int top = 0, size = 0;
                stack[top++] = s;
                label[s] = count;
                while (top > 0)
                {
                    int i = stack[--top];
                    size++;
                    int x = i % n, y = i / n;
                    float f = filled[i];
                    if (x > 0 && cls[i - 1] != 0 && label[i - 1] < 0 && Math.Abs(filled[i - 1] - f) < 0.003f) { label[i - 1] = count; stack[top++] = i - 1; }
                    if (x < n - 1 && cls[i + 1] != 0 && label[i + 1] < 0 && Math.Abs(filled[i + 1] - f) < 0.003f) { label[i + 1] = count; stack[top++] = i + 1; }
                    if (y > 0 && cls[i - n] != 0 && label[i - n] < 0 && Math.Abs(filled[i - n] - f) < 0.003f) { label[i - n] = count; stack[top++] = i - n; }
                    if (y < n - 1 && cls[i + n] != 0 && label[i + n] < 0 && Math.Abs(filled[i + n] - f) < 0.003f) { label[i + n] = count; stack[top++] = i + n; }
                }
                sizes.Add(size);
                count++;
            }
            return count;
        }

        private static void BuildLakes(World w, Field h, FlowGraph g, bool[] outlet, Field lakeDepth, Field waterLevel, int[] lakeId, bool allowLakes, Field lakeMul)
        {
            int n = w.N;
            float cell = w.Cell;
            var cls = new int[n * n];
            for (int i = 0; i < cls.Length; i++)
            {
                lakeId[i] = -1;
                cls[i] = !outlet[i] && g.Filled[i] - h.D[i] > 0.35f ? 1 : 0;
            }
            int[] label;
            List<int> sizes;
            int count = LakeComponents(cls, g.Filled, n, out label, out sizes);
            int minCells = Math.Max(10, (int)(n * (long)n * 0.00022f));
            // Un lac a besoin d'eau et de profondeur : sous climat aride, ou trop peu profonde, la cuvette reste à sec
            // (elle est comblée, comme une playa).
            var supply = new double[count];
            var deepest = new float[count];
            for (int i = 0; i < cls.Length; i++)
            {
                if (cls[i] == 0) continue;
                supply[label[i]] += w.Rainfall.D[i] * lakeMul.D[i];
                float dd = g.Filled[i] - h.D[i];
                if (dd > deepest[label[i]]) deepest[label[i]] = dd;
            }
            var comp = new Lake[count];
            var sumX = new double[count];
            var sumY = new double[count];
            for (int i = 0; i < cls.Length; i++)
            {
                if (cls[i] == 0) continue;
                int cmp = label[i];
                if (!allowLakes || sizes[cmp] < minCells || deepest[cmp] < 1.2f || supply[cmp] / sizes[cmp] < 260.0)
                {
                    h.D[i] = g.Filled[i]; // comblé par les sédiments
                    continue;
                }
                Lake lake = comp[cmp];
                if (lake == null)
                {
                    lake = new Lake { Id = w.Lakes.Count, Level = g.Filled[i] };
                    comp[cmp] = lake;
                    w.Lakes.Add(lake);
                }
                if (g.Filled[i] > lake.Level) lake.Level = g.Filled[i];
                float d = g.Filled[i] - h.D[i];
                lakeDepth.D[i] = d;
                lakeId[i] = lake.Id;
                lake.Area += cell * cell;
                lake.Volume += d * cell * cell;
                if (d > lake.MaxDepth) lake.MaxDepth = d;
                sumX[cmp] += (i % n) * cell;
                sumY[cmp] += (i / n) * cell;
                int r = g.Receiver[i];
                if (r >= 0 && (outlet[r] || cls[r] == 0 || label[r] != cmp) && !lake.HasOutlet)
                {
                    lake.HasOutlet = true;
                    lake.OutletX = (i % n) * cell;
                    lake.OutletY = (i / n) * cell;
                }
            }
            for (int cmp = 0; cmp < count; cmp++)
            {
                if (comp[cmp] == null) continue;
                comp[cmp].X = (float)(sumX[cmp] / sizes[cmp]);
                comp[cmp].Y = (float)(sumY[cmp] / sizes[cmp]);
            }
            for (int i = 0; i < cls.Length; i++)
                if (lakeId[i] >= 0) waterLevel.D[i] = w.Lakes[lakeId[i]].Level;
        }

        // ------------------------------------------------------------------------------------------ Rivières

        private sealed class Reach
        {
            public List<float> X = new List<float>(), Y = new List<float>(), Wd = new List<float>(), Z = new List<float>();
            public float Discharge;
            public string Mouth = "river";
            public bool Manual;
            public int EndCell = -1, FirstCell = -1;
            public List<int> Cells = new List<int>();
            public int Order = 1;
            public float SourceElevation;
        }

        private static void ExtractReaches(World w, Field h, FlowGraph g, bool[] outlet, Field flow, int[] lakeId, float density, List<Reach> reaches)
        {
            int n = w.N;
            float cell = w.Cell;
            HydrologySettings H = w.Config.Hydrology;
            // Bassin versant minimal d'une rivière, en fraction de la carte (pour 1000 mm de pluie par an).
            float threshold = 0.04f * (float)Math.Pow(0.0012f / 0.04f, density);
            var river = new bool[n * n];
            var upCount = new int[n * n];
            var mainUp = new int[n * n];
            for (int i = 0; i < river.Length; i++)
            {
                mainUp[i] = -1;
                river[i] = !outlet[i] && lakeId[i] < 0 && flow.D[i] >= threshold;
            }
            for (int k = 0; k < g.Count; k++)
            {
                int i = g.Order[k];
                if (!river[i]) continue;
                int r = g.Receiver[i];
                if (r < 0 || !river[r]) continue;
                upCount[r]++;
                if (mainUp[r] < 0 || flow.D[i] > flow.D[mainUp[r]]) mainUp[r] = i;
            }

            float widthMul = MathU.Clamp(H.RiverWidth, 0.1f, 8f);
            float sqrtArea = (float)Math.Sqrt(w.Size * w.Size);
            // De l'amont vers l'aval : les têtes de réseau d'abord.
            for (int k = g.Count - 1; k >= 0; k--)
            {
                int head = g.Order[k];
                if (!river[head] || upCount[head] > 0) continue;
                var reach = new Reach { FirstCell = head, SourceElevation = h.D[head] };
                int i = head;
                while (true)
                {
                    reach.Cells.Add(i);
                    AddPoint(reach, w, h, i, widthMul * 0.0072f * sqrtArea * (float)Math.Sqrt(flow.D[i]), h.D[i]);
                    reach.Discharge = flow.D[i];
                    int r = g.Receiver[i];
                    if (r < 0) { reach.Mouth = "edge"; break; }
                    if (w.Ocean[r]) { AddPoint(reach, w, h, r, reach.Wd[reach.Wd.Count - 1], -0.4f); reach.Mouth = "ocean"; reach.EndCell = r; break; }
                    if (outlet[r]) { AddPoint(reach, w, h, r, reach.Wd[reach.Wd.Count - 1], Math.Min(h.D[r], h.D[i])); reach.Mouth = "edge"; reach.EndCell = r; break; }
                    if (lakeId[r] >= 0) { AddPoint(reach, w, h, r, reach.Wd[reach.Wd.Count - 1], w.Lakes[lakeId[r]].Level - 0.3f); reach.Mouth = "lake"; reach.EndCell = r; break; }
                    if (!river[r]) { reach.Mouth = "edge"; break; }
                    if (mainUp[r] != i)
                    {
                        AddPoint(reach, w, h, r, reach.Wd[reach.Wd.Count - 1], h.D[r]);
                        reach.Mouth = "river";
                        reach.EndCell = r;
                        break;
                    }
                    i = r;
                }
                if (reach.Mouth == "river" && reach.Cells.Count < 4) continue; // moignon sans intérêt
                if (reach.X.Count >= 2) reaches.Add(reach);
            }

            // Ordre de Strahler : 1 pour un ruisseau de tête, +1 quand deux cours d'eau de même ordre se rejoignent.
            var owner = new Dictionary<int, Reach>();
            foreach (Reach r in reaches) foreach (int cl in r.Cells) owner[cl] = r;
            var tributaries = new Dictionary<Reach, List<Reach>>();
            foreach (Reach r in reaches)
            {
                Reach parent;
                if (r.Mouth != "river" || !owner.TryGetValue(r.EndCell, out parent) || parent == r) continue;
                List<Reach> list;
                if (!tributaries.TryGetValue(parent, out list)) tributaries[parent] = list = new List<Reach>();
                list.Add(r);
            }
            var done = new HashSet<Reach>();
            foreach (Reach r in reaches) Strahler(r, tributaries, done);
        }

        private static int Strahler(Reach r, Dictionary<Reach, List<Reach>> tributaries, HashSet<Reach> done)
        {
            if (done.Contains(r)) return r.Order;
            done.Add(r);
            int order = 1;
            List<Reach> list;
            if (tributaries.TryGetValue(r, out list))
                foreach (Reach t in list)
                {
                    int o = Strahler(t, tributaries, done);
                    if (o == order) order++;
                    else if (o > order) order = o;
                }
            r.Order = order;
            return order;
        }

        private static void AddPoint(Reach reach, World w, Field h, int cellIndex, float width, float z)
        {
            reach.X.Add((cellIndex % w.N) * w.Cell);
            reach.Y.Add((cellIndex / w.N) * w.Cell);
            reach.Wd.Add(Math.Max(0.8f, width));
            reach.Z.Add(z);
        }

        private static void AddManual(World w, Field h, ManualRiver mr, List<Reach> reaches)
        {
            if (mr.Points == null || mr.Points.Count < 4) return;
            var reach = new Reach { Manual = true, Mouth = "edge", Discharge = 0f };
            float step = w.Cell;
            for (int p = 0; p + 3 < mr.Points.Count; p += 2)
            {
                float ax = mr.Points[p], ay = mr.Points[p + 1], bx = mr.Points[p + 2], by = mr.Points[p + 3];
                float len = (float)Math.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay));
                int steps = Math.Max(1, (int)(len / step));
                for (int s = 0; s < steps; s++)
                {
                    float t = s / (float)steps;
                    float x = MathU.Clamp(ax + (bx - ax) * t, 0f, w.Size), y = MathU.Clamp(ay + (by - ay) * t, 0f, w.Size);
                    reach.X.Add(x);
                    reach.Y.Add(y);
                    reach.Wd.Add(Math.Max(1f, mr.Width));
                    reach.Z.Add(h.SampleGrid(x / w.Cell, y / w.Cell));
                }
            }
            int last = mr.Points.Count - 2;
            float ex = MathU.Clamp(mr.Points[last], 0f, w.Size), ey = MathU.Clamp(mr.Points[last + 1], 0f, w.Size);
            reach.X.Add(ex);
            reach.Y.Add(ey);
            reach.Wd.Add(Math.Max(1f, mr.Width));
            reach.Z.Add(h.SampleGrid(ex / w.Cell, ey / w.Cell));
            int endCell = MathU.Clamp((int)(ey / w.Cell), 0, w.N - 1) * w.N + MathU.Clamp((int)(ex / w.Cell), 0, w.N - 1);
            if (w.Ocean[endCell]) reach.Mouth = "ocean";
            reach.SourceElevation = reach.Z[0];
            if (reach.X.Count >= 2) reaches.Add(reach);
        }

        private static List<float> Chaikin(List<float> v)
        {
            if (v.Count < 3) return v;
            var r = new List<float>(v.Count * 2) { v[0] };
            for (int i = 0; i < v.Count - 1; i++)
            {
                r.Add(v[i] * 0.75f + v[i + 1] * 0.25f);
                r.Add(v[i] * 0.25f + v[i + 1] * 0.75f);
            }
            r.Add(v[v.Count - 1]);
            return r;
        }

        private static void CarveRivers(World w, Field h, List<Reach> reaches, Field riverMask, Field waterLevel, Field lakeDepth, int seed)
        {
            HydrologySettings H = w.Config.Hydrology;
            int n = w.N;
            float cell = w.Cell;
            float meander = MathU.Clamp01(H.Meander), depthMul = MathU.Clamp(H.RiverDepth, 0.05f, 8f), flood = MathU.Clamp01(H.Floodplain);
            var bestD = new float[n * n];
            var bedAt = new float[n * n];
            var surfAt = new float[n * n];
            var widthAt = new float[n * n];
            for (int i = 0; i < bestD.Length; i++) bestD[i] = float.MaxValue;
            Field slope = Algo.SlopeDegrees(h, cell);

            int id = 0;
            foreach (Reach reach in reaches)
            {
                // Lissage du tracé (les cellules donnent une ligne en escalier).
                List<float> xs = reach.X, ys = reach.Y, ws = reach.Wd, zs = reach.Z;
                for (int pass = 0; pass < 2; pass++)
                {
                    xs = Chaikin(xs);
                    ys = Chaikin(ys);
                    ws = Chaikin(ws);
                    zs = Chaikin(zs);
                }
                int count = xs.Count;

                // Méandres : ondulation latérale, forte en plaine, nulle en montagne et aux extrémités (les confluences restent jointes).
                if (meander > 0f && !reach.Manual && count >= 6)
                {
                    var ox = new float[count];
                    var oy = new float[count];
                    float arc = 0f;
                    float phase = Hash.Cell01(reach.FirstCell, 7, seed) * 6.28f;
                    for (int p = 1; p < count - 1; p++)
                    {
                        float tx = xs[p + 1] - xs[p - 1], ty = ys[p + 1] - ys[p - 1];
                        float tl = (float)Math.Sqrt(tx * tx + ty * ty);
                        if (tl < 1e-3f) continue;
                        arc += (float)Math.Sqrt((xs[p] - xs[p - 1]) * (xs[p] - xs[p - 1]) + (ys[p] - ys[p - 1]) * (ys[p] - ys[p - 1]));
                        float wd = Math.Max(ws[p], cell * 1.6f);
                        float flat = 1f - MathU.Smooth(1.5f, 9f, slope.SampleGrid(xs[p] / cell, ys[p] / cell));
                        float ends = MathU.Smooth(0f, 5f, p) * MathU.Smooth(0f, 5f, count - 1 - p);
                        float wave = (float)Math.Sin(arc / (wd * 14f) * 6.28f + phase) + 0.35f * (float)Math.Sin(arc / (wd * 31f) * 6.28f + phase * 1.7f);
                        float off = wave * wd * 2.6f * meander * flat * ends;
                        ox[p] = -ty / tl * off;
                        oy[p] = tx / tl * off;
                    }
                    for (int p = 1; p < count - 1; p++) { xs[p] += ox[p]; ys[p] += oy[p]; }
                }

                // Profil en long : le lit ne remonte jamais.
                var bed = new float[count];
                var surf = new float[count];
                float running = float.MaxValue;
                for (int p = 0; p < count; p++)
                {
                    float terrain = reach.Manual || meander > 0f ? Math.Min(zs[p], h.SampleGrid(xs[p] / cell, ys[p] / cell)) : zs[p];
                    if (p == count - 1 && reach.Mouth != "edge" && reach.Mouth != "river") terrain = zs[p];
                    float depth = Math.Min(7f * Math.Max(1f, depthMul), depthMul * (0.35f + 0.13f * ws[p]));
                    float taper = MathU.Smooth(0f, 3f, p); // la source n'est pas une tranchée
                    float b = terrain - depth * (0.3f + 0.7f * taper);
                    if (b > running) b = running;
                    running = b;
                    bed[p] = b;
                    surf[p] = b + depth * 0.7f * (0.3f + 0.7f * taper);
                }
                for (int p = 1; p < count; p++) if (surf[p] > surf[p - 1]) surf[p] = surf[p - 1];

                // Rastérisation : distance de chaque cellule au tracé.
                float length = 0f;
                for (int p = 0; p < count - 1; p++)
                {
                    float ax = xs[p], ay = ys[p], bx = xs[p + 1], by = ys[p + 1];
                    length += (float)Math.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay));
                    float wd = Math.Max(ws[p], ws[p + 1]);
                    float reachOut = Math.Max(wd * (2.5f + 9f * flood), wd * 0.5f + 3f * cell) + cell;
                    int x0 = Math.Max(0, (int)((Math.Min(ax, bx) - reachOut) / cell)), x1 = Math.Min(n - 1, (int)((Math.Max(ax, bx) + reachOut) / cell) + 1);
                    int y0 = Math.Max(0, (int)((Math.Min(ay, by) - reachOut) / cell)), y1 = Math.Min(n - 1, (int)((Math.Max(ay, by) + reachOut) / cell) + 1);
                    for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float t;
                        float d = MathU.SegmentDistance(x * cell, y * cell, ax, ay, bx, by, out t);
                        int i = y * n + x;
                        if (d >= bestD[i]) continue;
                        bestD[i] = d;
                        bedAt[i] = bed[p] + (bed[p + 1] - bed[p]) * t;
                        surfAt[i] = surf[p] + (surf[p + 1] - surf[p]) * t;
                        widthAt[i] = ws[p] + (ws[p + 1] - ws[p]) * t;
                    }
                }

                var river = new River
                {
                    Id = id++, Manual = reach.Manual, Discharge = reach.Discharge, Length = length, Order = reach.Order, Mouth = reach.Mouth,
                    SourceElevation = reach.SourceElevation, Points = new float[count * 2], Bed = bed, Surface = surf, Width = ws.ToArray()
                };
                for (int p = 0; p < count; p++) { river.Points[p * 2] = xs[p]; river.Points[p * 2 + 1] = ys[p]; }
                w.Rivers.Add(river);
            }

            // Creusement du lit, des berges et de la plaine alluviale.
            Parallel.For(0, n, y =>
            {
                for (int x = 0; x < n; x++)
                {
                    int i = y * n + x;
                    float d = bestD[i];
                    if (d == float.MaxValue || w.Ocean[i] || lakeDepth.D[i] > 0f) continue;
                    float wd = widthAt[i];
                    float half = Math.Max(wd * 0.5f, 0.4f * cell);
                    float bank = Math.Max(1.0f * cell, wd * 0.8f);
                    float cur = h.D[i];
                    if (d < half + bank)
                    {
                        float target = MathU.Lerp(bedAt[i], cur, MathU.Smooth(half, half + bank, d));
                        if (target < cur) cur = target;
                    }
                    if (flood > 0f && wd > 3f)
                    {
                        float fp = wd * (2.5f + 9f * flood);
                        float rel = cur - surfAt[i];
                        if (d < fp && rel > 0.6f)
                        {
                            float k = (1f - MathU.Smooth(half + bank, fp, d)) * flood * (1f - MathU.Smooth(3f, 16f, rel)) * 0.85f;
                            cur = MathU.Lerp(cur, surfAt[i] + 0.6f + (rel - 0.6f) * 0.2f, k);
                        }
                    }
                    h.D[i] = cur;
                    float cover = 1f - MathU.Smooth(half * 0.85f, half + 0.45f * cell, d);
                    riverMask.D[i] = cover;
                    if (cover > 0.3f) waterLevel.D[i] = surfAt[i];
                }
            });
        }

        // ------------------------------------------------------------------------------------------ Deltas

        /// <summary>À l'embouchure des plus grands fleuves : éventail de sédiments gagné sur la mer, parcouru par plusieurs bras.</summary>
        private static void BuildDeltas(World w, Field h, List<Reach> reaches, Field deltaMask, int seed)
        {
            int n = w.N;
            float cell = w.Cell;
            float biggest = 0f;
            foreach (River r in w.Rivers) if (r.Mouth == "ocean" && r.Discharge > biggest) biggest = r.Discharge;
            if (biggest <= 0f) return;
            foreach (River r in w.Rivers)
            {
                if (r.Mouth != "ocean" || r.Manual || r.Discharge < biggest * 0.45f || r.Points.Length < 8) continue;
                int last = r.Points.Length / 2 - 1;
                float mx = r.Points[last * 2], my = r.Points[last * 2 + 1];
                int back = Math.Max(0, last - 6);
                float dx = mx - r.Points[back * 2], dy = my - r.Points[back * 2 + 1];
                float len = (float)Math.Sqrt(dx * dx + dy * dy);
                if (len < 1e-3f) continue;
                dx /= len;
                dy /= len;
                float width = r.Width[last];
                float radius = MathU.Clamp(width * 16f, 7f * cell, 0.09f * w.Size);

                int x0 = Math.Max(1, (int)((mx - radius) / cell)), x1 = Math.Min(n - 2, (int)((mx + radius) / cell));
                int y0 = Math.Max(1, (int)((my - radius) / cell)), y1 = Math.Min(n - 2, (int)((my + radius) / cell));
                for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    int i = y * n + x;
                    float px = x * cell - mx, py = y * cell - my;
                    float d = (float)Math.Sqrt(px * px + py * py);
                    if (d >= radius || d < 1e-3f) continue;
                    float cosA = (px * dx + py * dy) / d;
                    float angular = MathU.Smooth(0.35f, 0.85f, cosA);
                    float fan = (float)Math.Pow(1f - d / radius, 1.1f) * angular;
                    if (fan <= 0f) continue;
                    float nz = Noise.Fbm(NoiseBasis.Simplex, x * cell / (radius * 0.35f), y * cell / (radius * 0.35f), seed + r.Id * 13, 3, 2f, 0.5f);
                    float target = MathU.Lerp(-3f, 0.7f, (float)Math.Pow(fan, 0.6f)) + nz * 0.9f;
                    if (w.Ocean[i] && h.D[i] > -22f && target > h.D[i]) h.D[i] = MathU.Lerp(h.D[i], target, MathU.Clamp01(fan * 1.6f));
                    if (fan > deltaMask.D[i]) deltaMask.D[i] = fan;
                }

                // Bras du delta.
                for (int b = -1; b <= 1; b++)
                {
                    float ang = b * (0.42f + 0.1f * Hash.Cell01(r.Id, b + 5, seed));
                    float ca = (float)Math.Cos(ang), sa = (float)Math.Sin(ang);
                    float bx = dx * ca - dy * sa, by = dx * sa + dy * ca;
                    float armLen = radius * (b == 0 ? 0.95f : 0.78f);
                    float half = Math.Max(width * (b == 0 ? 0.45f : 0.3f), 0.6f * cell);
                    int steps = (int)(armLen / (cell * 0.5f));
                    for (int s = 0; s <= steps; s++)
                    {
                        float t = s / (float)Math.Max(1, steps);
                        float wob = (float)Math.Sin(t * 5.5f + b * 2.1f) * radius * 0.05f;
                        float px = mx + bx * armLen * t - by * wob, py = my + by * armLen * t + bx * wob;
                        int cx = (int)(px / cell), cy = (int)(py / cell);
                        int rr = (int)Math.Ceiling(half / cell) + 1;
                        for (int oy = -rr; oy <= rr; oy++)
                        for (int ox = -rr; ox <= rr; ox++)
                        {
                            int xx = cx + ox, yy = cy + oy;
                            if (xx < 1 || yy < 1 || xx >= n - 1 || yy >= n - 1) continue;
                            int i = yy * n + xx;
                            if (!w.Ocean[i]) continue;
                            float dd = (float)Math.Sqrt((xx * cell - px) * (xx * cell - px) + (yy * cell - py) * (yy * cell - py));
                            if (dd < half + cell * 0.5f && h.D[i] > -1.4f) h.D[i] = -1.4f;
                        }
                    }
                }
            }
        }
    }
}
