using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEditor.SceneManagement;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Prefably
{
    // Outils MCP « contenu de jeu » (Document « nouveaux nœuds », phase 3) : matériaux pilotés par paramètres,
    // prefabs déclaratifs, blockout de niveau reproductible (seed) et dispersion de prefabs.
    // Même contrat que MCPSceneTools : JSON complet dans "__json", sortie JSON, simulation (dryRun) sans effet.
    public static class MCPContentTools
    {
        [InitializeOnLoadMethod]
        private static void RegisterTools()
        {
            MCPRegistry.RegisterTool("create_configure_material", "Crée, configure ou inspecte un matériau", "assets", "{}",
                (args, cb) => MCPSceneTools.Run(cb, () => Material(Args.Of(args))));
            MCPRegistry.RegisterTool("build_prefab_from_spec", "Construit un prefab depuis une recette JSON", "components", "{}",
                (args, cb) => MCPSceneTools.Run(cb, () => BuildPrefab(Args.Of(args))));
            MCPRegistry.RegisterTool("generate_level_blockout", "Génère un blockout de niveau reproductible", "scenes", "{}",
                (args, cb) => MCPSceneTools.Run(cb, () => Blockout(Args.Of(args))));
            MCPRegistry.RegisterTool("scatter_prefabs_on_terrain", "Disperse des prefabs selon des règles", "scenes", "{}",
                (args, cb) => MCPSceneTools.Run(cb, () => Scatter(Args.Of(args))));
        }

        // ------------------------------------------------------------------ valeurs JSON → Unity

        private static bool ToFloat(object v, out float result)
        {
            result = 0;
            if (v is long l) { result = l; return true; }
            if (v is double d) { result = (float)d; return true; }
            if (v is string s) return float.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out result);
            return false;
        }

        private static bool ToColor(object v, out Color color)
        {
            color = Color.white;
            if (v is string html) return ColorUtility.TryParseHtmlString(html.Trim(), out color);
            if (v is Dictionary<string, object> d)
            {
                float r = color.r, g = color.g, b = color.b, a = 1f;
                bool ok = true;
                foreach (var pair in d)
                {
                    if (!ToFloat(pair.Value, out float x)) { ok = false; break; }
                    if (pair.Key == "r") r = x; else if (pair.Key == "g") g = x; else if (pair.Key == "b") b = x; else if (pair.Key == "a") a = x; else ok = false;
                }
                color = new Color(r, g, b, a);
                return ok;
            }
            if (v is IList list && (list.Count == 3 || list.Count == 4))
            {
                var f = new float[4] { 0, 0, 0, 1 };
                for (int i = 0; i < list.Count; i++) if (!ToFloat(list[i], out f[i])) return false;
                color = new Color(f[0], f[1], f[2], f[3]);
                return true;
            }
            return false;
        }

        private static Vector3 Vec3(object v, Vector3 current)
        {
            if (v is Dictionary<string, object> d)
            {
                if (d.TryGetValue("x", out var x) && ToFloat(x, out float fx)) current.x = fx;
                if (d.TryGetValue("y", out var y) && ToFloat(y, out float fy)) current.y = fy;
                if (d.TryGetValue("z", out var z) && ToFloat(z, out float fz)) current.z = fz;
            }
            else if (v is IList list && list.Count == 3)
            {
                if (ToFloat(list[0], out float x)) current.x = x;
                if (ToFloat(list[1], out float y)) current.y = y;
                if (ToFloat(list[2], out float z)) current.z = z;
            }
            return current;
        }

        private static float Num(Dictionary<string, object> a, string key, float fallback)
        {
            return a != null && a.TryGetValue(key, out var v) && ToFloat(v, out float f) ? f : fallback;
        }

        private static void EnsureFolder(string assetFolder)
        {
            if (string.IsNullOrEmpty(assetFolder) || AssetDatabase.IsValidFolder(assetFolder)) return;
            string parent = Path.GetDirectoryName(assetFolder).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(assetFolder));
        }

        private static string RequireAssetPath(Dictionary<string, object> a, string key, string extension)
        {
            string path = SceneTools.NormalizeAssetPath(Args.Str(a, key));
            if (string.IsNullOrEmpty(path)) throw new ToolError(key + " est requis");
            if (!path.StartsWith("Assets/")) throw new ToolError(key + " doit être sous Assets/ : " + path);
            if (!path.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) throw new ToolError(key + " doit se terminer par " + extension + " : " + path);
            return path;
        }

        // ------------------------------------------------------------------ matériaux

        private static readonly Dictionary<string, string[]> MaterialAliases = new Dictionary<string, string[]>
        {
            { "baseColor", new[] { "_BaseColor", "_Color" } },
            { "baseMap", new[] { "_BaseMap", "_MainTex" } },
            { "normalMap", new[] { "_BumpMap" } },
            { "normalScale", new[] { "_BumpScale" } },
            { "metallic", new[] { "_Metallic" } },
            { "smoothness", new[] { "_Smoothness", "_Glossiness" } },
            { "occlusionMap", new[] { "_OcclusionMap" } },
            { "emission", new[] { "_EmissionColor" } },
            { "emissionMap", new[] { "_EmissionMap" } },
            { "cutoff", new[] { "_Cutoff" } }
        };

        private static string Pipeline()
        {
            var rp = GraphicsSettings.currentRenderPipeline;
            if (rp == null) return "builtin";
            string name = rp.GetType().Name;
            return name.Contains("Universal") ? "urp" : name.Contains("HDRender") ? "hdrp" : "custom";
        }

        private static string DefaultShaderName()
        {
            switch (Pipeline())
            {
                case "urp": return "Universal Render Pipeline/Lit";
                case "hdrp": return "HDRP/Lit";
                default: return "Standard";
            }
        }

        private static string FirstProperty(Material m, string[] names)
        {
            foreach (var n in names) if (m.HasProperty(n)) return n;
            return null;
        }

        private static Texture LoadTexture(string path)
        {
            return AssetDatabase.LoadAssetAtPath<Texture>(SceneTools.NormalizeAssetPath(path));
        }

        // Cartes de masque d'un matériau PBR (Metallic + smoothness d'URP, Mask map de HDRP) : ce sont des données, pas des
        // couleurs. L'importer repasse en linéaire (sRGB désactivé) et le mot-clé du shader est activé.
        private static void ConfigureMaskTexture(Material material, string property, object value, List<string> notes)
        {
            string keyword = property == "_MetallicGlossMap" ? "_METALLICSPECGLOSSMAP" : property == "_MaskMap" ? "_MASKMAP" : null;
            if (keyword == null) return;
            string texturePath = value as string;
            if (string.IsNullOrEmpty(texturePath)) return;
            material.EnableKeyword(keyword);
            var importer = AssetImporter.GetAtPath(SceneTools.NormalizeAssetPath(texturePath)) as TextureImporter;
            if (importer != null && importer.sRGBTexture)
            {
                importer.sRGBTexture = false;
                importer.SaveAndReimport();
                notes.Add("importer de " + texturePath + " passé en linéaire (sRGB désactivé)");
            }
        }

        // Applique une valeur à une propriété du shader selon SON type. Renvoie l'erreur, ou null.
        private static string SetShaderProperty(Material m, string name, object value, List<string> notes)
        {
            int index = m.shader.FindPropertyIndex(name);
            if (index < 0) return "propriété « " + name + " » absente du shader " + m.shader.name;
            switch (m.shader.GetPropertyType(index))
            {
                case ShaderPropertyType.Color:
                    if (!ToColor(value, out Color c)) return name + " : couleur attendue ({r,g,b,a}, [r,g,b,a] ou #RRGGBB)";
                    m.SetColor(name, c);
                    return null;
                case ShaderPropertyType.Float:
                case ShaderPropertyType.Range:
                    if (value is bool flag) { m.SetFloat(name, flag ? 1f : 0f); return null; }
                    if (!ToFloat(value, out float f)) return name + " : nombre attendu";
                    m.SetFloat(name, f);
                    return null;
                case ShaderPropertyType.Int:
                    if (!ToFloat(value, out float i)) return name + " : entier attendu";
                    m.SetInt(name, Mathf.RoundToInt(i));
                    return null;
                case ShaderPropertyType.Vector:
                    {
                        var v = m.GetVector(name);
                        var d = value as Dictionary<string, object>;
                        if (d != null) { v.x = Num(d, "x", v.x); v.y = Num(d, "y", v.y); v.z = Num(d, "z", v.z); v.w = Num(d, "w", v.w); }
                        else if (value is IList list && list.Count >= 1 && list.Count <= 4)
                        {
                            for (int k = 0; k < list.Count; k++) { if (!ToFloat(list[k], out float x)) return name + " : nombres attendus"; v[k] = x; }
                        }
                        else return name + " : vecteur attendu ({x,y,z,w} ou [x,y,z,w])";
                        m.SetVector(name, v);
                        return null;
                    }
                case ShaderPropertyType.Texture:
                    {
                        if (value == null || (value is string empty && empty.Length == 0)) { m.SetTexture(name, null); return null; }
                        string path = value as string;
                        if (path == null) return name + " : chemin de texture attendu";
                        var tex = LoadTexture(path);
                        if (tex == null) return name + " : texture introuvable « " + path + " »";
                        m.SetTexture(name, tex);
                        return null;
                    }
                default:
                    return name + " : type de propriété non pris en charge";
            }
        }

        private static void ApplyTransparency(Material m, bool transparent, List<string> notes, List<object> unsupported)
        {
            if (m.HasProperty("_Surface"))
            {
                m.SetFloat("_Surface", transparent ? 1f : 0f);
                m.SetFloat("_Blend", 0f);
                m.SetFloat("_SrcBlend", transparent ? 5f : 1f);
                m.SetFloat("_DstBlend", transparent ? 10f : 0f);
                m.SetFloat("_ZWrite", transparent ? 0f : 1f);
                m.SetOverrideTag("RenderType", transparent ? "Transparent" : "Opaque");
                if (transparent) m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); else m.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.renderQueue = transparent ? 3000 : -1;
                notes.Add("transparent");
            }
            else if (m.HasProperty("_Mode"))
            {
                m.SetFloat("_Mode", transparent ? 3f : 0f);
                m.SetInt("_SrcBlend", transparent ? 5 : 1);
                m.SetInt("_DstBlend", transparent ? 10 : 0);
                m.SetInt("_ZWrite", transparent ? 0 : 1);
                m.DisableKeyword("_ALPHATEST_ON");
                m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                if (transparent) m.EnableKeyword("_ALPHABLEND_ON"); else m.DisableKeyword("_ALPHABLEND_ON");
                m.renderQueue = transparent ? 3000 : -1;
                notes.Add("transparent");
            }
            else unsupported.Add(SceneTools.Obj("property", "transparent", "reason", "le shader " + m.shader.name + " n'a pas de mode de transparence connu (_Surface ou _Mode)"));
        }

        private static object Material(Dictionary<string, object> a)
        {
            string path = RequireAssetPath(a, "path", ".mat");
            string action = Args.Str(a, "action", "configure");
            var existing = AssetDatabase.LoadAssetAtPath<UnityEngine.Material>(path);

            if (action == "inspect")
            {
                if (existing == null) throw new ToolError("Matériau introuvable : " + path);
                var list = new List<object>();
                var shader = existing.shader;
                for (int i = 0; i < shader.GetPropertyCount(); i++)
                {
                    string name = shader.GetPropertyName(i);
                    var type = shader.GetPropertyType(i);
                    object value = null;
                    switch (type)
                    {
                        case ShaderPropertyType.Color: { var c = existing.GetColor(name); value = SceneTools.Obj("r", c.r, "g", c.g, "b", c.b, "a", c.a); break; }
                        case ShaderPropertyType.Float:
                        case ShaderPropertyType.Range: value = existing.GetFloat(name); break;
                        case ShaderPropertyType.Int: value = (long)existing.GetInt(name); break;
                        case ShaderPropertyType.Vector: { var v = existing.GetVector(name); value = SceneTools.Obj("x", v.x, "y", v.y, "z", v.z, "w", v.w); break; }
                        case ShaderPropertyType.Texture: { var t = existing.GetTexture(name); value = t != null ? AssetDatabase.GetAssetPath(t) : null; break; }
                    }
                    list.Add(SceneTools.Obj("name", name, "type", type.ToString(), "value", value));
                }
                return SceneTools.Obj("path", path, "shader", shader.name, "pipeline", Pipeline(), "properties", list);
            }
            if (action != "configure") throw new ToolError("action inconnue : " + action + " (configure ou inspect)");

            string shaderName = Args.Str(a, "shader");
            bool created = false;
            var material = existing;
            if (material == null)
            {
                var shader = Shader.Find(shaderName.Length > 0 ? shaderName : DefaultShaderName());
                if (shader == null) throw new ToolError("Shader introuvable : " + (shaderName.Length > 0 ? shaderName : DefaultShaderName()) + " (pipeline " + Pipeline() + ")");
                EnsureFolder(Path.GetDirectoryName(path).Replace('\\', '/'));
                material = new UnityEngine.Material(shader);
                AssetDatabase.CreateAsset(material, path);
                created = true;
            }
            else
            {
                if (Args.Str(a, "onExisting", "update") == "fail") throw new ToolError("Le matériau existe déjà : " + path + " (onExisting=fail)");
                if (shaderName.Length > 0 && material.shader.name != shaderName)
                {
                    var shader = Shader.Find(shaderName);
                    if (shader == null) throw new ToolError("Shader introuvable : " + shaderName);
                    material.shader = shader;
                }
            }

            var applied = new List<object>();
            var unsupported = new List<object>();
            var notes = new List<string>();
            var props = Args.Dict(a, "properties") ?? new Dictionary<string, object>();
            foreach (var pair in props)
            {
                string key = pair.Key;
                if (key == "transparent")
                {
                    ApplyTransparency(material, pair.Value is bool t && t, notes, unsupported);
                    continue;
                }
                if (key == "tiling" || key == "offset")
                {
                    string mainTex = FirstProperty(material, MaterialAliases["baseMap"]);
                    if (mainTex == null) { unsupported.Add(SceneTools.Obj("property", key, "reason", "pas de texture principale sur " + material.shader.name)); continue; }
                    var cur = key == "tiling" ? material.GetTextureScale(mainTex) : material.GetTextureOffset(mainTex);
                    var v = Vec3(pair.Value, new Vector3(cur.x, cur.y, 0));
                    if (key == "tiling") material.SetTextureScale(mainTex, new Vector2(v.x, v.y)); else material.SetTextureOffset(mainTex, new Vector2(v.x, v.y));
                    applied.Add(SceneTools.Obj("property", key, "as", mainTex));
                    continue;
                }
                string target;
                if (MaterialAliases.TryGetValue(key, out var candidates))
                {
                    target = FirstProperty(material, candidates);
                    if (target == null)
                    {
                        unsupported.Add(SceneTools.Obj("property", key, "reason", "le shader " + material.shader.name + " n'expose aucune de ces propriétés : " + string.Join(", ", candidates)));
                        continue;
                    }
                }
                else
                {
                    unsupported.Add(SceneTools.Obj("property", key, "reason", "propriété inconnue; connues : " + string.Join(", ", MaterialAliases.Keys) + ", transparent, tiling, offset (ou utilisez shaderProperties avec le nom exact du shader)"));
                    continue;
                }
                string error = SetShaderProperty(material, target, pair.Value, notes);
                if (error != null) { unsupported.Add(SceneTools.Obj("property", key, "reason", error)); continue; }
                applied.Add(SceneTools.Obj("property", key, "as", target));
                if (key == "emission" && ToColor(pair.Value, out Color em) && (em.r > 0 || em.g > 0 || em.b > 0))
                {
                    material.EnableKeyword("_EMISSION");
                    material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;
                }
                if (key == "normalMap" && pair.Value is string normalPath && normalPath.Length > 0)
                {
                    material.EnableKeyword("_NORMALMAP");
                    var importer = AssetImporter.GetAtPath(SceneTools.NormalizeAssetPath(normalPath)) as TextureImporter;
                    if (importer != null && importer.textureType != TextureImporterType.NormalMap)
                    {
                        importer.textureType = TextureImporterType.NormalMap;
                        importer.SaveAndReimport();
                        notes.Add("importer de " + normalPath + " passé en Normal Map");
                    }
                }
            }
            var raw = Args.Dict(a, "shaderProperties");
            if (raw != null)
            {
                foreach (var pair in raw)
                {
                    string error = SetShaderProperty(material, pair.Key, pair.Value, notes);
                    if (error != null) unsupported.Add(SceneTools.Obj("property", pair.Key, "reason", error));
                    else
                    {
                        applied.Add(SceneTools.Obj("property", pair.Key, "as", pair.Key));
                        ConfigureMaskTexture(material, pair.Key, pair.Value, notes);
                    }
                }
            }
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssets();
            return SceneTools.Obj("path", path, "created", created, "shader", material.shader.name, "pipeline", Pipeline(),
                "applied", applied, "unsupported", unsupported, "notes", notes,
                "guid", AssetDatabase.AssetPathToGUID(path));
        }

        // ------------------------------------------------------------------ prefab depuis une recette

        private sealed class BuildContext
        {
            public readonly List<string> Errors = new List<string>();
            public readonly List<string> Reused = new List<string>();
            public int Objects;
            public int Components;
            public Scene Scene;
        }

        private const int MaxPrefabObjects = 500;
        private const int MaxPrefabDepth = 10;

        private static GameObject BuildNode(Dictionary<string, object> spec, Transform parent, BuildContext ctx, int depth, string where)
        {
            if (depth > MaxPrefabDepth) { ctx.Errors.Add(where + " : profondeur maximale (" + MaxPrefabDepth + ") dépassée"); return null; }
            if (ctx.Objects >= MaxPrefabObjects) { ctx.Errors.Add(where + " : " + MaxPrefabObjects + " objets maximum"); return null; }

            GameObject go;
            string prefabPath = Args.Str(spec, "prefab");
            string primitive = Args.Str(spec, "primitive");
            if (prefabPath.Length > 0)
            {
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(SceneTools.NormalizeAssetPath(prefabPath));
                if (asset == null) { ctx.Errors.Add(where + " : prefab introuvable « " + prefabPath + " »"); return null; }
                go = (GameObject)PrefabUtility.InstantiatePrefab(asset, ctx.Scene);
                ctx.Reused.Add(SceneTools.NormalizeAssetPath(prefabPath));
            }
            else if (primitive.Length > 0)
            {
                if (!Enum.TryParse(primitive, true, out PrimitiveType type))
                { ctx.Errors.Add(where + " : primitive inconnue « " + primitive + " » (" + string.Join(", ", Enum.GetNames(typeof(PrimitiveType))) + ")"); return null; }
                go = GameObject.CreatePrimitive(type);
                if (!Args.Bool(spec, "collider", true)) { var col = go.GetComponent<Collider>(); if (col != null) UnityEngine.Object.DestroyImmediate(col); }
            }
            else go = new GameObject();
            ctx.Objects++;

            if (parent != null) go.transform.SetParent(parent, false);
            else SceneManager.MoveGameObjectToScene(go, ctx.Scene);
            string name = Args.Str(spec, "name");
            if (name.Length > 0) go.name = name;
            string here = where + "/" + go.name;

            if (spec.TryGetValue("position", out var position)) go.transform.localPosition = Vec3(position, go.transform.localPosition);
            if (spec.TryGetValue("rotation", out var rotation)) go.transform.localEulerAngles = Vec3(rotation, go.transform.localEulerAngles);
            if (spec.TryGetValue("scale", out var scale)) go.transform.localScale = Vec3(scale, go.transform.localScale);

            string tag = Args.Str(spec, "tag");
            if (tag.Length > 0) { try { go.tag = tag; } catch (UnityException) { ctx.Errors.Add(here + " : tag inconnu « " + tag + " »"); } }
            string layer = Args.Str(spec, "layer");
            if (layer.Length > 0) { int l = LayerMask.NameToLayer(layer); if (l < 0) ctx.Errors.Add(here + " : layer inconnu « " + layer + " »"); else go.layer = l; }

            string materialPath = Args.Str(spec, "material");
            if (materialPath.Length > 0)
            {
                var renderer = go.GetComponent<Renderer>();
                var mat = AssetDatabase.LoadAssetAtPath<UnityEngine.Material>(SceneTools.NormalizeAssetPath(materialPath));
                if (renderer == null) ctx.Errors.Add(here + " : material demandé mais l'objet n'a pas de Renderer");
                else if (mat == null) ctx.Errors.Add(here + " : matériau introuvable « " + materialPath + " »");
                else renderer.sharedMaterial = mat;
            }

            if (spec.TryGetValue("components", out var componentList) && componentList is IList components)
            {
                foreach (var item in components)
                {
                    var entry = item as Dictionary<string, object>;
                    string typeName = entry != null ? Args.Str(entry, "type") : "";
                    if (typeName.Length == 0) { ctx.Errors.Add(here + " : composant sans « type »"); continue; }
                    var type = SceneTools.ResolveComponentType(typeName);
                    if (type == null) { ctx.Errors.Add(here + " : type de composant introuvable « " + typeName + " »"); continue; }
                    // Un composant déjà présent (collider d'une primitive, Transform) est configuré, pas dupliqué.
                    var component = go.GetComponent(type);
                    if (component == null) component = go.AddComponent(type);
                    if (component == null) { ctx.Errors.Add(here + " : impossible d'ajouter " + typeName); continue; }
                    ctx.Components++;
                    var values = Args.Dict(entry, "properties");
                    if (values == null) continue;
                    var so = new SerializedObject(component);
                    foreach (var pair in values)
                    {
                        var sp = so.FindProperty(pair.Key);
                        if (sp == null) { ctx.Errors.Add(here + " : " + typeName + "." + pair.Key + " introuvable"); continue; }
                        if (!TypedProperties.Write(sp, pair.Value, out string error)) ctx.Errors.Add(here + " : " + typeName + "." + error);
                    }
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
            }

            if (spec.TryGetValue("children", out var childList) && childList is IList children)
            {
                int index = 0;
                foreach (var child in children)
                {
                    index++;
                    var childSpec = child as Dictionary<string, object>;
                    if (childSpec == null) { ctx.Errors.Add(here + " : enfant " + index + " invalide"); continue; }
                    BuildNode(childSpec, go.transform, ctx, depth + 1, here);
                }
            }
            return go;
        }

        private static object BuildPrefab(Dictionary<string, object> a)
        {
            string path = RequireAssetPath(a, "path", ".prefab");
            var spec = Args.Dict(a, "spec");
            if (spec == null) throw new ToolError("spec est requis (objet racine de la recette)");
            bool dryRun = Args.Bool(a, "dryRun");
            bool overwrite = Args.Bool(a, "overwrite");
            bool allowPartial = Args.Bool(a, "allowPartial");
            bool exists = AssetDatabase.LoadAssetAtPath<GameObject>(path) != null;
            if (exists && !overwrite && !dryRun) throw new ToolError("Le prefab existe déjà : " + path + " (overwrite=true pour l'écraser)");

            var ctx = new BuildContext { Scene = EditorSceneManager.NewPreviewScene() };
            try
            {
                var root = BuildNode(spec, null, ctx, 0, "");
                if (root == null) throw new ToolError("Recette invalide : " + string.Join("; ", ctx.Errors));
                bool saved = false;
                bool blocked = ctx.Errors.Count > 0 && !allowPartial;
                if (!dryRun && !blocked)
                {
                    EnsureFolder(Path.GetDirectoryName(path).Replace('\\', '/'));
                    PrefabUtility.SaveAsPrefabAsset(root, path, out saved);
                    if (!saved) throw new ToolError("Échec de l'enregistrement du prefab : " + path);
                }
                return SceneTools.Obj(
                    "path", path, "saved", saved, "dryRun", dryRun, "overwritten", saved && exists, "wouldOverwrite", exists,
                    "objectCount", (long)ctx.Objects, "componentCount", (long)ctx.Components,
                    "reused", ctx.Reused.Cast<object>().ToList(), "errors", ctx.Errors.Cast<object>().ToList(),
                    "guid", saved ? AssetDatabase.AssetPathToGUID(path) : null);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(ctx.Scene);
            }
        }

        // ------------------------------------------------------------------ blockout de niveau

        private const int MaxBlockoutObjects = 3000;

        private static List<RectInt> PlaceRooms(System.Random rng, int cols, int rows, int count, int minSize, int maxSize)
        {
            var rooms = new List<RectInt>();
            for (int attempt = 0; attempt < count * 40 && rooms.Count < count; attempt++)
            {
                int w = rng.Next(minSize, maxSize + 1), h = rng.Next(minSize, maxSize + 1);
                if (cols - w - 2 < 1 || rows - h - 2 < 1) continue;
                var room = new RectInt(rng.Next(1, cols - w - 1), rng.Next(1, rows - h - 1), w, h);
                var padded = new RectInt(room.x - 1, room.y - 1, room.width + 2, room.height + 2);
                if (rooms.Any(r => padded.Overlaps(r))) continue;
                rooms.Add(room);
            }
            return rooms;
        }

        private static void Carve(bool[,] walkable, int x0, int y0, int x1, int y1, int width)
        {
            int cols = walkable.GetLength(0), rows = walkable.GetLength(1);
            int xa = Math.Min(x0, x1), xb = Math.Max(x0, x1), ya = Math.Min(y0, y1), yb = Math.Max(y0, y1);
            for (int x = xa; x <= xb; x++)
                for (int y = ya; y <= yb; y++)
                    for (int dx = 0; dx < width; dx++)
                        for (int dy = 0; dy < width; dy++)
                            if (x + dx < cols - 1 && y + dy < rows - 1 && x + dx > 0 && y + dy > 0) walkable[x + dx, y + dy] = true;
        }

        private static int Reachable(bool[,] walkable, int sx, int sy)
        {
            int cols = walkable.GetLength(0), rows = walkable.GetLength(1);
            var seen = new bool[cols, rows];
            var queue = new Queue<int[]>();
            queue.Enqueue(new[] { sx, sy });
            seen[sx, sy] = true;
            int count = 0;
            int[][] steps = { new[] { 1, 0 }, new[] { -1, 0 }, new[] { 0, 1 }, new[] { 0, -1 } };
            while (queue.Count > 0)
            {
                var c = queue.Dequeue();
                count++;
                foreach (var s in steps)
                {
                    int nx = c[0] + s[0], ny = c[1] + s[1];
                    if (nx < 0 || ny < 0 || nx >= cols || ny >= rows || seen[nx, ny] || !walkable[nx, ny]) continue;
                    seen[nx, ny] = true;
                    queue.Enqueue(new[] { nx, ny });
                }
            }
            return count;
        }

        // Segments contigus : [début, fin] de chaque série de `true` dans une ligne.
        private static List<int[]> Runs(Func<int, bool> at, int length)
        {
            var runs = new List<int[]>();
            int start = -1;
            for (int i = 0; i <= length; i++)
            {
                bool on = i < length && at(i);
                if (on && start < 0) start = i;
                else if (!on && start >= 0) { runs.Add(new[] { start, i - 1 }); start = -1; }
            }
            return runs;
        }

        private static GameObject Cube(string name, Transform parent, Vector3 center, Vector3 size)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = center;
            go.transform.localScale = size;
            return go;
        }

        private static object Blockout(Dictionary<string, object> a)
        {
            int seed = Args.Int(a, "seed", 1);
            int cols = Math.Max(10, Math.Min(80, Args.Int(a, "cols", 24)));
            int rows = Math.Max(10, Math.Min(80, Args.Int(a, "rows", 24)));
            float cell = Math.Max(1f, Num(a, "cellSize", 4f));
            int roomCount = Math.Max(2, Math.Min(20, Args.Int(a, "rooms", 5)));
            int roomMin = Math.Max(2, Args.Int(a, "roomMin", 3));
            int roomMax = Math.Max(roomMin, Args.Int(a, "roomMax", 6));
            int corridor = Math.Max(1, Math.Min(3, Args.Int(a, "corridorWidth", 1)));
            float wallHeight = Math.Max(0.5f, Num(a, "wallHeight", 3f));
            int poiCount = Math.Max(0, Math.Min(20, Args.Int(a, "pointsOfInterest", 3)));
            bool dryRun = Args.Bool(a, "dryRun");
            bool replace = Args.Bool(a, "replaceExisting");
            string name = Args.Str(a, "name", "Blockout_" + seed);
            var origin = Vec3(a.TryGetValue("origin", out var o) ? o : null, Vector3.zero);

            var rng = new System.Random(seed);
            var rooms = PlaceRooms(rng, cols, rows, roomCount, roomMin, roomMax);
            if (rooms.Count < 2) throw new ToolError("Impossible de placer 2 salles dans " + cols + "x" + rows + " cellules : agrandir la grille ou réduire roomMax");

            var walkable = new bool[cols, rows];
            foreach (var r in rooms) Carve(walkable, r.x, r.y, r.x + r.width - 1, r.y + r.height - 1, 1);
            for (int i = 0; i + 1 < rooms.Count; i++)
            {
                var from = new Vector2Int((int)rooms[i].center.x, (int)rooms[i].center.y);
                var to = new Vector2Int((int)rooms[i + 1].center.x, (int)rooms[i + 1].center.y);
                Carve(walkable, from.x, from.y, to.x, from.y, corridor);
                Carve(walkable, to.x, from.y, to.x, to.y, corridor);
            }
            int walkableCount = 0;
            for (int x = 0; x < cols; x++) for (int y = 0; y < rows; y++) if (walkable[x, y]) walkableCount++;
            var first = new Vector2Int((int)rooms[0].center.x, (int)rooms[0].center.y);
            bool connected = Reachable(walkable, first.x, first.y) == walkableCount;

            // Séries de sols et de murs
            var floorRuns = new List<int[]>();
            for (int y = 0; y < rows; y++)
            {
                int row = y;
                foreach (var run in Runs(x => walkable[x, row], cols)) floorRuns.Add(new[] { run[0], run[1], row });
            }
            Func<int, int, bool> open = (x, y) => x >= 0 && y >= 0 && x < cols && y < rows && walkable[x, y];
            var wallRuns = new List<float[]>(); // x0, z0, sizeX, sizeZ (en cellules, centre du mur sur l'arête)
            for (int y = 0; y <= rows; y++)
            {
                int row = y;
                foreach (var run in Runs(x => open(x, row - 1) != open(x, row) && (open(x, row - 1) || open(x, row)), cols))
                    wallRuns.Add(new float[] { run[0], row, run[1] - run[0] + 1, 0 });
            }
            for (int x = 0; x <= cols; x++)
            {
                int col = x;
                foreach (var run in Runs(y => open(col - 1, y) != open(col, y) && (open(col - 1, y) || open(col, y)), rows))
                    wallRuns.Add(new float[] { col, run[0], 0, run[1] - run[0] + 1 });
            }
            int estimated = floorRuns.Count + wallRuns.Count + 2 + poiCount;
            if (estimated > MaxBlockoutObjects) throw new ToolError("Blockout trop gros (" + estimated + " objets, " + MaxBlockoutObjects + " maximum) : réduire la grille ou le nombre de salles");

            // Plan ASCII pour l'approbation (haut = z élevé)
            var map = new StringBuilder();
            var last = new Vector2Int((int)rooms[rooms.Count - 1].center.x, (int)rooms[rooms.Count - 1].center.y);
            var poiCells = new List<Vector2Int>();
            for (int i = 1; i < rooms.Count - 1 && poiCells.Count < poiCount; i++) poiCells.Add(new Vector2Int((int)rooms[i].center.x, (int)rooms[i].center.y));
            for (int y = rows - 1; y >= 0; y--)
            {
                for (int x = 0; x < cols; x++)
                {
                    var p = new Vector2Int(x, y);
                    map.Append(p == first ? 'S' : p == last ? 'E' : poiCells.Contains(p) ? 'P' : walkable[x, y] ? '.' : '#');
                }
                if (y > 0) map.Append('\n');
            }
            Func<Vector2Int, Vector3> world = c => origin + new Vector3((c.x + 0.5f) * cell, 0, (c.y + 0.5f) * cell);

            var summary = SceneTools.Obj(
                "seed", (long)seed, "dryRun", dryRun, "rooms", (long)rooms.Count, "walkableCells", (long)walkableCount,
                "objectCount", (long)estimated, "connected", connected, "map", map.ToString(),
                "spawn", SceneTools.Vec3(world(first)), "exit", SceneTools.Vec3(world(last)));
            if (dryRun) { summary["rootId"] = null; return summary; }

            var existing = GameObject.Find(name);
            if (existing != null)
            {
                if (!replace) throw new ToolError("« " + name + " » existe déjà dans la scène (replaceExisting=true pour le remplacer)");
                Undo.DestroyObjectImmediate(existing);
            }
            var root = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(root, "Prefably : blockout");
            string parentPath = Args.Str(a, "parentPath");
            if (parentPath.Length > 0)
            {
                var parent = SceneTools.FindByPath(parentPath);
                if (parent == null) { UnityEngine.Object.DestroyImmediate(root); throw new ToolError("Parent introuvable : " + parentPath); }
                root.transform.SetParent(parent.transform, false);
            }
            var floors = new GameObject("Floors").transform; floors.SetParent(root.transform, false);
            var walls = new GameObject("Walls").transform; walls.SetParent(root.transform, false);
            var markers = new GameObject("Markers").transform; markers.SetParent(root.transform, false);
            int n = 0;
            foreach (var run in floorRuns)
            {
                float length = run[1] - run[0] + 1;
                Cube("Floor_" + (++n), floors, origin + new Vector3((run[0] + length / 2f) * cell, -0.1f, (run[2] + 0.5f) * cell), new Vector3(length * cell, 0.2f, cell));
            }
            n = 0;
            foreach (var w in wallRuns)
            {
                Vector3 size = w[2] > 0 ? new Vector3(w[2] * cell, wallHeight, 0.2f) : new Vector3(0.2f, wallHeight, w[3] * cell);
                Vector3 center = w[2] > 0
                    ? new Vector3((w[0] + w[2] / 2f) * cell, wallHeight / 2f, w[1] * cell)
                    : new Vector3(w[0] * cell, wallHeight / 2f, (w[1] + w[3] / 2f) * cell);
                Cube("Wall_" + (++n), walls, origin + center, size);
            }
            Action<string, Vector2Int> marker = (markerName, c) => { var m = new GameObject(markerName); m.transform.SetParent(markers, false); m.transform.position = world(c); };
            marker("PlayerSpawn", first);
            marker("Exit", last);
            for (int i = 0; i < poiCells.Count; i++) marker("POI_" + (i + 1), poiCells[i]);
            SceneTools.MarkDirty(root);
            summary["rootId"] = SceneTools.IdOf(root);
            summary["rootPath"] = SceneTools.PathOf(root.transform);
            summary["objectCount"] = (long)(floorRuns.Count + wallRuns.Count + 2 + poiCells.Count);
            return summary;
        }

        // ------------------------------------------------------------------ dispersion

        private sealed class ScatterPrefab
        {
            public string Path;
            public GameObject Asset;
            public float Weight = 1f;
            public float ScaleMin = 1f;
            public float ScaleMax = 1f;
        }

        private static object Scatter(Dictionary<string, object> a)
        {
            var specs = a.TryGetValue("prefabs", out var list) ? list as IList : null;
            if (specs == null || specs.Count == 0) throw new ToolError("prefabs est requis (liste de { path, weight, scaleMin, scaleMax })");
            var prefabs = new List<ScatterPrefab>();
            foreach (var item in specs)
            {
                var d = item as Dictionary<string, object>;
                string p = d != null ? SceneTools.NormalizeAssetPath(Args.Str(d, "path")) : "";
                var asset = string.IsNullOrEmpty(p) ? null : AssetDatabase.LoadAssetAtPath<GameObject>(p);
                if (asset == null) throw new ToolError("Prefab introuvable : " + (string.IsNullOrEmpty(p) ? "(chemin vide)" : p));
                float min = Math.Max(0.01f, Num(d, "scaleMin", 1f));
                prefabs.Add(new ScatterPrefab { Path = p, Asset = asset, Weight = Math.Max(0f, Num(d, "weight", 1f)), ScaleMin = min, ScaleMax = Math.Max(min, Num(d, "scaleMax", min)) });
            }
            float totalWeight = prefabs.Sum(p => p.Weight);
            if (totalWeight <= 0) throw new ToolError("La somme des weight doit être positive");

            int seed = Args.Int(a, "seed", 1);
            int count = Math.Max(1, Math.Min(2000, Args.Int(a, "count", 50)));
            float spacing = Math.Max(0f, Num(a, "minSpacing", 1f));
            float maxSlope = Num(a, "maxSlope", 90f);
            bool hasMinH = a.ContainsKey("minHeight"), hasMaxH = a.ContainsKey("maxHeight");
            float minH = Num(a, "minHeight", float.NegativeInfinity), maxH = Num(a, "maxHeight", float.PositiveInfinity);
            float groundY = Num(a, "groundY", 0f);
            bool randomYaw = Args.Bool(a, "randomYaw", true);
            bool align = Args.Bool(a, "alignToNormal");
            bool dryRun = Args.Bool(a, "dryRun");
            bool replace = Args.Bool(a, "replaceExisting");
            string name = Args.Str(a, "name", "Scatter_" + seed);

            var terrain = Terrain.activeTerrain;
            var area = Args.Dict(a, "area");
            float ax, az, aw, ad;
            if (area != null) { ax = Num(area, "x", 0); az = Num(area, "z", 0); aw = Num(area, "width", 0); ad = Num(area, "depth", 0); }
            else if (terrain != null)
            {
                var tp = terrain.transform.position; var size = terrain.terrainData.size;
                ax = tp.x; az = tp.z; aw = size.x; ad = size.z;
            }
            else throw new ToolError("area est requise ({x, z, width, depth}) : aucun terrain actif dans la scène");
            if (aw <= 0 || ad <= 0) throw new ToolError("area.width et area.depth doivent être positifs");

            var zones = new List<Vector3>();
            if (a.TryGetValue("exclusionZones", out var zoneList) && zoneList is IList zl)
                foreach (var z in zl) { var zd = z as Dictionary<string, object>; if (zd != null) zones.Add(new Vector3(Num(zd, "x", 0), Num(zd, "radius", 0), Num(zd, "z", 0))); }

            var rng = new System.Random(seed);
            var placed = new List<Vector3>();
            var normals = new List<Vector3>();
            var chosen = new List<ScatterPrefab>();
            var hash = new Dictionary<long, List<Vector3>>();
            float cellSize = Math.Max(spacing, 0.01f);
            Func<float, float, long> key = (x, z) => ((long)Mathf.FloorToInt((x - ax) / cellSize) << 32) ^ (uint)Mathf.FloorToInt((z - az) / cellSize);
            long rejSpacing = 0, rejSlope = 0, rejHeight = 0, rejZone = 0;
            for (int attempt = 0; attempt < count * 30 && placed.Count < count; attempt++)
            {
                float x = ax + (float)rng.NextDouble() * aw, z = az + (float)rng.NextDouble() * ad;
                float y = groundY;
                var normal = Vector3.up;
                if (terrain != null && x >= terrain.transform.position.x && z >= terrain.transform.position.z
                    && x <= terrain.transform.position.x + terrain.terrainData.size.x && z <= terrain.transform.position.z + terrain.terrainData.size.z)
                {
                    var tp = terrain.transform.position;
                    y = terrain.SampleHeight(new Vector3(x, 0, z)) + tp.y;
                    normal = terrain.terrainData.GetInterpolatedNormal((x - tp.x) / terrain.terrainData.size.x, (z - tp.z) / terrain.terrainData.size.z);
                }
                if (zones.Any(zn => (zn.x - x) * (zn.x - x) + (zn.z - z) * (zn.z - z) <= zn.y * zn.y)) { rejZone++; continue; }
                if (Vector3.Angle(normal, Vector3.up) > maxSlope) { rejSlope++; continue; }
                if ((hasMinH && y < minH) || (hasMaxH && y > maxH)) { rejHeight++; continue; }
                bool tooClose = false;
                if (spacing > 0)
                {
                    int cx = Mathf.FloorToInt((x - ax) / cellSize), cz = Mathf.FloorToInt((z - az) / cellSize);
                    for (int dx = -1; dx <= 1 && !tooClose; dx++)
                        for (int dz = -1; dz <= 1 && !tooClose; dz++)
                            if (hash.TryGetValue(((long)(cx + dx) << 32) ^ (uint)(cz + dz), out var near))
                                foreach (var other in near) if ((other.x - x) * (other.x - x) + (other.z - z) * (other.z - z) < spacing * spacing) { tooClose = true; break; }
                }
                if (tooClose) { rejSpacing++; continue; }
                var point = new Vector3(x, y, z);
                if (!hash.TryGetValue(key(x, z), out var bucket)) hash[key(x, z)] = bucket = new List<Vector3>();
                bucket.Add(point);
                placed.Add(point);
                normals.Add(normal);
                double pick = rng.NextDouble() * totalWeight;
                ScatterPrefab selected = prefabs[prefabs.Count - 1];
                foreach (var p in prefabs) { pick -= p.Weight; if (pick <= 0) { selected = p; break; } }
                chosen.Add(selected);
            }

            var byPrefab = new Dictionary<string, object>();
            foreach (var p in prefabs) byPrefab[p.Path] = (long)chosen.Count(c => c == p);
            var summary = SceneTools.Obj(
                "seed", (long)seed, "dryRun", dryRun, "requested", (long)count, "placed", (long)placed.Count,
                "rejected", SceneTools.Obj("spacing", rejSpacing, "slope", rejSlope, "height", rejHeight, "excluded", rejZone),
                "byPrefab", byPrefab, "usedTerrain", terrain != null, "rootId", null);
            if (dryRun) return summary;

            var existing = GameObject.Find(name);
            if (existing != null)
            {
                if (!replace) throw new ToolError("« " + name + " » existe déjà dans la scène (replaceExisting=true pour le remplacer)");
                Undo.DestroyObjectImmediate(existing);
            }
            var root = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(root, "Prefably : scatter");
            for (int i = 0; i < placed.Count; i++)
            {
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(chosen[i].Asset);
                instance.transform.SetParent(root.transform, false);
                instance.transform.position = placed[i];
                var rotation = align ? Quaternion.FromToRotation(Vector3.up, normals[i]) : Quaternion.identity;
                if (randomYaw) rotation *= Quaternion.Euler(0, (float)rng.NextDouble() * 360f, 0);
                instance.transform.rotation = rotation;
                float scale = chosen[i].ScaleMin + (float)rng.NextDouble() * (chosen[i].ScaleMax - chosen[i].ScaleMin);
                instance.transform.localScale = Vector3.one * scale;
            }
            SceneTools.MarkDirty(root);
            summary["rootId"] = SceneTools.IdOf(root);
            summary["rootPath"] = SceneTools.PathOf(root.transform);
            return summary;
        }
    }
}
