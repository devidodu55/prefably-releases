using UnityEditor;
using UnityEngine;
using UnityEditor.SceneManagement;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Prefably
{
    // Outils MCP « spatial » (Document « nouveaux axes », axe B) : mesurer les volumes, valider des règles
    // de disposition et chercher une position valide. Tout est déterministe (boîtes englobantes, un seul
    // lancer de rayon pour « posé sur une surface ») : aucun seuil n'est laissé à un prompt IA.
    // Une règle qui ne peut pas être évaluée est « unknown », jamais « passed ».
    public static class MCPSpatialTools
    {
        [InitializeOnLoadMethod]
        private static void RegisterTools()
        {
            MCPRegistry.RegisterTool("inspect_spatial_bounds", "Mesure les volumes occupés par des objets", "inspection", "{}",
                (args, cb) => MCPSceneTools.Run(cb, () => InspectBounds(Args.Of(args))));
            MCPRegistry.RegisterTool("validate_spatial_layout", "Valide des règles de disposition spatiale", "inspection", "{}",
                (args, cb) => MCPSceneTools.Run(cb, () => ValidateLayout(Args.Of(args))));
            MCPRegistry.RegisterTool("find_valid_placement", "Cherche des positions respectant des contraintes", "scenes", "{}",
                (args, cb) => MCPSceneTools.Run(cb, () => FindPlacement(Args.Of(args))));
        }

        // ------------------------------------------------------------------ mesures

        internal sealed class Measured
        {
            public GameObject Object;
            public string Id;
            public string Path;
            public Bounds Bounds;
            public bool HasRenderer;
            public bool HasCollider;
            public List<string> Colliders = new List<string>();
        }

        internal static Measured Measure(GameObject go, bool includeChildren)
        {
            var renderers = includeChildren ? go.GetComponentsInChildren<Renderer>() : go.GetComponents<Renderer>();
            var colliders = includeChildren ? go.GetComponentsInChildren<Collider>() : go.GetComponents<Collider>();
            var m = new Measured { Object = go, Id = SceneTools.IdOf(go), Path = SceneTools.PathOf(go.transform), HasRenderer = renderers.Length > 0, HasCollider = colliders.Length > 0 };
            bool any = false;
            foreach (var r in renderers) { if (!any) { m.Bounds = r.bounds; any = true; } else m.Bounds.Encapsulate(r.bounds); }
            foreach (var c in colliders)
            {
                if (!any) { m.Bounds = c.bounds; any = true; } else m.Bounds.Encapsulate(c.bounds);
                m.Colliders.Add(c.GetType().Name);
            }
            return any ? m : null;
        }

        private static Dictionary<string, object> BoundsJson(Bounds b)
        {
            return SceneTools.Obj("center", SceneTools.Vec3(b.center), "size", SceneTools.Vec3(b.size), "min", SceneTools.Vec3(b.min), "max", SceneTools.Vec3(b.max));
        }

        private static float Num(Dictionary<string, object> d, string key, float fallback)
        {
            if (d == null || !d.TryGetValue(key, out var v) || v == null) return fallback;
            if (v is long l) return l;
            if (v is double x) return (float)x;
            return float.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out float f) ? f : fallback;
        }

        // Zone rectangulaire au sol {x, z, width, depth} avec une plage d'altitude facultative {minY, maxY}.
        private static bool TryZone(Dictionary<string, object> zone, out Bounds bounds)
        {
            bounds = new Bounds();
            if (zone == null) return false;
            float w = Num(zone, "width", 0), d = Num(zone, "depth", 0);
            if (w <= 0 || d <= 0) return false;
            float minY = Num(zone, "minY", -100000f), maxY = Num(zone, "maxY", 100000f);
            var min = new Vector3(Num(zone, "x", 0), minY, Num(zone, "z", 0));
            var max = new Vector3(min.x + w, maxY, min.z + d);
            bounds = new Bounds((min + max) / 2f, max - min);
            return true;
        }

        private static float Gap(Bounds a, Bounds b)
        {
            float dx = Math.Max(0f, Math.Max(a.min.x - b.max.x, b.min.x - a.max.x));
            float dy = Math.Max(0f, Math.Max(a.min.y - b.max.y, b.min.y - a.max.y));
            float dz = Math.Max(0f, Math.Max(a.min.z - b.max.z, b.min.z - a.max.z));
            return Mathf.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        // Profondeur de pénétration minimale entre deux boîtes qui se recoupent (0 si elles ne se touchent pas).
        private static float Penetration(Bounds a, Bounds b)
        {
            if (!a.Intersects(b)) return 0f;
            float ox = Math.Min(a.max.x, b.max.x) - Math.Max(a.min.x, b.min.x);
            float oy = Math.Min(a.max.y, b.max.y) - Math.Max(a.min.y, b.min.y);
            float oz = Math.Min(a.max.z, b.max.z) - Math.Max(a.min.z, b.min.z);
            return Math.Min(ox, Math.Min(oy, oz));
        }

        // Une boîte, élargie du rayon, coupe-t-elle le segment from→to ? (méthode des dalles)
        private static bool SegmentHits(Bounds box, Vector3 from, Vector3 to, float radius)
        {
            var b = new Bounds(box.center, box.size + Vector3.one * (radius * 2f));
            var dir = to - from;
            float tMin = 0f, tMax = 1f;
            for (int axis = 0; axis < 3; axis++)
            {
                if (Mathf.Abs(dir[axis]) < 1e-6f)
                {
                    if (from[axis] < b.min[axis] || from[axis] > b.max[axis]) return false;
                    continue;
                }
                float t1 = (b.min[axis] - from[axis]) / dir[axis], t2 = (b.max[axis] - from[axis]) / dir[axis];
                if (t1 > t2) { var swap = t1; t1 = t2; t2 = swap; }
                tMin = Math.Max(tMin, t1);
                tMax = Math.Min(tMax, t2);
                if (tMin > tMax) return false;
            }
            return true;
        }

        private static List<GameObject> ScopeTargets(Dictionary<string, object> a, bool includeDescendants)
        {
            var ids = Args.Strings(a, "ids");
            if (ids.Count > 0) return ids.Select(SceneTools.ResolveId).Where(go => go != null).Distinct().ToList();
            string root = Args.Str(a, "rootPath");
            if (root.Length == 0) throw new ToolError("Périmètre requis : fournir ids ou rootPath");
            var rootObject = SceneTools.FindByPath(root);
            if (rootObject == null) throw new ToolError("rootPath introuvable : " + root);
            if (!includeDescendants) return rootObject.transform.Cast<Transform>().Select(t => t.gameObject).ToList();
            return SceneTools.Subtree(rootObject).Where(go => go != rootObject && (go.GetComponent<Renderer>() != null || go.GetComponent<Collider>() != null)).ToList();
        }

        // ------------------------------------------------------------------ inspect_spatial_bounds

        private static object InspectBounds(Dictionary<string, object> a)
        {
            Physics.SyncTransforms(); // sans cela, Collider.bounds reste à la position d'avant un déplacement récent
            var targets = ScopeTargets(a, Args.Bool(a, "includeDescendants"));
            if (targets.Count > 1000) throw new ToolError("1000 objets au plus par appel (" + targets.Count + " demandés)");
            bool includeChildren = Args.Bool(a, "includeChildren", true);
            bool hasZone = TryZone(Args.Dict(a, "area"), out Bounds zone);
            var rows = new List<object>();
            var outside = new List<object>();
            var warnings = new List<object>();
            Bounds total = new Bounds();
            bool anyTotal = false;
            foreach (var go in targets)
            {
                var m = Measure(go, includeChildren);
                if (m == null) { warnings.Add(SceneTools.Obj("id", SceneTools.IdOf(go), "path", SceneTools.PathOf(go.transform), "message", "ni Renderer ni Collider : aucun volume mesurable")); continue; }
                var row = BoundsJson(m.Bounds);
                row["id"] = m.Id; row["path"] = m.Path; row["hasRenderer"] = m.HasRenderer; row["hasCollider"] = m.HasCollider; row["colliders"] = m.Colliders.Cast<object>().ToList();
                rows.Add(row);
                if (m.Bounds.size.sqrMagnitude < 1e-8f) warnings.Add(SceneTools.Obj("id", m.Id, "path", m.Path, "message", "volume nul"));
                if (m.HasRenderer && !m.HasCollider) warnings.Add(SceneTools.Obj("id", m.Id, "path", m.Path, "message", "visible mais sans collider"));
                if (hasZone && !(zone.Contains(m.Bounds.min) && zone.Contains(m.Bounds.max))) outside.Add(SceneTools.Obj("id", m.Id, "path", m.Path));
                if (!anyTotal) { total = m.Bounds; anyTotal = true; } else total.Encapsulate(m.Bounds);
            }
            return SceneTools.Obj("count", (long)rows.Count, "bounds", rows, "outOfBounds", outside, "warnings", warnings,
                "total", anyTotal ? BoundsJson(total) : null, "areaChecked", hasZone);
        }

        // ------------------------------------------------------------------ validate_spatial_layout

        private sealed class RuleResult
        {
            public string Rule, Label, Severity, Status = "passed";
            public List<object> Violations = new List<object>();
            public Dictionary<string, object> Measured = new Dictionary<string, object>();
            public void Violate(Measured o, string message, params object[] extra)
            {
                if (Violations.Count >= 100) return;
                var v = SceneTools.Obj("id", o.Id, "path", o.Path, "message", message);
                for (int i = 0; i + 1 < extra.Length; i += 2) v[(string)extra[i]] = extra[i + 1];
                Violations.Add(v);
            }
        }

        private static object ValidateLayout(Dictionary<string, object> a)
        {
            Physics.SyncTransforms();
            var targets = ScopeTargets(a, Args.Bool(a, "includeDescendants"));
            if (targets.Count > 300) throw new ToolError("300 objets au plus (comparaisons deux à deux) : " + targets.Count + " dans le périmètre");
            var rules = a.TryGetValue("rules", out var list) ? list as IList : null;
            if (rules == null || rules.Count == 0) throw new ToolError("rules est requis (liste de règles { type, … })");
            if (rules.Count > 50) throw new ToolError("50 règles au plus");

            var measured = new List<Measured>();
            var warnings = new List<object>();
            foreach (var go in targets)
            {
                var m = Measure(go, true);
                if (m == null) warnings.Add(SceneTools.Obj("id", SceneTools.IdOf(go), "path", SceneTools.PathOf(go.transform), "message", "aucun volume mesurable : ignoré par les règles géométriques"));
                else measured.Add(m);
            }

            var results = new List<RuleResult>();
            foreach (var item in rules)
            {
                var rule = item as Dictionary<string, object>;
                string type = rule != null ? Args.Str(rule, "type") : "";
                var result = new RuleResult { Rule = type, Label = Args.Str(rule, "label", type), Severity = Args.Str(rule, "severity", "error") == "warning" ? "warning" : "error" };
                results.Add(result);
                if (rule == null) { result.Status = "unknown"; result.Measured["reason"] = "règle invalide"; continue; }
                if (measured.Count == 0 && type != "min_count_in_zone") { result.Status = "unknown"; result.Measured["reason"] = "aucun objet mesurable"; continue; }
                switch (type)
                {
                    case "no_overlap":
                        {
                            float tolerance = Num(rule, "tolerance", 0.01f);
                            bool ignoreFamily = Args.Bool(rule, "ignoreParentChild", true);
                            int pairs = 0;
                            for (int i = 0; i < measured.Count; i++)
                                for (int j = i + 1; j < measured.Count; j++)
                                {
                                    var p = measured[i].Object.transform; var q = measured[j].Object.transform;
                                    if (ignoreFamily && (p.IsChildOf(q) || q.IsChildOf(p))) continue;
                                    pairs++;
                                    float depth = Penetration(measured[i].Bounds, measured[j].Bounds);
                                    if (depth > tolerance) result.Violate(measured[i], "chevauche " + measured[j].Path, "otherId", measured[j].Id, "penetration", depth);
                                }
                            result.Measured["pairsChecked"] = (long)pairs;
                            break;
                        }
                    case "min_distance":
                        {
                            float distance = Num(rule, "distance", 0);
                            if (distance <= 0) { result.Status = "unknown"; result.Measured["reason"] = "distance (> 0) requise"; break; }
                            float closest = float.PositiveInfinity;
                            for (int i = 0; i < measured.Count; i++)
                                for (int j = i + 1; j < measured.Count; j++)
                                {
                                    float gap = Gap(measured[i].Bounds, measured[j].Bounds);
                                    closest = Math.Min(closest, gap);
                                    if (gap < distance) result.Violate(measured[i], "à " + gap.ToString("0.##", CultureInfo.InvariantCulture) + " m de " + measured[j].Path + " (minimum " + distance.ToString("0.##", CultureInfo.InvariantCulture) + ")", "otherId", measured[j].Id, "distance", gap);
                                }
                            result.Measured["closestDistance"] = float.IsInfinity(closest) ? null : (object)closest;
                            break;
                        }
                    case "inside_zone":
                        {
                            if (!TryZone(Args.Dict(rule, "zone"), out Bounds zone)) { result.Status = "unknown"; result.Measured["reason"] = "zone {x, z, width, depth} requise"; break; }
                            foreach (var m in measured)
                                if (!(zone.Contains(m.Bounds.min) && zone.Contains(m.Bounds.max))) result.Violate(m, "hors de la zone");
                            break;
                        }
                    case "on_surface":
                        {
                            float maxGap = Num(rule, "maxGap", 0.2f), minGap = Num(rule, "minGap", -0.2f);
                            Physics.SyncTransforms();
                            int checkedCount = 0;
                            foreach (var m in measured)
                            {
                                var origin = new Vector3(m.Bounds.center.x, m.Bounds.min.y + 0.1f, m.Bounds.center.z);
                                var hits = Physics.RaycastAll(origin, Vector3.down, 200f).Where(h => !h.collider.transform.IsChildOf(m.Object.transform)).OrderBy(h => h.distance).ToList();
                                if (hits.Count == 0) { result.Violate(m, "aucune surface sous l'objet"); continue; }
                                checkedCount++;
                                float gap = m.Bounds.min.y - hits[0].point.y;
                                if (gap > maxGap || gap < minGap) result.Violate(m, "écart au sol de " + gap.ToString("0.##", CultureInfo.InvariantCulture) + " m (attendu entre " + minGap.ToString("0.##", CultureInfo.InvariantCulture) + " et " + maxGap.ToString("0.##", CultureInfo.InvariantCulture) + ")", "gap", gap);
                            }
                            result.Measured["objectsOnSurface"] = (long)checkedCount;
                            break;
                        }
                    case "min_count_in_zone":
                        {
                            if (!TryZone(Args.Dict(rule, "zone"), out Bounds zone)) { result.Status = "unknown"; result.Measured["reason"] = "zone {x, z, width, depth} requise"; break; }
                            string contains = Args.Str(rule, "nameContains"), component = Args.Str(rule, "componentType");
                            int inside = measured.Count(m => zone.Contains(m.Bounds.center)
                                && (contains.Length == 0 || m.Object.name.IndexOf(contains, StringComparison.OrdinalIgnoreCase) >= 0)
                                && (component.Length == 0 || SceneTools.HasComponent(m.Object, component)));
                            result.Measured["count"] = (long)inside;
                            int min = (int)Num(rule, "min", 1), max = (int)Num(rule, "max", int.MaxValue);
                            if (inside < min || inside > max) result.Violations.Add(SceneTools.Obj("message", inside + " objet(s) dans la zone (attendu entre " + min + " et " + (max == int.MaxValue ? "∞" : max.ToString()) + ")", "count", (long)inside));
                            break;
                        }
                    case "clear_path":
                        {
                            var from = Vec(Args.Dict(rule, "from")); var to = Vec(Args.Dict(rule, "to"));
                            if (from == null || to == null) { result.Status = "unknown"; result.Measured["reason"] = "from et to {x, y, z} requis"; break; }
                            float radius = Num(rule, "radius", 0.5f);
                            var ignore = new HashSet<string>(Args.Strings(rule, "ignoreIds"));
                            foreach (var m in measured)
                                if (!ignore.Contains(m.Id) && SegmentHits(m.Bounds, from.Value, to.Value, radius)) result.Violate(m, "bloque le passage");
                            break;
                        }
                    default:
                        result.Status = "unknown";
                        result.Measured["reason"] = "type de règle inconnu « " + type + " » (no_overlap, min_distance, inside_zone, on_surface, min_count_in_zone, clear_path)";
                        break;
                }
                if (result.Status != "unknown" && result.Violations.Count > 0) result.Status = "failed";
            }

            var affected = new HashSet<string>();
            var flat = new List<object>();
            foreach (var r in results)
                foreach (var v in r.Violations)
                {
                    var d = (Dictionary<string, object>)v;
                    if (d.TryGetValue("id", out var id) && id is string s) affected.Add(s);
                    if (flat.Count < 200) { var copy = new Dictionary<string, object>(d); copy["rule"] = r.Rule; copy["severity"] = r.Severity; flat.Add(copy); }
                }
            int errors = results.Count(r => r.Status == "failed" && r.Severity == "error");
            int warns = results.Count(r => r.Status == "failed" && r.Severity == "warning");
            int unknown = results.Count(r => r.Status == "unknown");
            return SceneTools.Obj("passed", errors == 0 && unknown == 0, "errorCount", (long)errors, "warningCount", (long)warns, "unknownCount", (long)unknown,
                "objectCount", (long)measured.Count,
                "results", results.Select(r => (object)SceneTools.Obj("rule", r.Rule, "label", r.Label, "severity", r.Severity, "status", r.Status,
                    "violations", r.Violations, "measured", r.Measured)).ToList(),
                "violations", flat, "affectedObjects", affected.Cast<object>().ToList(), "warnings", warnings);
        }

        private static Vector3? Vec(Dictionary<string, object> d)
        {
            if (d == null) return null;
            return new Vector3(Num(d, "x", 0), Num(d, "y", 0), Num(d, "z", 0));
        }

        // ------------------------------------------------------------------ find_valid_placement

        private static Vector3 PrefabSize(string prefabPath)
        {
            string path = SceneTools.NormalizeAssetPath(prefabPath);
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (asset == null) throw new ToolError("Prefab introuvable : " + path);
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(asset, scene);
                instance.transform.position = Vector3.zero;
                instance.transform.rotation = Quaternion.identity;
                var m = Measure(instance, true);
                if (m == null) throw new ToolError("Le prefab « " + path + " » n'a ni Renderer ni Collider : fournir size {x, y, z}");
                return m.Bounds.size;
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        private static object FindPlacement(Dictionary<string, object> a)
        {
            Physics.SyncTransforms();
            Vector3 size;
            var sizeArg = Args.Dict(a, "size");
            if (sizeArg != null) size = new Vector3(Num(sizeArg, "x", 1), Num(sizeArg, "y", 1), Num(sizeArg, "z", 1));
            else if (Args.Str(a, "prefabPath").Length > 0) size = PrefabSize(Args.Str(a, "prefabPath"));
            else throw new ToolError("size {x, y, z} ou prefabPath est requis (l'encombrement de ce qu'on place)");
            if (size.x <= 0 || size.z <= 0) throw new ToolError("L'encombrement doit avoir une largeur et une profondeur positives");

            var terrain = Terrain.activeTerrain;
            float ax, az, aw, ad;
            var area = Args.Dict(a, "searchArea");
            if (area != null) { ax = Num(area, "x", 0); az = Num(area, "z", 0); aw = Num(area, "width", 0); ad = Num(area, "depth", 0); }
            else if (terrain != null) { var tp = terrain.transform.position; var ts = terrain.terrainData.size; ax = tp.x; az = tp.z; aw = ts.x; ad = ts.z; }
            else throw new ToolError("searchArea est requise ({x, z, width, depth}) : aucun terrain actif dans la scène");
            if (aw <= 0 || ad <= 0) throw new ToolError("searchArea.width et searchArea.depth doivent être positifs");

            float minDistance = Math.Max(0f, Num(a, "minDistance", 0f));
            float maxSlope = Num(a, "maxSlope", 90f);
            float groundY = Num(a, "groundY", 0f);
            int attempts = Math.Max(1, Math.Min(5000, Args.Int(a, "attemptLimit", 200)));
            int wanted = Math.Max(1, Math.Min(20, Args.Int(a, "results", 5)));
            int seed = Args.Int(a, "seed", 1);
            var faceTowards = Vec(Args.Dict(a, "faceTowards"));

            // Obstacles : un périmètre explicite, ou tout ce qui est mesurable dans les scènes ouvertes.
            var ignore = new HashSet<string>(Args.Strings(a, "ignoreIds"));
            IEnumerable<GameObject> obstacleObjects;
            var obstacleIds = Args.Strings(a, "obstacleIds");
            if (obstacleIds.Count > 0) obstacleObjects = obstacleIds.Select(SceneTools.ResolveId).Where(go => go != null);
            else if (Args.Str(a, "obstacleRootPath").Length > 0)
            {
                var root = SceneTools.FindByPath(Args.Str(a, "obstacleRootPath"));
                if (root == null) throw new ToolError("obstacleRootPath introuvable");
                obstacleObjects = SceneTools.Subtree(root);
            }
            else obstacleObjects = SceneTools.AllObjects();
            var obstacles = new List<Bounds>();
            foreach (var go in obstacleObjects)
            {
                if (go.GetComponent<Terrain>() != null) continue;
                var m = Measure(go, false);
                if (m == null || ignore.Contains(m.Id)) continue;
                obstacles.Add(m.Bounds);
                if (obstacles.Count > 5000) throw new ToolError("Plus de 5000 obstacles : restreindre avec obstacleRootPath ou obstacleIds");
            }

            var rng = new System.Random(seed);
            var accepted = new List<KeyValuePair<Vector3, float>>();
            long rejOverlap = 0, rejSlope = 0, rejZone = 0;
            var zones = new List<Vector3>();
            if (a.TryGetValue("exclusionZones", out var zoneList) && zoneList is IList zl)
                foreach (var z in zl) { var zd = z as Dictionary<string, object>; if (zd != null) zones.Add(new Vector3(Num(zd, "x", 0), Num(zd, "radius", 0), Num(zd, "z", 0))); }

            for (int attempt = 0; attempt < attempts; attempt++)
            {
                float x = ax + (float)rng.NextDouble() * aw, z = az + (float)rng.NextDouble() * ad;
                float y = groundY;
                var normal = Vector3.up;
                if (terrain != null)
                {
                    var tp = terrain.transform.position; var ts = terrain.terrainData.size;
                    if (x >= tp.x && z >= tp.z && x <= tp.x + ts.x && z <= tp.z + ts.z)
                    {
                        y = terrain.SampleHeight(new Vector3(x, 0, z)) + tp.y;
                        normal = terrain.terrainData.GetInterpolatedNormal((x - tp.x) / ts.x, (z - tp.z) / ts.z);
                    }
                }
                if (zones.Any(zn => (zn.x - x) * (zn.x - x) + (zn.z - z) * (zn.z - z) <= zn.y * zn.y)) { rejZone++; continue; }
                if (terrain != null && Vector3.Angle(normal, Vector3.up) > maxSlope) { rejSlope++; continue; }
                var box = new Bounds(new Vector3(x, y + size.y / 2f, z), size);
                var padded = new Bounds(box.center, box.size + Vector3.one * (minDistance * 2f));
                bool blocked = false;
                float clearance = 50f;
                foreach (var o in obstacles)
                {
                    if (padded.Intersects(o)) { blocked = true; break; }
                    clearance = Math.Min(clearance, Gap(box, o));
                }
                if (blocked) { rejOverlap++; continue; }
                accepted.Add(new KeyValuePair<Vector3, float>(new Vector3(x, y, z), clearance));
            }

            var ranked = accepted.OrderByDescending(p => p.Value).Take(wanted).ToList();
            Func<Vector3, object> yawOf = p => faceTowards.HasValue
                ? (object)(Mathf.Atan2(faceTowards.Value.x - p.x, faceTowards.Value.z - p.z) * Mathf.Rad2Deg)
                : null;
            var candidates = ranked.Select(p => (object)SceneTools.Obj("position", SceneTools.Vec3(p.Key), "clearance", p.Value, "yaw", yawOf(p.Key))).ToList();
            bool found = ranked.Count > 0;
            return SceneTools.Obj(
                "found", found, "selectedPosition", found ? SceneTools.Vec3(ranked[0].Key) : null, "selectedYaw", found ? yawOf(ranked[0].Key) : null,
                "candidatePositions", candidates, "attempts", (long)attempts, "acceptedCount", (long)accepted.Count,
                "rejected", SceneTools.Obj("overlap", rejOverlap, "slope", rejSlope, "excluded", rejZone),
                "constraintsPassed", SceneTools.Obj("noOverlap", true, "minDistance", true, "slope", terrain != null ? (object)true : "unknown"),
                "slopeChecked", terrain != null, "obstacleCount", (long)obstacles.Count, "size", SceneTools.Vec3(size),
                "reason", found ? null : "aucune position valide en " + attempts + " essais : " + rejOverlap + " refus par chevauchement, " + rejSlope + " par pente, " + rejZone + " par zone interdite");
        }
    }
}
