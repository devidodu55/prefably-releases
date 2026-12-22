using UnityEditor;
using UnityEngine;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Prefably
{
    // Outils MCP « résultat visuel » (Document « nouveaux axes », axe C). Deux outils, tous deux déterministes :
    //  - capture_view : rend la scène depuis une caméra REPRODUCTIBLE (position, cible, champ de vision ; jamais la vue
    //    de l'utilisateur), mesure ce qui peut l'être par le code (objet dans le cadre, caché par un collider, image vide)
    //    et enregistre l'image pour la comparer plus tard ;
    //  - compare_visual_versions : compare deux captures de même taille, avec des zones « changement attendu » et des
    //    zones ignorées, et sépare ce qui a changé comme prévu de ce qui n'aurait pas dû changer.
    // Les critères qui ne se mesurent pas (composition, lisibilité) sont jugés plus haut, par un modèle de vision, sur
    // l'image renvoyée en base64 (JPEG réduit) ; ici rien n'est interprété.
    // Convention : toutes les coordonnées d'image sont normalisées 0..1, origine EN HAUT À GAUCHE.
    public static class MCPVisualTools
    {
        [InitializeOnLoadMethod]
        private static void RegisterTools()
        {
            MCPRegistry.RegisterTool("capture_view", "Capture une vue reproductible et mesure sa visibilité", "visual", "{}",
                (args, cb) => MCPSceneTools.Run(cb, () => CaptureView(Args.Of(args))));
            MCPRegistry.RegisterTool("compare_visual_versions", "Compare deux captures", "visual", "{}",
                (args, cb) => MCPSceneTools.Run(cb, () => CompareCaptures(Args.Of(args))));
        }

        private static float Num(Dictionary<string, object> d, string key, float fallback)
        {
            if (d == null || !d.TryGetValue(key, out var v) || v == null) return fallback;
            if (v is long l) return l;
            if (v is double x) return (float)x;
            return float.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out float f) ? f : fallback;
        }

        private static Vector3? Vec(Dictionary<string, object> a, string key)
        {
            var d = Args.Dict(a, key);
            return d == null ? (Vector3?)null : new Vector3(Num(d, "x", 0), Num(d, "y", 0), Num(d, "z", 0));
        }

        private static string CapturePath(string id) { return SceneTools.StoreFile("captures", id).Replace(".json", ".png"); }

        // ------------------------------------------------------------------ capture_view

        private sealed class Target
        {
            public GameObject Object;
            public string Id;
            public string Path;
        }

        private static object CaptureView(Dictionary<string, object> a)
        {
            int width = Math.Max(64, Math.Min(1920, Args.Int(a, "width", 640)));
            int height = Math.Max(64, Math.Min(1080, Args.Int(a, "height", 360)));
            bool inline = Args.Bool(a, "inline");
            int quality = Math.Max(30, Math.Min(95, Args.Int(a, "jpegQuality", 70)));
            var targets = Args.Strings(a, "targets").Select(SceneTools.ResolveId).Where(go => go != null).Distinct()
                .Select(go => new Target { Object = go, Id = SceneTools.IdOf(go), Path = SceneTools.PathOf(go.transform) }).ToList();
            var missing = Args.Strings(a, "targets").Where(id => SceneTools.ResolveId(id) == null).ToList();
            bool frame = Args.Bool(a, "frameTargets");
            Physics.SyncTransforms();

            Color background = new Color(0.1f, 0.1f, 0.1f, 1f);
            string bgText = Args.Str(a, "background");
            if (bgText.Length > 0 && !ColorUtility.TryParseHtmlString(bgText, out background)) throw new ToolError("background : couleur invalide « " + bgText + " » (#RRGGBB)");
            background.a = 1f;

            var cameraObject = new GameObject("ASH_CaptureCamera") { hideFlags = HideFlags.HideAndDontSave };
            GameObject lightObject = null;
            RenderTexture rt = null;
            Texture2D texture = null;
            try
            {
                var cam = cameraObject.AddComponent<Camera>();
                cam.enabled = false;
                string cameraPath = Args.Str(a, "cameraPath");
                if (cameraPath.Length > 0)
                {
                    var sourceObject = SceneTools.FindByPath(cameraPath);
                    var source = sourceObject != null ? sourceObject.GetComponent<Camera>() : null;
                    if (source == null) throw new ToolError("cameraPath : aucune caméra à « " + cameraPath + " »");
                    cam.CopyFrom(source);
                    cam.enabled = false;
                    cam.targetTexture = null;
                    cameraObject.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
                }
                else
                {
                    cam.fieldOfView = Math.Max(5f, Math.Min(120f, Num(a, "fov", 60f)));
                    cam.orthographic = Args.Bool(a, "orthographic");
                    if (cam.orthographic) cam.orthographicSize = Math.Max(0.1f, Num(a, "orthoSize", 5f));
                    var position = Vec(a, "position") ?? new Vector3(0, 5, -10);
                    var lookAt = Vec(a, "lookAt") ?? Vector3.zero;
                    if (frame && targets.Count > 0)
                    {
                        Bounds? all = null;
                        foreach (var t in targets)
                        {
                            var m = MCPSpatialTools.Measure(t.Object, true);
                            if (m == null) continue;
                            if (all == null) all = m.Bounds; else { var b = all.Value; b.Encapsulate(m.Bounds); all = b; }
                        }
                        if (all != null)
                        {
                            float radius = Math.Max(0.5f, all.Value.extents.magnitude);
                            float distance = radius / Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.2f;
                            lookAt = all.Value.center;
                            position = lookAt + new Vector3(0.5f, 0.45f, -1f).normalized * distance;
                        }
                    }
                    cameraObject.transform.position = position;
                    cameraObject.transform.LookAt(lookAt);
                }
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = background;
                cam.nearClipPlane = 0.05f;
                cam.farClipPlane = Math.Max(cam.farClipPlane, 200f);

                // Sans aucune lumière, les matériaux éclairés sortent noirs : une lumière temporaire est ajoutée et signalée.
                bool temporaryLight = false;
                if (!UnityApiCompat.FindAll<Light>().Any(l => l.enabled && l.gameObject.activeInHierarchy))
                {
                    lightObject = new GameObject("ASH_CaptureLight") { hideFlags = HideFlags.HideAndDontSave };
                    var light = lightObject.AddComponent<Light>();
                    light.type = LightType.Directional;
                    light.intensity = 1.1f;
                    lightObject.transform.rotation = Quaternion.Euler(50, -30, 0);
                    temporaryLight = true;
                }

                rt = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
                cam.targetTexture = rt;
                cam.Render();
                var previous = RenderTexture.active;
                RenderTexture.active = rt;
                texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
                texture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                texture.Apply();
                RenderTexture.active = previous;
                cam.targetTexture = null;

                var stats = ImageStats(texture.GetPixels32(), background);
                string id = SceneTools.NewStoreId("cap");
                File.WriteAllBytes(CapturePath(id), texture.EncodeToPNG());
                PruneCaptures(40);

                var result = SceneTools.Obj(
                    "captureId", id, "width", (long)width, "height", (long)height, "imageStats", stats,
                    "camera", SceneTools.Obj("position", SceneTools.Vec3(cameraObject.transform.position), "rotation", SceneTools.Vec3(cameraObject.transform.eulerAngles),
                        "fieldOfView", cam.orthographic ? (object)null : cam.fieldOfView, "orthographic", cam.orthographic),
                    "usedTemporaryLight", temporaryLight,
                    "visibility", targets.Select(t => (object)Visibility(cam, t)).ToList(),
                    "unknownTargets", missing.Cast<object>().ToList(),
                    "limitations", new List<object>
                    {
                        "Visibilité : cadre par boîte englobante; caché = rayons contre les colliders (un obstacle sans collider n'est pas vu).",
                        "Une lumière temporaire est ajoutée si la scène n'en a aucune."
                    });
                if (inline)
                {
                    // JPEG réduit : la capture voyage dans l'historique du workflow, elle doit rester légère.
                    var jpeg = EncodeSmall(texture, quality, 150000, out int jw, out int jh);
                    result["imageBase64"] = Convert.ToBase64String(jpeg);
                    result["mimeType"] = "image/jpeg";
                    result["inlineSize"] = SceneTools.Obj("width", (long)jw, "height", (long)jh, "bytes", (long)jpeg.Length);
                }
                return result;
            }
            finally
            {
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
                if (texture != null) UnityEngine.Object.DestroyImmediate(texture);
                if (lightObject != null) UnityEngine.Object.DestroyImmediate(lightObject);
                UnityEngine.Object.DestroyImmediate(cameraObject);
            }
        }

        private static byte[] EncodeSmall(Texture2D source, int quality, int maxBytes, out int width, out int height)
        {
            width = source.width; height = source.height;
            var bytes = source.EncodeToJPG(quality);
            int[] longSides = { 640, 480, 384, 256 };
            foreach (int side in longSides)
            {
                if (bytes.Length <= maxBytes) break;
                float ratio = (float)side / Math.Max(source.width, source.height);
                if (ratio >= 1f) continue;
                int w = Math.Max(32, Mathf.RoundToInt(source.width * ratio)), h = Math.Max(32, Mathf.RoundToInt(source.height * ratio));
                var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
                var previous = RenderTexture.active;
                Graphics.Blit(source, rt);
                RenderTexture.active = rt;
                var small = new Texture2D(w, h, TextureFormat.RGB24, false);
                small.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                small.Apply();
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(rt);
                bytes = small.EncodeToJPG(quality);
                UnityEngine.Object.DestroyImmediate(small);
                width = w; height = h;
            }
            return bytes;
        }

        private static object ImageStats(Color32[] pixels, Color background)
        {
            double sum = 0, sumSq = 0;
            long near = 0;
            Color32 bg = background;
            foreach (var p in pixels)
            {
                double lum = (0.2126 * p.r + 0.7152 * p.g + 0.0722 * p.b) / 255.0;
                sum += lum; sumSq += lum * lum;
                if (Math.Abs(p.r - bg.r) <= 2 && Math.Abs(p.g - bg.g) <= 2 && Math.Abs(p.b - bg.b) <= 2) near++;
            }
            double n = Math.Max(1, pixels.Length);
            double mean = sum / n;
            double std = Math.Sqrt(Math.Max(0, sumSq / n - mean * mean));
            return SceneTools.Obj("meanLuminance", Math.Round(mean, 4), "luminanceStdDev", Math.Round(std, 4),
                "backgroundFraction", Math.Round(near / n, 4), "isBlank", std < 0.004);
        }

        private static Dictionary<string, object> Visibility(Camera cam, Target t)
        {
            var info = SceneTools.Obj("id", t.Id, "path", t.Path);
            var m = MCPSpatialTools.Measure(t.Object, true);
            if (m == null)
            {
                info["visibility"] = "unknown"; info["reason"] = "ni Renderer ni Collider : aucun volume à projeter";
                return info;
            }
            var planes = GeometryUtility.CalculateFrustumPlanes(cam);
            bool inFrustum = GeometryUtility.TestPlanesAABB(planes, m.Bounds);
            info["inFrustum"] = inFrustum;
            var corners = new List<Vector3>();
            var min = m.Bounds.min; var max = m.Bounds.max;
            for (int i = 0; i < 8; i++) corners.Add(new Vector3((i & 1) == 0 ? min.x : max.x, (i & 2) == 0 ? min.y : max.y, (i & 4) == 0 ? min.z : max.z));
            var projected = corners.Select(c => cam.WorldToViewportPoint(c)).Where(v => v.z > 0).ToList();
            if (!inFrustum || projected.Count == 0)
            {
                info["visibility"] = "outside"; info["visibleFraction"] = 0.0; info["screenCoverage"] = 0.0;
                return info;
            }
            float x0 = projected.Min(v => v.x), x1 = projected.Max(v => v.x), y0 = projected.Min(v => v.y), y1 = projected.Max(v => v.y);
            float fullArea = Math.Max(1e-6f, (x1 - x0) * (y1 - y0));
            float cx0 = Mathf.Clamp01(x0), cx1 = Mathf.Clamp01(x1), cy0 = Mathf.Clamp01(y0), cy1 = Mathf.Clamp01(y1);
            float visibleArea = Math.Max(0f, (cx1 - cx0) * (cy1 - cy0));
            // origine en haut à gauche
            info["screenRect"] = SceneTools.Obj("x", cx0, "y", 1f - cy1, "width", cx1 - cx0, "height", cy1 - cy0);
            info["screenCoverage"] = Math.Round(visibleArea, 4);
            info["clippedByFrame"] = visibleArea / fullArea < 0.7f;

            // Occlusion : 5 points de la boîte, un rayon de la caméra vers chacun.
            bool anyCollider = UnityApiCompat.FindAll<Collider>().Length > 0;
            if (!anyCollider)
            {
                info["visibility"] = "unknown"; info["reason"] = "aucun collider dans la scène : l'occlusion ne peut pas être vérifiée";
                info["visibleFraction"] = null;
                return info;
            }
            var origin = cam.transform.position;
            var c0 = m.Bounds.center; var ext = m.Bounds.extents;
            var right = cam.transform.right; var up = cam.transform.up;
            var points = new[] { c0, c0 + right * ext.x * 0.6f, c0 - right * ext.x * 0.6f, c0 + up * ext.y * 0.6f, c0 - up * ext.y * 0.6f };
            int clear = 0;
            string blocker = null;
            foreach (var point in points)
            {
                var dir = point - origin;
                float dist = dir.magnitude;
                var hits = Physics.RaycastAll(origin, dir.normalized, dist, ~0, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance);
                bool blocked = false;
                foreach (var h in hits)
                {
                    if (h.collider.transform.IsChildOf(t.Object.transform) || t.Object.transform.IsChildOf(h.collider.transform)) break;
                    blocked = true;
                    if (blocker == null) blocker = SceneTools.PathOf(h.collider.transform);
                    break;
                }
                if (!blocked) clear++;
            }
            float fraction = clear / (float)points.Length;
            info["visibleFraction"] = Math.Round(fraction, 3);
            info["visibility"] = fraction >= 0.8f ? "visible" : fraction >= 0.2f ? "partially" : "occluded";
            if (fraction < 0.8f && blocker != null) info["occludedBy"] = blocker;
            return info;
        }

        private static void PruneCaptures(int keep)
        {
            var files = new DirectoryInfo(SceneTools.StoreDirectory("captures")).GetFiles("*.png").OrderByDescending(f => f.LastWriteTimeUtc).ToList();
            for (int i = keep; i < files.Count; i++) { try { files[i].Delete(); } catch (IOException) { } }
        }

        // ------------------------------------------------------------------ compare_visual_versions

        private struct Region { public float X, Y, W, H; public bool Contains(float px, float py) { return px >= X && px < X + W && py >= Y && py < Y + H; } }

        private static List<Region> Regions(Dictionary<string, object> a, string key)
        {
            var list = new List<Region>();
            if (a.TryGetValue(key, out var raw) && raw is System.Collections.IList items)
                foreach (var item in items)
                {
                    var d = item as Dictionary<string, object>;
                    if (d == null) continue;
                    list.Add(new Region { X = Num(d, "x", 0), Y = Num(d, "y", 0), W = Num(d, "width", 0), H = Num(d, "height", 0) });
                }
            return list;
        }

        private static Texture2D LoadCapture(string id)
        {
            if (id.Length == 0) throw new ToolError("baselineId et currentId sont requis (captureId renvoyé par capture_view)");
            string path = CapturePath(id);
            if (!File.Exists(path)) throw new ToolError("Capture introuvable : " + id + " (les 40 dernières sont conservées)");
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!tex.LoadImage(File.ReadAllBytes(path))) { UnityEngine.Object.DestroyImmediate(tex); throw new ToolError("Capture illisible : " + id); }
            return tex;
        }

        private static object CompareCaptures(Dictionary<string, object> a)
        {
            Texture2D baseline = LoadCapture(Args.Str(a, "baselineId"));
            Texture2D current = null;
            try
            {
                current = LoadCapture(Args.Str(a, "currentId"));
                if (baseline.width != current.width || baseline.height != current.height)
                    throw new ToolError("Les captures n'ont pas la même taille (" + baseline.width + "x" + baseline.height + " et " + current.width + "x" + current.height + ") : reprendre avec la même caméra et la même résolution");
                int w = baseline.width, h = baseline.height;
                int threshold = Math.Max(1, Math.Min(255, Args.Int(a, "threshold", 24)));
                int grid = Math.Max(2, Math.Min(32, Args.Int(a, "gridSize", 8)));
                float maxUnexpected = Num(a, "maxUnexpectedFraction", 0.01f);
                float minExpected = Num(a, "minExpectedChange", 0.02f);
                var expected = Regions(a, "expectedRegions");
                var ignored = Regions(a, "ignoreRegions");
                var pb = baseline.GetPixels32(); var pc = current.GetPixels32();

                long considered = 0, changed = 0, unexpectedChanged = 0;
                double deltaSum = 0;
                var cellConsidered = new long[grid, grid]; var cellUnexpected = new long[grid, grid]; var cellChanged = new long[grid, grid];
                var expectedChanged = new long[expected.Count]; var expectedTotal = new long[expected.Count];
                int minX = w, minY = h, maxX = -1, maxY = -1;
                for (int yb = 0; yb < h; yb++)
                {
                    int yTop = h - 1 - yb; // origine en haut à gauche
                    float ny = (yTop + 0.5f) / h;
                    for (int x = 0; x < w; x++)
                    {
                        float nx = (x + 0.5f) / w;
                        if (ignored.Any(r => r.Contains(nx, ny))) continue;
                        var p = pb[yb * w + x]; var q = pc[yb * w + x];
                        int delta = Math.Max(Math.Abs(p.r - q.r), Math.Max(Math.Abs(p.g - q.g), Math.Abs(p.b - q.b)));
                        int gx = Math.Min(grid - 1, (int)(nx * grid)), gy = Math.Min(grid - 1, (int)(ny * grid));
                        considered++; cellConsidered[gx, gy]++; deltaSum += delta;
                        bool inExpected = false;
                        for (int i = 0; i < expected.Count; i++)
                            if (expected[i].Contains(nx, ny)) { inExpected = true; expectedTotal[i]++; if (delta > threshold) expectedChanged[i]++; }
                        if (delta <= threshold) continue;
                        changed++; cellChanged[gx, gy]++;
                        if (x < minX) minX = x; if (x > maxX) maxX = x; if (yTop < minY) minY = yTop; if (yTop > maxY) maxY = yTop;
                        if (!inExpected) { unexpectedChanged++; cellUnexpected[gx, gy]++; }
                    }
                }
                double n = Math.Max(1, considered);
                var rows = new List<object>();
                var unexpectedCells = new List<object>();
                for (int gy = 0; gy < grid; gy++)
                {
                    var row = new List<object>();
                    for (int gx = 0; gx < grid; gx++)
                    {
                        double frac = cellConsidered[gx, gy] == 0 ? 0 : cellChanged[gx, gy] / (double)cellConsidered[gx, gy];
                        row.Add(Math.Round(frac, 3));
                        double unexpectedFrac = cellConsidered[gx, gy] == 0 ? 0 : cellUnexpected[gx, gy] / (double)cellConsidered[gx, gy];
                        if (unexpectedFrac > 0.1)
                            unexpectedCells.Add(SceneTools.Obj("x", gx / (double)grid, "y", gy / (double)grid, "width", 1.0 / grid, "height", 1.0 / grid, "changedFraction", Math.Round(unexpectedFrac, 3)));
                    }
                    rows.Add(row);
                }
                var observed = new List<object>();
                for (int i = 0; i < expected.Count; i++)
                {
                    double frac = expectedTotal[i] == 0 ? 0 : expectedChanged[i] / (double)expectedTotal[i];
                    observed.Add(SceneTools.Obj("region", SceneTools.Obj("x", expected[i].X, "y", expected[i].Y, "width", expected[i].W, "height", expected[i].H),
                        "changedFraction", Math.Round(frac, 4), "observed", frac >= minExpected));
                }
                double unexpectedFraction = unexpectedChanged / n;
                return SceneTools.Obj(
                    "identical", changed == 0, "changedFraction", Math.Round(changed / n, 5), "meanDelta", Math.Round(deltaSum / n / 255.0, 5),
                    "unexpectedFraction", Math.Round(unexpectedFraction, 5), "unexpectedChanges", unexpectedFraction > maxUnexpected,
                    "expectedChangesObserved", observed, "unexpectedCells", unexpectedCells, "grid", rows,
                    "changedBox", changed == 0 ? null : (object)SceneTools.Obj("x", minX / (double)w, "y", minY / (double)h, "width", (maxX - minX + 1) / (double)w, "height", (maxY - minY + 1) / (double)h),
                    "pixelsCompared", considered, "threshold", (long)threshold,
                    "limitations", new List<object>
                    {
                        "Comparaison pixel à pixel : sensible à la lumière et à la caméra. Garder la même caméra, la même résolution et la même scène d'éclairage.",
                        "Un changement de pixels n'est pas un jugement : décider si c'est un défaut demande un critère explicite."
                    });
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(baseline);
                if (current != null) UnityEngine.Object.DestroyImmediate(current);
            }
        }
    }
}
