using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace TerrainEngine
{
    /// <summary>
    /// Enchaîne les étapes de génération et ne recalcule que le nécessaire. Chaque étape a une « clé » : l'empreinte des
    /// réglages qu'elle lit, combinée à la clé de l'étape précédente. Si la clé n'a pas changé depuis la dernière
    /// génération, le résultat en mémoire est réutilisé. Changer un matériau ne recalcule donc que les matériaux ;
    /// changer le climat recalcule climat, hydrologie, biomes, détail et matériaux, mais ni le relief ni l'érosion.
    ///
    /// Le pipeline ne dépend d'aucune interface graphique : il prend une configuration, rend un <see cref="World"/>.
    /// </summary>
    public sealed class TerrainPipeline
    {
        public static readonly string[] StageNames = { "régions", "relief", "érosion", "climat", "hydrologie", "biomes", "détail", "matériaux" };
        private static readonly Action<World>[] Stages =
        {
            LayoutStage.Run, ReliefStage.Run, ErosionStage.Run, ClimateStage.Run, HydrologyStage.Run, BiomeStage.Run, DetailStage.Run, MaterialStage.Run
        };

        private World _world;
        private readonly string[] _keys = new string[Stages.Length];

        /// <summary>Étapes réellement recalculées lors du dernier appel à <see cref="Generate"/> (pour les tests et l'affichage).</summary>
        public readonly List<string> LastRun = new List<string>();

        public World World { get { return _world; } }

        public void Invalidate()
        {
            for (int i = 0; i < _keys.Length; i++) _keys[i] = null;
        }

        /// <summary>Part approximative de chaque étape dans la durée totale (barre de progression).</summary>
        private static readonly float[] StageWeight = { 0.06f, 0.08f, 0.46f, 0.03f, 0.17f, 0.11f, 0.05f, 0.04f };

        /// <param name="progress">Reçoit le nom de l'étape (et son détail) et l'avancement global 0..1.</param>
        /// <param name="cancel">Interrogé régulièrement : s'il renvoie true, la génération s'arrête par une
        /// <see cref="OperationCanceledException"/> et les étapes interrompues seront recalculées la fois suivante.</param>
        public World Generate(WorldConfig config, Dictionary<string, Field> inputs = null, Action<string, float> progress = null, Func<bool> cancel = null)
        {
            int n = config.SimResolution();
            if (_world == null || _world.N != n)
            {
                _world = new World();
                Invalidate();
            }
            World w = _world;
            w.Config = config;
            w.N = n;
            w.Size = Math.Max(100f, config.Map.Size);
            w.Cell = w.Size / (n - 1);
            w.Inputs = inputs ?? new Dictionary<string, Field>();
            w.PaintedMasks = Brush.Rasterize(config.Edits.Masks, n, w.Cell);

            string[] own = OwnKeys(config, w);
            LastRun.Clear();
            string chain = "v2|" + n;
            bool dirty = false;
            float done = 0f;
            w.CancelRequested = cancel;
            for (int s = 0; s < Stages.Length; s++)
            {
                chain = Hash.Mix(Hash.String(chain + "|" + own[s])).ToString("x16");
                float start = done, span = StageWeight[s];
                done += span;
                if (!dirty && _keys[s] == chain) continue;
                if (!dirty)
                {
                    dirty = true;
                    w.Diagnostics.RemoveAll(d => d.Stage >= s);
                }
                string stageName = StageNames[s];
                w.StageProgress = progress == null ? (Action<string, float>)null
                    : (detail, t) => progress(string.IsNullOrEmpty(detail) ? stageName : stageName + " · " + detail, start + span * MathU.Clamp01(t));
                w.CurrentStage = s;
                var sw = Stopwatch.StartNew();
                try
                {
                    w.Step(null, 0f);
                    Stages[s](w);
                }
                catch
                {
                    // Étape interrompue (annulation ou erreur) : elle et les suivantes seront recalculées.
                    for (int k = s; k < _keys.Length; k++) _keys[k] = null;
                    w.StageProgress = null;
                    throw;
                }
                w.Timings[StageNames[s]] = sw.Elapsed.TotalMilliseconds;
                _keys[s] = chain;
                LastRun.Add(StageNames[s]);
            }
            w.StageProgress = null;
            w.CurrentStage = Stages.Length;
            w.Diagnostics.RemoveAll(d => d.Stage >= Stages.Length);
            WorldValidator.Run(w);
            if (progress != null) progress("terminé", 1f);
            return w;
        }

        private static string J(object o) { return Json.Write(JsonMapper.ToJson(o)); }

        /// <summary>Réglages lus par chaque étape. Un masque peint ou une image ne compte que pour les étapes qui s'en servent.</summary>
        private static string[] OwnKeys(WorldConfig c, World w)
        {
            var erosion = Json.Obj(JsonMapper.ToJson(c.Erosion));
            erosion.Remove("snow");
            erosion.Remove("glaciers");

            var keys = new string[Stages.Length];
            // La qualité change le travail de l'érosion, de l'hydrologie et du détail : elle entre dans la clé de
            // l'érosion, donc (par chaînage) dans celle de toutes les étapes suivantes. Le relief brut ne dépend que
            // de la résolution, déjà dans la clé de départ.
            keys[0] = c.Seed + J(c.Map) + J(c.Regions) + J(c.Relief);
            keys[1] = J(c.Noise) + FilterLibrary.Key(c, "relief") + MaskEngine.ModifierKey(c, "height") + c.Climate.WindDirection;
            keys[2] = Json.Write(erosion) + c.Output.Quality + FilterLibrary.Key(c, "erosion") + MaskEngine.ModifierKey(c, "erosion") + J(c.Edits.Height) + c.Climate.WindDirection + c.Relief.Amplitude;
            keys[3] = J(c.Climate) + c.Erosion.Snow + c.Erosion.Glaciers + MaskEngine.ModifierKey(c, "rainfall", "temperature");
            keys[4] = J(c.Hydrology) + J(c.Edits.Rivers);
            keys[5] = J(c.Biomes) + MaskEngine.ModifierKey(c, "biome:", "vegetation") + J(c.Edits.Biomes);
            keys[6] = J(c.Detail) + MaskEngine.ModifierKey(c, "detail");
            keys[7] = J(c.Materials) + MaskEngine.ModifierKey(c, "material:") + J(c.Edits.Materials);

            string painted = null, images = null;
            for (int s = 0; s < keys.Length; s++)
            {
                if (keys[s].Contains("\"painted\""))
                {
                    if (painted == null) painted = J(c.Edits.Masks);
                    keys[s] += painted;
                }
                if (keys[s].Contains("\"image\""))
                {
                    if (images == null)
                    {
                        var names = new List<string>(w.Inputs.Keys);
                        names.Sort(string.CompareOrdinal);
                        images = "";
                        foreach (string name in names) images += name + ":" + w.Inputs[name].ContentHash().ToString("x") + ";";
                    }
                    keys[s] += images;
                }
            }
            return keys;
        }
    }

    /// <summary>Contrôles de cohérence et statistiques, exécutés après chaque génération.</summary>
    public static class WorldValidator
    {
        public static void Run(World w)
        {
            WorldConfig c = w.Config;
            int n = w.N;
            int land = 0, bad = 0;
            float min = float.MaxValue, max = float.MinValue;
            double slopeSum = 0;
            for (int i = 0; i < w.Final.D.Length; i++)
            {
                float v = w.Final.D[i];
                if (float.IsNaN(v) || float.IsInfinity(v)) { bad++; continue; }
                if (v < min) min = v;
                if (v > max) max = v;
                if (!w.Sea[i]) { land++; slopeSum += w.Slope.D[i]; }
            }
            if (bad > 0) w.Report(Severity.Error, "valid.nan", bad + " cellules ont une hauteur invalide : la génération est inutilisable. Vérifie les filtres et les couches de bruit personnalisés.");
            double landPct = 100.0 * land / (n * (double)n);
            if (land == 0) w.Report(Severity.Error, "valid.noland", "La carte ne contient aucune terre émergée : baisse le niveau de la mer ou augmente la part de terres.");
            else if (w.HasSea && landPct < 4) w.Report(Severity.Warning, "valid.fewland", "Moins de 4 % de la carte est émergée.");

            // Aucune rivière ne doit remonter.
            int uphill = 0;
            double riverLength = 0;
            foreach (River r in w.Rivers)
            {
                riverLength += r.Length;
                for (int p = 1; p < r.Bed.Length; p++) if (r.Bed[p] > r.Bed[p - 1] + 1e-3f) { uphill++; break; }
            }
            if (uphill > 0) w.Report(Severity.Error, "valid.uphill", uphill + " rivière(s) ont un lit qui remonte : c'est une erreur du moteur, merci de la signaler avec la graine et la configuration.");

            // Relief trop raide pour la taille de la carte : les versants deviennent des murs, rien n'y tient.
            double steepSum = 0;
            int steepCount = 0;
            for (int i = 0; i < w.Final.D.Length; i++)
                if (!w.Sea[i] && w.Final.D[i] > c.Map.MaxElevation * 0.3f) { steepSum += w.Slope.D[i]; steepCount++; }
            if (steepCount > 50 && steepSum / steepCount > 44)
                w.Report(Severity.Warning, "valid.steep", "Les reliefs ont une pente moyenne de " + Math.Round(steepSum / steepCount) + "° : l'altitude maximale (" + c.Map.MaxElevation + " m) est trop forte pour une carte de " + Math.Round(w.Size) + " m. Agrandis la carte ou baisse l'altitude maximale pour des montagnes crédibles (neige, forêts et éboulis ne tiennent pas sur des murs).");

            double lakeArea = 0;
            foreach (Lake l in w.Lakes) lakeArea += l.Area;

            if (c.Map.Kind == MapKind.Inland && c.Relief.CliffCoast != new ReliefSettings().CliffCoast)
                w.Report(Severity.Info, "valid.inland", "Les réglages de côte (falaises, plages) sont sans effet sur une carte intérieure sans mer.");
            int tiles = MathU.Clamp(c.Output.Tiles, 1, 8);
            int tileRes = c.Output.TileResolution > 0 ? c.Output.TileResolution : n;
            double memoryMb = (n * (double)n * 4 * 34 + tiles * tiles * (double)tileRes * tileRes * 4 * 2) / (1024 * 1024);
            if (memoryMb > 3000) w.Report(Severity.Warning, "valid.memory", "Cette configuration demande environ " + Math.Round(memoryMb) + " Mo de mémoire. Réduis la résolution ou le nombre de tuiles.");
            if (w.Cell > 40f) w.Report(Severity.Info, "valid.coarse", "Une cellule de simulation mesure " + Math.Round(w.Cell) + " m : les plages, lits de rivières et détails plus petits ne seront pas résolus. Augmente la qualité ou réduis la taille de la carte.");

            w.Stats["resolution"] = (double)n;
            w.Stats["cellSize"] = Math.Round(w.Cell, 2);
            w.Stats["landPercent"] = Math.Round(landPct, 2);
            w.Stats["minElevation"] = Math.Round(min, 1);
            w.Stats["maxElevation"] = Math.Round(max, 1);
            w.Stats["meanSlope"] = land > 0 ? Math.Round(slopeSum / land, 2) : 0.0;
            w.Stats["riverCount"] = (double)w.Rivers.Count;
            w.Stats["riverLength"] = Math.Round(riverLength);
            w.Stats["lakeCount"] = (double)w.Lakes.Count;
            w.Stats["lakeArea"] = Math.Round(lakeArea);
            w.Stats["regionCount"] = (double)w.Regions.Count;
            double snow = 0, ice = 0;
            for (int i = 0; i < w.Snow.D.Length; i++) { if (w.Snow.D[i] > 0.5f) snow++; if (w.Ice.D[i] > 0.3f) ice++; }
            w.Stats["snowPercent"] = Math.Round(100.0 * snow / Math.Max(1, land), 2);
            w.Stats["glacierPercent"] = Math.Round(100.0 * ice / Math.Max(1, land), 2);
            w.Stats["memoryMb"] = Math.Round(memoryMb);
            double total = 0;
            var timings = new Dictionary<string, object>();
            foreach (var kv in w.Timings) { timings[kv.Key] = Math.Round(kv.Value); total += kv.Value; }
            w.Stats["timingsMs"] = timings;
            w.Stats["totalMs"] = Math.Round(total);
        }
    }
}
