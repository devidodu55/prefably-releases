using UnityEditor;
using UnityEngine;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine.SceneManagement;
using UnityEditor.SceneManagement;

namespace Prefably
{
    // Outils MCP "scène" (Document « nouveaux nœuds », phases 0 et 1) : requêtes structurées avec identifiant
    // stable, mutations en lot, propriétés sérialisées TYPÉES, instantanés et points de contrôle.
    // Les arguments arrivent en JSON complet (clé "__json", voir CommandHandler.HandleMCPCallTool) car
    // MCPRegistry.ParseArgumentsJson ne lit ni les tableaux ni les objets imbriqués.

    internal sealed class ToolError : Exception
    {
        public ToolError(string message) : base(message) { }
    }

    // ------------------------------------------------------------------ JSON

    internal static class MiniJson
    {
        public static object Parse(string json)
        {
            if (json == null) throw new FormatException("JSON vide");
            int i = 0;
            object value = ParseValue(json, ref i);
            SkipSpace(json, ref i);
            if (i != json.Length) throw new FormatException("JSON : caractères en trop à la position " + i);
            return value;
        }

        public static bool TryParse(string json, out object value)
        {
            try { value = Parse(json); return true; }
            catch (FormatException) { value = null; return false; }
        }

        private static void SkipSpace(string s, ref int i)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        }

        private static object ParseValue(string s, ref int i)
        {
            SkipSpace(s, ref i);
            if (i >= s.Length) throw new FormatException("JSON : fin inattendue");
            char c = s[i];
            if (c == '{') return ParseObject(s, ref i);
            if (c == '[') return ParseArray(s, ref i);
            if (c == '"') return ParseString(s, ref i);
            if (Match(s, i, "true")) { i += 4; return true; }
            if (Match(s, i, "false")) { i += 5; return false; }
            if (Match(s, i, "null")) { i += 4; return null; }
            return ParseNumber(s, ref i);
        }

        private static bool Match(string s, int i, string word)
        {
            return i + word.Length <= s.Length && string.CompareOrdinal(s, i, word, 0, word.Length) == 0;
        }

        private static Dictionary<string, object> ParseObject(string s, ref int i)
        {
            var result = new Dictionary<string, object>();
            i++; // {
            SkipSpace(s, ref i);
            if (i < s.Length && s[i] == '}') { i++; return result; }
            while (true)
            {
                SkipSpace(s, ref i);
                if (i >= s.Length || s[i] != '"') throw new FormatException("JSON : clé attendue à la position " + i);
                string key = ParseString(s, ref i);
                SkipSpace(s, ref i);
                if (i >= s.Length || s[i] != ':') throw new FormatException("JSON : ':' attendu à la position " + i);
                i++;
                result[key] = ParseValue(s, ref i);
                SkipSpace(s, ref i);
                if (i >= s.Length) throw new FormatException("JSON : objet non terminé");
                if (s[i] == ',') { i++; continue; }
                if (s[i] == '}') { i++; return result; }
                throw new FormatException("JSON : ',' ou '}' attendu à la position " + i);
            }
        }

        private static List<object> ParseArray(string s, ref int i)
        {
            var result = new List<object>();
            i++; // [
            SkipSpace(s, ref i);
            if (i < s.Length && s[i] == ']') { i++; return result; }
            while (true)
            {
                result.Add(ParseValue(s, ref i));
                SkipSpace(s, ref i);
                if (i >= s.Length) throw new FormatException("JSON : tableau non terminé");
                if (s[i] == ',') { i++; continue; }
                if (s[i] == ']') { i++; return result; }
                throw new FormatException("JSON : ',' ou ']' attendu à la position " + i);
            }
        }

