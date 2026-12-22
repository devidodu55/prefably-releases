using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace TerrainEngine
{
    /// <summary>
    /// Géologie du sous-sol : une dureté de fond (bandes de roche résistante) et, à partir de la qualité Medium, des
    /// strates légèrement inclinées et ondulées. La dureté dépend de l'altitude : en s'enfonçant, l'érosion rencontre
    /// tour à tour des couches tendres, vite déblayées, et des bancs durs, qui restent en corniche. C'est ce qui donne
    /// bancs rocheux, escarpements, terrasses structurales, gorges à ressauts et crêtes dissymétriques, sans qu'aucune
    /// de ces formes soit dessinée à la main.
    /// </summary>
    public sealed class Geology
    {
        public Field Bands;      // 0..1 : dureté de fond
        public Field Offset;     // m : décalage vertical des strates (pendage régional + plis)
        public Field Weight;     // 0..1 : présence des strates
        public float Thickness;  // m : épaisseur d'un cycle banc dur / couche tendre
        public bool Layered;

        /// <summary>Profil d'un cycle de strates : 1 dans le banc dur (un tiers du cycle, d'épaisseur irrégulière), 0 dans la couche tendre.</summary>
        public static float Bed(float u)
        {
            float v = (float)Math.Sin(6.2831853f * u + 1.7f * (float)Math.Sin(2.3247f * u));
            return MathU.Smooth(0.1f, 0.5f, v);
        }

        /// <summary>Dureté 0..1 de la roche à l'altitude <paramref name="z"/> dans la cellule <paramref name="i"/>.</summary>
        public float At(int i, float z)
        {
            float b = Bands.D[i];
            if (!Layered) return b;
            float k = Weight.D[i];
            if (k <= 0f) return b;
            return MathU.Lerp(b, Bed((z + Offset.D[i]) / Thickness), 0.75f * k);
        }

        /// <summary>La même géologie sur une grille plus grossière (niveau de la pyramide d'érosion).</summary>
        public Geology Level(int m)
        {
            if (m == Bands.W) return this;
            return new Geology
            {
                Bands = Bands.Resample(m, m), Offset = Layered ? Offset.Resample(m, m) : null, Weight = Layered ? Weight.Resample(m, m) : null,
                Thickness = Thickness, Layered = Layered
            };
        }

        /// <summary>Dureté de la roche à l'affleurement, pour le relief <paramref name="h"/>.</summary>
        public Field Surface(Field h)
        {
            var f = new Field(h.W, h.H);
            Parallel.For(0, h.H, y =>
            {
                for (int x = 0; x < h.W; x++)
                {
                    int i = y * h.W + x;
                    f.D[i] = At(i, h.D[i]);
                }
            });
            return f;
        }

        public static Geology Build(World w)
        {
            WorldConfig c = w.Config;
            int n = w.N;
            float cell = w.Cell;
            int seed = Hash.Seed(c.Seed, "hardness");
            float strata = c.Output.Quality == Quality.Low ? 0f : MathU.Clamp(c.Erosion.Strata, 0f, 2f);
            var g = new Geology { Bands = new Field(n, n), Layered = strata > 0.001f, Thickness = MathU.Clamp(c.Map.MaxElevation / 14f, 10f, 80f) };
            Parallel.For(0, n, y =>
            {
                for (int x = 0; x < n; x++)
                {
                    float px = x * cell, py = y * cell;
                    float bands = Noise.Fbm(NoiseBasis.Simplex, px / 420f, py / 420f, seed, 3, 2.1f, 0.5f) * 0.5f + 0.5f;
                    g.Bands.D[y * n + x] = MathU.Clamp01(bands * 0.7f + w.MountainEnv.D[y * n + x] * 0.6f);
                }
            });
            if (!g.Layered) return g;

            // Régions où la roche est naturellement à nu : les strates y sont pleinement exprimées.
            var rocky = new List<int>();
            for (int r = 0; r < w.Regions.Count; r++)
            {
                RegionKind k = w.Regions[r].Kind;
                if (k == RegionKind.Canyons || k == RegionKind.Badlands || k == RegionKind.Plateau || k == RegionKind.RockField) rocky.Add(r);
            }
            // Pendage régional : les couches sont inclinées de quelques pour cent dans une direction propre au monde.
            var rng = new Rng(c.Seed, "strata");
            float dipAngle = rng.Range(0f, 6.2831853f), dip = rng.Range(0.025f, 0.07f);
            float dipX = (float)Math.Cos(dipAngle) * dip, dipY = (float)Math.Sin(dipAngle) * dip;
            float fold = g.Thickness * 1.6f, foldScale = Math.Max(900f, w.Size * 0.22f);
            g.Offset = new Field(n, n);
            g.Weight = new Field(n, n);
            Parallel.For(0, n, y =>
            {
                for (int x = 0; x < n; x++)
                {
                    int i = y * n + x;
                    float px = x * cell, py = y * cell;
                    g.Offset.D[i] = px * dipX + py * dipY + fold * Noise.Fbm(NoiseBasis.Simplex, px / foldScale, py / foldScale, seed + 31, 3, 2f, 0.5f);
                    float exposed = w.MountainEnv.D[i];
                    for (int k = 0; k < rocky.Count; k++) exposed = Math.Max(exposed, w.RegionInfluence(rocky[k], x, y));
                    g.Weight.D[i] = MathU.Clamp01(strata * (0.3f + 0.7f * MathU.Clamp01(exposed * 1.4f)));
                }
            });
            return g;
        }
    }

    /// <summary>
    /// Étape 3 — Érosion. Trois processus complémentaires, chacun activable séparément :
    ///   fluviale    : incision des vallées par la loi de puissance du courant (schéma implicite de Braun et Willett).
    ///                 Elle est résolue du plus grossier au plus fin sur une pyramide de grilles : le niveau de base
    ///                 (257) dessine les grandes vallées, identiques quelle que soit la résolution finale ; chaque
    ///                 niveau plus fin reprend ce résultat et y creuse les affluents, ravins et ravines que sa cellule
    ///                 permet de représenter. Plus la résolution est haute, plus le réseau descend vers les petites formes ;
    ///   thermique   : éboulement des pentes au-delà de l'angle de talus, formation d'éboulis ; la roche dure tient en falaise ;
    ///   hydraulique : ruissellement de gouttes (rigoles, cônes de dépôt).
    /// La qualité fixe jusqu'où la pyramide est parcourue (Low : 513, Medium : 1025, Ultra : la grille entière) et
    /// l'usage de la géologie (strates) à partir de Medium. Tout est déterministe : aucun résultat ne dépend du nombre
    /// de threads ni de l'ordre d'exécution.
    /// Puis les filtres « après érosion » et les coups de pinceau de sculpture sont appliqués.
    /// </summary>
    public static class ErosionStage
    {
        public static void Run(World w)
        {
            WorldConfig c = w.Config;
            ErosionSettings E = c.Erosion;
            int n = w.N;
            Field h = w.Relief0.Clone();
            var eroded = new Field(n, n);
            var deposit = new Field(n, n);
            float strength = MathU.Clamp01(E.Strength);
            Quality q = c.Output.Quality;

            var ctx = new MaskContext(w, h, "érosion");
            Field mod = MaskEngine.Modifier(ctx, "erosion");
            Field factor = null;
            if (mod != null)
            {
                factor = new Field(n, n);
                for (int i = 0; i < factor.D.Length; i++) factor.D[i] = Math.Max(0f, 1f + mod.D[i]);
            }

            Geology geology = Geology.Build(w);
            if (strength > 0.001f)
            {
                if (E.Fluvial && E.FluvialStrength > 0f) Fluvial(w, h, strength, factor, geology, eroded, deposit);
                if (E.Thermal && E.ThermalStrength > 0f)
                {
                    w.Step("éboulis", 0.72f);
                    int iterations = (int)((q == Quality.Low ? 10 : q == Quality.Medium ? 20 : 36) * (0.4f + strength * 1.2f));
                    ThermalPass(h, w.Cell, E.TalusAngle, MathU.Clamp01(E.ThermalStrength) * 0.5f, iterations, factor, geology.Surface(h), deposit);
                }
                if (E.Hydraulic && E.Rain > 0f)
                {
                    w.Step("ruissellement", 0.8f);
                    Hydraulic(w, h, strength, factor, eroded, deposit);
                }
            }
            w.Step("finitions", 0.96f);
            // Le sable est mobile : les dunes se posent sur le relief déjà érodé, puis s'équilibrent à l'angle de repos.
            Dunes(w, h, E.Sand && strength > 0.001f);

            // Retour à l'altitude maximale demandée (l'érosion abaisse les sommets).
            ReliefStage.Normalize(h, c.Map.MaxElevation);

            FilterLibrary.Apply(new MaskContext(w, h, "érosion"), h, "erosion");
            foreach (Stroke s in c.Edits.Height) Brush.ApplyHeight(h, w.Cell, s);

            // La mer reste la mer : l'érosion et les filtres ne déplacent pas le rivage.
            for (int i = 0; i < h.D.Length; i++)
            {
                if (w.Ocean[i]) { if (h.D[i] > -0.05f) h.D[i] = -0.05f; }
                else if (h.D[i] < 0.05f && c.Edits.Height.Count == 0) h.D[i] = 0.05f;
            }

            w.Relief1 = h;
            w.Geology = geology;
            w.ErosionMap = eroded;
            w.DepositMap = deposit;
        }

        // ------------------------------------------------------------------------------------------ Érosion fluviale

        /// <summary>Tailles des grilles de la pyramide d'érosion, de la plus grossière à la plus fine.</summary>
        public static List<int> FluvialLevels(int n, Quality q)
        {
            int top = Math.Min(n, q == Quality.Low ? 513 : q == Quality.Medium ? 1025 : n);
            var sizes = new List<int>();
            for (int m = Math.Min(top, 513); m <= top; m = (m - 1) * 2 + 1) sizes.Add(m);
            return sizes;
        }

        private static void Fluvial(World w, Field h, float strength, Field factor, Geology geology, Field eroded, Field deposit)
        {
            ErosionSettings E = w.Config.Erosion;
            Quality q = w.Config.Output.Quality;
            int n = w.N;
            List<int> sizes = FluvialLevels(n, q);
            bool detailed = q != Quality.Low;
            float gullies = detailed ? MathU.Clamp(E.Gullies, 0f, 2f) : 0f;
            // Coefficient d'incision sans dimension : indépendant de la résolution et de la taille de la carte.
            float k = 2.6f * E.FluvialStrength * strength;
            float sediment = MathU.Clamp01(E.Sediment);
            int jitterSeed = Hash.Seed(w.Config.Seed, "fluvial");
            float effort = 0.5f + strength;

            // Durée relative de chaque niveau (la barre de progression avance au rythme réel du calcul).
            var cost = new float[sizes.Count];
            var passes = new int[sizes.Count];
            float totalCost = 0f;
            for (int L = 0; L < sizes.Count; L++)
            {
                int fine = q == Quality.Medium ? 10 : (L == 1 ? 12 : L == 2 ? 8 : 6);
                // Niveau de base : une incision remonte d'autant plus vite le réseau que la grille compte peu de cellules.
                int coarse = (int)Math.Round(26.0 * Math.Sqrt(Math.Min(1.0, sizes[0] / 513.0)));
                passes[L] = Math.Max(2, (int)((L == 0 ? coarse : fine) * effort));
                cost[L] = passes[L] * (float)sizes[L] * sizes[L];
                totalCost += cost[L];
            }

            Field prevDelta = null, delta = null;
            float doneCost = 0f, prevFrac = 0.00012f;
            for (int L = 0; L < sizes.Count; L++)
            {
                int m = sizes[L];
                bool last = L == sizes.Count - 1;
                float scaleIdx = (n - 1f) / (m - 1f);
                float cellM = w.Size / (m - 1);
                var outlet = new bool[m * m];
                for (int y = 0; y < m; y++)
                for (int x = 0; x < m; x++)
                {
                    int sx = Math.Min(n - 1, (int)Math.Round(x * scaleIdx)), sy = Math.Min(n - 1, (int)Math.Round(y * scaleIdx));
                    bool border = !w.HasSea && (x == 0 || y == 0 || x == m - 1 || y == m - 1);
                    outlet[y * m + x] = w.Ocean[sy * n + sx] || border;
                }

                // Relief de départ du niveau : le relief brut à cette finesse, plus ce que les niveaux grossiers ont déjà creusé.
                Field before = m == n ? h.Clone() : h.Downsample(m);
                for (int i = 0; i < before.D.Length; i++)
                {
                    bool sea = outlet[i] && w.HasSea;
                    if (sea) { if (before.D[i] > -0.05f) before.D[i] = -0.05f; }
                    else if (before.D[i] < 0.05f) before.D[i] = 0.05f;
                }
                Field work = before.Clone();
                if (prevDelta != null)
                {
                    // Le niveau grossier transmet la forme des vallées, pas ses chenaux d'une cellule de large : son
                    // creusement est légèrement adouci, et le niveau fin y retrace ses propres talwegs, nets.
                    prevDelta.Blur(1f, 1);
                    Field coarse = prevDelta;
                    float up = (coarse.W - 1f) / (m - 1f);
                    Parallel.For(0, m, y =>
                    {
                        for (int x = 0; x < m; x++)
                        {
                            int i = y * m + x;
                            if (!outlet[i]) work.D[i] = Math.Max(0.05f, work.D[i] + coarse.SampleCubic(x * up, y * up));
                        }
                    });
                }
                Geology geo = geology.Level(m);
                Field levelFactor = factor == null ? null : factor.Resample(m, m);

                // Seuil de chenalisation : en dessous d'un certain bassin versant, l'eau ruisselle en nappe et n'incise pas.
                // Niveau de base : 0,012 % de la carte. Aux niveaux fins (Medium, Ultra), le seuil descend à une douzaine
                // de cellules : chaque doublement de résolution fait apparaître une génération de ravins plus petits.
                float baseFrac = 0.00012f;
                float fineFrac = L == 0 ? baseFrac : Math.Min(baseFrac, (q == Quality.Ultra ? 18f : 24f) / (m * (float)m));
                float startFrac = MathU.Lerp(baseFrac, fineFrac, MathU.Clamp01(gullies));
                float channelStart = (float)Math.Sqrt(startFrac);
                // Un niveau fin n'a pas à recreuser les vallées déjà à l'équilibre : il travaille surtout les bassins
                // plus petits que ceux du niveau précédent.
                float settledLo = prevFrac * 1.5f, settledHi = prevFrac * 6f;
                // Les petits bassins répondent lentement : aux niveaux fins, le pas de temps est allongé pour que
                // ravins et ravines soient réellement entaillés en quelques passes.
                float tau = L == 0 || !detailed ? 1f : 1f + (q == Quality.Ultra ? 0.9f : 0.6f) * gullies;
                bool multiFlow = detailed;
                float invCells = 1f / (m * (float)m);
                var area = new float[m * m];
                var diffused = new float[m * m];
                var routed = new float[m * m];
                float jitter = 0.35f * cellM / 8f * Math.Max(1f, w.Config.Map.MaxElevation / 900f);
                int levelSeed = jitterSeed + L * 7717;

                for (int it = 0; it < passes[L]; it++)
                {
                    w.Step("vallées " + m + "²", 0.02f + 0.68f * (doneCost + cost[L] * it / passes[L]) / totalCost);
                    // Le routage se fait sur une surface très légèrement bruitée, différente à chaque passe : sur les pentes
                    // régulières, les chenaux divaguent au lieu de suivre les 8 directions de la grille.
                    int itSeed = levelSeed + it * 131;
                    Parallel.For(0, m, y =>
                    {
                        for (int x = 0; x < m; x++)
                        {
                            int i = y * m + x;
                            routed[i] = outlet[i] ? work.D[i] : work.D[i] + jitter * Noise.Perlin(x / 4.3f, y / 4.3f, itSeed);
                        }
                    });
                    FlowGraph g = Algo.Route(routed, m, m, outlet);
                    if (multiFlow) Algo.AccumulateMultiFlow(g, m, m, outlet, area);
                    else Algo.AccumulateSingleFlow(g, outlet, area);

                    for (int c = 0; c < g.Count; c++)
                    {
                        int i = g.Order[c];
                        int r = g.Receiver[i];
                        if (r < 0) continue;
                        float hi = work.D[i], hr = work.D[r];
                        if (hi > hr)
                        {
                            // Schéma implicite : inconditionnellement stable, la cellule ne passe jamais sous son receveur.
                            float frac = area[i] * invCells;
                            float a = (float)Math.Sqrt(frac) - channelStart;
                            if (a <= 0f) continue;
                            float f = k * a * 14f * tau;
                            if (L > 0) f *= 1f - 0.85f * MathU.Smooth(settledLo, settledHi, frac);
                            // Roche dure : incision lente (ressauts, verrous, corniches) ; roche tendre : incision rapide.
                            if (detailed) f *= MathU.Lerp(1.15f, 0.35f, geo.At(i, hi));
                            if (levelFactor != null) f *= levelFactor.D[i];
                            float nh = (hi + f * hr) / (1f + f);
                            work.D[i] = Math.Max(nh, 0.05f);
                        }
                        else if (sediment > 0f)
                        {
                            // Creux fermé : les sédiments le comblent peu à peu jusqu'à son seuil de débordement.
                            float fill = g.Filled[i];
                            if (fill > hi + 2.5f * jitter) work.D[i] = hi + (fill - hi) * sediment * 0.35f;
                        }
                    }
                    // Diffusion des versants (reptation du sol) : arrondit les flancs des vallées fraîchement incisées.
                    Array.Copy(work.D, diffused, diffused.Length);
                    Parallel.For(1, m - 1, y =>
                    {
                        for (int x = 1; x < m - 1; x++)
                        {
                            int i = y * m + x;
                            if (outlet[i]) continue;
                            float lap = diffused[i - 1] + diffused[i + 1] + diffused[i - m] + diffused[i + m] - 4f * diffused[i];
                            work.D[i] = Math.Max(0.05f, diffused[i] + 0.03f * lap);
                        }
                    });
                }
                doneCost += cost[L];

                // Les creux encore fermés finissent comblés : ce sont les fonds plats alluviaux. Les lacs sont créés plus
                // tard, par l'hydrologie, là où ils sont plausibles.
                if (last && sediment > 0f)
                {
                    FlowGraph end = Algo.Route(work.D, m, m, outlet);
                    for (int i = 0; i < work.D.Length; i++)
                        if (!outlet[i] && end.Filled[i] > work.D[i]) work.D[i] = MathU.Lerp(work.D[i], end.Filled[i], MathU.Clamp01(sediment * 2f));
                }

                delta = new Field(m, m);
                for (int i = 0; i < delta.D.Length; i++) delta.D[i] = outlet[i] ? 0f : work.D[i] - before.D[i];
                prevDelta = delta;
                prevFrac = startFrac;
            }

            // Report de la différence sur la grille complète (qui garde ainsi tout son détail fin).
            int top = delta.W;
            if (!detailed) delta.Blur(1f, 1);
            float back = (top - 1f) / (n - 1f);
            Field result = delta;
            Parallel.For(0, n, y =>
            {
                for (int x = 0; x < n; x++)
                {
                    int i = y * n + x;
                    if (w.Ocean[i]) continue;
                    float d = top == n ? result.D[i] : result.SampleCubic(x * back, y * back);
                    h.D[i] = Math.Max(0.05f, h.D[i] + d);
                    if (d < 0f) eroded.D[i] -= d; else deposit.D[i] += d;
                }
            });
        }

        // ------------------------------------------------------------------------------------------ Érosion thermique

        /// <summary>
        /// Érosion thermique : toute pente plus raide que l'angle de talus cède de la matière à son voisin le plus bas.
        /// Chaque passe se fait en deux temps parallèles (ce que chaque cellule cède, puis ce que chacune reçoit) :
        /// le résultat est identique quel que soit le nombre de threads.
        /// </summary>
        /// <param name="mask">Facteur local (null = partout).</param>
        /// <param name="hardness">Roche dure : relève localement l'angle de talus (null = aucun effet).</param>
        /// <param name="deposit">Reçoit la matière déposée (éboulis), si non null.</param>
        public static void ThermalPass(Field h, float cell, float talusDeg, float rate, int iterations, Field mask, Field hardness, Field deposit)
        {
            int w = h.W, hg = h.H;
            var target = new int[w * hg];
            var moved = new float[w * hg];
            float baseTan = (float)Math.Tan(MathU.Clamp(talusDeg, 5f, 80f) * MathU.Deg2Rad);
            float[] d = h.D;
            for (int it = 0; it < iterations; it++)
            {
                Parallel.For(0, hg, y =>
                {
                    for (int x = 0; x < w; x++)
                    {
                        int i = y * w + x;
                        target[i] = -1;
                        moved[i] = 0f;
                        if (x == 0 || y == 0 || x == w - 1 || y == hg - 1) continue;
                        float hi = d[i];
                        if (hi <= 0f) continue;
                        float tan = baseTan;
                        if (hardness != null) tan *= 1f + hardness.D[i] * 0.9f;
                        float best = 0f;
                        int bestJ = -1;
                        for (int k = 0; k < 8; k++)
                        {
                            int j = i + Algo.Dx8[k] + Algo.Dy8[k] * w;
                            float excess = (hi - d[j]) - tan * cell * Algo.Dist8[k];
                            if (excess > best) { best = excess; bestJ = j; }
                        }
                        if (bestJ < 0) continue;
                        float move = best * rate * (mask == null ? 1f : MathU.Clamp01(mask.D[i]));
                        if (move <= 0f) continue;
                        target[i] = bestJ;
                        moved[i] = move;
                    }
                });
                Parallel.For(0, hg, y =>
                {
                    for (int x = 0; x < w; x++)
                    {
                        int i = y * w + x;
                        float gain = 0f;
                        for (int k = 0; k < 8; k++)
                        {
                            int nx = x + Algo.Dx8[k], ny = y + Algo.Dy8[k];
                            if (nx < 0 || ny < 0 || nx >= w || ny >= hg) continue;
                            int j = ny * w + nx;
                            if (target[j] == i) gain += moved[j];
                        }
                        float change = gain - moved[i];
                        if (change == 0f) continue;
                        d[i] += change;
                        if (deposit != null && gain > 0f) deposit.D[i] += gain;
                    }
                });
            }
        }

        // ------------------------------------------------------------------------------------------ Érosion hydraulique

        /// <summary>
        /// Ruissellement de gouttes. Les gouttes sont traitées par lots : toutes celles d'un lot ruissellent en parallèle
        /// sur le même état du relief et notent ce qu'elles arrachent et déposent ; ces notes sont ensuite appliquées
        /// dans l'ordre des gouttes. Le point de départ de chaque goutte ne dépend que de la graine et de son numéro :
        /// le résultat est donc reproductible au bit près, sur n'importe quelle machine.
        /// </summary>
        private static void Hydraulic(World w, Field h, float strength, Field factor, Field eroded, Field deposit)
        {
            ErosionSettings E = w.Config.Erosion;
            Quality q = w.Config.Output.Quality;
            int n = w.N;
            float cell = w.Cell;
            float effort = E.Rain * (0.35f + strength * 1.3f);
            float density = (q == Quality.Low ? 0.3f : q == Quality.Medium ? 0.55f : 1.1f) * effort;
            // Sur les très grandes grilles, les ravines sont déjà creusées par l'érosion fluviale à pleine résolution :
            // le nombre de gouttes est plafonné pour que le temps de calcul reste raisonnable.
            int drops = (int)Math.Min(n * (double)n * density, 2.2e6 * effort);
            if (drops <= 0) return;

            // Travail en unités de cellule : les pentes sont alors de vraies pentes (m/m).
            float[] d = h.D;
            float[] before = (float[])h.D.Clone();
            // Ce que les gouttes arrachent et déposent est noté à part, puis lissé : sur une grande grille, chaque
            // cellule ne reçoit que quelques gouttes et ces cartes seraient un piqueté.
            var taken = new Field(n, n);
            var laid = new Field(n, n);
            float inv = 1f / cell;
            const int MaxLife = 64;
            const float Inertia = 0.06f, MinSlope = 0.01f, Gravity = 4f;
            float capacity = E.Capacity, depositRate = MathU.Clamp(E.Deposition, 0.01f, 1f), evaporate = MathU.Clamp(E.Evaporation, 0.0005f, 0.5f);
            float erodeRate = 0.3f;
            int seed = Hash.Seed(w.Config.Seed, "droplets");

            // Pinceau d'érosion (rayon 2 cellules) : évite les entailles d'une seule cellule de large.
            const int R = 2;
            var bx = new int[(2 * R + 1) * (2 * R + 1)];
            var by = new int[bx.Length];
            var bw = new float[bx.Length];
            int bn = 0;
            float bsum = 0f;
            for (int oy = -R; oy <= R; oy++)
            for (int ox = -R; ox <= R; ox++)
            {
                float dist = (float)Math.Sqrt(ox * ox + oy * oy);
                if (dist > R) continue;
                bx[bn] = ox;
                by[bn] = oy;
                bw[bn] = 1f - dist / (R + 0.5f);
                bsum += bw[bn++];
            }
            for (int k = 0; k < bn; k++) bw[k] /= bsum;

            // Lots petits devant la grille : deux gouttes d'un même lot se croisent rarement, et chaque lot voit le
            // travail des précédents (les rigoles se renforcent d'un lot à l'autre).
            int batch = MathU.Clamp(n * n / 4096, 64, 2048);
            var recCell = new int[batch * MaxLife];
            var recFx = new float[batch * MaxLife];
            var recFy = new float[batch * MaxLife];
            var recAmount = new float[batch * MaxLife];   // > 0 : dépôt (m) ; < 0 : arrachement (m)
            var recCeil = new float[batch * MaxLife];     // dépôt en montée : altitude à ne pas dépasser (le creux est comblé, pas plus) ; arrachement : altitude du point aval, sous laquelle on ne creuse pas
            var recCount = new int[batch];
            const float Unit = 1f / 16777216f;

            for (int first = 0; first < drops; first += batch)
            {
                if ((first / batch) % 8 == 0) w.Step("ruissellement", 0.8f + 0.15f * first / drops);
                int count = Math.Min(batch, drops - first);
                int start = first;
                Parallel.For(0, count, slot =>
                {
                    int drop = start + slot;
                    int at = slot * MaxLife, steps = 0;
                    // Point de départ : 48 bits tirés d'un mélange 64 bits de (graine, numéro de goutte).
                    ulong bits = Hash.Mix(((ulong)(uint)seed << 32) ^ (ulong)(uint)drop * 0x9E3779B97F4A7C15UL);
                    float px = 1f + (n - 3f) * ((uint)(bits >> 40) * Unit), py = 1f + (n - 3f) * ((uint)((bits >> 16) & 0xFFFFFF) * Unit);
                    recCount[slot] = 0;
                    if (d[(int)py * n + (int)px] <= 0f) return;
                    float dirX = 0f, dirY = 0f, speed = 1f, water = 1f, carried = 0f;
                    for (int life = 0; life < MaxLife; life++)
                    {
                        int cx = (int)px, cy = (int)py;
                        float fx = px - cx, fy = py - cy;
                        int i = cy * n + cx;
                        float h00 = d[i], h10 = d[i + 1], h01 = d[i + n], h11 = d[i + n + 1];
                        float gx = ((h10 - h00) * (1f - fy) + (h11 - h01) * fy) * inv;
                        float gy = ((h01 - h00) * (1f - fx) + (h11 - h10) * fx) * inv;
                        float height = h00 * (1f - fx) * (1f - fy) + h10 * fx * (1f - fy) + h01 * (1f - fx) * fy + h11 * fx * fy;

                        dirX = dirX * Inertia - gx * (1f - Inertia);
                        dirY = dirY * Inertia - gy * (1f - Inertia);
                        float len = (float)Math.Sqrt(dirX * dirX + dirY * dirY);
                        if (len < 1e-6f) break;
                        dirX /= len;
                        dirY /= len;
                        float nxp = px + dirX, nyp = py + dirY;
                        if (nxp < 1f || nyp < 1f || nxp >= n - 2 || nyp >= n - 2) break;

                        int ncx = (int)nxp, ncy = (int)nyp;
                        float nfx = nxp - ncx, nfy = nyp - ncy;
                        int ni = ncy * n + ncx;
                        float newHeight = d[ni] * (1f - nfx) * (1f - nfy) + d[ni + 1] * nfx * (1f - nfy) + d[ni + n] * (1f - nfx) * nfy + d[ni + n + 1] * nfx * nfy;
                        float dh = (newHeight - height) * inv; // dénivelé en unités de cellule

                        float cap = Math.Max(-dh, MinSlope) * speed * water * capacity;
                        bool intoSea = newHeight <= 0f;
                        if (carried > cap || dh > 0f || intoSea)
                        {
                            // Dépôt : au fond d'un creux (la suite monte) ou à la mer, la goutte dépose toute sa charge et
                            // s'arrête ; ailleurs elle dépose l'excédent. Le dépôt dans un creux est plafonné, à l'application,
                            // au niveau qui le comble.
                            bool pit = dh > 0f;
                            float amount = pit || intoSea ? carried : (carried - cap) * depositRate;
                            carried -= amount;
                            if (amount > 0f)
                            {
                                recCell[at + steps] = i; recFx[at + steps] = fx; recFy[at + steps] = fy; recAmount[at + steps] = amount * cell;
                                recCeil[at + steps] = dh > 0f ? newHeight : float.MaxValue;
                                steps++;
                            }
                            if (intoSea || pit) break;
                        }
                        else
                        {
                            float amount = Math.Min((cap - carried) * erodeRate, -dh);
                            if (factor != null) amount *= factor.D[i];
                            if (amount > 0f)
                            {
                                recCell[at + steps] = i; recFx[at + steps] = fx; recFy[at + steps] = fy; recAmount[at + steps] = -amount * cell;
                                recCeil[at + steps] = newHeight;
                                steps++;
                                carried += amount;
                            }
                        }
                        speed = (float)Math.Sqrt(Math.Max(0f, speed * speed - dh * Gravity));
                        water *= 1f - evaporate;
                        px = nxp;
                        py = nyp;
                        if (water < 0.01f) break;
                    }
                    recCount[slot] = steps;
                });

                // Application des notes, dans l'ordre des gouttes.
                for (int slot = 0; slot < count; slot++)
                {
                    int at = slot * MaxLife;
                    for (int s = 0; s < recCount[slot]; s++)
                    {
                        int i = recCell[at + s];
                        float am = recAmount[at + s];
                        if (am > 0f)
                        {
                            float fx = recFx[at + s], fy = recFy[at + s];
                            float ceil = recCeil[at + s];
                            if (ceil != float.MaxValue)
                            {
                                // Une autre goutte du lot a pu combler ce creux entre-temps : on ne dépose que ce qui manque.
                                float now = d[i] * (1f - fx) * (1f - fy) + d[i + 1] * fx * (1f - fy) + d[i + n] * (1f - fx) * fy + d[i + n + 1] * fx * fy;
                                am = Math.Min(am, ceil - now);
                                if (am <= 0f) continue;
                            }
                            d[i] += am * (1f - fx) * (1f - fy);
                            d[i + 1] += am * fx * (1f - fy);
                            d[i + n] += am * (1f - fx) * fy;
                            d[i + n + 1] += am * fx * fy;
                            laid.D[i] += am;
                        }
                        else
                        {
                            // Plusieurs gouttes d'un même lot empruntent le même chenal : ensemble, elles ne doivent pas
                            // creuser plus bas que le point aval (sinon le chenal se transforme en chapelet de trous).
                            float fx = recFx[at + s], fy = recFy[at + s];
                            float now = d[i] * (1f - fx) * (1f - fy) + d[i + 1] * fx * (1f - fy) + d[i + n] * (1f - fx) * fy + d[i + n + 1] * fx * fy;
                            am = Math.Max(am, recCeil[at + s] - now);
                            if (am >= 0f) continue;
                            int cx = i % n, cy = i / n;
                            for (int k = 0; k < bn; k++)
                            {
                                int ex = cx + bx[k], ey = cy + by[k];
                                if (ex < 0 || ey < 0 || ex >= n || ey >= n) continue;
                                int ei = ey * n + ex;
                                float cur = d[ei];
                                if (cur <= 0.05f) continue; // ni le rivage ni les fonds marins ne sont creusés
                                float take = Math.Min(-am * bw[k], cur - 0.05f);
                                d[ei] = cur - take;
                                taken.D[ei] += take;
                            }
                        }
                    }
                }
            }
            taken.Blur(1f, 2);
            laid.Blur(2f, 2);
            for (int i = 0; i < d.Length; i++) { eroded.D[i] += taken.D[i]; deposit.D[i] += laid.D[i]; }

            // Les impacts isolés laissent un piqueté d'une cellule : on lisse légèrement la variation produite par les
            // gouttes (pas le relief lui-même), ce qui garde rigoles et ravines mais efface ce bruit.
            var delta = new Field(n, n);
            for (int i = 0; i < d.Length; i++) delta.D[i] = d[i] - before[i];
            delta.Blur(1f, 1);
            for (int i = 0; i < d.Length; i++)
                if (before[i] > 0f) d[i] = Math.Max(0.05f, before[i] + delta.D[i]);
        }

        // ------------------------------------------------------------------------------------------ Sable

        /// <summary>
        /// Champs de dunes des régions dunaires : crêtes transversales au vent dominant. Avec la simulation du sable,
        /// les dunes sont ensuite ramenées à l'angle de repos (33°) : la face sous le vent devient une face d'avalanche.
        /// </summary>
        private static void Dunes(World w, Field h, bool relax)
        {
            int n = w.N;
            Field mask = null;
            for (int r = 0; r < w.Regions.Count; r++)
            {
                if (w.Regions[r].Kind != RegionKind.Dunes) continue;
                if (mask == null) mask = new Field(n, n);
                int rr = r;
                float relief = Math.Max(0f, w.Regions[r].Spec.Relief);
                Parallel.For(0, n, y =>
                {
                    for (int x = 0; x < n; x++)
                    {
                        float v = MathU.Smooth(0.05f, 0.75f, w.RegionInfluence(rr, x, y)) * relief;
                        if (v > mask.D[y * n + x]) mask.D[y * n + x] = v;
                    }
                });
            }
            if (mask == null) return;
            float a = w.Config.Climate.WindDirection * MathU.Deg2Rad;
            float windX = -(float)Math.Sin(a), windY = -(float)Math.Cos(a);
            int seed = Hash.Seed(w.Config.Seed, "dunes");
            // Une dune doit couvrir au moins 5 cellules pour exister sur la grille : sur une grille grossière, les dunes
            // sont donc plus grandes (et plus hautes, à proportion) que sur une grille fine.
            float lambda = Math.Max(115f, 5f * w.Cell);
            float amp = 17f * Math.Max(0f, w.Config.Relief.Amplitude) * lambda / 115f;
            Parallel.For(0, n, y =>
            {
                for (int x = 0; x < n; x++)
                {
                    int i = y * n + x;
                    if (mask.D[i] <= 0f || w.Ocean[i]) continue;
                    float fade = w.HasSea ? MathU.Smooth(0f, 4f * w.Cell, w.SeaDist.D[i]) : 1f;
                    h.D[i] += mask.D[i] * fade * amp * ReliefStage.Dunes(x * w.Cell, y * w.Cell, windX, windY, seed, lambda);
                }
            });
            if (relax) ThermalPass(h, w.Cell, 33f, 0.5f, w.Config.Output.Quality == Quality.Low ? 6 : 14, mask, null, null);
        }
    }
}
