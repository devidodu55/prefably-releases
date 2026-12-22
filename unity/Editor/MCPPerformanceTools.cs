using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Prefably
{
    // Outils MCP « performance et préparation du build » (Document « nouveaux axes », axe D). Trois outils, tous en
    // lecture seule, qui séparent ce qui est MESURÉ de ce qui est déduit (la déduction est faite plus haut, par
    // find_performance_hotspots) :
    //  - profile_scene_performance : états statiques de la scène, mémoire, et temps de rendu d'une caméra échantillonné
    //    plusieurs fois (échauffement exclu). Tout indicateur indisponible est nommé dans « metricsMissing » avec sa raison.
    //  - validate_asset_import_settings : paramètres d'import (textures, modèles, audio) contre un profil de plateforme.
    //    Ne corrige rien : « suggestedFixes » décrit la correction, une autre étape l'applique après aperçu.
    //  - validate_build_readiness : contrôles configurés avant un build. « ready » signifie uniquement que ces
    //    contrôles ont passé; un contrôle qui n'a pas pu s'exécuter rend le résultat « non prêt », jamais « prêt ».
    public static class MCPPerformanceTools
    {
        [InitializeOnLoadMethod]
        private static void RegisterTools()
        {
            MCPRegistry.RegisterTool("profile_scene_performance", "Mesure la scène (objets, mémoire, rendu échantillonné, Play Mode)", "performance", "{}",
                (args, cb) =>
                {
                    var a = Args.Of(args);
                    if (Args.Str(a, "scenario") == "play_mode") StartPlayModeProfile(a, cb);
                    else MCPSceneTools.Run(cb, () => ProfileScene(a));
                });
            MCPRegistry.RegisterTool("validate_asset_import_settings", "Vérifie les paramètres d'import des assets (lecture seule)", "performance", "{}",
                (args, cb) => MCPSceneTools.Run(cb, () => ValidateImportSettings(Args.Of(args))));
            MCPRegistry.RegisterTool("validate_build_readiness", "Vérifie la préparation du build (lecture seule)", "performance", "{}",
                (args, cb) => MCPSceneTools.Run(cb, () => ValidateBuildReadiness(Args.Of(args))));
        }

        // ------------------------------------------------------------------ outils communs

        private static double Num(Dictionary<string, object> d, string key, double fallback)
        {
            if (d == null || !d.TryGetValue(key, out var v) || v == null) return fallback;
            if (v is long l) return l;
            if (v is double x) return x;
            return double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out double f) ? f : fallback;
        }

        private static double Round(double value, int digits = 3) { return Math.Round(value, digits); }

        private static double Mb(long bytes) { return Round(bytes / 1048576.0, 2); }

        private static string PlatformKey(string platform)
        {
            switch ((platform ?? "").Trim().ToLowerInvariant())
            {
                case "": return PlatformKey(PlatformOf(EditorUserBuildSettings.activeBuildTarget));
                case "standalone": case "windows": case "win": case "mac": case "macos": case "linux": case "pc": return "Standalone";
                case "android": return "Android";
                case "ios": case "iphone": return "iOS";
                case "webgl": case "web": return "WebGL";
                default: throw new ToolError("Plateforme inconnue « " + platform + " » (Standalone, Android, iOS, WebGL)");
            }
        }

        private static string PlatformOf(BuildTarget target)
        {
            switch (target)
            {
                case BuildTarget.Android: return "Android";
                case BuildTarget.iOS: return "iOS";
                case BuildTarget.WebGL: return "WebGL";
                default: return "Standalone";
            }
        }

        private static BuildTarget TargetFor(string platform)
        {
            switch (platform)
            {
                case "Android": return BuildTarget.Android;
                case "iOS": return BuildTarget.iOS;
                case "WebGL": return BuildTarget.WebGL;
                default:
                    var active = EditorUserBuildSettings.activeBuildTarget;
                    if (PlatformOf(active) == "Standalone") return active;
                    switch (Application.platform)
                    {
                        case RuntimePlatform.OSXEditor: return BuildTarget.StandaloneOSX;
                        case RuntimePlatform.LinuxEditor: return BuildTarget.StandaloneLinux64;
                        default: return BuildTarget.StandaloneWindows64;
                    }
            }
        }

        private static Dictionary<string, object> Describe(IList<double> samples)
        {
            var sorted = samples.OrderBy(x => x).ToList();
            double mean = sorted.Average();
            double variance = sorted.Count > 1 ? sorted.Sum(x => (x - mean) * (x - mean)) / (sorted.Count - 1) : 0;
            Func<double, double> percentile = p => sorted[Math.Max(0, Math.Min(sorted.Count - 1, (int)Math.Ceiling(p * sorted.Count) - 1))];
            return SceneTools.Obj("mean", Round(mean), "median", Round(percentile(0.5)), "p95", Round(percentile(0.95)), "min", Round(sorted[0]), "max", Round(sorted[sorted.Count - 1]), "stdDev", Round(Math.Sqrt(variance)));
        }

        // ------------------------------------------------------------------ profile_scene_performance

        private static readonly string[] AllMetrics = { "static", "memory", "render" };

        private static object ProfileScene(Dictionary<string, object> a)
        {
            var wanted = Args.Strings(a, "metrics");
            if (wanted.Count == 0) wanted.AddRange(AllMetrics);
            foreach (var m in wanted) if (!AllMetrics.Contains(m)) throw new ToolError("metrics : « " + m + " » inconnu (static, memory, render)");
            string scenario = Args.Str(a, "scenario", "scene_render");
            if (scenario != "scene_render" && scenario != "static_only")
                throw new ToolError("scenario : « " + scenario + " » inconnu (scene_render, static_only, play_mode)");
            if (scenario == "static_only") wanted.Remove("render");
            double duration = Math.Max(0.2, Math.Min(10.0, Num(a, "duration", 2.0)));
            int warmup = Math.Max(0, Math.Min(60, Args.Int(a, "warmup", 5)));
            int maxSamples = Math.Max(5, Math.Min(1000, Args.Int(a, "maxSamples", 300)));
            int width = Math.Max(64, Math.Min(3840, Args.Int(a, "width", 1280)));
            int height = Math.Max(64, Math.Min(2160, Args.Int(a, "height", 720)));
            string targetPlatform = Args.Str(a, "targetPlatform");

            var missing = new List<object>();
            var limitations = new List<object>
            {
                "Mesures prises dans l'éditeur, sur la machine actuelle : elles ne représentent pas les performances d'un appareil cible.",
                "Le temps de rendu est mesuré caméra par caméra (soumission CPU + attente du GPU par une lecture d'un pixel), sans scripts de jeu, physique ni animation."
            };
            var measurements = new Dictionary<string, object>();
            var census = Census();

            if (wanted.Contains("static")) measurements["static"] = census.Static;
            if (wanted.Contains("memory"))
            {
                var memory = SceneTools.Obj(
                    "totalAllocatedMB", Mb(UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong()),
                    "totalReservedMB", Mb(UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong()),
                    "monoUsedMB", Mb(UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong()),
                    "sceneTextureMemoryMB", Mb(census.TextureBytes), "sceneMeshMemoryMB", Mb(census.MeshBytes),
                    "heaviestTextures", census.HeaviestTextures);
                measurements["memory"] = memory;
                limitations.Add("Mémoire : les totaux incluent l'éditeur lui-même; seules les tailles des textures et maillages de la scène décrivent le contenu.");
            }

            int sampleCount = 0;
            if (wanted.Contains("render"))
            {
                string reason;
                var render = MeasureRender(a, census, duration, warmup, maxSamples, width, height, out reason);
                if (render == null) missing.Add(SceneTools.Obj("metric", "render", "reason", reason));
                else
                {
                    measurements["render"] = render;
                    sampleCount = (int)(long)render["sampleCount"];
                    if (render.ContainsKey("gpuStatsReason")) missing.Add(SceneTools.Obj("metric", "render.batches", "reason", render["gpuStatsReason"]));
                }
            }

            var environment = SceneTools.Obj(
                "unityVersion", Application.unityVersion, "editorPlatform", Application.platform.ToString(),
                "activeBuildTarget", EditorUserBuildSettings.activeBuildTarget.ToString(),
                "graphicsDevice", SystemInfo.graphicsDeviceType.ToString(), "graphicsDeviceName", SystemInfo.graphicsDeviceName,
                "processorCount", (long)SystemInfo.processorCount, "systemMemoryMB", (long)SystemInfo.systemMemorySize,
                "qualityLevel", QualitySettings.names.Length > 0 ? QualitySettings.names[QualitySettings.GetQualityLevel()] : "",
                "colorSpace", QualitySettings.activeColorSpace.ToString(), "batchMode", Application.isBatchMode, "playMode", EditorApplication.isPlaying,
                "scenes", census.SceneNames.Cast<object>().ToList(), "resolution", wanted.Contains("render") ? width + "x" + height : null);
            if (targetPlatform.Length > 0)
            {
                string requested = PlatformKey(targetPlatform);
                environment["targetPlatform"] = requested;
                if (requested != PlatformOf(EditorUserBuildSettings.activeBuildTarget))
                    limitations.Add("La plateforme demandée (" + requested + ") n'est pas la plateforme active (" + EditorUserBuildSettings.activeBuildTarget + ") : les mesures décrivent l'éditeur actuel, pas la cible.");
            }

            var report = SceneTools.Obj(
                "scenario", scenario, "measurements", measurements, "sampleCount", (long)sampleCount, "warmupFrames", (long)(wanted.Contains("render") && sampleCount > 0 ? warmup : 0),
                "environment", environment,
                "metricsAvailable", measurements.Keys.Cast<object>().ToList(), "metricsMissing", missing, "limitations", limitations,
                "baselineComparison", null);
            var baseline = Args.Dict(a, "baseline");
            if (baseline != null)
                report["baselineComparison"] = CompareToBaseline(measurements, baseline, Math.Max(0.01, Math.Min(1.0, Num(a, "tolerance", 0.15))));
            return report;
        }

        private sealed class SceneCensus
        {
            public Dictionary<string, object> Static;
            public long TextureBytes, MeshBytes;
            public List<object> HeaviestTextures, SceneNames;
            public List<Camera> Cameras = new List<Camera>();
            public int RendererCount;
        }

        private static SceneCensus Census()
        {
            var census = new SceneCensus { SceneNames = new List<object>() };
            var materials = new HashSet<Material>(); var meshes = new HashSet<Mesh>(); var textures = new HashSet<Texture>(); var shaders = new HashSet<Shader>();
            var meshInstances = new Dictionary<Mesh, int>();
            var meshOwner = new Dictionary<Mesh, string>();
            long gameObjects = 0, active = 0, renderers = 0, meshRenderers = 0, skinned = 0, particles = 0, colliders = 0, rigidbodies = 0, cameras = 0, canvases = 0, audio = 0, lodGroups = 0;
            long lightsTotal = 0, lightsRealtime = 0, lightsShadowed = 0, batchingStatic = 0, multiMaterial = 0, triangles = 0, vertices = 0;
            var tmpMaterials = new List<Material>();

            for (int s = 0; s < SceneManager.sceneCount; s++)
            {
                var scene = SceneManager.GetSceneAt(s);
                if (!scene.isLoaded) continue;
                census.SceneNames.Add(string.IsNullOrEmpty(scene.name) ? "(sans titre)" : scene.name);
                foreach (var root in scene.GetRootGameObjects())
                {
                    foreach (var t in root.GetComponentsInChildren<Transform>(true))
                    {
                        gameObjects++;
                        if (t.gameObject.activeInHierarchy) active++;
                    }
                    foreach (var r in root.GetComponentsInChildren<Renderer>(false))
                    {
                        if (!r.enabled) continue;
                        renderers++;
                        Mesh mesh = null;
                        if (r is SkinnedMeshRenderer smr) { skinned++; mesh = smr.sharedMesh; }
                        else if (r is MeshRenderer)
                        {
                            meshRenderers++;
                            var filter = r.GetComponent<MeshFilter>();
                            mesh = filter != null ? filter.sharedMesh : null;
                        }
                        if ((GameObjectUtility.GetStaticEditorFlags(r.gameObject) & StaticEditorFlags.BatchingStatic) != 0) batchingStatic++;
                        tmpMaterials.Clear();
                        r.GetSharedMaterials(tmpMaterials);
                        if (tmpMaterials.Count > 1) multiMaterial++;
                        foreach (var m in tmpMaterials)
                        {
                            if (m == null || !materials.Add(m)) continue;
                            if (m.shader != null) shaders.Add(m.shader);
                            foreach (var property in m.GetTexturePropertyNames())
                            {
                                var texture = m.GetTexture(property);
                                if (texture != null) textures.Add(texture);
                            }
                        }
                        if (mesh != null)
                        {
                            meshes.Add(mesh);
                            int count; meshInstances.TryGetValue(mesh, out count); meshInstances[mesh] = count + 1;
                            if (!meshOwner.ContainsKey(mesh)) meshOwner[mesh] = SceneTools.PathOf(r.transform);
                            triangles += MeshTriangles(mesh);
                            vertices += mesh.vertexCount;
                        }
                    }
                    particles += root.GetComponentsInChildren<ParticleSystem>(false).Length;
                    colliders += root.GetComponentsInChildren<Collider>(false).Length;
                    rigidbodies += root.GetComponentsInChildren<Rigidbody>(false).Length;
                    canvases += root.GetComponentsInChildren<Canvas>(false).Length;
                    audio += root.GetComponentsInChildren<AudioSource>(false).Length;
                    lodGroups += root.GetComponentsInChildren<LODGroup>(false).Length;
                    foreach (var cam in root.GetComponentsInChildren<Camera>(false)) { cameras++; if (cam.enabled) census.Cameras.Add(cam); }
                    foreach (var light in root.GetComponentsInChildren<Light>(false))
                    {
                        if (!light.enabled) continue;
                        lightsTotal++;
                        if (light.lightmapBakeType != LightmapBakeType.Baked)
                        {
                            lightsRealtime++;
                            if (light.shadows != LightShadows.None) lightsShadowed++;
                        }
                    }
                }
            }

            foreach (var t in textures) census.TextureBytes += UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(t);
            foreach (var m in meshes) census.MeshBytes += UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(m);
            census.HeaviestTextures = textures.Select(t => new { t, bytes = UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(t) })
                .OrderByDescending(x => x.bytes).Take(5)
                .Select(x => (object)SceneTools.Obj("name", x.t.name, "path", AssetDatabase.GetAssetPath(x.t), "memoryMB", Mb(x.bytes), "width", (long)x.t.width, "height", (long)x.t.height)).ToList();
            var heaviestMeshes = meshes.Select(m => new { m, tris = MeshTriangles(m), instances = meshInstances[m] })
                .OrderByDescending(x => x.tris * (long)x.instances).Take(5)
                .Select(x => (object)SceneTools.Obj("name", x.m.name, "firstObject", meshOwner[x.m], "triangles", x.tris, "instances", (long)x.instances, "totalTriangles", x.tris * x.instances)).ToList();

            census.RendererCount = (int)renderers;
            census.Static = SceneTools.Obj(
                "gameObjects", gameObjects, "activeGameObjects", active, "renderers", renderers, "meshRenderers", meshRenderers, "skinnedMeshRenderers", skinned,
                "triangles", triangles, "vertices", vertices, "uniqueMaterials", (long)materials.Count, "uniqueShaders", (long)shaders.Count,
                "uniqueMeshes", (long)meshes.Count, "uniqueTextures", (long)textures.Count, "multiMaterialRenderers", multiMaterial, "batchingStaticRenderers", batchingStatic,
                "lights", SceneTools.Obj("total", lightsTotal, "realtime", lightsRealtime, "realtimeShadowed", lightsShadowed),
                "particleSystems", particles, "colliders", colliders, "rigidbodies", rigidbodies, "cameras", cameras, "canvases", canvases, "audioSources", audio, "lodGroups", lodGroups,
                "heaviestMeshes", heaviestMeshes);
            return census;
        }

        private static long MeshTriangles(Mesh mesh)
        {
            long total = 0;
            for (int i = 0; i < mesh.subMeshCount; i++)
                if (mesh.GetTopology(i) == MeshTopology.Triangles) total += mesh.GetIndexCount(i) / 3;
            return total;
        }

        private static Dictionary<string, object> MeasureRender(Dictionary<string, object> a, SceneCensus census, double duration, int warmup, int maxSamples, int width, int height, out string reason)
        {
            reason = null;
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) { reason = "aucun périphérique graphique (éditeur lancé avec -nographics)"; return null; }
            Camera source = null;
            string cameraPath = Args.Str(a, "cameraPath");
            if (cameraPath.Length > 0)
            {
                var found = SceneTools.FindByPath(cameraPath);
                source = found != null ? found.GetComponent<Camera>() : null;
                if (source == null) throw new ToolError("cameraPath : aucune caméra à « " + cameraPath + " »");
            }
            else source = census.Cameras.FirstOrDefault(c => c.CompareTag("MainCamera")) ?? census.Cameras.FirstOrDefault();
            if (source == null) { reason = "aucune caméra active dans la scène (indiquez cameraPath ou ajoutez une caméra)"; return null; }

            var cameraObject = new GameObject("ASH_ProfileCamera") { hideFlags = HideFlags.HideAndDontSave };
            RenderTexture rt = null; Texture2D pixel = null;
            var previousActive = RenderTexture.active;
            try
            {
                var cam = cameraObject.AddComponent<Camera>();
                cam.CopyFrom(source);
                cam.enabled = false;
                cameraObject.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
                rt = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
                cam.targetTexture = rt;
                pixel = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                Action renderAndWait = () =>
                {
                    cam.Render();
                    RenderTexture.active = rt;
                    pixel.ReadPixels(new Rect(0, 0, 1, 1), 0, 0); // force l'attente du GPU
                };
                for (int i = 0; i < warmup; i++) renderAndWait();

                var samples = new List<double>();
                var clock = Stopwatch.StartNew();
                var frame = new Stopwatch();
                while (samples.Count < maxSamples && (clock.Elapsed.TotalSeconds < duration || samples.Count < 5))
                {
                    frame.Restart();
                    renderAndWait();
                    frame.Stop();
                    samples.Add(frame.Elapsed.TotalMilliseconds);
                }

                var result = SceneTools.Obj("camera", SceneTools.PathOf(source.transform), "sampleCount", (long)samples.Count, "frameMs", Describe(samples),
                    "elapsedSeconds", Round(clock.Elapsed.TotalSeconds, 2));
                // Compteurs du dernier rendu. UnityStats change d'une version d'Unity à l'autre : lus par nom, un compteur
                // absent ou resté à zéro est déclaré indisponible plutôt que renvoyé comme « 0 ».
                var stats = new Dictionary<string, long>();
                foreach (var name in new[] { "batches", "drawCalls", "setPassCalls", "triangles", "vertices", "shadowCasters", "renderTextureChanges" })
                {
                    var property = typeof(UnityStats).GetProperty(name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                    if (property == null) continue;
                    try { stats[name] = Convert.ToInt64(property.GetValue(null, null), CultureInfo.InvariantCulture); } catch (Exception) { }
                }
                long batches = stats.ContainsKey("batches") ? stats["batches"] : -1, drawCalls = stats.ContainsKey("drawCalls") ? stats["drawCalls"] : -1;
                if (stats.Count == 0) result["gpuStatsReason"] = "cette version d'Unity n'expose pas les compteurs de rendu de l'éditeur (UnityStats)";
                else if (census.RendererCount > 0 && batches <= 0 && drawCalls <= 0)
                    result["gpuStatsReason"] = "les compteurs de l'éditeur (batches, draw calls) n'ont pas été mis à jour par ce rendu hors vue Game";
                else foreach (var pair in stats) result[pair.Key] = pair.Value;
                return result;
            }
            finally
            {
                RenderTexture.active = previousActive;
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
                if (pixel != null) UnityEngine.Object.DestroyImmediate(pixel);
                UnityEngine.Object.DestroyImmediate(cameraObject);
            }
        }

        // Indicateurs comparés (plus bas = mieux). Le bruit de mesure d'un temps est son écart type de référence.
        private static readonly string[][] ComparedMetrics =
        {
            new[] { "static", "triangles" }, new[] { "static", "renderers" }, new[] { "static", "uniqueMaterials" }, new[] { "static", "lights.realtimeShadowed" },
            new[] { "memory", "sceneTextureMemoryMB" }, new[] { "memory", "sceneMeshMemoryMB" },
            new[] { "render", "batches" }, new[] { "render", "drawCalls" }, new[] { "render", "setPassCalls" },
            new[] { "render", "frameMs.mean" }, new[] { "render", "frameMs.p95" },
            new[] { "playMode", "frameMs.mean" }, new[] { "playMode", "frameMs.p95" }, new[] { "playMode", "hitchFrames" }, new[] { "playMode", "gcAllocKBPerFrame.mean" },
            new[] { "playMode", "drawCalls.median" }
        };

        private static object Dig(Dictionary<string, object> root, string section, string path)
        {
            object current = root != null && root.TryGetValue(section, out var s) ? s : null;
            foreach (var part in path.Split('.'))
            {
                var d = current as Dictionary<string, object>;
                if (d == null || !d.TryGetValue(part, out current)) return null;
            }
            return current;
        }

        private static Dictionary<string, object> CompareToBaseline(Dictionary<string, object> current, Dictionary<string, object> baseline, double tolerance)
        {
            var reference = baseline.ContainsKey("measurements") && baseline["measurements"] is Dictionary<string, object> inner ? inner : baseline;
            var entries = new List<object>();
            int regressions = 0, improvements = 0;
            foreach (var metric in ComparedMetrics)
            {
                object was = Dig(reference, metric[0], metric[1]), now = Dig(current, metric[0], metric[1]);
                string name = metric[0] + "." + metric[1];
                if (was == null || now == null) continue;
                double before = Convert.ToDouble(was, CultureInfo.InvariantCulture), after = Convert.ToDouble(now, CultureInfo.InvariantCulture);
                double delta = after - before;
                // Un temps varie d'un échantillonnage à l'autre : on ne conclut qu'au-delà du bruit observé (écart type de référence).
                double noise = metric[1].StartsWith("frameMs", StringComparison.Ordinal) ? Num(Dig(reference, "render", "frameMs") as Dictionary<string, object>, "stdDev", 0) : 0;
                double allowed = Math.Max(Math.Abs(before) * tolerance, noise);
                string verdict = Math.Abs(delta) <= allowed ? "unchanged" : (delta > 0 ? "regression" : "improvement");
                if (verdict == "regression") regressions++; else if (verdict == "improvement") improvements++;
                entries.Add(SceneTools.Obj("metric", name, "baseline", Round(before), "current", Round(after), "delta", Round(delta),
                    "deltaFraction", Math.Abs(before) > 1e-9 ? (object)Round(delta / before, 4) : null, "verdict", verdict));
            }
            return SceneTools.Obj("compared", (long)entries.Count, "regressions", (long)regressions, "improvements", (long)improvements, "tolerance", tolerance,
                "hasRegression", regressions > 0, "entries", entries,
                "note", entries.Count == 0 ? "Aucun indicateur commun entre la référence et la mesure actuelle." : "Un temps n'est déclaré modifié qu'au-delà de la tolérance et du bruit mesuré sur la référence.");
        }

        // ------------------------------------------------------------------ profile_scene_performance, scenario play_mode

        // Le Play Mode est mesuré en vrai : la scène est lancée, les images du jeu sont échantillonnées (temps par image,
        // allocations, draw calls quand l'éditeur les expose), puis le Play Mode est quitté. L'appel ne rend la main
        // qu'à ce moment. Pour que l'appel survive à l'entrée en Play Mode, le rechargement de domaine est coupé
        // pendant la mesure (réglage d'éditeur rétabli ensuite).
        private static bool _playProfileRunning;

        private sealed class PlayProfile
        {
            public Dictionary<string, object> Args, Report;
            public Action<bool, string> Callback;
            public double Duration, Timeout, StartedAt, SamplingStartedAt;
            public int Warmup, SeenFrames, LastFrame = -1;
            public bool PreviousOptionsEnabled, SettingsChanged, Entered, Finished, LeavingRequested;
            public EnterPlayModeOptions PreviousOptions;
            public List<double> FrameMs = new List<double>();
            public List<double> GcKb = new List<double>(), DrawCalls = new List<double>(), Batches = new List<double>();
            public Unity.Profiling.ProfilerRecorder Gc, Draw, Batch;
            public string Error;
            public EditorApplication.CallbackFunction Tick;
            public Action<PlayModeStateChange> StateHandler;
        }

        private static void StartPlayModeProfile(Dictionary<string, object> a, Action<bool, string> cb)
        {
            PlayProfile run = null;
            try
            {
                if (_playProfileRunning) throw new ToolError("Une mesure en Play Mode est déjà en cours");
                if (EditorApplication.isPlayingOrWillChangePlaymode) throw new ToolError("Le Play Mode est déjà actif : quittez-le avant de lancer la mesure");
                if (EditorApplication.isCompiling) throw new ToolError("Une compilation est en cours : attendez sa fin");
                if (EditorUtility.scriptCompilationFailed) throw new ToolError("Des erreurs de compilation empêchent d'entrer en Play Mode (voir get_compilation_errors)");
                if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) throw new ToolError("Aucun périphérique graphique (éditeur lancé avec -nographics) : le Play Mode ne peut pas être mesuré");

                // États statiques et mémoire AVANT le lancement : ils décrivent la scène, pas le jeu en cours.
                var staticArgs = new Dictionary<string, object>(a) { ["scenario"] = "static_only" };
                staticArgs.Remove("baseline");
                var wanted = Args.Strings(a, "metrics").Where(m => m == "static" || m == "memory").ToList();
                if (wanted.Count == 0) wanted.AddRange(new[] { "static", "memory" });
                staticArgs["metrics"] = wanted.Cast<object>().ToList();
                var report = (Dictionary<string, object>)ProfileScene(staticArgs);
                report["scenario"] = "play_mode";

                run = new PlayProfile
                {
                    Args = a, Report = report, Callback = cb,
                    Duration = Math.Max(0.5, Math.Min(30.0, Num(a, "duration", 3.0))),
                    Warmup = Math.Max(0, Math.Min(600, Args.Int(a, "warmup", 30))),
                    Timeout = Math.Max(10.0, Math.Min(300.0, Num(a, "timeoutSeconds", 60.0))),
                    StartedAt = EditorApplication.timeSinceStartup
                };

                run.PreviousOptionsEnabled = EditorSettings.enterPlayModeOptionsEnabled;
                run.PreviousOptions = EditorSettings.enterPlayModeOptions;
                if (!(run.PreviousOptionsEnabled && (run.PreviousOptions & EnterPlayModeOptions.DisableDomainReload) != 0))
                {
                    EditorSettings.enterPlayModeOptionsEnabled = true;
                    EditorSettings.enterPlayModeOptions = run.PreviousOptions | EnterPlayModeOptions.DisableDomainReload;
                    run.SettingsChanged = true;
                }

                run.Gc = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Memory, "GC Allocated In Frame");
                run.Draw = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "Draw Calls Count");
                run.Batch = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "Batches Count");

                _playProfileRunning = true;
                var captured = run;
                run.StateHandler = change => OnPlayState(captured, change);
                EditorApplication.playModeStateChanged += run.StateHandler;
                run.Tick = () => PlayTick(captured);
                EditorApplication.update += run.Tick;
                EditorApplication.EnterPlaymode();
            }
            catch (ToolError ex) { Abort(run, ex.Message, cb); }
            catch (Exception ex) { Abort(run, ex.GetType().Name + " : " + ex.Message, cb); }
        }

        private static void Abort(PlayProfile run, string message, Action<bool, string> cb)
        {
            if (run != null) { run.Error = message; Cleanup(run); }
            cb(false, message);
        }

        private static void OnPlayState(PlayProfile run, PlayModeStateChange change)
        {
            if (run.Finished) return;
            if (change == PlayModeStateChange.EnteredPlayMode) { run.Entered = true; run.SamplingStartedAt = EditorApplication.timeSinceStartup; }
            if (change == PlayModeStateChange.EnteredEditMode && run.Entered) Complete(run);
        }

        private static void PlayTick(PlayProfile run)
        {
            if (run.Finished) return;
            double now = EditorApplication.timeSinceStartup;
            if (now - run.StartedAt > run.Timeout && !run.LeavingRequested)
            {
                run.Error = run.Entered ? "Délai dépassé pendant la mesure en Play Mode" : "Le Play Mode n'a pas démarré dans le délai imparti (" + (long)run.Timeout + " s)";
                if (!run.Entered) { Cleanup(run); run.Callback(false, run.Error); return; }
                LeavePlayMode(run);
                return;
            }
            if (!run.Entered || !EditorApplication.isPlaying || run.LeavingRequested) return;
            // Une image du jeu : l'éditeur peut tourner plus souvent que lui.
            int frame = Time.frameCount;
            if (frame == run.LastFrame) return;
            run.LastFrame = frame;
            run.SeenFrames++;
            if (run.SeenFrames <= run.Warmup) { run.SamplingStartedAt = now; return; }
            run.FrameMs.Add(Time.unscaledDeltaTime * 1000.0);
            if (run.Gc.Valid) run.GcKb.Add(run.Gc.LastValue / 1024.0);
            if (run.Draw.Valid) run.DrawCalls.Add(run.Draw.LastValue);
            if (run.Batch.Valid) run.Batches.Add(run.Batch.LastValue);
            if (now - run.SamplingStartedAt >= run.Duration && run.FrameMs.Count >= 5) LeavePlayMode(run);
        }

        private static void LeavePlayMode(PlayProfile run)
        {
            run.LeavingRequested = true;
            EditorApplication.ExitPlaymode();
        }

        private static void Cleanup(PlayProfile run)
        {
            if (run.Finished) return;
            run.Finished = true;
            _playProfileRunning = false;
            if (run.Tick != null) EditorApplication.update -= run.Tick;
            if (run.StateHandler != null) EditorApplication.playModeStateChanged -= run.StateHandler;
            if (run.Gc.Valid) run.Gc.Dispose();
            if (run.Draw.Valid) run.Draw.Dispose();
            if (run.Batch.Valid) run.Batch.Dispose();
            if (run.SettingsChanged)
            {
                EditorSettings.enterPlayModeOptions = run.PreviousOptions;
                EditorSettings.enterPlayModeOptionsEnabled = run.PreviousOptionsEnabled;
            }
            if (EditorApplication.isPlayingOrWillChangePlaymode) EditorApplication.ExitPlaymode();
        }

        // Median of the counter, or null when the editor did not provide it (absent or never above zero).
        private static Dictionary<string, object> CounterSummary(List<double> values)
        {
            if (values.Count == 0 || values.All(v => v <= 0)) return null;
            var sorted = values.OrderBy(v => v).ToList();
            return SceneTools.Obj("median", Round(sorted[sorted.Count / 2], 1), "max", Round(sorted[sorted.Count - 1], 1));
        }

        private static void Complete(PlayProfile run)
        {
            var frames = run.FrameMs.ToList();
            bool gcSeen = run.GcKb.Count > 0;
            var drawSummary = CounterSummary(run.DrawCalls);
            var batchSummary = CounterSummary(run.Batches);
            Cleanup(run);
            try
            {
                var report = run.Report;
                var measurements = (Dictionary<string, object>)report["measurements"];
                var missing = (List<object>)report["metricsMissing"];
                var limitations = (List<object>)report["limitations"];
                limitations.Clear();
                limitations.Add("Mesures prises dans l'éditeur, sur la machine actuelle : elles ne représentent pas les performances d'un appareil cible.");
                limitations.Add("Le Play Mode de l'éditeur est plus lent qu'un build (outils, vues de l'éditeur). Comparez des mesures entre elles plutôt que de les lire comme des valeurs absolues.");
                limitations.Add("Le rechargement de domaine est coupé pendant la mesure : les variables statiques de vos scripts ne sont pas remises à zéro entre deux mesures.");
                if (Application.isBatchMode)
                    limitations.Add("Éditeur lancé en mode batch : aucune image n'est rendue à l'écran, le temps par image ne comprend donc pas le rendu (il mesure surtout les scripts, la physique et l'animation). Lancez l'éditeur avec sa fenêtre pour mesurer le rendu.");
                limitations.Add("Le temps par image est borné par la synchronisation verticale ou la fréquence cible si elles sont actives (voir environment.vSyncCount et targetFrameRate).");

                if (frames.Count < 5)
                {
                    missing.Add(SceneTools.Obj("metric", "playMode", "reason", "moins de 5 images mesurées : la scène n'est pas restée assez longtemps en Play Mode"));
                }
                else
                {
                    var sorted = frames.OrderBy(v => v).ToList();
                    double median = sorted[sorted.Count / 2];
                    var playMode = SceneTools.Obj(
                        "frames", (long)frames.Count, "frameMs", Describe(frames), "fpsMedian", Round(median > 0 ? 1000.0 / median : 0, 1),
                        "hitchFrames", (long)frames.Count(v => v > median * 2.0 && v > 20.0),
                        "warmupFrames", (long)run.Warmup, "durationSeconds", Round(run.Duration, 2));
                    if (gcSeen) playMode["gcAllocKBPerFrame"] = Describe(run.GcKb);
                    else missing.Add(SceneTools.Obj("metric", "playMode.gcAlloc", "reason", "le compteur « GC Allocated In Frame » n'est pas disponible dans cette version d'Unity"));
                    if (drawSummary != null) playMode["drawCalls"] = drawSummary;
                    else missing.Add(SceneTools.Obj("metric", "playMode.drawCalls", "reason", "l'éditeur n'a pas fourni de compteur de draw calls pour ce rendu (jamais au-dessus de zéro)"));
                    if (batchSummary != null) playMode["batches"] = batchSummary;
                    measurements["playMode"] = playMode;
                    report["sampleCount"] = (long)frames.Count;
                    report["warmupFrames"] = (long)run.Warmup;
                }

                var environment = (Dictionary<string, object>)report["environment"];
                environment["playMode"] = true;
                environment["vSyncCount"] = (long)QualitySettings.vSyncCount;
                environment["targetFrameRate"] = (long)Application.targetFrameRate;
                environment["renderedToScreen"] = !Application.isBatchMode;
                environment["domainReloadDisabledForMeasure"] = run.SettingsChanged || (run.PreviousOptionsEnabled && (run.PreviousOptions & EnterPlayModeOptions.DisableDomainReload) != 0);
                report["metricsAvailable"] = measurements.Keys.Cast<object>().ToList();
                if (run.Error != null) report["warning"] = run.Error;
                var baseline = Args.Dict(run.Args, "baseline");
                if (baseline != null) report["baselineComparison"] = CompareToBaseline(measurements, baseline, Math.Max(0.01, Math.Min(1.0, Num(run.Args, "tolerance", 0.15))));
                run.Callback(true, MiniJson.Serialize(report));
            }
            catch (Exception ex) { run.Callback(false, ex.GetType().Name + " : " + ex.Message); }
        }

        // ------------------------------------------------------------------ validate_asset_import_settings

        private sealed class ImportProfile
        {
            public int MaxTextureSize, MaxModelTriangles;
            public double LongAudioSeconds;
            public bool Constrained; // plateformes à mémoire serrée : les écarts « mémoire » pèsent plus
        }

        private static ImportProfile ProfileFor(string id, Dictionary<string, object> overrides)
        {
            ImportProfile p;
            switch (id)
            {
                case "desktop": p = new ImportProfile { MaxTextureSize = 4096, MaxModelTriangles = 200000, LongAudioSeconds = 20, Constrained = false }; break;
                case "mobile": p = new ImportProfile { MaxTextureSize = 2048, MaxModelTriangles = 50000, LongAudioSeconds = 10, Constrained = true }; break;
                case "web": p = new ImportProfile { MaxTextureSize = 2048, MaxModelTriangles = 50000, LongAudioSeconds = 10, Constrained = true }; break;
                default: throw new ToolError("profileId : « " + id + " » inconnu (desktop, mobile, web)");
            }
            if (overrides != null)
            {
                p.MaxTextureSize = (int)Num(overrides, "maxTextureSize", p.MaxTextureSize);
                p.MaxModelTriangles = (int)Num(overrides, "maxModelTriangles", p.MaxModelTriangles);
                p.LongAudioSeconds = Num(overrides, "longAudioSeconds", p.LongAudioSeconds);
            }
            return p;
        }

        private static int SeverityRank(string severity) { return severity == "error" ? 3 : severity == "warning" ? 2 : 1; }

        private static object ValidateImportSettings(Dictionary<string, object> a)
        {
            string platform = PlatformKey(Args.Str(a, "platform"));
            string defaultProfile = platform == "Standalone" ? "desktop" : platform == "WebGL" ? "web" : "mobile";
            string profileId = Args.Str(a, "profileId", defaultProfile);
            var profile = ProfileFor(profileId, Args.Dict(a, "rules"));
            string strictness = Args.Str(a, "strictness", "standard");
            if (strictness != "lenient" && strictness != "standard" && strictness != "strict") throw new ToolError("strictness : lenient, standard ou strict");
            int minRank = strictness == "lenient" ? 3 : strictness == "standard" ? 2 : 1;
            var kinds = Args.Strings(a, "types");
            if (kinds.Count == 0) kinds.AddRange(new[] { "texture", "model", "audio" });
            foreach (var k in kinds) if (k != "texture" && k != "model" && k != "audio") throw new ToolError("types : « " + k + " » inconnu (texture, model, audio)");
            int maxAssets = Math.Max(10, Math.Min(20000, Args.Int(a, "maxAssets", 5000)));
            int maxViolations = Math.Max(10, Math.Min(1000, Args.Int(a, "limit", 200)));

            var scope = Args.Strings(a, "scope").Select(SceneTools.NormalizeAssetPath).Select(p => p.TrimEnd('/')).ToList();
            if (scope.Count == 0) scope.Add("Assets");
            var paths = new List<string>();
            foreach (var entry in scope)
            {
                if (AssetDatabase.IsValidFolder(entry))
                {
                    var filters = new List<string>();
                    if (kinds.Contains("texture")) filters.Add("t:Texture2D");
                    if (kinds.Contains("model")) filters.Add("t:Model");
                    if (kinds.Contains("audio")) filters.Add("t:AudioClip");
                    foreach (var filter in filters)
                        foreach (var guid in AssetDatabase.FindAssets(filter, new[] { entry }))
                        {
                            string p = AssetDatabase.GUIDToAssetPath(guid);
                            if (p.StartsWith("Assets/", StringComparison.Ordinal) && !paths.Contains(p)) paths.Add(p);
                        }
                }
                else if (File.Exists(Path.Combine(Directory.GetParent(Application.dataPath).FullName, entry))) { if (!paths.Contains(entry)) paths.Add(entry); }
                else throw new ToolError("scope : introuvable « " + entry + " »");
            }
            bool truncated = paths.Count > maxAssets;
            var skipped = new List<object>();
            if (truncated) { skipped.Add(SceneTools.Obj("path", "(" + (paths.Count - maxAssets) + " assets)", "reason", "au-delà du plafond maxAssets=" + maxAssets)); paths = paths.Take(maxAssets).ToList(); }

            var violations = new List<Dictionary<string, object>>();
            var fixes = new List<object>();
            long checkedCount = 0, skippedCount = truncated ? 1 : 0;
            Action<string, string, string, string, object, object, string, string, object, object> add = (path, type, check, setting, actual, expected, severity, message, fixValue, memory) =>
            {
                if (SeverityRank(severity) < minRank) return;
                var v = SceneTools.Obj("path", path, "assetType", type, "check", check, "setting", setting, "actual", actual, "expected", expected, "severity", severity, "message", message);
                if (memory != null) v["estimatedMemoryMB"] = memory;
                violations.Add(v);
                if (fixValue != null) fixes.Add(SceneTools.Obj("path", path, "importer", type == "texture" ? "TextureImporter" : type == "model" ? "ModelImporter" : "AudioImporter", "setting", setting, "value", fixValue, "platform", platform));
            };

            foreach (var path in paths)
            {
                var importer = AssetImporter.GetAtPath(path);
                if (importer is TextureImporter ti && kinds.Contains("texture")) { checkedCount++; CheckTexture(path, ti, platform, profile, add); }
                else if (importer is ModelImporter mi && kinds.Contains("model")) { checkedCount++; CheckModel(path, mi, profile, add); }
                else if (importer is AudioImporter ai && kinds.Contains("audio")) { checkedCount++; CheckAudio(path, ai, platform, profile, add); }
                else { skippedCount++; if (skipped.Count < 50) skipped.Add(SceneTools.Obj("path", path, "reason", "importeur non pris en charge (" + (importer == null ? "aucun" : importer.GetType().Name) + ")")); }
            }

            violations = violations.OrderByDescending(v => SeverityRank((string)v["severity"])).ThenBy(v => (string)v["path"], StringComparer.Ordinal).ToList();
            var byCheck = new Dictionary<string, object>();
            foreach (var v in violations) { string c = (string)v["check"]; byCheck[c] = (byCheck.ContainsKey(c) ? (long)byCheck[c] : 0L) + 1; }
            bool violationsCut = violations.Count > maxViolations;
            return SceneTools.Obj(
                "platform", platform, "profileId", profileId, "strictness", strictness,
                "appliedLimits", SceneTools.Obj("maxTextureSize", (long)profile.MaxTextureSize, "maxModelTriangles", (long)profile.MaxModelTriangles, "longAudioSeconds", profile.LongAudioSeconds),
                "checkedCount", checkedCount, "skippedCount", skippedCount, "skipped", skipped,
                "violationCount", (long)violations.Count, "violations", violations.Take(maxViolations).Cast<object>().ToList(), "violationsTruncated", violationsCut,
                "violationsByCheck", byCheck,
                "errorCount", (long)violations.Count(v => (string)v["severity"] == "error"),
                "suggestedFixes", fixes.Take(maxViolations).ToList(), "passed", !violations.Any(v => (string)v["severity"] == "error"),
                "limitations", new List<object>
                {
                    "Lecture seule : aucune correction n'est appliquée. suggestedFixes décrit chaque changement; l'appliquer est une étape séparée, avec aperçu.",
                    "Les profils sont des seuils par défaut raisonnables, pas des règles propres à votre projet : ajustez-les avec « rules ».",
                    "Les assets au-delà de maxAssets, ou d'un type sans contrôle (vidéos, polices, atlas…), ne sont pas vérifiés."
                });
        }

        private static void CheckTexture(string path, TextureImporter ti, string platform, ImportProfile profile, Action<string, string, string, string, object, object, string, string, object, object> add)
        {
            var overrideSettings = ti.GetPlatformTextureSettings(platform);
            int maxSize = overrideSettings != null && overrideSettings.overridden ? overrideSettings.maxTextureSize : ti.maxTextureSize;
            var loaded = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            object memory = loaded != null ? (object)Mb(UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(loaded)) : null;
            bool ui = ti.textureType == TextureImporterType.Sprite || ti.textureType == TextureImporterType.GUI || ti.textureType == TextureImporterType.Cursor;
            if (maxSize > profile.MaxTextureSize)
                add(path, "texture", "texture_size", "maxTextureSize", (long)maxSize, (long)profile.MaxTextureSize, maxSize > profile.MaxTextureSize * 2 ? "error" : "warning",
                    "Taille maximale " + maxSize + " au-dessus de " + profile.MaxTextureSize + " pour ce profil", (long)profile.MaxTextureSize, memory);
            if (ti.isReadable)
                add(path, "texture", "texture_read_write", "isReadable", true, false, "warning", "Read/Write activé : la texture est gardée deux fois en mémoire", false, memory);
            if (ti.mipmapEnabled && ui)
                add(path, "texture", "texture_mipmaps", "mipmapEnabled", true, false, "warning", "Mipmaps inutiles sur une texture d'interface ou un sprite (≈ +33 % de mémoire)", false, memory);
            if (ti.textureCompression == TextureImporterCompression.Uncompressed && !ui && ti.textureType != TextureImporterType.Lightmap && ti.textureType != TextureImporterType.NormalMap && maxSize >= 512)
                add(path, "texture", "texture_compression", "textureCompression", "Uncompressed", "Compressed", profile.Constrained ? "warning" : "info",
                    "Texture non compressée de " + maxSize + " px : 4 à 8 fois plus de mémoire qu'une version compressée", "Compressed", memory);
            if (ti.streamingMipmaps == false && maxSize >= 2048 && !ui)
                add(path, "texture", "texture_streaming", "streamingMipmaps", false, true, "info", "Grande texture sans streaming de mipmaps", true, memory);
        }

        private static void CheckModel(string path, ModelImporter mi, ImportProfile profile, Action<string, string, string, string, object, object, string, string, object, object> add)
        {
            if (mi.isReadable)
                add(path, "model", "model_read_write", "isReadable", true, false, "warning", "Read/Write activé : le maillage est gardé deux fois en mémoire", false, null);
            if (mi.importCameras || mi.importLights)
                add(path, "model", "model_extra_objects", mi.importCameras ? "importCameras" : "importLights", true, false, "info", "Importe des caméras ou lumières du fichier source, rarement voulues", false, null);
            if (mi.meshCompression == ModelImporterMeshCompression.Off)
                add(path, "model", "model_mesh_compression", "meshCompression", "Off", "Low", "info", "Compression de maillage désactivée", "Low", null);
            if (!mi.optimizeMeshPolygons || !mi.optimizeMeshVertices)
                add(path, "model", "model_mesh_optimization", !mi.optimizeMeshPolygons ? "optimizeMeshPolygons" : "optimizeMeshVertices", false, true, "info", "Optimisation de l'ordre des polygones ou sommets désactivée", true, null);
            if (!mi.useFileScale && Math.Abs(mi.globalScale - 1f) > 0.0001f)
                add(path, "model", "model_scale", "globalScale", Round(mi.globalScale, 4), 1.0, "info", "Échelle globale différente de 1 : peut cacher une différence d'unités du fichier source", null, null);
            long triangles = 0;
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(path)) { var mesh = asset as Mesh; if (mesh != null) triangles += MeshTriangles(mesh); }
            if (triangles > profile.MaxModelTriangles)
                add(path, "model", "model_triangles", "triangles", triangles, (long)profile.MaxModelTriangles, triangles > profile.MaxModelTriangles * 2L ? "error" : "warning",
                    "Modèle de " + triangles + " triangles au-dessus de " + profile.MaxModelTriangles + " pour ce profil", null, null);
        }

        private static void CheckAudio(string path, AudioImporter ai, string platform, ImportProfile profile, Action<string, string, string, string, object, object, string, string, object, object> add)
        {
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            if (clip == null) return;
            var settings = ai.ContainsSampleSettingsOverride(platform) ? ai.GetOverrideSampleSettings(platform) : ai.defaultSampleSettings;
            double length = clip.length;
            double decompressedMb = Mb((long)clip.samples * clip.channels * 2);
            if (length >= profile.LongAudioSeconds && settings.loadType == AudioClipLoadType.DecompressOnLoad)
                add(path, "audio", "audio_long_decompress", "loadType", "DecompressOnLoad", "Streaming", decompressedMb > 20 ? "error" : "warning",
                    "Clip de " + Round(length, 1) + " s décompressé au chargement (≈ " + decompressedMb + " Mo en mémoire)", "Streaming", decompressedMb);
            if (length > 1.0 && settings.compressionFormat == AudioCompressionFormat.PCM)
                add(path, "audio", "audio_pcm", "compressionFormat", "PCM", "Vorbis", profile.Constrained ? "warning" : "info",
                    "Clip de " + Round(length, 1) + " s non compressé (PCM)", "Vorbis", decompressedMb);
            if (length < 1.0 && settings.loadType == AudioClipLoadType.Streaming)
                add(path, "audio", "audio_short_streaming", "loadType", "Streaming", "DecompressOnLoad", "info", "Clip très court lu en streaming : le coût de lecture dépasse celui de la mémoire", "DecompressOnLoad", null);
            if (profile.Constrained && !ai.forceToMono && clip.channels > 1 && length >= 3.0)
                add(path, "audio", "audio_stereo", "forceToMono", false, true, "info", "Clip stéréo sur plateforme à mémoire serrée : à mettre en mono s'il est positionné dans l'espace", true, null);
        }

        // ------------------------------------------------------------------ validate_build_readiness

        private static readonly string[] BuildChecks = { "compilation", "scenes", "platform", "player_settings", "references", "import_settings" };
        private static readonly string[] DefaultBuildChecks = { "compilation", "scenes", "platform", "player_settings", "references" };

        private static object ValidateBuildReadiness(Dictionary<string, object> a)
        {
            string platformName = PlatformKey(Args.Str(a, "targetPlatform"));
            var target = TargetFor(platformName);
            string profile = Args.Str(a, "buildProfile", "release");
            if (profile != "release" && profile != "development") throw new ToolError("buildProfile : release ou development");
            var required = Args.Strings(a, "requiredScenes");
            var checks = Args.Strings(a, "requiredChecks");
            if (checks.Count == 0) checks.AddRange(DefaultBuildChecks);
            foreach (var c in checks) if (!BuildChecks.Contains(c)) throw new ToolError("requiredChecks : « " + c + " » inconnu (" + string.Join(", ", BuildChecks) + ")");

            var blockers = new List<object>(); var warnings = new List<object>(); var checksRun = new List<object>();
            Func<string, string, string, string, object> issue = (check, code, message, path) => path == null
                ? SceneTools.Obj("check", check, "code", code, "message", message) : SceneTools.Obj("check", check, "code", code, "message", message, "path", path);
            var limitations = new List<object>
            {
                "« ready » signifie que les contrôles demandés ont passé. Il ne garantit ni l'absence de bugs ni la réussite du build.",
                "Les erreurs de compilation ne sont pas listées ici (voir get_compilation_errors) : seul leur état global est lu.",
                "Seuls les fichiers sérialisés en texte sont analysés pour les références; les scènes binaires sont signalées comme non analysées."
            };

            foreach (var check in checks.Distinct())
            {
                int blockersBefore = blockers.Count, warningsBefore = warnings.Count;
                string status = "passed"; string detail = null;
                var clock = Stopwatch.StartNew();
                try
                {
                    switch (check)
                    {
                        case "compilation":
                            if (EditorApplication.isCompiling) blockers.Add(issue(check, "COMPILING", "Une compilation est en cours : attendez sa fin avant de construire", null));
                            if (EditorUtility.scriptCompilationFailed) blockers.Add(issue(check, "COMPILATION_FAILED", "Des erreurs de compilation bloquent le build", null));
                            if (EditorApplication.isUpdating) warnings.Add(issue(check, "ASSETS_UPDATING", "L'éditeur importe encore des assets", null));
                            break;
                        case "scenes": detail = CheckBuildScenes(required, blockers, warnings, issue); break;
                        case "platform": CheckPlatform(target, platformName, blockers, warnings, issue); break;
                        case "player_settings": CheckPlayerSettings(target, profile, blockers, warnings, issue); break;
                        case "references": detail = CheckReferences(blockers, warnings, issue); break;
                        case "import_settings":
                            var import = (Dictionary<string, object>)ValidateImportSettings(SceneTools.Obj("platform", platformName, "strictness", "lenient"));
                            foreach (var v in (List<object>)import["violations"])
                            {
                                var vd = (Dictionary<string, object>)v;
                                warnings.Add(issue(check, ((string)vd["check"]).ToUpperInvariant(), (string)vd["message"], (string)vd["path"]));
                            }
                            detail = import["checkedCount"] + " assets contrôlés";
                            break;
                    }
                }
                catch (Exception ex)
                {
                    status = "unavailable";
                    detail = "le contrôle n'a pas pu s'exécuter : " + ex.Message;
                }
                clock.Stop();
                if (status != "unavailable") status = blockers.Count > blockersBefore ? "failed" : warnings.Count > warningsBefore ? "warning" : "passed";
                checksRun.Add(SceneTools.Obj("name", check, "status", status, "durationMs", (long)clock.ElapsedMilliseconds, "detail", detail));
            }

            bool unavailable = checksRun.Cast<Dictionary<string, object>>().Any(c => (string)c["status"] == "unavailable");
            return SceneTools.Obj(
                "ready", blockers.Count == 0 && !unavailable, "buildProfile", profile, "targetPlatform", platformName, "buildTarget", target.ToString(),
                "blockers", blockers, "warnings", warnings, "checksRun", checksRun,
                "unverified", checksRun.Cast<Dictionary<string, object>>().Where(c => (string)c["status"] == "unavailable").Select(c => c["name"]).ToList(),
                "limitations", limitations);
        }

        private static string CheckBuildScenes(List<string> required, List<object> blockers, List<object> warnings, Func<string, string, string, string, object> issue)
        {
            var scenes = EditorBuildSettings.scenes;
            if (scenes.Length == 0) blockers.Add(issue("scenes", "NO_BUILD_SCENES", "Aucune scène dans les Build Settings", null));
            else if (!scenes.Any(s => s.enabled)) blockers.Add(issue("scenes", "NO_ENABLED_SCENES", "Toutes les scènes des Build Settings sont désactivées", null));
            string root = Directory.GetParent(Application.dataPath).FullName;
            var seen = new HashSet<string>();
            foreach (var scene in scenes)
            {
                if (!seen.Add(scene.path)) warnings.Add(issue("scenes", "DUPLICATE_SCENE", "Scène présente plusieurs fois dans les Build Settings", scene.path));
                if (scene.enabled && !File.Exists(Path.Combine(root, scene.path))) blockers.Add(issue("scenes", "SCENE_FILE_MISSING", "Scène activée mais fichier introuvable", scene.path));
            }
            foreach (var name in required)
            {
                var wanted = SceneTools.NormalizeAssetPath(name);
                var match = scenes.FirstOrDefault(s => s.path == wanted || Path.GetFileNameWithoutExtension(s.path) == name);
                if (match == null) blockers.Add(issue("scenes", "REQUIRED_SCENE_MISSING", "Scène requise absente des Build Settings", name));
                else if (!match.enabled) blockers.Add(issue("scenes", "REQUIRED_SCENE_DISABLED", "Scène requise présente mais désactivée", match.path));
            }
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var open = SceneManager.GetSceneAt(i);
                if (open.isDirty) warnings.Add(issue("scenes", "UNSAVED_SCENE", "Scène ouverte avec des modifications non enregistrées : le build utilisera la version du disque", string.IsNullOrEmpty(open.path) ? open.name : open.path));
            }
            return scenes.Count(s => s.enabled) + " scène(s) activée(s)";
        }

        private static void CheckPlatform(BuildTarget target, string platformName, List<object> blockers, List<object> warnings, Func<string, string, string, string, object> issue)
        {
            var group = BuildPipeline.GetBuildTargetGroup(target);
            if (!BuildPipeline.IsBuildTargetSupported(group, target))
                blockers.Add(issue("platform", "PLATFORM_MODULE_MISSING", "Le module de build " + target + " n'est pas installé dans cet éditeur", null));
            if (EditorUserBuildSettings.activeBuildTarget != target && PlatformOf(EditorUserBuildSettings.activeBuildTarget) != platformName)
                warnings.Add(issue("platform", "PLATFORM_NOT_ACTIVE", "La plateforme active est " + EditorUserBuildSettings.activeBuildTarget + " : le changement vers " + target + " relancera un long réimport", null));
        }

        private static void CheckPlayerSettings(BuildTarget target, string profile, List<object> blockers, List<object> warnings, Func<string, string, string, string, object> issue)
        {
            bool release = profile == "release";
            if (string.IsNullOrWhiteSpace(PlayerSettings.productName)) blockers.Add(issue("player_settings", "PRODUCT_NAME_EMPTY", "Le nom du produit est vide", null));
            if (release && PlayerSettings.companyName == "DefaultCompany") warnings.Add(issue("player_settings", "DEFAULT_COMPANY", "Nom de société par défaut (DefaultCompany)", null));
            if (string.IsNullOrWhiteSpace(PlayerSettings.bundleVersion)) blockers.Add(issue("player_settings", "VERSION_EMPTY", "La version du produit est vide", null));
            if (release && EditorUserBuildSettings.development) warnings.Add(issue("player_settings", "DEVELOPMENT_BUILD_ON", "« Development Build » est activé alors que le profil est release", null));
            if (!release && !EditorUserBuildSettings.development) warnings.Add(issue("player_settings", "DEVELOPMENT_BUILD_OFF", "« Development Build » est désactivé : pas de profilage ni de débogage dans le build", null));
            var group = BuildPipeline.GetBuildTargetGroup(target);
            if (target == BuildTarget.Android || target == BuildTarget.iOS)
            {
                string id = PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.FromBuildTargetGroup(group));
                if (string.IsNullOrWhiteSpace(id) || !System.Text.RegularExpressions.Regex.IsMatch(id, @"^[A-Za-z][A-Za-z0-9_]*(\.[A-Za-z][A-Za-z0-9_]*)+$"))
                    blockers.Add(issue("player_settings", "BAD_APPLICATION_ID", "Identifiant d'application invalide (« " + id + " »), format attendu com.societe.produit", null));
                else if (release && id.IndexOf("DefaultCompany", StringComparison.OrdinalIgnoreCase) >= 0)
                    warnings.Add(issue("player_settings", "DEFAULT_APPLICATION_ID", "Identifiant d'application par défaut (« " + id + " »)", null));
            }
            if (target == BuildTarget.Android && release && !PlayerSettings.Android.useCustomKeystore)
                warnings.Add(issue("player_settings", "DEBUG_KEYSTORE", "Aucun keystore personnalisé : le build sera signé avec la clé de débogage", null));
        }

        private static string CheckReferences(List<object> blockers, List<object> warnings, Func<string, string, string, string, object> issue)
        {
            var textExtensions = new HashSet<string>(new[] { ".unity", ".prefab", ".mat", ".asset", ".controller", ".anim", ".overrideController" }, StringComparer.OrdinalIgnoreCase);
            var scenePaths = EditorBuildSettings.scenes.Where(s => s.enabled && File.Exists(Path.Combine(Directory.GetParent(Application.dataPath).FullName, s.path))).Select(s => s.path).ToList();
            if (scenePaths.Count == 0) return "aucune scène activée à analyser";
            var files = new HashSet<string>(scenePaths);
            foreach (var scene in scenePaths)
                foreach (var dep in AssetDatabase.GetDependencies(scene, true))
                    if (dep.StartsWith("Assets/", StringComparison.Ordinal) && textExtensions.Contains(Path.GetExtension(dep))) files.Add(dep);
            var report = (Dictionary<string, object>)MCPAssetTools.FindBrokenReferences(SceneTools.Obj("assetPaths", files.Cast<object>().ToList(), "autoSuggest", false, "maxFiles", 5000L));
            int missingScripts = 0;
            foreach (var item in (List<object>)report["brokenReferences"])
            {
                var broken = (Dictionary<string, object>)item;
                bool script = (string)broken["property"] == "m_Script";
                if (script) missingScripts++;
                warnings.Add(issue("references", script ? "MISSING_SCRIPT" : "BROKEN_REFERENCE",
                    (script ? "Script introuvable" : "Référence vers un asset absent") + " (propriété « " + broken["property"] + " », GUID " + broken["missingGuid"] + ")", (string)broken["file"]));
            }
            var completeness = (Dictionary<string, object>)report["scanCompleteness"];
            int skippedFiles = ((List<object>)completeness["skippedFiles"]).Count;
            return completeness["scannedFiles"] + " fichiers analysés" + (skippedFiles > 0 ? ", " + skippedFiles + " non analysés (binaires)" : "") + (missingScripts > 0 ? ", " + missingScripts + " script(s) manquant(s)" : "");
        }
    }
}
