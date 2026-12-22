using UnityEditor;
using UnityEngine;
using UnityEditor.SceneManagement;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Prefably
{
    // Outils MCP « catalogue d'assets » (Document « nouveaux axes », axe A) : trouver des assets existants,
    // savoir où ils sont utilisés, repérer les références cassées. Tout vient de l'AssetDatabase et des fichiers
    // du projet, jamais d'un cache : un asset renvoyé existe, une propriété renvoyée a été lue. Ce qui n'a pas pu
    // être vérifié est nommé dans « unverified » / « scanCompleteness », jamais déduit.
    public static class MCPAssetTools
    {
        [InitializeOnLoadMethod]
        private static void RegisterTools()
        {
            MCPRegistry.RegisterTool("find_assets_by_intent", "Cherche des assets existants par mots, type, dossier et composants", "assets", "{}",
                (args, cb) => MCPSceneTools.Run(cb, () => FindAssets(Args.Of(args))));
            MCPRegistry.RegisterTool("inspect_asset_usage", "Liste les assets qui référencent un asset", "inspection", "{}",
                (args, cb) => MCPSceneTools.Run(cb, () => AssetUsage(Args.Of(args))));
            MCPRegistry.RegisterTool("resolve_asset_references", "Détecte les références cassées (lecture seule)", "inspection", "{}",
                (args, cb) => MCPSceneTools.Run(cb, () => FindBrokenReferences(Args.Of(args))));
        }

        // ------------------------------------------------------------------ outils communs

        private static readonly HashSet<string> StopWords = new HashSet<string>
        {
            "un", "une", "des", "de", "du", "la", "le", "les", "et", "ou", "pour", "avec", "sans", "sur", "dans", "au", "aux",
            "the", "an", "of", "for", "with", "and", "or", "to", "in", "on", "is", "are"
        };

        // Minuscules, sans accents, « MonArbreMort_01 » → « mon arbre mort 01 ».
        private static string Fold(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            text = Regex.Replace(text, "([a-z0-9])([A-Z])", "$1 $2");
            var decomposed = text.Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(decomposed.Length);
            foreach (char c in decomposed)
                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
            return sb.ToString().ToLowerInvariant();
        }

        private static List<string> Tokens(string text)
        {
            return Regex.Split(Fold(text), "[^a-z0-9]+").Where(t => t.Length > 1 && !StopWords.Contains(t)).Distinct().ToList();
        }

        private static string[] TypeFilters(string assetType)
        {
            switch (assetType)
            {
                case "Prefab": return new[] { "t:Prefab" };
                case "Material": return new[] { "t:Material" };
                case "Texture": return new[] { "t:Texture" };
                case "Model3D": return new[] { "t:Model" };
                case "AudioClip": return new[] { "t:AudioClip" };
                case "ScriptableObject": return new[] { "t:ScriptableObject" };
                case "Animation": return new[] { "t:AnimationClip" };
                case "Shader": return new[] { "t:Shader" };
                case "Font": return new[] { "t:Font" };
                default: throw new ToolError("assetTypes : type inconnu « " + assetType + " » (Prefab, Material, Texture, Model3D, AudioClip, ScriptableObject, Animation, Shader, Font)");
            }
        }

        // Tags du catalogue du plugin, lus sans le créer s'il n'existe pas.
        private static Dictionary<string, string[]> CatalogTags()
        {
            var map = new Dictionary<string, string[]>();
            foreach (var guid in AssetDatabase.FindAssets("t:AssetCatalog"))
            {
                var catalog = AssetDatabase.LoadAssetAtPath<AssetCatalog>(AssetDatabase.GUIDToAssetPath(guid));
                if (catalog == null || catalog.Entries == null) continue;
                foreach (var entry in catalog.Entries)
                    if (entry != null && !string.IsNullOrEmpty(entry.AssetPath)) map[entry.AssetPath] = entry.Tags;
            }
            return map;
        }

        // ------------------------------------------------------------------ find_assets_by_intent

        private sealed class Candidate
        {
            public string Path, Name, Type;
            public double Score;
            public List<string> Reasons = new List<string>();
            public string[] Labels = new string[0];
            public string[] Tags = new string[0];
        }

        private static void ScoreTokens(Candidate c, IEnumerable<string> tokens, double weight, string foldedName, HashSet<string> nameWords, string foldedFolders, HashSet<string> folderWords, HashSet<string> labelWords, ref double total, ref double maxTotal)
        {
            foreach (var token in tokens)
            {
                maxTotal += weight * 3;
                double best = 0; string reason = null;
                if (nameWords.Contains(token)) { best = 3; reason = "nom contient le mot « " + token + " »"; }
                else if (foldedName.Contains(token)) { best = 2; reason = "nom contient « " + token + " »"; }
                if (labelWords.Contains(token) && best < 2) { best = 2; reason = "label ou tag « " + token + " »"; }
                else if (folderWords.Contains(token) && best < 1) { best = 1; reason = "dossier « " + token + " »"; }
                else if (best == 0 && foldedFolders.Contains(token)) { best = 0.5; reason = "chemin contient « " + token + " »"; }
                if (best > 0) { total += weight * best; if (!c.Reasons.Contains(reason)) c.Reasons.Add(reason); }
            }
        }

        private static object FindAssets(Dictionary<string, object> a)
        {
            string query = Args.Str(a, "query");
            var terms = Args.Strings(a, "terms");
            var queryTokens = Tokens(query);
            var termTokens = terms.SelectMany(Tokens).Where(t => !queryTokens.Contains(t)).Distinct().ToList();
            var types = Args.Strings(a, "assetTypes");
            if (types.Count == 0) types.Add("Prefab");
            var folders = Args.Strings(a, "folderScope");
            if (folders.Count == 0) folders.Add("Assets");
            folders = folders.Select(f => SceneTools.NormalizeAssetPath(f).TrimEnd('/')).ToList();
            foreach (var f in folders) if (!AssetDatabase.IsValidFolder(f)) throw new ToolError("folderScope : dossier introuvable « " + f + " »");
            var requiredTags = Args.Strings(a, "tags").Select(Fold).ToList();
            var requiredComponents = Args.Strings(a, "requiredComponents");
            int limit = Math.Max(1, Math.Min(100, Args.Int(a, "limit", 20)));
            bool inspect = Args.Bool(a, "inspect", true);
            if (queryTokens.Count == 0 && termTokens.Count == 0 && requiredTags.Count == 0 && requiredComponents.Count == 0 && folders.Count == 1 && folders[0] == "Assets")
                throw new ToolError("Précisez au moins un mot (query), des tags, des composants requis ou un dossier (folderScope)");

            const int maxScan = 20000;
            var paths = new List<string>();
            foreach (var type in types.Distinct())
                foreach (var filter in TypeFilters(type))
                    foreach (var guid in AssetDatabase.FindAssets(filter, folders.ToArray()))
                    {
                        string p = AssetDatabase.GUIDToAssetPath(guid);
                        if (p.StartsWith("Assets/") && !paths.Contains(p)) paths.Add(p);
                        if (paths.Count >= maxScan) break;
                    }
            bool truncatedScan = paths.Count >= maxScan;

            var tagMap = CatalogTags();
            var candidates = new List<Candidate>();
            bool wordsGiven = queryTokens.Count + termTokens.Count > 0;
            foreach (var p in paths)
            {
                var c = new Candidate { Path = p, Name = Path.GetFileNameWithoutExtension(p), Type = AssetCatalogScanner.DetectAssetType(p).ToString() };
                var main = AssetDatabase.LoadMainAssetAtPath(p);
                if (main != null) c.Labels = AssetDatabase.GetLabels(main);
                if (tagMap.TryGetValue(p, out var tags) && tags != null) c.Tags = tags;
                var labelWords = new HashSet<string>(c.Labels.Concat(c.Tags).SelectMany(Tokens));
                if (requiredTags.Count > 0 && !requiredTags.All(t => labelWords.Contains(t) || c.Tags.Concat(c.Labels).Any(x => Fold(x) == t))) continue;

                string foldedName = Fold(c.Name);
                var nameWords = new HashSet<string>(Tokens(c.Name));
                string folderPart = Path.GetDirectoryName(p).Replace('\\', '/');
                string foldedFolders = Fold(folderPart);
                var folderWords = new HashSet<string>(Tokens(folderPart));
                double total = 0, max = 0;
                ScoreTokens(c, queryTokens, 1.0, foldedName, nameWords, foldedFolders, folderWords, labelWords, ref total, ref max);
                ScoreTokens(c, termTokens, 0.6, foldedName, nameWords, foldedFolders, folderWords, labelWords, ref total, ref max);
                c.Score = max > 0 ? Math.Round(total / max, 3) : 0;
                if (wordsGiven && c.Score <= 0) continue;
                if (requiredTags.Count > 0) c.Reasons.Add("tags requis présents");
                candidates.Add(c);
            }
            candidates = candidates.OrderByDescending(c => c.Score).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();

            // Vérification des composants requis et mesures : sur les meilleurs candidats seulement (chargement coûteux).
            int excludedByComponents = 0;
            var results = new List<object>();
            var previewScene = inspect || requiredComponents.Count > 0 ? EditorSceneManager.NewPreviewScene() : default(UnityEngine.SceneManagement.Scene);
            try
            {
                int examined = 0;
                foreach (var c in candidates)
                {
                    if (results.Count >= limit) break;
                    if (++examined > 300 && requiredComponents.Count > 0) break;
                    var entry = Describe(c, inspect || requiredComponents.Count > 0, previewScene, requiredComponents, out bool hasRequired);
                    if (requiredComponents.Count > 0)
                    {
                        if (!hasRequired) { excludedByComponents++; continue; }
                        c.Reasons.Add("composants requis présents (" + string.Join(", ", requiredComponents) + ")");
                        entry["matchReasons"] = c.Reasons.Cast<object>().ToList();
                    }
                    results.Add(entry);
                }
            }
            finally { if (previewScene.IsValid()) EditorSceneManager.ClosePreviewScene(previewScene); }

            return SceneTools.Obj(
                "count", (long)results.Count, "candidates", results, "hasCandidates", results.Count > 0,
                "scanned", (long)paths.Count, "truncatedScan", truncatedScan,
                "excluded", SceneTools.Obj("missingComponents", (long)excludedByComponents),
                "query", SceneTools.Obj("tokens", queryTokens.Cast<object>().ToList(), "terms", termTokens.Cast<object>().ToList()),
                "limitations", new List<object>
                {
                    "Recherche par mots (nom, dossier, labels, tags du catalogue), pas sémantique : fournir des synonymes dans « terms ».",
                    "Une mesure absente d'un candidat figure dans sa liste « unverified » : elle n'a pas été lue."
                });
        }

        private static Dictionary<string, object> Describe(Candidate c, bool inspect, UnityEngine.SceneManagement.Scene scene, List<string> requiredComponents, out bool hasRequired)
        {
            hasRequired = true;
            var metrics = new Dictionary<string, object>();
            var unverified = new List<object>();
            string full = Path.Combine(Directory.GetParent(Application.dataPath).FullName, c.Path);
            try { metrics["sizeBytes"] = new FileInfo(full).Length; } catch (IOException) { unverified.Add("sizeBytes"); }
            metrics["extension"] = Path.GetExtension(c.Path).ToLowerInvariant();

            if (inspect)
            {
                if (c.Type == "Prefab" || c.Type == "Model3D")
                {
                    var asset = AssetDatabase.LoadAssetAtPath<GameObject>(c.Path);
                    if (asset == null) { unverified.Add("components"); unverified.Add("size"); unverified.Add("triangles"); hasRequired = requiredComponents.Count == 0; }
                    else
                    {
                        var all = asset.GetComponentsInChildren<Component>(true).Where(x => x != null).ToList();
                        var names = all.Select(x => x.GetType().Name).Distinct().OrderBy(x => x).ToList();
                        metrics["components"] = names.Cast<object>().ToList();
                        metrics["objectCount"] = (long)asset.GetComponentsInChildren<Transform>(true).Length;
                        hasRequired = requiredComponents.All(r => all.Any(x => SceneTools.TypeMatches(x.GetType(), r)));
                        long triangles = 0;
                        var meshes = new HashSet<Mesh>();
                        foreach (var mf in asset.GetComponentsInChildren<MeshFilter>(true)) if (mf.sharedMesh != null) meshes.Add(mf.sharedMesh);
                        foreach (var sm in asset.GetComponentsInChildren<SkinnedMeshRenderer>(true)) if (sm.sharedMesh != null) meshes.Add(sm.sharedMesh);
                        foreach (var mesh in meshes) for (int i = 0; i < mesh.subMeshCount; i++) triangles += mesh.GetIndexCount(i) / 3;
                        metrics["triangles"] = triangles;
                        metrics["materialCount"] = (long)asset.GetComponentsInChildren<Renderer>(true).SelectMany(r => r.sharedMaterials).Where(m => m != null).Distinct().Count();
                        metrics["hasCollider"] = all.Any(x => x is Collider);
                        if (scene.IsValid())
                        {
                            var instance = (GameObject)PrefabUtility.InstantiatePrefab(asset, scene);
                            try
                            {
                                var measured = MCPSpatialTools.Measure(instance, true);
                                if (measured != null) metrics["size"] = SceneTools.Vec3(measured.Bounds.size);
                                else unverified.Add("size");
                            }
                            finally { UnityEngine.Object.DestroyImmediate(instance); }
                        }
                    }
                }
                else if (c.Type == "Texture")
                {
                    var tex = AssetDatabase.LoadAssetAtPath<Texture>(c.Path);
                    if (tex != null) { metrics["width"] = (long)tex.width; metrics["height"] = (long)tex.height; } else unverified.Add("dimensions");
                }
                else if (c.Type == "Material")
                {
                    var mat = AssetDatabase.LoadAssetAtPath<Material>(c.Path);
                    if (mat != null) { metrics["shader"] = mat.shader != null ? mat.shader.name : null; metrics["renderQueue"] = (long)mat.renderQueue; } else unverified.Add("shader");
                }
                else if (c.Type == "AudioClip")
                {
                    var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(c.Path);
                    if (clip != null) { metrics["lengthSeconds"] = clip.length; metrics["channels"] = (long)clip.channels; metrics["frequency"] = (long)clip.frequency; } else unverified.Add("audio");
                }
            }
            else unverified.Add("metrics (inspect=false)");

            return SceneTools.Obj(
                "path", c.Path, "guid", AssetDatabase.AssetPathToGUID(c.Path), "name", c.Name, "type", c.Type, "score", c.Score,
                "matchReasons", c.Reasons.Cast<object>().ToList(), "labels", c.Labels.Cast<object>().ToList(), "tags", c.Tags.Cast<object>().ToList(),
                "metrics", metrics, "unverified", unverified);
        }

        // ------------------------------------------------------------------ inspect_asset_usage

        // Types de fichiers qui peuvent contenir une référence à un autre asset (sérialisés avec des GUID).
        private static readonly string[] ReferencingExtensions =
        {
            ".prefab", ".mat", ".asset", ".controller", ".overrideController", ".anim", ".playable", ".mixer", ".physicMaterial",
            ".physicsMaterial2D", ".renderTexture", ".flare", ".guiskin", ".spriteatlas", ".shadergraph", ".shadersubgraph", ".lighting", ".signal"
        };

        private static object AssetUsage(Dictionary<string, object> a)
        {
            var targets = Args.Strings(a, "assetPaths");
            string single = Args.Str(a, "assetPath");
            if (single.Length > 0) targets.Add(single);
            targets = targets.Select(SceneTools.NormalizeAssetPath).Distinct().ToList();
            if (targets.Count == 0) throw new ToolError("assetPath ou assetPaths est requis");
            if (targets.Count > 50) throw new ToolError("50 assets au plus par appel");
            foreach (var t in targets)
                if (AssetDatabase.LoadMainAssetAtPath(t) == null && !AssetDatabase.IsValidFolder(t)) throw new ToolError("Asset introuvable : " + t);
            bool includeScenes = Args.Bool(a, "includeScenes", true);
            bool includePrefabs = Args.Bool(a, "includePrefabInstances", true);
            int maxScan = Math.Max(100, Math.Min(100000, Args.Int(a, "maxScan", 30000)));
            int maxMs = Math.Max(1000, Math.Min(180000, Args.Int(a, "timeLimitMs", 60000)));

            var extensions = new HashSet<string>(ReferencingExtensions, StringComparer.OrdinalIgnoreCase);
            if (includeScenes) extensions.Add(".unity");
            if (!includePrefabs) extensions.Remove(".prefab");
            var allPaths = AssetDatabase.GetAllAssetPaths().Where(p => p.StartsWith("Assets/") && extensions.Contains(Path.GetExtension(p)) && !targets.Contains(p)).ToList();
            var targetSet = new HashSet<string>(targets);
            var usedBy = targets.ToDictionary(t => t, t => new List<string>());
            var watch = Stopwatch.StartNew();
            int scanned = 0;
            bool timedOut = false;
            foreach (var p in allPaths)
            {
                if (scanned >= maxScan || watch.ElapsedMilliseconds > maxMs) { timedOut = true; break; }
                scanned++;
                foreach (var dep in AssetDatabase.GetDependencies(p, false))
                    if (targetSet.Contains(dep)) usedBy[dep].Add(p);
            }
            bool complete = !timedOut;

            var warnings = new List<object>
            {
                "Non détecté : chargement par chaîne de caractères (Resources.Load, Addressables, chemins écrits dans le code) et références depuis les scripts.",
            };
            var dirty = Enumerable.Range(0, UnityEngine.SceneManagement.SceneManager.sceneCount).Select(UnityEngine.SceneManagement.SceneManager.GetSceneAt).Where(s => s.isDirty).Select(s => s.name).ToList();
            if (dirty.Count > 0) warnings.Add("Scènes ouvertes avec modifications non sauvegardées (" + string.Join(", ", dirty) + ") : leurs références récentes ne sont pas vues.");
            if (timedOut) warnings.Add("Analyse interrompue (limite de " + maxScan + " fichiers ou " + maxMs + " ms) : la liste peut être incomplète.");

            var references = new List<object>();
            var affected = new HashSet<string>();
            var byType = new Dictionary<string, long>();
            foreach (var t in targets)
            {
                var list = usedBy[t].Distinct().OrderBy(x => x).ToList();
                foreach (var p in list)
                {
                    affected.Add(p);
                    string ext = Path.GetExtension(p).ToLowerInvariant();
                    byType[ext] = byType.TryGetValue(ext, out var n) ? n + 1 : 1;
                }
                references.Add(SceneTools.Obj(
                    "assetPath", t, "referenceCount", (long)list.Count,
                    "referencedBy", list.Select(p => (object)SceneTools.Obj("path", p, "type", AssetCatalogScanner.DetectAssetType(p).ToString(), "extension", Path.GetExtension(p).ToLowerInvariant())).ToList(),
                    // « Non utilisé » n'est affirmé que si l'analyse est complète.
                    "unreferenced", complete && list.Count == 0 ? (object)true : (list.Count == 0 ? null : (object)false)));
            }
            return SceneTools.Obj(
                "references", references, "affectedAssets", affected.OrderBy(x => x).Cast<object>().ToList(),
                "byExtension", byType.ToDictionary(k => k.Key, k => (object)k.Value),
                "scanCompleteness", SceneTools.Obj("complete", complete, "scanned", (long)scanned, "total", (long)allPaths.Count, "elapsedMs", watch.ElapsedMilliseconds,
                    "includes", extensions.OrderBy(x => x).Cast<object>().ToList()),
                "warnings", warnings);
        }

        // ------------------------------------------------------------------ resolve_asset_references

        private static readonly string[] BuiltinGuids = { "0000000000000000e000000000000000", "0000000000000000f000000000000000", "0000000000000000d000000000000000" };

        private static readonly Dictionary<string, string> KindByProperty = new Dictionary<string, string>
        {
            { "m_Script", "MonoScript" }, { "m_Texture", "Texture" }, { "m_Materials", "Material" }, { "m_Material", "Material" }, { "m_Mesh", "Mesh" },
            { "m_Controller", "RuntimeAnimatorController" }, { "m_Sprite", "Sprite" }, { "m_AudioClip", "AudioClip" }, { "m_Shader", "Shader" },
            { "m_Clip", "AnimationClip" }, { "m_Avatar", "Avatar" }, { "m_ParentPrefab", "Prefab" }, { "m_SourcePrefab", "Prefab" }
        };

        private static string FilterFor(string kind)
        {
            switch (kind)
            {
                case "MonoScript": return "t:MonoScript";
                case "Texture": return "t:Texture";
                case "Material": return "t:Material";
                case "Mesh": return "t:Mesh";
                case "RuntimeAnimatorController": return "t:RuntimeAnimatorController";
                case "Sprite": return "t:Sprite";
                case "AudioClip": return "t:AudioClip";
                case "Shader": return "t:Shader";
                case "AnimationClip": return "t:AnimationClip";
                case "Prefab": return "t:Prefab";
                default: return null;
            }
        }

        internal static object FindBrokenReferences(Dictionary<string, object> a)
        {
            var scope = Args.Strings(a, "assetPaths").Select(SceneTools.NormalizeAssetPath).ToList();
            string folder = Args.Str(a, "folder");
            var extensions = new HashSet<string>(new[] { ".unity", ".prefab", ".mat", ".asset", ".controller", ".anim", ".playable", ".overrideController" }, StringComparer.OrdinalIgnoreCase);
            List<string> files;
            if (scope.Count > 0) files = scope.Where(p => File.Exists(Path.Combine(Directory.GetParent(Application.dataPath).FullName, p))).ToList();
            else
            {
                string root = SceneTools.NormalizeAssetPath(folder.Length > 0 ? folder : "Assets").TrimEnd('/');
                if (!AssetDatabase.IsValidFolder(root)) throw new ToolError("folder introuvable : " + root);
                files = AssetDatabase.GetAllAssetPaths().Where(p => p.StartsWith(root + "/") && extensions.Contains(Path.GetExtension(p))).ToList();
            }
            int maxFiles = Math.Max(10, Math.Min(20000, Args.Int(a, "maxFiles", 5000)));
            bool truncated = files.Count > maxFiles;
            if (truncated) files = files.Take(maxFiles).ToList();
            var hints = Args.Dict(a, "nameHints");
            bool suggest = Args.Bool(a, "autoSuggest", true);

            var guidRegex = new Regex(@"guid: ([0-9a-f]{32})", RegexOptions.Compiled);
            var keyRegex = new Regex(@"^\s*(?:- )?([A-Za-z_][A-Za-z0-9_]*):", RegexOptions.Compiled);
            var ownerRegex = new Regex(@"^([A-Za-z0-9_]+):\s*$", RegexOptions.Compiled);
            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            var guidExists = new Dictionary<string, bool>();
            var broken = new List<object>();
            var skipped = new List<object>();
            var perGuid = new Dictionary<string, Dictionary<string, object>>();
            int scannedFiles = 0;

            foreach (var file in files)
            {
                string full = Path.Combine(projectRoot, file);
                string[] lines;
                try
                {
                    using (var reader = new StreamReader(full))
                    {
                        if (!(reader.ReadLine() ?? "").StartsWith("%YAML")) { skipped.Add(SceneTools.Obj("path", file, "reason", "fichier binaire (sérialisation non texte)")); continue; }
                    }
                    lines = File.ReadAllLines(full);
                }
                catch (IOException ex) { skipped.Add(SceneTools.Obj("path", file, "reason", ex.Message)); continue; }
                scannedFiles++;
                string owner = "";
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    var ownerMatch = ownerRegex.Match(line);
                    if (ownerMatch.Success) { owner = ownerMatch.Groups[1].Value; continue; }
                    var match = guidRegex.Match(line);
                    if (!match.Success) continue;
                    string guid = match.Groups[1].Value;
                    if (BuiltinGuids.Contains(guid)) continue;
                    if (!guidExists.TryGetValue(guid, out bool exists)) guidExists[guid] = exists = !string.IsNullOrEmpty(AssetDatabase.GUIDToAssetPath(guid));
                    if (exists) continue;
                    var keyMatch = keyRegex.Match(line);
                    string property = keyMatch.Success ? keyMatch.Groups[1].Value : "";
                    // Une référence dans un tableau : la clé est sur une ligne précédente (« m_Materials: »).
                    for (int back = i - 1; property.Length == 0 && back >= Math.Max(0, i - 3); back--)
                    {
                        var prev = keyRegex.Match(lines[back]);
                        if (prev.Success) property = prev.Groups[1].Value;
                    }
                    string kind;
                    KindByProperty.TryGetValue(property, out kind);
                    if (broken.Count < 500)
                        broken.Add(SceneTools.Obj("file", file, "line", (long)(i + 1), "ownerType", owner, "property", property, "missingGuid", guid, "expectedKind", kind));
                    if (!perGuid.TryGetValue(guid, out var entry))
                        perGuid[guid] = entry = SceneTools.Obj("guid", guid, "expectedKind", kind, "usageCount", 0L, "files", new List<object>());
                    entry["usageCount"] = (long)entry["usageCount"] + 1;
                    var fileList = (List<object>)entry["files"];
                    if (!fileList.Contains(file) && fileList.Count < 20) fileList.Add(file);
                    if (entry["expectedKind"] == null && kind != null) entry["expectedKind"] = kind;
                }
            }

            // Un remplaçant n'est proposé que sur indice fourni (nameHints) : Unity ne garde pas le nom d'un asset disparu.
            var proposed = new List<object>();
            var unresolved = new List<object>();
            foreach (var entry in perGuid.Values.OrderByDescending(e => (long)e["usageCount"]))
            {
                string guid = (string)entry["guid"];
                string hint = hints != null && hints.TryGetValue(guid, out var h) ? Convert.ToString(h) : null;
                string kind = entry["expectedKind"] as string;
                var candidates = new List<object>();
                if (suggest && !string.IsNullOrEmpty(hint))
                {
                    string filter = FilterFor(kind);
                    foreach (var g in AssetDatabase.FindAssets(hint + (filter != null ? " " + filter : ""), new[] { "Assets" }).Take(5))
                    {
                        string p = AssetDatabase.GUIDToAssetPath(g);
                        string name = Path.GetFileNameWithoutExtension(p);
                        bool exact = string.Equals(name, hint, StringComparison.OrdinalIgnoreCase);
                        candidates.Add(SceneTools.Obj("path", p, "guid", g, "confidence", exact ? "high" : "low", "reason", (exact ? "nom identique à l'indice « " : "nom proche de l'indice « ") + hint + (filter != null ? " », type compatible (" + kind + ")" : " »")));
                    }
                }
                if (candidates.Count > 0) proposed.Add(SceneTools.Obj("missingGuid", guid, "usageCount", entry["usageCount"], "expectedKind", kind, "candidates", candidates, "requiresConfirmation", true));
                else unresolved.Add(SceneTools.Obj("missingGuid", guid, "usageCount", entry["usageCount"], "expectedKind", kind, "files", entry["files"],
                    "reason", string.IsNullOrEmpty(hint)
                        ? "GUID d'origine absent du projet : l'asset a été supprimé ou n'a jamais été importé. Unity ne conserve pas son nom : aucun remplaçant fiable ne peut être déduit sans indice (nameHints)."
                        : "aucun asset du type attendu ne correspond à l'indice « " + hint + " »"));
            }

            return SceneTools.Obj(
                "brokenCount", (long)broken.Count, "brokenReferences", broken, "proposedMappings", proposed, "unresolved", unresolved,
                "safeToApply", false,
                "scanCompleteness", SceneTools.Obj("complete", !truncated && skipped.Count == 0, "scannedFiles", (long)scannedFiles, "skippedFiles", skipped, "truncated", truncated),
                "limitations", new List<object>
                {
                    "Lecture seule : aucune référence n'est modifiée. Appliquer une correction est une étape séparée, avec aperçu et confirmation.",
                    "Seuls les fichiers sérialisés en texte (ForceText) sont analysés ; les références écrites en chaîne dans le code ne sont pas vues."
                });
        }
    }
}
