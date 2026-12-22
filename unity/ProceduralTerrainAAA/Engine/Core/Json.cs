using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;

namespace TerrainEngine
{
    /// <summary>
    /// JSON minimal (lecture/écriture) : le moteur est indépendant de Unity, il ne peut donc pas utiliser JsonUtility.
    /// Valeurs : null, bool, double, string, List&lt;object&gt;, Dictionary&lt;string, object&gt;.
    /// </summary>
    public static class Json
    {
        public static object Parse(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            int i = 0;
            object v = ReadValue(text, ref i);
            SkipSpace(text, ref i);
            if (i != text.Length) throw new FormatException("JSON : caractères inattendus à la position " + i);
            return v;
        }

        private static void SkipSpace(string s, ref int i)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        }

        private static object ReadValue(string s, ref int i)
        {
            SkipSpace(s, ref i);
            if (i >= s.Length) throw new FormatException("JSON : fin inattendue");
            char c = s[i];
            if (c == '{')
            {
                var obj = new Dictionary<string, object>();
                i++;
                SkipSpace(s, ref i);
                if (i < s.Length && s[i] == '}') { i++; return obj; }
                while (true)
                {
                    SkipSpace(s, ref i);
                    string key = ReadString(s, ref i);
                    SkipSpace(s, ref i);
                    if (i >= s.Length || s[i] != ':') throw new FormatException("JSON : « : » attendu à la position " + i);
                    i++;
                    obj[key] = ReadValue(s, ref i);
                    SkipSpace(s, ref i);
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    if (i < s.Length && s[i] == '}') { i++; return obj; }
                    throw new FormatException("JSON : « , » ou « } » attendu à la position " + i);
                }
            }
            if (c == '[')
            {
                var list = new List<object>();
                i++;
                SkipSpace(s, ref i);
                if (i < s.Length && s[i] == ']') { i++; return list; }
                while (true)
                {
                    list.Add(ReadValue(s, ref i));
                    SkipSpace(s, ref i);
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    if (i < s.Length && s[i] == ']') { i++; return list; }
                    throw new FormatException("JSON : « , » ou « ] » attendu à la position " + i);
                }
            }
            if (c == '"') return ReadString(s, ref i);
            if (string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
            if (string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
            if (string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
            int start = i;
            while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '-' || s[i] == '+' || s[i] == '.' || s[i] == 'e' || s[i] == 'E')) i++;
            double number;
            if (start == i || !double.TryParse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out number))
                throw new FormatException("JSON : valeur invalide à la position " + start);
            return number;
        }

