using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace TerrainEngine
{
    /// <summary>
    /// Étape 1 — Organisation géographique. Dessine la forme des terres (île, archipel, côte…), calcule la distance à la
    /// côte, puis place les grandes régions du profil (massifs, plaines, plateaux…) à des emplacements cohérents.
    /// Tout le reste du pipeline s'appuie sur ce plan : c'est lui qui garantit que les biomes ne sont pas semés au hasard.
    /// </summary>
    public static class LayoutStage
    {
        public static void Run(World w)
        {
            WorldConfig c = w.Config;
            int n = w.N;
            int seed = Hash.Seed(c.Seed, "layout");
            w.HasSea = c.Map.Kind != MapKind.Inland;

            bool[] ocean = BuildLandMask(w, seed);
            BuildCoastDistance(w, ocean);
            BuildCliffness(w, seed);
            PlaceRegions(w, seed);
            BuildInfluence(w, seed);
        }

        // ------------------------------------------------------------------------------------------ Forme des terres

        private struct Blob { public float X, Y, R; }

        private static bool[] BuildLandMask(World w, int seed)
        {
            MapSettings m = w.Config.Map;
            int n = w.N;
            var ocean = new bool[n * n];
            if (m.Kind == MapKind.Inland) return ocean;

            var land = new float[n * n];
            var rng = new Rng(seed, "land");
            float aspect = rng.Range(0.82f, 1.22f), rot = rng.Range(0f, 3.14159f);
            float cr = (float)Math.Cos(rot), sr = (float)Math.Sin(rot);
            float seaA = m.SeaSide * MathU.Deg2Rad;
            float sx = (float)Math.Sin(seaA), sy = (float)Math.Cos(seaA); // 0° = nord (+y), 90° = est (+x)

            Blob[] blobs = null;
            if (m.Kind == MapKind.Archipelago)
            {
                int count = MathU.Clamp(m.IslandCount, 2, 16);
                blobs = new Blob[count];
                for (int i = 0; i < count; i++)
                {
                    Blob best = new Blob();
                    float bestScore = -1f;
                    for (int attempt = 0; attempt < 24; attempt++)
                    {
                        var b = new Blob { X = rng.Range(0.16f, 0.84f), Y = rng.Range(0.16f, 0.84f), R = i == 0 ? rng.Range(0.17f, 0.22f) : rng.Range(0.07f, 0.16f) };
                        float nearest = 9f;
                        for (int k = 0; k < i; k++)
                        {
                            float d = (float)Math.Sqrt((b.X - blobs[k].X) * (b.X - blobs[k].X) + (b.Y - blobs[k].Y) * (b.Y - blobs[k].Y)) - blobs[k].R - b.R;
                            if (d < nearest) nearest = d;
                        }
                        if (nearest > bestScore) { bestScore = nearest; best = b; }
                    }
                    blobs[i] = best;
                }
            }

            float cc = MathU.Clamp01(m.CoastComplexity);
            Parallel.For(0, n, y =>
            {
                float v = y / (float)(n - 1);
                for (int x = 0; x < n; x++)
                {
                    float u = x / (float)(n - 1);
                    float du = u - 0.5f, dv = v - 0.5f;
                    float l;
                    float edge = Math.Min(Math.Min(u, 1f - u), Math.Min(v, 1f - v));
                    float edgeCut = 1f - MathU.Smooth(0.015f, 0.11f, edge);
                    switch (m.Kind)
                    {
                        case MapKind.Archipelago:
                        {
                            l = -1f;
                            for (int i = 0; i < blobs.Length; i++)
                            {
                                float d = (float)Math.Sqrt((u - blobs[i].X) * (u - blobs[i].X) + (v - blobs[i].Y) * (v - blobs[i].Y));
                                float bl = 1f - d / blobs[i].R;
                                if (bl > l) l = bl;
                            }
                            l = Math.Max(l, -1.2f) * 0.55f - edgeCut * 2f;
                            break;
                        }
                        case MapKind.Coastal:
                        {
                            float t = du * sx + dv * sy;
                            l = -t * 2f;
                            break;
                        }
                        case MapKind.Peninsula:
                        {
                            float t = du * sx + dv * sy;           // vers la mer
                            float q = Math.Abs(-du * sy + dv * sx); // écart latéral
                            float mainland = (-t - 0.30f) * 4f;
                            float tip = 0.20f;
                            float cap = t < tip ? 1f - q / 0.19f : 1f - (float)Math.Sqrt(q * q + (t - tip) * (t - tip)) / 0.19f;
                            l = Math.Max(mainland, cap * 0.8f) - edgeCut * 2f * MathU.Smooth(-0.36f, -0.2f, t);
                            break;
                        }
                        default:
                        {
                            float qx = (du * cr + dv * sr) * aspect, qy = (-du * sr + dv * cr) / aspect;
                            l = 1f - (float)Math.Sqrt(qx * qx + qy * qy) / 0.5f - edgeCut * 2f;
                            break;
                        }
                    }
                    float lobes = Noise.Fbm(NoiseBasis.Simplex, u * 2.1f + 13f, v * 2.1f - 7f, seed, 4, 2f, 0.5f);
                    float fine = Noise.Fbm(NoiseBasis.Simplex, u * 7.5f - 31f, v * 7.5f + 19f, seed + 77, 5, 2.1f, 0.55f);
                    l += lobes * (0.10f + 0.34f * cc) + fine * (0.02f + 0.20f * cc);
                    land[y * n + x] = l;
                }
            });

            // Seuil réglé pour que la part de terres soit exactement celle demandée.
            var sorted = (float[])land.Clone();
            Array.Sort(sorted);
            float coverage = MathU.Clamp(m.LandCoverage, 0.05f, 0.97f);
            float threshold = sorted[MathU.Clamp((int)((1f - coverage) * sorted.Length), 0, sorted.Length - 1)];
            for (int i = 0; i < land.Length; i++) ocean[i] = land[i] <= threshold;

            // La mer est ce qui communique avec le bord de la carte ; les « mers » enfermées redeviennent des terres.
            var cls = new int[n * n];
            for (int i = 0; i < cls.Length; i++) cls[i] = ocean[i] ? 0 : 1;
            int[] label;
            List<int> sizes;
            int count2 = Algo.Components(cls, n, n, out label, out sizes);
            var touchesBorder = new bool[count2];
            for (int i = 0; i < n; i++)
            {
                touchesBorder[label[i]] = true;
                touchesBorder[label[(n - 1) * n + i]] = true;
                touchesBorder[label[i * n]] = true;
                touchesBorder[label[i * n + n - 1]] = true;
            }
            int minIsland = Math.Max(12, (int)(n * (long)n * 0.0004f));
            for (int i = 0; i < cls.Length; i++)
            {
                int comp = label[i];
                if (ocean[i]) { if (!touchesBorder[comp]) ocean[i] = false; }
                else if (sizes[comp] < minIsland) ocean[i] = true; // îlots parasites
            }
            return ocean;
        }

        private static void BuildCoastDistance(World w, bool[] ocean)
        {
            int n = w.N;
            w.CoastDist = new Field(n, n);
            if (!w.HasSea)
            {
                for (int i = 0; i < w.CoastDist.D.Length; i++) w.CoastDist.D[i] = 1e6f;
                return;
            }
            var landMask = new bool[ocean.Length];
            bool anyOcean = false;
            for (int i = 0; i < ocean.Length; i++)
            {
                landMask[i] = !ocean[i];
                anyOcean |= ocean[i];
            }
            if (!anyOcean)
            {
                for (int i = 0; i < w.CoastDist.D.Length; i++) w.CoastDist.D[i] = 1e6f;
                w.HasSea = false;
                return;
            }
            Field toOcean = Algo.Distance(ocean, n, n);
            Field toLand = Algo.Distance(landMask, n, n);
            for (int i = 0; i < ocean.Length; i++)
                w.CoastDist.D[i] = ocean[i] ? -(toLand.D[i] - 0.5f) * w.Cell : (toOcean.D[i] - 0.5f) * w.Cell;
        }

        private static void BuildCliffness(World w, int seed)
        {
            int n = w.N;
            w.Cliffness = new Field(n, n);
            float amount = MathU.Clamp01(w.Config.Relief.CliffCoast);
            if (!w.HasSea || amount <= 0f) return;
            float threshold = MathU.Lerp(0.62f, -0.62f, amount);
            Parallel.For(0, n, y =>
            {
                for (int x = 0; x < n; x++)
                {
                    float u = x / (float)(n - 1), v = y / (float)(n - 1);
                    float nz = Noise.Fbm(NoiseBasis.Simplex, u * 4.6f + 91f, v * 4.6f + 3f, seed + 311, 3, 2f, 0.5f);
                    w.Cliffness.D[y * n + x] = amount >= 1f ? 1f : MathU.Smooth(threshold - 0.12f, threshold + 0.12f, nz);
                }
            });
        }

        // ------------------------------------------------------------------------------------------ Placement des régions

        private static void PlaceRegions(World w, int seed)
        {
            WorldConfig c = w.Config;
            int n = w.N;
            float size = w.Size;
            var rng = new Rng(seed, "regions");
            w.Regions.Clear();

            // Point le plus « intérieur » de la carte : sert de centre géographique.
            float centerX = size * 0.5f, centerY = size * 0.5f, maxCd = 1f;
            if (w.HasSea)
            {
                maxCd = 0f;
                for (int i = 0; i < w.CoastDist.D.Length; i++)
                    if (w.CoastDist.D[i] > maxCd)
                    {
                        maxCd = w.CoastDist.D[i];
                        centerX = (i % n) * w.Cell;
                        centerY = (i / n) * w.Cell;
                    }
                if (maxCd <= 0f) maxCd = 1f;
            }

            float mountain = Math.Max(0f, c.Relief.MountainAmount);
            int autoIndex = 0;
            foreach (RegionSpec spec in c.Regions)
            {
                bool isMountain = spec.Kind == RegionKind.Massif || spec.Kind == RegionKind.Range || spec.Kind == RegionKind.Peak || spec.Kind == RegionKind.Volcano;
                if (isMountain && mountain < 0.02f) continue;
                int copies = MathU.Clamp(spec.Count, 1, 24);
                for (int copy = 0; copy < copies; copy++)
                {
                    var r = new Region { Spec = spec, Kind = spec.Kind, Seed = Hash.Seed(seed, "r" + w.Regions.Count) };
                    string baseName = string.IsNullOrEmpty(spec.Name) ? spec.Kind + " " + (++autoIndex) : spec.Name;
                    r.Name = copies > 1 ? baseName + " " + (copy + 1) : baseName;

                    float rx = Math.Max(0.02f, spec.Size) * size;
                    float ry = rx * MathU.Clamp(spec.Aspect, 0.15f, 1f);
                    if (isMountain)
                    {
                        float scale = MathU.Lerp(0.55f, 1.45f, MathU.Clamp01(mountain / 2f));
                        rx *= scale;
                        ry *= scale * MathU.Clamp(c.Relief.MountainSize, 0.3f, 3f);
                    }
                    r.Rx = rx;
                    r.Ry = ry;

                    if (spec.X >= 0f && spec.Y >= 0f)
                    {
                        r.X = MathU.Clamp01(spec.X) * size;
                        r.Y = MathU.Clamp01(spec.Y) * size;
                    }
                    else
                    {
                        ChoosePosition(w, r, spec, ref rng, centerX, centerY, maxCd, copy, copies);
                    }

                    float angle = spec.Angle >= 0f ? spec.Angle * MathU.Deg2Rad : ChooseAngle(w, r, spec, ref rng);
                    r.Cos = (float)Math.Cos(angle);
                    r.Sin = (float)Math.Sin(angle);

                    if (isMountain)
                    {
                        float frac = spec.Elevation > 0f ? spec.Elevation : (spec.Kind == RegionKind.Massif ? 1f : spec.Kind == RegionKind.Range ? 0.85f : spec.Kind == RegionKind.Volcano ? 0.8f : 0.6f);
                        float hgt = frac <= 1f ? frac * c.Map.MaxElevation : Math.Min(frac, c.Map.MaxElevation);
                        r.Height = hgt * Math.Min(1f, 0.6f + 0.4f * mountain);
                        BuildSpines(r, ref rng);
                    }
                    else
                    {
                        r.Height = spec.Elevation;
                    }
                    w.Regions.Add(r);
                }
            }

            if (w.Regions.Count > 24)
                w.Report(Severity.Warning, "layout.regions", "Plus de 24 régions : les suivantes sont ignorées pour limiter le temps de calcul.");
            while (w.Regions.Count > 24) w.Regions.RemoveAt(w.Regions.Count - 1);
        }

        private static float CoastAt(World w, float px, float py)
        {
            return w.CoastDist.SampleGrid(px / w.Cell, py / w.Cell);
        }

        private static void ChoosePosition(World w, Region r, RegionSpec spec, ref Rng rng, float cx, float cy, float maxCd, int copy, int copies)
        {
            float size = w.Size;
            string placement = (spec.Placement ?? "auto").Trim().ToLowerInvariant();
            Region anchor = null;
            bool around = false;
            if (placement.StartsWith("near:") || placement.StartsWith("around:"))
            {
                around = placement.StartsWith("around:");
                string target = placement.Substring(placement.IndexOf(':') + 1).Trim();
                foreach (Region q in w.Regions)
                    if (string.Equals(q.Name, target, StringComparison.OrdinalIgnoreCase) || string.Equals(q.Spec.Name, target, StringComparison.OrdinalIgnoreCase)) { anchor = q; break; }
                if (anchor == null)
                    w.Report(Severity.Warning, "layout.anchor", "La région « " + r.Name + " » se place par rapport à « " + target + " », qui n'existe pas : placement automatique.");
            }

            bool wantsCoast = placement == "coast";
            float radius = Math.Max(r.Rx, r.Ry);
            float bestScore = float.NegativeInfinity, bestX = cx, bestY = cy;
            const int G = 30;
            for (int gy = 0; gy < G; gy++)
            for (int gx = 0; gx < G; gx++)
            {
                float px = (gx + rng.Next()) / G * size, py = (gy + rng.Next()) / G * size;
                float cd = CoastAt(w, px, py);
                if (cd <= 0f) continue;
                float u = px / size, v = py / size;
                float score = rng.Next() * 0.12f;

                // Part de la région réellement sur la terre ferme.
                int onLand = 0;
                for (int k = 0; k < 8; k++)
                {
                    float a = k * 0.785398f;
                    if (CoastAt(w, px + (float)Math.Cos(a) * radius * 0.7f, py + (float)Math.Sin(a) * radius * 0.7f) > 0f) onLand++;
                }
                score += onLand / 8f * (wantsCoast ? 0.6f : 2.2f);

                if (anchor != null)
                {
                    float d = (float)Math.Sqrt((px - anchor.X) * (px - anchor.X) + (py - anchor.Y) * (py - anchor.Y));
                    float target = (Math.Max(anchor.Rx, anchor.Ry) * (around ? 1.25f : 0.9f) + radius * 0.75f);
                    score -= Math.Abs(d - target) / size * 14f;
                    if (around && copies > 1)
                    {
                        // Répartit les exemplaires autour de l'ancre.
                        float want = copy * 6.2831853f / copies + (r.Seed % 628) * 0.01f;
                        float got = (float)Math.Atan2(py - anchor.Y, px - anchor.X);
                        float diff = Math.Abs((float)Math.IEEERemainder(got - want, 6.2831853f));
                        score -= diff * 0.9f;
                    }
                }
                else
                {
                    switch (placement)
                    {
                        case "center": score -= (float)Math.Sqrt((px - cx) * (px - cx) + (py - cy) * (py - cy)) / size * 9f; break;
                        case "inland": score += cd / maxCd * 2.5f; break;
                        case "coast": score -= Math.Abs(cd - radius * 0.55f) / size * 12f; break;
                        case "north": score += (v - 0.5f) * 3.5f; break;
                        case "south": score -= (v - 0.5f) * 3.5f; break;
                        case "east": score += (u - 0.5f) * 3.5f; break;
                        case "west": score -= (u - 0.5f) * 3.5f; break;
                        case "edge": score -= Math.Min(Math.Min(u, 1f - u), Math.Min(v, 1f - v)) * 7f; break;
                    }
                }

                // Évite d'empiler les régions de même nature.
                foreach (Region q in w.Regions)
                {
                    if (q.IsMountain != r.IsMountain) continue;
                    if (anchor == q) continue;
                    float d = (float)Math.Sqrt((px - q.X) * (px - q.X) + (py - q.Y) * (py - q.Y));
                    float overlap = 1f - d / (Math.Max(q.Rx, q.Ry) + radius);
                    if (overlap > 0f) score -= overlap * (q.Spec == spec ? 4f : 2.4f);
                }
                if (score > bestScore) { bestScore = score; bestX = px; bestY = py; }
            }
            r.X = bestX;
            r.Y = bestY;
        }

        private static float ChooseAngle(World w, Region r, RegionSpec spec, ref Rng rng)
        {
            string placement = (spec.Placement ?? "").ToLowerInvariant();
            if (w.HasSea && (placement == "coast" || spec.Kind == RegionKind.Dunes))
            {
                // Parallèle à la côte : perpendiculaire au gradient de la distance à la mer.
                float e = w.Cell * 4f;
                float gx = CoastAt(w, r.X + e, r.Y) - CoastAt(w, r.X - e, r.Y);
                float gy = CoastAt(w, r.X, r.Y + e) - CoastAt(w, r.X, r.Y - e);
                if (Math.Abs(gx) + Math.Abs(gy) > 1e-3f) return (float)Math.Atan2(gx, -gy);
            }
            return rng.Range(0f, 3.14159265f);
        }

        /// <summary>Lignes de crête d'un relief : crête principale, crêtes secondaires et contreforts.</summary>
        private static void BuildSpines(Region r, ref Rng rng)
        {
            if (r.Kind == RegionKind.Peak || r.Kind == RegionKind.Volcano) return;
            if (r.Kind == RegionKind.Range)
            {
                // Crête principale sinueuse le long de l'axe.
                const int K = 8;
                var main = new float[K * 2];
                float phase = rng.Range(0f, 6.28f), bend = rng.Range(0.18f, 0.42f);
                for (int i = 0; i < K; i++)
                {
                    float t = i / (float)(K - 1) * 2f - 1f;
                    float lateral = (float)Math.Sin(t * 2.6f + phase) * bend * r.Ry + rng.Range(-0.08f, 0.08f) * r.Ry;
                    main[i * 2] = r.X + t * r.Rx * r.Cos - lateral * r.Sin;
                    main[i * 2 + 1] = r.Y + t * r.Rx * r.Sin + lateral * r.Cos;
                }
                AddSpine(r, main, 1f, r.Ry * 0.62f);
                // Contreforts perpendiculaires, alternés de part et d'autre.
                int spurs = 4 + rng.Range(0, 3);
                for (int s = 0; s < spurs; s++)
                {
                    float t = (s + 0.5f + rng.Range(-0.25f, 0.25f)) / spurs * 1.7f - 0.85f;
                    int idx = MathU.Clamp((int)((t * 0.5f + 0.5f) * (K - 1)), 0, K - 1);
                    float side = (s % 2 == 0 ? 1f : -1f);
                    float len = r.Ry * rng.Range(0.75f, 1.15f), skew = rng.Range(-0.5f, 0.5f);
                    float ox = main[idx * 2], oy = main[idx * 2 + 1];
                    float dx = -r.Sin * side + r.Cos * skew, dy = r.Cos * side + r.Sin * skew;
                    AddSpine(r, new[] { ox, oy, ox + dx * len * 0.55f, oy + dy * len * 0.55f, ox + dx * len, oy + dy * len + rng.Range(-0.1f, 0.1f) * len }, rng.Range(0.45f, 0.68f), r.Ry * 0.34f);
                }
                return;
            }

            // Massif : crêtes maîtresses rayonnant d'un sommet central, puis crêtes secondaires.
            int arms = 3 + rng.Range(0, 2);
            float start = rng.Range(0f, 6.28f);
            for (int a = 0; a < arms; a++)
            {
                float ang = start + a * 6.2831853f / arms + rng.Range(-0.35f, 0.35f);
                float ca = (float)Math.Cos(ang), sa = (float)Math.Sin(ang);
                // Étire selon les axes de l'ellipse.
                float ex = ca * r.Rx * r.Cos - sa * r.Ry * r.Sin, ey = ca * r.Rx * r.Sin + sa * r.Ry * r.Cos;
                float len = rng.Range(0.62f, 0.9f), curl = rng.Range(-0.28f, 0.28f);
                float mx = r.X + ex * len * 0.5f - ey * curl * 0.3f, my = r.Y + ey * len * 0.5f + ex * curl * 0.3f;
                AddSpine(r, new[] { r.X, r.Y, mx, my, r.X + ex * len, r.Y + ey * len }, a == 0 ? 1f : rng.Range(0.72f, 0.92f), Math.Min(r.Rx, r.Ry) * 0.58f);
                // Crête secondaire greffée à mi-longueur.
                float side = rng.Next() < 0.5f ? 1f : -1f;
                float sl = rng.Range(0.35f, 0.55f);
                AddSpine(r, new[] { mx, my, mx + (ex * 0.35f - ey * side * 0.8f) * sl, my + (ey * 0.35f + ex * side * 0.8f) * sl }, rng.Range(0.42f, 0.62f), Math.Min(r.Rx, r.Ry) * 0.36f);
            }
        }

        private static void AddSpine(Region r, float[] pts, float height, float width)
        {
            r.Spines.Add(pts);
            r.SpineHeight.Add(height);
            r.SpineWidth.Add(Math.Max(width, 1f));
        }

        // ------------------------------------------------------------------------------------------ Champs d'influence

        /// <summary>Coordonnées déformées : donne des limites de régions organiques plutôt que des ellipses parfaites.</summary>
        public static void WarpPoint(World w, int seed, ref float px, ref float py)
        {
            float amp = w.Size * 0.05f * MathU.Clamp01(w.Config.Relief.Warp) * 2f;
            if (amp <= 0f) return;
            float f = 2.6f / w.Size;
            float ox = Noise.Fbm(NoiseBasis.Simplex, px * f + 3.1f, py * f + 7.7f, seed + 901, 3, 2f, 0.5f);
            float oy = Noise.Fbm(NoiseBasis.Simplex, px * f - 11.3f, py * f + 29.9f, seed + 1907, 3, 2f, 0.5f);
            px += ox * amp;
            py += oy * amp;
        }

        private static void BuildInfluence(World w, int seed)
        {
            int m = Math.Min(w.N, 257);
            w.Influence = new Field[w.Regions.Count];
            for (int r = 0; r < w.Regions.Count; r++) w.Influence[r] = new Field(m, m);
            float step = w.Size / (m - 1);
            Parallel.For(0, m, y =>
            {
                for (int x = 0; x < m; x++)
                {
                    float px = x * step, py = y * step;
                    WarpPoint(w, seed, ref px, ref py);
                    for (int r = 0; r < w.Regions.Count; r++) w.Influence[r].D[y * m + x] = w.Regions[r].Influence(px, py);
                }
            });
        }
    }
}