        private static string ParseString(string s, ref int i)
        {
            var sb = new StringBuilder();
            i++; // "
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= s.Length) break;
                char e = s[i++];
                switch (e)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        if (i + 4 > s.Length || !int.TryParse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int code))
                            throw new FormatException("JSON : séquence \\u invalide");
                        sb.Append((char)code);
                        i += 4;
                        break;
                    default: throw new FormatException("JSON : échappement inconnu \\" + e);
                }
            }
            throw new FormatException("JSON : chaîne non terminée");
        }

        private static object ParseNumber(string s, ref int i)
        {
            int start = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            if (i == start) throw new FormatException("JSON : valeur inattendue à la position " + start);
            string token = s.Substring(start, i - start);
            bool integral = token.IndexOfAny(new[] { '.', 'e', 'E' }) < 0;
            if (integral && long.TryParse(token, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long l)) return l;
            if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) return d;
            throw new FormatException("JSON : nombre invalide « " + token + " »");
        }

        // ---- sérialisation

        public static string Serialize(object value)
        {
            var sb = new StringBuilder();
            Write(sb, value);
            return sb.ToString();
        }

        private static void Write(StringBuilder sb, object value)
        {
            switch (value)
            {
                case null: sb.Append("null"); return;
                case string s: WriteString(sb, s); return;
                case bool b: sb.Append(b ? "true" : "false"); return;
                case float f: WriteDouble(sb, double.Parse(f.ToString("R", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)); return;
                case double d: WriteDouble(sb, d); return;
                case IDictionary<string, object> dict:
                    sb.Append('{');
                    bool first = true;
                    foreach (var pair in dict)
                    {
                        if (!first) sb.Append(',');
                        first = false;
                        WriteString(sb, pair.Key);
                        sb.Append(':');
                        Write(sb, pair.Value);
                    }
                    sb.Append('}');
                    return;
                case IEnumerable list when !(value is string):
                    sb.Append('[');
                    bool firstItem = true;
                    foreach (var item in list)
                    {
                        if (!firstItem) sb.Append(',');
                        firstItem = false;
                        Write(sb, item);
                    }
                    sb.Append(']');
                    return;
                case IConvertible convertible when value.GetType().IsPrimitive:
                    sb.Append(convertible.ToString(CultureInfo.InvariantCulture));
                    return;
                default:
                    WriteString(sb, value.ToString());
                    return;
            }
        }

        private static void WriteDouble(StringBuilder sb, double d)
        {
            if (double.IsNaN(d) || double.IsInfinity(d)) sb.Append("null");
            else sb.Append(d.ToString("R", CultureInfo.InvariantCulture));
        }

        private static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        // Valeurs de deux arbres JSON égales ? Les nombres sont comparés avec une tolérance (flottants Unity).
        public static bool Equal(object a, object b, double tolerance = 0.0001)
        {
            if (a == null || b == null) return a == null && b == null;
            if (IsNumber(a) && IsNumber(b)) return Math.Abs(Convert.ToDouble(a, CultureInfo.InvariantCulture) - Convert.ToDouble(b, CultureInfo.InvariantCulture)) <= tolerance;
            if (a is string sa && b is string sb) return sa == sb;
            if (a is bool ba && b is bool bb) return ba == bb;
            if (a is IDictionary<string, object> da && b is IDictionary<string, object> db)
            {
                if (da.Count != db.Count) return false;
                foreach (var pair in da)
                    if (!db.TryGetValue(pair.Key, out var other) || !Equal(pair.Value, other, tolerance)) return false;
                return true;
            }
            if (a is IList la && b is IList lb)
            {
                if (la.Count != lb.Count) return false;
                for (int i = 0; i < la.Count; i++) if (!Equal(la[i], lb[i], tolerance)) return false;
                return true;
            }
            return false;
        }

        private static bool IsNumber(object o) { return o is long || o is double || o is int || o is float; }
    }

    // ------------------------------------------------------------------ arguments

    internal static class Args
    {
        // Les arguments complets en JSON si disponibles ; sinon le dictionnaire plat historique.
        public static Dictionary<string, object> Of(Dictionary<string, object> raw)
        {
            if (raw != null && raw.TryGetValue("__json", out var json) && json is string text && text.Trim().Length > 0)
            {
                if (MiniJson.TryParse(text, out var parsed) && parsed is Dictionary<string, object> dict) return dict;
            }
            return raw ?? new Dictionary<string, object>();
        }

        public static string Str(Dictionary<string, object> a, string key, string fallback = "")
        {
            return a.TryGetValue(key, out var v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : fallback;
        }

        public static bool Bool(Dictionary<string, object> a, string key, bool fallback = false)
        {
            if (!a.TryGetValue(key, out var v) || v == null) return fallback;
            if (v is bool b) return b;
            return bool.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), out bool parsed) ? parsed : fallback;
        }

        public static int Int(Dictionary<string, object> a, string key, int fallback)
        {
            if (!a.TryGetValue(key, out var v) || v == null) return fallback;
            if (v is long l) return (int)l;
            if (v is double d) return (int)d;
            return int.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), out int i) ? i : fallback;
        }

        public static List<string> Strings(Dictionary<string, object> a, string key)
        {
            var result = new List<string>();
            if (a.TryGetValue(key, out var v) && v is IList list)
                foreach (var item in list) if (item != null) result.Add(Convert.ToString(item, CultureInfo.InvariantCulture));
            return result;
        }

        public static Dictionary<string, object> Dict(Dictionary<string, object> a, string key)
        {
            return a.TryGetValue(key, out var v) ? v as Dictionary<string, object> : null;
        }
    }

    // ------------------------------------------------------------------ objets de scène

    internal static class SceneTools
    {
        private static readonly HashSet<string> IgnoredProperties = new HashSet<string>
        {
            "m_ObjectHideFlags", "m_CorrespondingSourceObject", "m_PrefabInstance", "m_PrefabAsset", "m_GameObject",
            "m_EditorHideFlags", "m_Script", "m_EditorClassIdentifier", "m_LocalEulerAnglesHint", "m_Children", "m_Father", "m_RootOrder"
        };

        public static Dictionary<string, object> Obj(params object[] pairs)
        {
            var d = new Dictionary<string, object>();
            for (int i = 0; i + 1 < pairs.Length; i += 2) d[(string)pairs[i]] = pairs[i + 1];
            return d;
        }

        // ---- identité et recherche

        public static string IdOf(GameObject go)
        {
            var gid = GlobalObjectId.GetGlobalObjectIdSlow(go);
            // Dans une scène jamais sauvegardée, l'identifiant de fichier est nul : repli sur l'instance (valable tant que l'éditeur reste ouvert).
            if (gid.targetObjectId == 0UL) return "instance:" + UnityApiCompat.InstanceId(go);
            return gid.ToString();
        }

        public static GameObject ResolveId(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (id.StartsWith("instance:", StringComparison.Ordinal))
            {
                if (!long.TryParse(id.Substring(9), out long instanceId)) return null;
                return UnityApiCompat.ObjectFromInstanceId(instanceId) as GameObject;
            }
            if (!GlobalObjectId.TryParse(id, out GlobalObjectId gid)) return null;
            var obj = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(gid);
            if (obj is GameObject go) return go;
            if (obj is Component component) return component.gameObject;
            return null;
        }

        public static string PathOf(Transform t)
        {
            if (t == null) return "";
            var parts = new List<string>();
            while (t != null) { parts.Add(t.name); t = t.parent; }
            parts.Reverse();
            return string.Join("/", parts);
        }

        public static GameObject FindByPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            var parts = path.Trim('/').Split('/');
            for (int s = 0; s < SceneManager.sceneCount; s++)
            {
                var scene = SceneManager.GetSceneAt(s);
                if (!scene.isLoaded) continue;
                foreach (var root in scene.GetRootGameObjects())
                {
                    if (root.name != parts[0]) continue;
                    Transform t = root.transform;
                    for (int i = 1; i < parts.Length && t != null; i++) t = t.Find(parts[i]);
                    if (t != null) return t.gameObject;
                }
            }
            return null;
        }

        // id > path > name > sélection courante (comportement historique des outils par nom).
        public static GameObject ResolveTarget(Dictionary<string, object> a)
        {
            string id = Args.Str(a, "id");
            if (id.Length > 0) return ResolveId(id);
            string path = Args.Str(a, "path");
            if (path.Length > 0) return FindByPath(path);
            string name = Args.Str(a, "name");
            return name.Length == 0 ? Selection.activeGameObject : GameObject.Find(name);
        }

        public static IEnumerable<GameObject> AllObjects(string sceneName = null)
        {
            for (int s = 0; s < SceneManager.sceneCount; s++)
            {
                var scene = SceneManager.GetSceneAt(s);
                if (!scene.isLoaded) continue;
                if (!string.IsNullOrEmpty(sceneName) && scene.name != sceneName) continue;
                foreach (var root in scene.GetRootGameObjects())
                    foreach (var t in root.GetComponentsInChildren<Transform>(true))
                        if ((t.gameObject.hideFlags & HideFlags.HideInHierarchy) == 0) yield return t.gameObject;
            }
        }

        public static IEnumerable<GameObject> Subtree(GameObject root)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) yield return t.gameObject;
        }

        public static bool TypeMatches(Type type, string name)
        {
            for (var t = type; t != null; t = t.BaseType)
                if (string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase) || string.Equals(t.FullName, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public static bool HasComponent(GameObject go, string typeName)
        {
            foreach (var c in go.GetComponents<Component>()) if (c != null && TypeMatches(c.GetType(), typeName)) return true;
            return false;
        }

        // Composant « Type » ou « Type#2 » (n-ième du même type).
        public static Component FindComponent(GameObject go, string typeKey)
        {
            string name = typeKey;
            int occurrence = 1;
            int hash = typeKey.IndexOf('#');
            if (hash > 0) { name = typeKey.Substring(0, hash); int.TryParse(typeKey.Substring(hash + 1), out occurrence); }
            int seen = 0;
            foreach (var c in go.GetComponents<Component>())
            {
                if (c == null || !string.Equals(c.GetType().Name, name, StringComparison.OrdinalIgnoreCase)) continue;
                if (++seen == occurrence) return c;
            }
            if (hash < 0) foreach (var c in go.GetComponents<Component>()) if (c != null && TypeMatches(c.GetType(), name)) return c;
            return null;
        }

        // Type de composant par nom court ou complet, dans tous les assemblies (Rigidbody, MyScript, UnityEngine.UI.Image…).
        public static Type ResolveComponentType(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var direct = Type.GetType(name);
            if (direct != null && typeof(Component).IsAssignableFrom(direct)) return direct;
            Type shortMatch = null;
            foreach (var type in TypeCache.GetTypesDerivedFrom<Component>())
            {
                if (type.IsAbstract) continue;
                if (string.Equals(type.FullName, name, StringComparison.OrdinalIgnoreCase)) return type;
                if (shortMatch == null && string.Equals(type.Name, name, StringComparison.OrdinalIgnoreCase)) shortMatch = type;
            }
            return shortMatch;
        }

        public static int MissingCount(GameObject go)
        {
            int n = 0;
            foreach (var c in go.GetComponents<Component>()) if (c == null) n++;
            return n;
        }

        public static Dictionary<string, object> Vec3(Vector3 v) { return Obj("x", v.x, "y", v.y, "z", v.z); }

        public static Dictionary<string, object> Describe(GameObject go)
        {
            var names = new List<object>();
            foreach (var c in go.GetComponents<Component>()) if (c != null) names.Add(c.GetType().Name);
            return Obj(
                "id", IdOf(go), "name", go.name, "path", PathOf(go.transform), "scene", go.scene.name,
                "active", go.activeInHierarchy, "tag", go.tag, "layer", LayerMask.LayerToName(go.layer),
                "components", names, "position", Vec3(go.transform.position), "missingReferences", MissingCount(go));
        }

        public static void MarkDirty(GameObject go)
        {
            if (go != null && go.scene.IsValid() && !EditorApplication.isPlaying) EditorSceneManager.MarkSceneDirty(go.scene);
        }

        public static string NormalizeAssetPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            path = path.Replace('\\', '/');
            if (path.Contains("..")) throw new ToolError("Chemin d'asset invalide : " + path);
            if (!path.StartsWith("Assets/") && !path.StartsWith("Packages/") && path != "Assets") path = "Assets/" + path;
            return path;
        }

        // ---- dossier de stockage des instantanés et points de contrôle

        public static string StoreDirectory(string kind)
        {
            string root = Directory.GetParent(Application.dataPath).FullName;
            string dir = Path.Combine(root, "Library", "Prefably", kind);
            Directory.CreateDirectory(dir);
            return dir;
        }

        public static string NewStoreId(string prefix)
        {
            return prefix + "-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6);
        }

        public static string StoreFile(string kind, string id)
        {
            if (string.IsNullOrEmpty(id) || id.Any(ch => !(char.IsLetterOrDigit(ch) || ch == '-' || ch == '_')))
                throw new ToolError("Identifiant invalide : " + id);
            return Path.Combine(StoreDirectory(kind), id + ".json");
        }

        public static void PruneStore(string kind, int keep)
        {
            var files = new DirectoryInfo(StoreDirectory(kind)).GetFiles("*.json").OrderByDescending(f => f.LastWriteTimeUtc).ToList();
            for (int i = keep; i < files.Count; i++) { try { files[i].Delete(); } catch (IOException) { } }
        }

        // ---- propriétés sérialisées

        public static bool IsIgnoredProperty(string name) { return IgnoredProperties.Contains(name); }

        // Valeurs de premier niveau d'un composant, typées (même format que l'écriture).
        public static Dictionary<string, object> ReadComponent(Component component, int arrayCap = 100)
        {
            var result = new Dictionary<string, object>();
            var so = new SerializedObject(component);
            var it = so.GetIterator();
            bool enter = true;
            while (it.NextVisible(enter))
            {
                enter = false;
                if (IsIgnoredProperty(it.name)) continue;
                result[it.propertyPath] = TypedProperties.Read(it, 0, arrayCap);
            }
            return result;
        }
    }

    // ------------------------------------------------------------------ lecture / écriture typées

    internal static class TypedProperties
    {
        private const int MaxDepth = 4;

        public static object Read(SerializedProperty p, int depth = 0, int arrayCap = 100)
        {
            switch (p.propertyType)
            {
                case SerializedPropertyType.Integer: return p.longValue;
                case SerializedPropertyType.Boolean: return p.boolValue;
                case SerializedPropertyType.Float:
                    return p.numericType == SerializedPropertyNumericType.Double ? p.doubleValue : (object)p.floatValue;
                case SerializedPropertyType.String: return p.stringValue;
                case SerializedPropertyType.Color:
                    { var c = p.colorValue; return SceneTools.Obj("r", c.r, "g", c.g, "b", c.b, "a", c.a); }
                case SerializedPropertyType.ObjectReference: return ReferenceToString(p.objectReferenceValue);
                case SerializedPropertyType.LayerMask: return (long)p.intValue;
                case SerializedPropertyType.Enum:
                    {
                        var names = p.enumNames;
                        int index = p.enumValueIndex;
                        return index >= 0 && index < names.Length ? (object)names[index] : (long)p.intValue;
                    }
                case SerializedPropertyType.ArraySize:
                case SerializedPropertyType.Character: return (long)p.intValue;
                case SerializedPropertyType.Vector2: { var v = p.vector2Value; return SceneTools.Obj("x", v.x, "y", v.y); }
                case SerializedPropertyType.Vector3: return SceneTools.Vec3(p.vector3Value);
                case SerializedPropertyType.Vector4: { var v = p.vector4Value; return SceneTools.Obj("x", v.x, "y", v.y, "z", v.z, "w", v.w); }
                case SerializedPropertyType.Quaternion: { var q = p.quaternionValue; return SceneTools.Obj("x", q.x, "y", q.y, "z", q.z, "w", q.w); }
                case SerializedPropertyType.Vector2Int: { var v = p.vector2IntValue; return SceneTools.Obj("x", v.x, "y", v.y); }
                case SerializedPropertyType.Vector3Int: { var v = p.vector3IntValue; return SceneTools.Obj("x", v.x, "y", v.y, "z", v.z); }
                case SerializedPropertyType.Rect: { var r = p.rectValue; return SceneTools.Obj("x", r.x, "y", r.y, "width", r.width, "height", r.height); }
                case SerializedPropertyType.Bounds: { var b = p.boundsValue; return SceneTools.Obj("center", SceneTools.Vec3(b.center), "size", SceneTools.Vec3(b.size)); }
                case SerializedPropertyType.AnimationCurve: return "(AnimationCurve)";
                case SerializedPropertyType.Gradient: return "(Gradient)";
                case SerializedPropertyType.ManagedReference: return "(ManagedReference)";
                case SerializedPropertyType.Generic:
                    if (depth >= MaxDepth) return "(profondeur max)";
                    if (p.isArray)
                    {
                        var list = new List<object>();
                        int count = Math.Min(p.arraySize, arrayCap);
                        for (int i = 0; i < count; i++) list.Add(Read(p.GetArrayElementAtIndex(i), depth + 1, arrayCap));
                        return list;
                    }
                    else
                    {
                        var dict = new Dictionary<string, object>();
                        var it = p.Copy();
                        var end = p.GetEndProperty();
                        bool enter = it.NextVisible(true);
                        while (enter && !SerializedProperty.EqualContents(it, end))
                        {
                            dict[it.name] = Read(it, depth + 1, arrayCap);
                            enter = it.NextVisible(false);
                        }
                        return dict;
                    }
                default: return "(" + p.propertyType + ")";
            }
        }

        private static object ReferenceToString(UnityEngine.Object obj)
        {
            if (obj == null) return null;
            if (obj is GameObject go && go.scene.IsValid()) return "scene:" + SceneTools.PathOf(go.transform);
            if (obj is Component c && c.gameObject.scene.IsValid()) return "scene:" + SceneTools.PathOf(c.transform);
            string path = AssetDatabase.GetAssetPath(obj);
            return string.IsNullOrEmpty(path) ? obj.name : path;
        }

        // ---- écriture

        // Écrit `value` (JSON) selon le type RÉEL du champ. `error` décrit pourquoi une valeur est refusée.
        public static bool Write(SerializedProperty p, object value, out string error)
        {
            error = null;
            try
            {
                switch (p.propertyType)
                {
                    case SerializedPropertyType.Boolean:
                        if (value is bool b) { p.boolValue = b; return true; }
                        if (value is string sb && bool.TryParse(sb, out bool parsedBool)) { p.boolValue = parsedBool; return true; }
                        return Fail(out error, p, "booléen attendu (true/false)");
                    case SerializedPropertyType.Integer:
                        if (TryLong(value, out long l)) { p.longValue = l; return true; }
                        return Fail(out error, p, "entier attendu");
                    case SerializedPropertyType.ArraySize:
                    case SerializedPropertyType.Character:
                        if (TryLong(value, out long n)) { p.intValue = (int)n; return true; }
                        return Fail(out error, p, "entier attendu");
                    case SerializedPropertyType.LayerMask:
                        if (TryLong(value, out long mask)) { p.intValue = (int)mask; return true; }
                        if (value is string layers) { p.intValue = LayerMask.GetMask(layers.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).ToArray()); return true; }
                        return Fail(out error, p, "masque (nombre) ou noms de layers attendus");
                    case SerializedPropertyType.Float:
                        if (TryDouble(value, out double d)) { p.doubleValue = d; return true; }
                        return Fail(out error, p, "nombre attendu");
                    case SerializedPropertyType.String:
                        if (value == null) return Fail(out error, p, "texte attendu (null refusé)");
                        p.stringValue = value is string text ? text : Convert.ToString(value, CultureInfo.InvariantCulture);
                        return true;
                    case SerializedPropertyType.Enum:
                        return WriteEnum(p, value, out error);
                    case SerializedPropertyType.Color:
                        return WriteColor(p, value, out error);
                    case SerializedPropertyType.Vector2:
                        { var v = p.vector2Value; var f = new[] { v.x, v.y }; if (!Floats(value, new[] { "x", "y" }, f)) return Fail(out error, p, "{x,y} attendu"); p.vector2Value = new Vector2(f[0], f[1]); return true; }
                    case SerializedPropertyType.Vector3:
                        { var v = p.vector3Value; var f = new[] { v.x, v.y, v.z }; if (!Floats(value, new[] { "x", "y", "z" }, f)) return Fail(out error, p, "{x,y,z} attendu"); p.vector3Value = new Vector3(f[0], f[1], f[2]); return true; }
                    case SerializedPropertyType.Vector4:
                        { var v = p.vector4Value; var f = new[] { v.x, v.y, v.z, v.w }; if (!Floats(value, new[] { "x", "y", "z", "w" }, f)) return Fail(out error, p, "{x,y,z,w} attendu"); p.vector4Value = new Vector4(f[0], f[1], f[2], f[3]); return true; }
                    case SerializedPropertyType.Quaternion:
                        return WriteQuaternion(p, value, out error);
                    case SerializedPropertyType.Vector2Int:
                        { var v = p.vector2IntValue; var f = new float[] { v.x, v.y }; if (!Floats(value, new[] { "x", "y" }, f)) return Fail(out error, p, "{x,y} attendu"); p.vector2IntValue = new Vector2Int(Mathf.RoundToInt(f[0]), Mathf.RoundToInt(f[1])); return true; }
                    case SerializedPropertyType.Vector3Int:
                        { var v = p.vector3IntValue; var f = new float[] { v.x, v.y, v.z }; if (!Floats(value, new[] { "x", "y", "z" }, f)) return Fail(out error, p, "{x,y,z} attendu"); p.vector3IntValue = new Vector3Int(Mathf.RoundToInt(f[0]), Mathf.RoundToInt(f[1]), Mathf.RoundToInt(f[2])); return true; }
                    case SerializedPropertyType.Rect:
                        { var r = p.rectValue; var f = new[] { r.x, r.y, r.width, r.height }; if (!Floats(value, new[] { "x", "y", "width", "height" }, f)) return Fail(out error, p, "{x,y,width,height} attendu"); p.rectValue = new Rect(f[0], f[1], f[2], f[3]); return true; }
                    case SerializedPropertyType.Bounds:
                        return WriteBounds(p, value, out error);
                    case SerializedPropertyType.ObjectReference:
                        return WriteReference(p, value, out error);
                    case SerializedPropertyType.Generic:
                        return WriteGeneric(p, value, out error);
                    default:
                        return Fail(out error, p, "type non pris en charge (" + p.propertyType + ")");
                }
            }
            catch (Exception ex)
            {
                error = p.propertyPath + " : " + ex.Message;
                return false;
            }
        }

        // Écriture depuis le texte brut du paramètre propertyValue : JSON si possible, sinon texte tel quel.
        public static bool WriteFromText(SerializedProperty p, string text, out string error)
        {
            if (p.propertyType == SerializedPropertyType.String) return Write(p, text, out error);
            if (MiniJson.TryParse(text, out var parsed)) return Write(p, parsed, out error);
            return Write(p, text, out error);
        }

        private static bool Fail(out string error, SerializedProperty p, string message)
        {
            error = p.propertyPath + " (" + p.propertyType + ") : " + message;
            return false;
        }

        private static bool TryLong(object v, out long result)
        {
            result = 0;
            if (v is long l) { result = l; return true; }
            if (v is double d) { if (Math.Abs(d - Math.Round(d)) > 1e-9) return false; result = (long)Math.Round(d); return true; }
            if (v is string s) return long.TryParse(s.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out result);
            return false;
        }

        private static bool TryDouble(object v, out double result)
        {
            result = 0;
            if (v is long l) { result = l; return true; }
            if (v is double d) { result = d; return true; }
            if (v is string s) return double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out result);
            return false;
        }

        // Remplit `target` depuis {clé: n}, [n, n, …] ou "n,n,n" ; une clé absente garde la valeur courante.
        private static bool Floats(object v, string[] keys, float[] target)
        {
            if (v is Dictionary<string, object> dict)
            {
                foreach (var pair in dict)
                {
                    int index = Array.IndexOf(keys, pair.Key);
                    if (index < 0) return false;
                    if (!TryDouble(pair.Value, out double d)) return false;
                    target[index] = (float)d;
                }
                return true;
            }
            IList items = v as IList;
            if (items == null && v is string s) items = s.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (items == null || items.Count == 0 || items.Count > target.Length) return false;
            for (int i = 0; i < items.Count; i++)
            {
                if (!TryDouble(items[i], out double d)) return false;
                target[i] = (float)d;
            }
            return true;
        }

        private static bool WriteEnum(SerializedProperty p, object value, out string error)
        {
            error = null;
            var names = p.enumNames;
            if (value is string name)
            {
                // Unity expose « Continuous Dynamic » : on accepte aussi « ContinuousDynamic » et « continuous_dynamic ».
                Func<string, string> key = s => s.Replace(" ", "").Replace("_", "").ToLowerInvariant();
                for (int i = 0; i < names.Length; i++)
                    if (key(names[i]) == key(name)) { p.enumValueIndex = i; return true; }
                if (!long.TryParse(name, out _)) return Fail(out error, p, "valeur « " + name + " » inconnue; valeurs : " + string.Join(", ", names));
            }
            if (TryLong(value, out long index))
            {
                if (index < 0 || index >= names.Length) return Fail(out error, p, "index " + index + " hors limites (0.." + (names.Length - 1) + ")");
                p.enumValueIndex = (int)index;
                return true;
            }
            return Fail(out error, p, "nom ou index d'enum attendu; valeurs : " + string.Join(", ", names));
        }

        private static bool WriteColor(SerializedProperty p, object value, out string error)
        {
            error = null;
            if (value is string html)
            {
                if (ColorUtility.TryParseHtmlString(html.Trim(), out Color parsed)) { p.colorValue = parsed; return true; }
                return Fail(out error, p, "couleur HTML invalide (#RRGGBB, #RRGGBBAA ou nom)");
            }
            var c = p.colorValue;
            var f = new[] { c.r, c.g, c.b, c.a };
            if (value is Dictionary<string, object> || value is IList)
            {
                if (!Floats(value, new[] { "r", "g", "b", "a" }, f)) return Fail(out error, p, "{r,g,b,a} attendu");
                p.colorValue = new Color(f[0], f[1], f[2], f[3]);
                return true;
            }
            return Fail(out error, p, "couleur attendue ({r,g,b,a}, [r,g,b,a] ou #RRGGBB)");
        }

        private static bool WriteQuaternion(SerializedProperty p, object value, out string error)
        {
            error = null;
            if (value is Dictionary<string, object> dict && dict.TryGetValue("euler", out var euler))
            {
                var f3 = new float[3];
                if (!Floats(euler, new[] { "x", "y", "z" }, f3)) return Fail(out error, p, "euler : {x,y,z} attendu");
                p.quaternionValue = Quaternion.Euler(f3[0], f3[1], f3[2]);
                return true;
            }
            if (value is IList list && list.Count == 3)
            {
                var f3 = new float[3];
                if (!Floats(value, new[] { "x", "y", "z" }, f3)) return Fail(out error, p, "[x,y,z] (angles) attendu");
                p.quaternionValue = Quaternion.Euler(f3[0], f3[1], f3[2]);
                return true;
            }
            var q = p.quaternionValue;
            var f = new[] { q.x, q.y, q.z, q.w };
            if (!Floats(value, new[] { "x", "y", "z", "w" }, f)) return Fail(out error, p, "{x,y,z,w}, {euler:{x,y,z}} ou [x,y,z] attendu");
            p.quaternionValue = new Quaternion(f[0], f[1], f[2], f[3]);
            return true;
        }

        private static bool WriteBounds(SerializedProperty p, object value, out string error)
        {
            error = null;
            var b = p.boundsValue;
            var center = new[] { b.center.x, b.center.y, b.center.z };
            var size = new[] { b.size.x, b.size.y, b.size.z };
            if (!(value is Dictionary<string, object> dict)) return Fail(out error, p, "{center:{x,y,z}, size:{x,y,z}} attendu");
            foreach (var pair in dict)
            {
                if (pair.Key == "center") { if (!Floats(pair.Value, new[] { "x", "y", "z" }, center)) return Fail(out error, p, "center invalide"); }
                else if (pair.Key == "size") { if (!Floats(pair.Value, new[] { "x", "y", "z" }, size)) return Fail(out error, p, "size invalide"); }
                else return Fail(out error, p, "clé inconnue « " + pair.Key + " »");
            }
            p.boundsValue = new Bounds(new Vector3(center[0], center[1], center[2]), new Vector3(size[0], size[1], size[2]));
            return true;
        }

        private static string ExpectedType(SerializedProperty p)
        {
            string t = p.type ?? "";
            int a = t.IndexOf('$');
            int b = t.LastIndexOf('>');
            return a >= 0 && b > a ? t.Substring(a + 1, b - a - 1) : "Object";
        }

        private static bool Assignable(UnityEngine.Object o, string expected)
        {
            if (expected == "Object") return true;
            for (var t = o.GetType(); t != null; t = t.BaseType) if (t.Name == expected) return true;
            return false;
        }

        private static bool WriteReference(SerializedProperty p, object value, out string error)
        {
            error = null;
            if (value == null || (value is string empty && empty.Length == 0)) { p.objectReferenceValue = null; return true; }
            if (!(value is string text)) return Fail(out error, p, "chemin d'asset (Assets/…), « scene:Chemin/Objet » ou identifiant attendu");
            string expected = ExpectedType(p);

            GameObject sceneObject = null;
            if (text.StartsWith("scene:", StringComparison.Ordinal)) sceneObject = SceneTools.FindByPath(text.Substring(6));
            else if (text.StartsWith("instance:", StringComparison.Ordinal) || text.StartsWith("GlobalObjectId", StringComparison.Ordinal)) sceneObject = SceneTools.ResolveId(text);
            if (text.StartsWith("scene:", StringComparison.Ordinal) || text.StartsWith("instance:", StringComparison.Ordinal) || text.StartsWith("GlobalObjectId", StringComparison.Ordinal))
            {
                if (sceneObject == null) return Fail(out error, p, "objet de scène introuvable : " + text);
                if (expected == "GameObject" || expected == "Object") { p.objectReferenceValue = sceneObject; return true; }
                var component = SceneTools.FindComponent(sceneObject, expected);
                if (component == null) return Fail(out error, p, "l'objet « " + sceneObject.name + " » n'a pas de composant " + expected);
                p.objectReferenceValue = component;
                return true;
            }

            string path = SceneTools.NormalizeAssetPath(text);
            foreach (var candidate in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                if (candidate == null || !Assignable(candidate, expected)) continue;
                p.objectReferenceValue = candidate;
                return true;
            }
            var main = AssetDatabase.LoadMainAssetAtPath(path);
            if (main == null) return Fail(out error, p, "asset introuvable : " + path);
            if (main is GameObject prefab && expected != "GameObject")
            {
                var component = SceneTools.FindComponent(prefab, expected);
                if (component != null) { p.objectReferenceValue = component; return true; }
            }
            return Fail(out error, p, "type incompatible : « " + path + " » est un " + main.GetType().Name + ", " + expected + " attendu");
        }

        private static bool WriteGeneric(SerializedProperty p, object value, out string error)
        {
            error = null;
            if (p.isArray)
            {
                if (!(value is IList list)) return Fail(out error, p, "tableau attendu");
                p.arraySize = list.Count;
                for (int i = 0; i < list.Count; i++)
                    if (!Write(p.GetArrayElementAtIndex(i), list[i], out error)) return false;
                return true;
            }
            if (!(value is Dictionary<string, object> dict)) return Fail(out error, p, "objet {champ: valeur} attendu");
            foreach (var pair in dict)
            {
                var child = p.FindPropertyRelative(pair.Key);
                if (child == null) return Fail(out error, p, "champ inconnu « " + pair.Key + " »");
                if (!Write(child, pair.Value, out error)) return false;
            }
            return true;
        }
    }

    // ------------------------------------------------------------------ outils

    public static class MCPSceneTools
    {
        internal static void Run(Action<bool, string> cb, Func<object> body)
        {
            try { cb(true, MiniJson.Serialize(body())); }
            catch (ToolError ex) { cb(false, ex.Message); }
            catch (Exception ex) { cb(false, ex.GetType().Name + " : " + ex.Message); }
        }

        [InitializeOnLoadMethod]
        private static void RegisterTools()
        {
            MCPRegistry.RegisterTool("query_gameobjects", "Recherche structurée de GameObjects avec identifiant stable", "gameobjects", "{}",
                (args, cb) => Run(cb, () => Query(Args.Of(args))));
            MCPRegistry.RegisterTool("batch_transform_objects", "Transformation / re-parentage en lot", "gameobjects", "{}",
                (args, cb) => Run(cb, () => BatchTransform(Args.Of(args))));
            MCPRegistry.RegisterTool("batch_component_update", "Modification typée d'une propriété sur plusieurs objets", "components", "{}",
                (args, cb) => Run(cb, () => BatchComponentUpdate(Args.Of(args))));
            MCPRegistry.RegisterTool("scene_diff_snapshot", "Instantané de scène et comparaison", "inspection", "{}",
                (args, cb) => Run(cb, () => SnapshotTool(Args.Of(args))));
            MCPRegistry.RegisterTool("scene_checkpoint", "Point de contrôle de scène (création / restauration)", "scenes", "{}",
                (args, cb) => Run(cb, () => CheckpointTool(Args.Of(args))));
            MCPRegistry.RegisterTool("asset_exists", "Vérifie qu'un asset existe", "assets", "{}",
                (args, cb) => Run(cb, () => AssetExists(Args.Of(args))));
        }

        // ---------------------------------------------------------------- asset_exists

        private static object AssetExists(Dictionary<string, object> a)
        {
            string path = SceneTools.NormalizeAssetPath(Args.Str(a, "path"));
            if (string.IsNullOrEmpty(path)) throw new ToolError("path est requis");
            bool folder = AssetDatabase.IsValidFolder(path);
            var main = folder ? null : AssetDatabase.LoadMainAssetAtPath(path);
            return SceneTools.Obj("exists", folder || main != null, "path", path, "type", folder ? "Folder" : main != null ? main.GetType().Name : null);
        }

        // ---------------------------------------------------------------- query_gameobjects

        private static object Query(Dictionary<string, object> a)
        {
            int limit = Math.Max(1, Math.Min(1000, Args.Int(a, "limit", 200)));
            string nameEquals = Args.Str(a, "nameEquals");
            string nameContains = Args.Str(a, "nameContains");
            string pathEquals = Args.Str(a, "pathEquals");
            string pathContains = Args.Str(a, "pathContains");
            string componentType = Args.Str(a, "componentType");
            string withoutType = Args.Str(a, "withoutComponentType");
            string tag = Args.Str(a, "tag");
            string layer = Args.Str(a, "layer");
            string scene = Args.Str(a, "scene");
            bool hasActive = a.ContainsKey("active") && a["active"] != null;
            bool active = Args.Bool(a, "active");
            bool onlyMissing = Args.Bool(a, "hasMissingReferences");
            var ids = Args.Strings(a, "ids");

            IEnumerable<GameObject> candidates = ids.Count > 0
                ? ids.Select(SceneTools.ResolveId).Where(go => go != null)
                : SceneTools.AllObjects(scene.Length > 0 ? scene : null);

            var objects = new List<object>();
            var foundIds = new List<object>();
            bool truncated = false;
            foreach (var go in candidates)
            {
                if (nameEquals.Length > 0 && go.name != nameEquals) continue;
                if (nameContains.Length > 0 && go.name.IndexOf(nameContains, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (hasActive && go.activeInHierarchy != active) continue;
                if (tag.Length > 0 && go.tag != tag) continue;
                if (layer.Length > 0 && LayerMask.LayerToName(go.layer) != layer) continue;
                if (componentType.Length > 0 && !SceneTools.HasComponent(go, componentType)) continue;
                if (withoutType.Length > 0 && SceneTools.HasComponent(go, withoutType)) continue;
                if (onlyMissing && SceneTools.MissingCount(go) == 0) continue;
                if (pathEquals.Length > 0 || pathContains.Length > 0)
                {
                    string path = SceneTools.PathOf(go.transform);
                    if (pathEquals.Length > 0 && path != pathEquals) continue;
                    if (pathContains.Length > 0 && path.IndexOf(pathContains, StringComparison.OrdinalIgnoreCase) < 0) continue;
                }
                if (objects.Count >= limit) { truncated = true; break; }
                var described = SceneTools.Describe(go);
                objects.Add(described);
                foundIds.Add(described["id"]);
            }
            return SceneTools.Obj("count", (long)objects.Count, "truncated", truncated, "ids", foundIds, "objects", objects);
        }

        // ---------------------------------------------------------------- batch_transform_objects

        private sealed class TransformPlan
        {
            public string Id;
            public GameObject Target;
            public Transform NewParent;
            public string Error;
        }

        private static bool HasAxes(Dictionary<string, object> d) { return d != null && d.Count > 0; }

        private static float Axis(Dictionary<string, object> d, string key, float current, bool relative, bool multiply)
        {
            if (d == null || !d.TryGetValue(key, out var v) || v == null) return current;
            float value = (float)Convert.ToDouble(v, CultureInfo.InvariantCulture);
            return relative ? (multiply ? current * value : current + value) : value;
        }

        private static object BatchTransform(Dictionary<string, object> a)
        {
            var ids = Args.Strings(a, "ids");
            if (ids.Count == 0) throw new ToolError("ids est requis (liste non vide d'identifiants stables)");
            if (ids.Count > 1000) throw new ToolError("1000 objets maximum par appel");
            var position = Args.Dict(a, "position");
            var rotation = Args.Dict(a, "rotation");
            var scale = Args.Dict(a, "scale");
            bool local = Args.Str(a, "space", "world") == "local";
            bool relative = Args.Str(a, "mode", "absolute") == "relative";
            bool dryRun = Args.Bool(a, "dryRun");
            bool allowPartial = Args.Bool(a, "allowPartial");
            bool changeParent = a.ContainsKey("parentPath");
            string parentPath = Args.Str(a, "parentPath");
            if (!HasAxes(position) && !HasAxes(rotation) && !HasAxes(scale) && !changeParent)
                throw new ToolError("Rien à faire : fournir position, rotation, scale ou parentPath");

            Transform newParent = null;
            if (changeParent && parentPath.Length > 0)
            {
                var parentObject = SceneTools.FindByPath(parentPath);
                if (parentObject == null) throw new ToolError("Parent introuvable : " + parentPath);
                newParent = parentObject.transform;
            }

            // 1) validation de toutes les cibles avant la moindre écriture
            var plans = new List<TransformPlan>();
            foreach (var id in ids)
            {
                var plan = new TransformPlan { Id = id, Target = SceneTools.ResolveId(id) };
                if (plan.Target == null) plan.Error = "objet introuvable (supprimé ou identifiant périmé)";
                else if (changeParent && newParent != null && (newParent == plan.Target.transform || newParent.IsChildOf(plan.Target.transform)))
                    plan.Error = "un objet ne peut pas devenir enfant de lui-même ou d'un de ses descendants";
                else plan.NewParent = newParent;
                plans.Add(plan);
            }
            bool anyInvalid = plans.Any(p => p.Error != null);

            // 2) application
            var results = new List<object>();
            int modified = 0, failed = 0;
            bool apply = !dryRun && (!anyInvalid || allowPartial);
            if (apply)
            {
                Undo.IncrementCurrentGroup();
                Undo.SetCurrentGroupName("Prefably : batch_transform_objects");
            }
            int group = Undo.GetCurrentGroup();
            foreach (var plan in plans)
            {
                string path = plan.Target != null ? SceneTools.PathOf(plan.Target.transform) : null;
                if (plan.Error != null) { failed++; results.Add(SceneTools.Obj("id", plan.Id, "path", path, "status", "error", "error", plan.Error)); continue; }
                if (!apply)
                {
                    string status = dryRun ? "ok" : "not_applied";
                    results.Add(SceneTools.Obj("id", plan.Id, "path", path, "status", status));
                    continue;
                }
                var t = plan.Target.transform;
                Undo.RecordObject(t, "Prefably : transform");
                if (changeParent) Undo.SetTransformParent(t, plan.NewParent, "Prefably : parent");
                if (HasAxes(position))
                {
                    var cur = local ? t.localPosition : t.position;
                    var next = new Vector3(Axis(position, "x", cur.x, relative, false), Axis(position, "y", cur.y, relative, false), Axis(position, "z", cur.z, relative, false));
                    if (local) t.localPosition = next; else t.position = next;
                }
                if (HasAxes(rotation))
                {
                    var cur = local ? t.localEulerAngles : t.eulerAngles;
                    var next = new Vector3(Axis(rotation, "x", cur.x, relative, false), Axis(rotation, "y", cur.y, relative, false), Axis(rotation, "z", cur.z, relative, false));
                    if (local) t.localEulerAngles = next; else t.eulerAngles = next;
                }
                if (HasAxes(scale))
                {
                    var cur = t.localScale;
                    t.localScale = new Vector3(Axis(scale, "x", cur.x, relative, true), Axis(scale, "y", cur.y, relative, true), Axis(scale, "z", cur.z, relative, true));
                }
                SceneTools.MarkDirty(plan.Target);
                modified++;
                results.Add(SceneTools.Obj("id", plan.Id, "path", SceneTools.PathOf(t), "status", "modified"));
            }
            if (apply) Undo.CollapseUndoOperations(group);
            return SceneTools.Obj("modified", (long)modified, "failed", (long)failed, "dryRun", dryRun,
                "applied", apply, "results", results);
        }

        // ---------------------------------------------------------------- batch_component_update

        private static object BatchComponentUpdate(Dictionary<string, object> a)
        {
            var ids = Args.Strings(a, "ids");
            string componentType = Args.Str(a, "componentType");
            string propertyPath = Args.Str(a, "propertyPath");
            if (ids.Count == 0) throw new ToolError("ids est requis (liste non vide d'identifiants stables)");
            if (ids.Count > 1000) throw new ToolError("1000 objets maximum par appel");
            if (componentType.Length == 0) throw new ToolError("componentType est requis");
            if (propertyPath.Length == 0) throw new ToolError("propertyPath est requis");
            if (!a.ContainsKey("value")) throw new ToolError("value est requis");
            object value = a["value"];
            bool dryRun = Args.Bool(a, "dryRun");
            bool allowPartial = Args.Bool(a, "allowPartial");

            // 1) validation : écriture à blanc sur un SerializedObject jeté (aucun Apply)
            var checks = new List<KeyValuePair<string, Dictionary<string, object>>>();
            var targets = new List<Component>();
            int invalid = 0;
            foreach (var id in ids)
            {
                var go = SceneTools.ResolveId(id);
                string error = null;
                object previous = null;
                Component component = null;
                string path = null;
                if (go == null) error = "objet introuvable (supprimé ou identifiant périmé)";
                else
                {
                    path = SceneTools.PathOf(go.transform);
                    component = SceneTools.FindComponent(go, componentType);
                    if (component == null) error = "composant " + componentType + " absent";
                    else
                    {
                        var so = new SerializedObject(component);
                        var prop = so.FindProperty(propertyPath);
                        if (prop == null) error = "propriété introuvable : " + propertyPath;
                        else { previous = TypedProperties.Read(prop); TypedProperties.Write(prop, value, out error); }
                    }
                }
                if (error != null) invalid++;
                var entry = SceneTools.Obj("id", id, "path", path, "status", error != null ? "error" : (dryRun ? "ok" : "pending"));
                if (error != null) entry["error"] = error; else { entry["previous"] = previous; entry["value"] = value; }
                checks.Add(new KeyValuePair<string, Dictionary<string, object>>(id, entry));
                targets.Add(error == null ? component : null);
            }

            // 2) application aux objets valides (tous, ou aucun si une cible est invalide et allowPartial est faux)
            bool apply = !dryRun && (invalid == 0 || allowPartial);
            int modified = 0;
            if (apply)
            {
                Undo.IncrementCurrentGroup();
                Undo.SetCurrentGroupName("Prefably : batch_component_update");
                int group = Undo.GetCurrentGroup();
                for (int i = 0; i < targets.Count; i++)
                {
                    if (targets[i] == null) continue;
                    var so = new SerializedObject(targets[i]);
                    var prop = so.FindProperty(propertyPath);
                    if (TypedProperties.Write(prop, value, out string error)) { so.ApplyModifiedProperties(); SceneTools.MarkDirty(targets[i].gameObject); modified++; checks[i].Value["status"] = "modified"; }
                    else { checks[i].Value["status"] = "error"; checks[i].Value["error"] = error; }
                }
                Undo.CollapseUndoOperations(group);
            }
            else if (!dryRun)
            {
                foreach (var check in checks) if ((string)check.Value["status"] == "pending") check.Value["status"] = "not_applied";
            }
            int failed = checks.Count(c => (string)c.Value["status"] == "error");
            return SceneTools.Obj("modified", (long)modified, "failed", (long)failed, "dryRun", dryRun, "applied", apply,
                "results", checks.Select(c => (object)c.Value).ToList());
        }

        // ---------------------------------------------------------------- instantanés

        private static Dictionary<string, object> RecordObject(GameObject go, bool withValues)
        {
            var components = new Dictionary<string, object>();
            var counts = new Dictionary<string, int>();
            foreach (var c in go.GetComponents<Component>())
            {
                if (c == null) continue;
                string name = c.GetType().Name;
                counts.TryGetValue(name, out int n);
                counts[name] = ++n;
                string key = n == 1 ? name : name + "#" + n;
                components[key] = withValues ? (object)SceneTools.ReadComponent(c, 50) : true;
            }
            var parent = go.transform.parent;
            return SceneTools.Obj(
                "id", SceneTools.IdOf(go), "name", go.name, "path", SceneTools.PathOf(go.transform),
                "parentId", parent != null ? SceneTools.IdOf(parent.gameObject) : null,
                "parentPath", parent != null ? SceneTools.PathOf(parent) : null,
                "siblingIndex", (long)go.transform.GetSiblingIndex(),
                "active", go.activeSelf, "tag", go.tag, "layer", LayerMask.LayerToName(go.layer),
                "components", components, "missingReferences", (long)SceneTools.MissingCount(go));
        }

        private static List<GameObject> ScopeObjects(string rootPath, List<string> ids, bool allowWholeScene)
        {
            var result = new List<GameObject>();
            if (ids != null && ids.Count > 0)
            {
                foreach (var id in ids) { var go = SceneTools.ResolveId(id); if (go != null) result.AddRange(SceneTools.Subtree(go)); }
                return result.Distinct().ToList();
            }
            if (!string.IsNullOrEmpty(rootPath))
            {
                var root = SceneTools.FindByPath(rootPath);
                if (root == null) throw new ToolError("rootPath introuvable : " + rootPath);
                return SceneTools.Subtree(root).ToList();
            }
            if (!allowWholeScene) throw new ToolError("Périmètre requis : fournir ids ou rootPath");
            return SceneTools.AllObjects().ToList();
        }

        private const int MaxSnapshotObjects = 5000;

        // Normalise (nombres, types) en passant par le JSON : deux captures deviennent comparables.
        private static object Normalize(object value) { return MiniJson.Parse(MiniJson.Serialize(value)); }

        private static object SnapshotTool(Dictionary<string, object> a)
        {
            string action = Args.Str(a, "action", "capture");
            if (action == "capture") return CaptureSnapshot(a);
            if (action == "compare") return CompareSnapshot(a);
            throw new ToolError("action inconnue : " + action + " (capture ou compare)");
        }

        private static object CaptureSnapshot(Dictionary<string, object> a)
        {
            string rootPath = Args.Str(a, "rootPath");
            var objects = ScopeObjects(rootPath, null, true);
            if (objects.Count > MaxSnapshotObjects) throw new ToolError("Scène trop grande pour un instantané (" + objects.Count + " objets, " + MaxSnapshotObjects + " maximum) : limitez-la avec rootPath");
            var records = new List<object>();
            foreach (var go in objects) records.Add(RecordObject(go, true));
            string id = SceneTools.NewStoreId("snap");
            var snapshot = SceneTools.Obj("version", 1L, "id", id, "rootPath", rootPath, "createdAt", DateTime.UtcNow.ToString("o"), "objects", records);
            File.WriteAllText(SceneTools.StoreFile("snapshots", id), MiniJson.Serialize(snapshot), Encoding.UTF8);
            SceneTools.PruneStore("snapshots", 20);
            return SceneTools.Obj("snapshotId", id, "objectCount", (long)records.Count);
        }

        private static Dictionary<string, object> LoadStore(string kind, string id)
        {
            string file = SceneTools.StoreFile(kind, id);
            if (!File.Exists(file)) throw new ToolError((kind == "snapshots" ? "Instantané" : "Point de contrôle") + " introuvable : " + id + " (conservés 20 derniers, effacés avec le dossier Library)");
            return (Dictionary<string, object>)MiniJson.Parse(File.ReadAllText(file, Encoding.UTF8));
        }

        private static bool IsAllowed(string id, string path, List<string> allowed)
        {
            foreach (var item in allowed)
            {
                if (item == id || item == path) return true;
                if (path != null && path.StartsWith(item + "/", StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static void Diff(string field, object before, object after, List<object> changes)
        {
            if (changes.Count >= 50 || MiniJson.Equal(before, after)) return;
            if (before is Dictionary<string, object> db && after is Dictionary<string, object> da)
            {
                foreach (var key in db.Keys.Union(da.Keys))
                {
                    db.TryGetValue(key, out var b);
                    da.TryGetValue(key, out var n);
                    Diff(field.Length == 0 ? key : field + "." + key, b, n, changes);
                }
                return;
            }
            changes.Add(SceneTools.Obj("field", field, "before", before, "after", after));
        }

        private static object CompareSnapshot(Dictionary<string, object> a)
        {
            string snapshotId = Args.Str(a, "snapshotId");
            if (snapshotId.Length == 0) throw new ToolError("snapshotId est requis pour compare");
            var allowed = Args.Strings(a, "allowed");
            var snapshot = LoadStore("snapshots", snapshotId);
            string rootPath = Args.Str(snapshot, "rootPath");

            var before = new Dictionary<string, Dictionary<string, object>>();
            foreach (var item in (List<object>)snapshot["objects"]) { var d = (Dictionary<string, object>)item; before[(string)d["id"]] = d; }
            var after = new Dictionary<string, Dictionary<string, object>>();
            var missing = new List<object>();
            foreach (var go in ScopeObjects(rootPath, null, true))
            {
                var record = (Dictionary<string, object>)Normalize(RecordObject(go, true));
                after[(string)record["id"]] = record;
                if ((long)record["missingReferences"] > 0) missing.Add(SceneTools.Obj("id", record["id"], "path", record["path"]));
            }

            var added = new List<object>();
            var removed = new List<object>();
            var changed = new List<object>();
            var unexpected = new List<object>();
            foreach (var pair in after)
            {
                if (before.ContainsKey(pair.Key)) continue;
                var entry = SceneTools.Obj("kind", "added", "id", pair.Key, "path", pair.Value["path"]);
                added.Add(entry);
                if (!IsAllowed(pair.Key, (string)pair.Value["path"], allowed)) unexpected.Add(entry);
            }
            foreach (var pair in before)
            {
                if (after.ContainsKey(pair.Key)) continue;
                var entry = SceneTools.Obj("kind", "removed", "id", pair.Key, "path", pair.Value["path"]);
                removed.Add(entry);
                if (!IsAllowed(pair.Key, (string)pair.Value["path"], allowed)) unexpected.Add(entry);
            }
            foreach (var pair in after)
            {
                if (!before.TryGetValue(pair.Key, out var old)) continue;
                var changes = new List<object>();
                Diff("", old, pair.Value, changes);
                if (changes.Count == 0) continue;
                // « path » et « parentPath » changent avec un renommage ou un déplacement du parent : déjà couverts par name/parentId.
                // L'ordre entre frères (siblingIndex) bouge dès qu'un voisin est ajouté ou supprimé : bruit, pas un changement de l'objet.
                changes = changes.Where(c => { string f = (string)((Dictionary<string, object>)c)["field"]; return f != "path" && f != "parentPath" && f != "siblingIndex"; }).ToList();
                if (changes.Count == 0) continue;
                var entry = SceneTools.Obj("kind", "changed", "id", pair.Key, "path", pair.Value["path"], "previousPath", old["path"], "changes", changes);
                changed.Add(entry);
                if (!IsAllowed(pair.Key, (string)pair.Value["path"], allowed)) unexpected.Add(entry);
            }
            return SceneTools.Obj("identical", added.Count + removed.Count + changed.Count == 0,
                "added", added, "removed", removed, "changed", changed, "missingReferences", missing, "unexpectedChanges", unexpected,
                "compared", (long)after.Count);
        }

        // ---------------------------------------------------------------- points de contrôle (réversibilité)
        //
        // create  : état AVANT du lot (objets, valeurs de composants, fichiers d'assets listés).
        // seal    : état APRÈS l'application du lot.
        // restore : remet l'état d'avant, mais seulement ce qui est encore tel que le lot l'a laissé. Ce qui a été
        //           modifié depuis (par l'utilisateur, un autre outil, un autre lot) est un CONFLIT : rapporté, jamais
        //           écrasé en silence (sauf conflictPolicy=overwrite, explicite).
        // Une seule règle pour chaque champ d'objet, propriété de composant ou fichier : avant = B, après (scellé) = A,
        // maintenant = C. C == B : rien à faire. C == A : on restaure B. Sinon : conflit.

        private const int MaxCheckpointAssets = 200;
        private const long MaxCheckpointAssetBytes = 200L * 1024 * 1024;

        private static object CheckpointTool(Dictionary<string, object> a)
        {
            string action = Args.Str(a, "action", "create");
            switch (action)
            {
                case "create": return CreateCheckpoint(a);
                case "seal": return SealCheckpoint(a);
                case "restore": return RestoreCheckpoint(a);
                case "status": return CheckpointStatus(a);
                case "discard": return DiscardCheckpoint(a);
                default: throw new ToolError("action inconnue : " + action + " (create, seal, restore, status ou discard)");
            }
        }

        private static string ProjectRoot() { return Directory.GetParent(Application.dataPath).FullName; }

        private static string AssetBackupDir(string checkpointId) { return Path.Combine(SceneTools.StoreDirectory("checkpoints"), checkpointId + "_assets"); }

        private static string FileHash(string path)
        {
            if (!File.Exists(path)) return null;
            using (var sha = System.Security.Cryptography.SHA1.Create())
            using (var stream = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        private static string AssetFullPath(string assetPath) { return Path.Combine(ProjectRoot(), assetPath.Replace('/', Path.DirectorySeparatorChar)); }

        private static List<string> CheckpointAssetPaths(Dictionary<string, object> a)
        {
            var paths = new List<string>();
            foreach (var raw in Args.Strings(a, "assetPaths"))
            {
                string path = SceneTools.NormalizeAssetPath(raw);
                if (!path.StartsWith("Assets/") || path.EndsWith(".meta")) throw new ToolError("assetPaths : chemin invalide « " + raw + " » (fichier sous Assets/ attendu)");
                if (AssetDatabase.IsValidFolder(path)) throw new ToolError("assetPaths : « " + path + " » est un dossier (indiquer les fichiers)");
                if (!paths.Contains(path)) paths.Add(path);
            }
            if (paths.Count > MaxCheckpointAssets) throw new ToolError("assetPaths : " + MaxCheckpointAssets + " fichiers au plus");
            return paths;
        }

        private static object CreateCheckpoint(Dictionary<string, object> a)
        {
            var assetPaths = CheckpointAssetPaths(a);
            var ids = Args.Strings(a, "ids");
            string rootPath = Args.Str(a, "rootPath");
            var objects = ids.Count == 0 && rootPath.Length == 0 && assetPaths.Count > 0
                ? new List<GameObject>()
                : ScopeObjects(rootPath, ids, false);
            if (objects.Count == 0 && assetPaths.Count == 0) throw new ToolError("Aucun objet ni asset dans le périmètre");
            if (objects.Count > MaxSnapshotObjects) throw new ToolError("Périmètre trop grand (" + objects.Count + " objets, " + MaxSnapshotObjects + " maximum)");

            string id = SceneTools.NewStoreId("chk");
            var records = new List<object>();
            var notRestorable = new List<object>();
            foreach (var go in objects)
            {
                records.Add(RecordObject(go, true));
                if (SceneTools.MissingCount(go) > 0) notRestorable.Add(SceneTools.Obj("kind", "object", "path", SceneTools.PathOf(go.transform), "reason", "script manquant : non couvert"));
            }

            var assets = new List<object>();
            long totalBytes = 0;
            if (assetPaths.Count > 0)
            {
                string backupDir = AssetBackupDir(id);
                Directory.CreateDirectory(backupDir);
                for (int i = 0; i < assetPaths.Count; i++)
                {
                    string full = AssetFullPath(assetPaths[i]);
                    bool existed = File.Exists(full);
                    string hash = FileHash(full);
                    string backup = null;
                    if (existed)
                    {
                        totalBytes += new FileInfo(full).Length;
                        if (totalBytes > MaxCheckpointAssetBytes) throw new ToolError("Fichiers d'assets trop volumineux pour une sauvegarde (" + (MaxCheckpointAssetBytes / 1024 / 1024) + " Mo maximum)");
                        backup = "a" + i;
                        File.Copy(full, Path.Combine(backupDir, backup), true);
                        if (File.Exists(full + ".meta")) File.Copy(full + ".meta", Path.Combine(backupDir, backup + ".meta"), true);
                    }
                    assets.Add(SceneTools.Obj("path", assetPaths[i], "existed", existed, "hash", hash, "backup", backup));
                }
            }

            var checkpoint = SceneTools.Obj("version", 2L, "id", id, "label", Args.Str(a, "label"), "createdAt", DateTime.UtcNow.ToString("o"),
                "objects", records, "assets", assets);
            File.WriteAllText(SceneTools.StoreFile("checkpoints", id), MiniJson.Serialize(checkpoint), Encoding.UTF8);
            SceneTools.PruneStore("checkpoints", 20);
            foreach (var dir in new DirectoryInfo(SceneTools.StoreDirectory("checkpoints")).GetDirectories("*_assets"))
                if (!File.Exists(Path.Combine(dir.Parent.FullName, dir.Name.Substring(0, dir.Name.Length - 7) + ".json"))) { try { dir.Delete(true); } catch (IOException) { } }
            return SceneTools.Obj("checkpointId", id, "objectCount", (long)records.Count, "assetCount", (long)assets.Count, "sealed", false, "notRestorable", notRestorable);
        }

        private static Dictionary<string, object> LoadCheckpoint(Dictionary<string, object> a)
        {
            string id = Args.Str(a, "checkpointId");
            if (id.Length == 0) throw new ToolError("checkpointId est requis");
            return LoadStore("checkpoints", id);
        }

        private static object SealCheckpoint(Dictionary<string, object> a)
        {
            var checkpoint = LoadCheckpoint(a);
            string id = (string)checkpoint["id"];
            if (checkpoint.ContainsKey("after")) throw new ToolError("Point de contrôle déjà scellé : " + id);
            var afterObjects = new Dictionary<string, object>();
            int changedObjects = 0;
            foreach (var item in (List<object>)checkpoint["objects"])
            {
                var before = (Dictionary<string, object>)item;
                var go = SceneTools.ResolveId((string)before["id"]);
                if (go == null) { afterObjects[(string)before["id"]] = null; changedObjects++; continue; }
                var now = (Dictionary<string, object>)Normalize(RecordObject(go, true));
                afterObjects[(string)before["id"]] = now;
                if (!MiniJson.Equal(Flatten(before), Flatten(now))) changedObjects++;
            }
            var afterAssets = new Dictionary<string, object>();
            int changedAssets = 0;
            if (checkpoint.TryGetValue("assets", out var assetList) && assetList is List<object> list)
                foreach (var item in list)
                {
                    var asset = (Dictionary<string, object>)item;
                    string hash = FileHash(AssetFullPath((string)asset["path"]));
                    afterAssets[(string)asset["path"]] = hash;
                    if (hash != asset["hash"] as string) changedAssets++;
                }
            checkpoint["after"] = SceneTools.Obj("objects", afterObjects, "assets", afterAssets, "sealedAt", DateTime.UtcNow.ToString("o"));
            File.WriteAllText(SceneTools.StoreFile("checkpoints", id), MiniJson.Serialize(checkpoint), Encoding.UTF8);
            return SceneTools.Obj("checkpointId", id, "sealed", true, "changedObjects", (long)changedObjects, "changedAssets", (long)changedAssets);
        }

        private static object CheckpointStatus(Dictionary<string, object> a)
        {
            var checkpoint = LoadCheckpoint(a);
            int assets = checkpoint.TryGetValue("assets", out var list) && list is List<object> l ? l.Count : 0;
            return SceneTools.Obj("checkpointId", checkpoint["id"], "label", checkpoint["label"], "createdAt", checkpoint["createdAt"],
                "sealed", checkpoint.ContainsKey("after"), "objectCount", (long)((List<object>)checkpoint["objects"]).Count, "assetCount", (long)assets);
        }

        private static object DiscardCheckpoint(Dictionary<string, object> a)
        {
            string id = Args.Str(a, "checkpointId");
            string file = SceneTools.StoreFile("checkpoints", id);
            bool existed = File.Exists(file);
            if (existed) File.Delete(file);
            string dir = AssetBackupDir(id);
            if (Directory.Exists(dir)) { try { Directory.Delete(dir, true); } catch (IOException) { } }
            return SceneTools.Obj("checkpointId", id, "discarded", existed);
        }

        // Champs comparables d'un objet : name, active, tag, layer, parentId, et chaque propriété de composant.
        private static Dictionary<string, object> Flatten(Dictionary<string, object> record)
        {
            var flat = new Dictionary<string, object>();
            foreach (var key in new[] { "name", "active", "tag", "layer", "parentId" })
                flat[key] = record != null && record.TryGetValue(key, out var v) ? v : null;
            if (record != null && record.TryGetValue("components", out var comps) && comps is Dictionary<string, object> map)
                foreach (var c in map)
                    if (c.Value is Dictionary<string, object> props)
                        foreach (var p in props) flat["components." + c.Key + "|" + p.Key] = p.Value;
                    else flat["components." + c.Key + "|"] = true;
            return flat;
        }

        private static string ApplyField(GameObject go, string key, object value)
        {
            switch (key)
            {
                case "name": go.name = Convert.ToString(value); return null;
                case "active": go.SetActive(value is bool b && b); return null;
                case "tag":
                    try { go.tag = Convert.ToString(value); return null; }
                    catch (UnityException) { return "tag inconnu « " + value + " »"; }
                case "layer":
                    { int layer = LayerMask.NameToLayer(Convert.ToString(value) ?? ""); if (layer < 0) return "layer inconnu « " + value + " »"; go.layer = layer; return null; }
                case "parentId":
                    {
                        Transform parent = null;
                        if (value != null)
                        {
                            var parentObject = SceneTools.ResolveId((string)value);
                            if (parentObject == null) return "ancien parent supprimé";
                            parent = parentObject.transform;
                        }
                        if (go.transform.parent != parent) Undo.SetTransformParent(go.transform, parent, "Prefably : parent");
                        return null;
                    }
            }
            if (!key.StartsWith("components.", StringComparison.Ordinal)) return "champ inconnu";
            int bar = key.IndexOf('|');
            string componentKey = key.Substring(11, bar - 11), property = key.Substring(bar + 1);
            if (property.Length == 0) return null;
            var component = SceneTools.FindComponent(go, componentKey);
            if (component == null) return "composant " + componentKey + " supprimé : non recréé";
            var so = new SerializedObject(component);
            var sp = so.FindProperty(property);
            if (sp == null) return "propriété " + property + " introuvable";
            if (!TypedProperties.Write(sp, value, out string error)) return error;
            so.ApplyModifiedProperties();
            return null;
        }

        private static void AddConflict(List<object> conflicts, string kind, string path, string field, object before, object current, object expected)
        {
            if (conflicts.Count < 200)
                conflicts.Add(SceneTools.Obj("kind", kind, "path", path, "field", field, "before", before, "current", current, "expectedAfter", expected));
        }

        private static object RestoreCheckpoint(Dictionary<string, object> a)
        {
            var checkpoint = LoadCheckpoint(a);
            string id = (string)checkpoint["id"];
            string policy = Args.Str(a, "conflictPolicy", "skip");
            if (policy != "skip" && policy != "abort" && policy != "overwrite") throw new ToolError("conflictPolicy inconnue : " + policy + " (skip, abort ou overwrite)");
            bool dryRun = Args.Bool(a, "dryRun");
            bool sealedState = checkpoint.ContainsKey("after");
            if (!sealedState && policy != "overwrite")
                throw new ToolError("Point de contrôle non scellé : les modifications faites depuis le lot ne peuvent pas être détectées. Scellez-le (action seal) juste après l'application du lot, ou passez conflictPolicy=overwrite pour tout écraser.");
            var after = sealedState ? (Dictionary<string, object>)checkpoint["after"] : null;
            var afterObjects = sealedState ? (Dictionary<string, object>)after["objects"] : null;
            var afterAssets = sealedState ? (Dictionary<string, object>)after["assets"] : null;

            var conflicts = new List<object>();
            var notRestorable = new List<object>();
            // Plan : (objet, champ, valeur d'avant) à remettre ; (asset, hash d'avant) à remettre.
            var objectPlan = new List<KeyValuePair<GameObject, Dictionary<string, object>>>();
            var assetPlan = new List<Dictionary<string, object>>();

            foreach (var item in (List<object>)checkpoint["objects"])
            {
                var before = (Dictionary<string, object>)item;
                string objectId = (string)before["id"];
                string path = (string)before["path"];
                var go = SceneTools.ResolveId(objectId);
                if (go == null) { notRestorable.Add(SceneTools.Obj("kind", "object", "path", path, "reason", "objet supprimé depuis le point de contrôle : non recréé")); continue; }
                var current = Flatten((Dictionary<string, object>)Normalize(RecordObject(go, true)));
                var beforeFlat = Flatten(before);
                Dictionary<string, object> afterFlat = null;
                if (sealedState)
                {
                    afterObjects.TryGetValue(objectId, out var afterRecord);
                    afterFlat = afterRecord is Dictionary<string, object> ar ? Flatten(ar) : null;
                }
                var toRestore = new Dictionary<string, object>();
                foreach (var field in beforeFlat)
                {
                    if (!current.TryGetValue(field.Key, out var now)) { notRestorable.Add(SceneTools.Obj("kind", "object", "path", path, "reason", field.Key.Substring(0, Math.Max(0, field.Key.IndexOf('|'))) + " supprimé : non recréé")); continue; }
                    if (MiniJson.Equal(now, field.Value)) continue;
                    bool untouchedSince = !sealedState || (afterFlat != null && afterFlat.TryGetValue(field.Key, out var expected) && MiniJson.Equal(now, expected));
                    if (untouchedSince || policy == "overwrite") toRestore[field.Key] = field.Value;
                    else
                    {
                        object expectedValue = null;
                        if (afterFlat != null) afterFlat.TryGetValue(field.Key, out expectedValue);
                        AddConflict(conflicts, "object", path, field.Key, field.Value, now, expectedValue);
                    }
                }
                foreach (var key in current.Keys)
                    if (key.StartsWith("components.", StringComparison.Ordinal) && !beforeFlat.ContainsKey(key) && key.EndsWith("|", StringComparison.Ordinal))
                        notRestorable.Add(SceneTools.Obj("kind", "object", "path", path, "reason", "composant " + key.Substring(11, key.Length - 12) + " ajouté depuis : non retiré"));
                if (toRestore.Count > 0) objectPlan.Add(new KeyValuePair<GameObject, Dictionary<string, object>>(go, toRestore));
            }

            if (checkpoint.TryGetValue("assets", out var assetList) && assetList is List<object> assetRecords)
                foreach (var item in assetRecords)
                {
                    var asset = (Dictionary<string, object>)item;
                    string assetPath = (string)asset["path"];
                    string beforeHash = asset["hash"] as string;
                    string nowHash = FileHash(AssetFullPath(assetPath));
                    if (nowHash == beforeHash) continue;
                    string expectedHash = null;
                    bool known = false;
                    if (sealedState && afterAssets.TryGetValue(assetPath, out var eh)) { expectedHash = eh as string; known = true; }
                    bool untouchedSince = !sealedState || (known && nowHash == expectedHash);
                    if (untouchedSince || policy == "overwrite") assetPlan.Add(asset);
                    else AddConflict(conflicts, "asset", assetPath, "file", beforeHash, nowHash, expectedHash);
                }

            bool aborted = policy == "abort" && conflicts.Count > 0;
            int restoredFields = objectPlan.Sum(p => p.Value.Count);
            int restoredObjects = objectPlan.Count;
            int restoredAssets = assetPlan.Count;
            if (!dryRun && !aborted)
            {
                Undo.IncrementCurrentGroup();
                Undo.SetCurrentGroupName("Prefably : restauration " + id);
                int group = Undo.GetCurrentGroup();
                foreach (var entry in objectPlan)
                {
                    Undo.RecordObject(entry.Key, "Prefably : restore");
                    // Le parent d'abord : un changement de parent déplace les valeurs locales restaurées ensuite.
                    foreach (var field in entry.Value.OrderBy(f => f.Key == "parentId" ? 0 : 1))
                    {
                        string error = ApplyField(entry.Key, field.Key, field.Value);
                        if (error != null) notRestorable.Add(SceneTools.Obj("kind", "object", "path", SceneTools.PathOf(entry.Key.transform), "reason", field.Key + " : " + error));
                    }
                    SceneTools.MarkDirty(entry.Key);
                }
                Undo.CollapseUndoOperations(group);
                string backupDir = AssetBackupDir(id);
                foreach (var asset in assetPlan)
                {
                    string assetPath = (string)asset["path"];
                    string full = AssetFullPath(assetPath);
                    if (asset["existed"] is bool existed && existed)
                    {
                        string backup = Path.Combine(backupDir, (string)asset["backup"]);
                        if (!File.Exists(backup)) { notRestorable.Add(SceneTools.Obj("kind", "asset", "path", assetPath, "reason", "sauvegarde introuvable")); continue; }
                        Directory.CreateDirectory(Path.GetDirectoryName(full));
                        File.Copy(backup, full, true);
                        if (File.Exists(backup + ".meta")) File.Copy(backup + ".meta", full + ".meta", true);
                    }
                    else if (File.Exists(full)) AssetDatabase.DeleteAsset(assetPath);
                }
                if (assetPlan.Count > 0) AssetDatabase.Refresh();
            }
            return SceneTools.Obj("checkpointId", id, "sealed", sealedState, "dryRun", dryRun, "aborted", aborted, "conflictPolicy", policy,
                "restored", (long)(dryRun || aborted ? 0 : restoredObjects), "restoredFields", (long)(dryRun || aborted ? 0 : restoredFields),
                "assetsRestored", (long)(dryRun || aborted ? 0 : restoredAssets),
                "wouldRestore", SceneTools.Obj("objects", (long)restoredObjects, "fields", (long)restoredFields, "assets", (long)restoredAssets),
                "conflicts", conflicts, "notRestorable", notRestorable,
                "complete", conflicts.Count == 0 && notRestorable.Count == 0 && !aborted);
        }
    }
}