        private static string ReadString(string s, ref int i)
        {
            if (i >= s.Length || s[i] != '"') throw new FormatException("JSON : chaîne attendue à la position " + i);
            i++;
            var sb = new StringBuilder();
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= s.Length) break;
                char e = s[i++];
                switch (e)
                {
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case 'r': sb.Append('\r'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u':
                        if (i + 4 > s.Length) throw new FormatException("JSON : séquence \\u incomplète");
                        sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                        i += 4;
                        break;
                    default: sb.Append(e); break;
                }
            }
            throw new FormatException("JSON : chaîne non terminée");
        }

        public static string Write(object value, bool indent = false)
        {
            var sb = new StringBuilder();
            WriteValue(sb, value, indent, 0);
            return sb.ToString();
        }

        private static void Newline(StringBuilder sb, bool indent, int depth)
        {
            if (!indent) return;
            sb.Append('\n');
            sb.Append(' ', depth * 2);
        }

        private static void WriteValue(StringBuilder sb, object v, bool indent, int depth)
        {
            if (v == null) { sb.Append("null"); return; }
            if (v is bool) { sb.Append((bool)v ? "true" : "false"); return; }
            if (v is string) { WriteString(sb, (string)v); return; }
            if (v is float) { sb.Append(((float)v).ToString("R", CultureInfo.InvariantCulture)); return; }
            if (v is double) { sb.Append(((double)v).ToString("R", CultureInfo.InvariantCulture)); return; }
            if (v is int || v is long || v is uint || v is ulong) { sb.Append(Convert.ToString(v, CultureInfo.InvariantCulture)); return; }
            var dict = v as IDictionary;
            if (dict != null)
            {
                sb.Append('{');
                bool first = true;
                foreach (DictionaryEntry e in dict)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    Newline(sb, indent, depth + 1);
                    WriteString(sb, Convert.ToString(e.Key, CultureInfo.InvariantCulture));
                    sb.Append(indent ? ": " : ":");
                    WriteValue(sb, e.Value, indent, depth + 1);
                }
                if (!first) Newline(sb, indent, depth);
                sb.Append('}');
                return;
            }
            var list = v as IEnumerable;
            if (list != null)
            {
                sb.Append('[');
                bool first = true;
                foreach (object item in list)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    WriteValue(sb, item, false, depth + 1);
                }
                sb.Append(']');
                return;
            }
            WriteString(sb, v.ToString());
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
                        if (c < 32) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        public static Dictionary<string, object> Obj(object v) { return v as Dictionary<string, object>; }
        public static List<object> Arr(object v) { return v as List<object>; }
    }

    /// <summary>
    /// Conversion objet ↔ JSON par réflexion sur les champs publics (float, int, bool, string, enum, classes imbriquées,
    /// List&lt;T&gt;, Dictionary&lt;string, T&gt;). Les clés JSON sont en camelCase. <see cref="Apply"/> fusionne un JSON partiel
    /// dans un objet existant : c'est le mécanisme des « réglages avancés » (on ne transmet que ce qu'on change).
    /// </summary>
    public static class JsonMapper
    {
        public static string Key(string fieldName)
        {
            return fieldName.Length == 0 ? fieldName : char.ToLowerInvariant(fieldName[0]) + fieldName.Substring(1);
        }

        public static object ToJson(object o)
        {
            if (o == null) return null;
            Type t = o.GetType();
            if (o is string || o is bool) return o;
            if (t.IsEnum) return o.ToString();
            if (o is float) return (double)(float)o;
            if (o is int) return (double)(int)o;
            if (o is double) return o;
            var dict = o as IDictionary;
            if (dict != null)
            {
                var keys = new List<string>();
                foreach (object k in dict.Keys) keys.Add((string)k);
                keys.Sort(string.CompareOrdinal);
                var d = new Dictionary<string, object>();
                foreach (string k in keys) d[k] = ToJson(dict[k]);
                return d;
            }
            var list = o as IEnumerable;
            if (list != null)
            {
                var l = new List<object>();
                foreach (object item in list) l.Add(ToJson(item));
                return l;
            }
            var result = new Dictionary<string, object>();
            foreach (FieldInfo f in t.GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (f.IsDefined(typeof(NonSerializedAttribute), false)) continue;
                result[Key(f.Name)] = ToJson(f.GetValue(o));
            }
            return result;
        }

        /// <summary>Fusionne <paramref name="json"/> dans <paramref name="target"/>. Les clés inconnues sont rapportées dans <paramref name="unknown"/>.</summary>
        public static void Apply(Dictionary<string, object> json, object target, List<string> unknown = null, string path = "")
        {
            if (json == null || target == null) return;
            Type t = target.GetType();
            foreach (var kv in json)
            {
                FieldInfo field = FindField(t, kv.Key);
                if (field == null)
                {
                    if (unknown != null) unknown.Add(path + kv.Key);
                    continue;
                }
                try
                {
                    object current = field.GetValue(target);
                    field.SetValue(target, Convert(kv.Value, field.FieldType, current, unknown, path + kv.Key + "."));
                }
                catch (Exception e)
                {
                    if (unknown != null) unknown.Add(path + kv.Key + " (" + e.Message + ")");
                }
            }
        }

        public static FieldInfo FindField(Type t, string key)
        {
            foreach (FieldInfo f in t.GetFields(BindingFlags.Public | BindingFlags.Instance))
                if (string.Equals(f.Name, key, StringComparison.OrdinalIgnoreCase)) return f;
            return null;
        }

        public static object Convert(object v, Type type, object current, List<string> unknown, string path)
        {
            if (v == null) return type.IsValueType ? Activator.CreateInstance(type) : null;
            if (type == typeof(string)) return System.Convert.ToString(v, CultureInfo.InvariantCulture);
            if (type == typeof(bool)) return v is bool ? (bool)v : (v is string ? string.Equals((string)v, "true", StringComparison.OrdinalIgnoreCase) : System.Convert.ToDouble(v, CultureInfo.InvariantCulture) != 0);
            if (type == typeof(float)) return (float)ToDouble(v);
            if (type == typeof(int)) return (int)Math.Round(ToDouble(v));
            if (type == typeof(double)) return ToDouble(v);
            if (type.IsEnum)
            {
                Quality quality;
                if (type == typeof(Quality) && v is string && QualityNames.TryParse((string)v, out quality)) return quality;
                if (v is string) return Enum.Parse(type, (string)v, true);
                return Enum.ToObject(type, (int)ToDouble(v));
            }
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
            {
                Type item = type.GetGenericArguments()[0];
                var list = (IList)Activator.CreateInstance(type);
                var src = v as List<object>;
                if (src != null)
                    for (int i = 0; i < src.Count; i++) list.Add(Convert(src[i], item, null, unknown, path + i + "."));
                return list;
            }
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Dictionary<,>))
            {
                Type item = type.GetGenericArguments()[1];
                var dict = (IDictionary)(current ?? Activator.CreateInstance(type));
                var src = v as Dictionary<string, object>;
                if (src != null)
                    foreach (var kv in src) dict[kv.Key] = Convert(kv.Value, item, null, unknown, path + kv.Key + ".");
                return dict;
            }
            var obj = v as Dictionary<string, object>;
            if (obj != null)
            {
                object instance = current ?? Activator.CreateInstance(type);
                Apply(obj, instance, unknown, path);
                return instance;
            }
            throw new FormatException("type inattendu");
        }

        private static double ToDouble(object v)
        {
            if (v is double) return (double)v;
            if (v is bool) return (bool)v ? 1 : 0;
            if (v is string) return double.Parse((string)v, NumberStyles.Float, CultureInfo.InvariantCulture);
            return System.Convert.ToDouble(v, CultureInfo.InvariantCulture);
        }

        public static T Clone<T>(T source) where T : class, new()
        {
            var copy = new T();
            Apply(Json.Obj(ToJson(source)), copy);
            return copy;
        }
    }
}
