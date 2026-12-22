using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Prefably
{
    // get_compilation_errors : les erreurs et avertissements de la dernière compilation de scripts, avec fichier, ligne et
    // code (CSxxxx). Unity ne permet pas de relire la Console par programme; les messages sont donc capturés au moment où
    // le compilateur les produit (CompilationPipeline) et gardés dans Library/ pour survivre au rechargement de domaine
    // et au redémarrage de l'éditeur. Une compilation qui a eu lieu AVANT le chargement du plugin n'a pas pu être
    // capturée : l'outil le dit (« captured » faux) au lieu de rapporter zéro erreur.
    [InitializeOnLoad]
    public static class MCPCompilationTools
    {
        private const int DefaultMax = 100;
        private const int HardMax = 500;
        private const int StoredMax = 2000;

        // « Assets\X.cs(4,24): error CS1525: texte » -> « texte » : le fichier, la ligne et le code sont déjà des champs.
        private static readonly Regex PrefixPattern = new Regex(@"^.*?\(\d+,\d+\):\s*(error|warning)\s+[A-Za-z]+\d+:\s*", RegexOptions.Compiled);
        private static readonly Regex CodePattern = new Regex(@"\b(CS\d{4}|CS\d{3}|UNT\d+)\b", RegexOptions.Compiled);

        private sealed class Entry
        {
            public string Severity; public string File; public int Line; public int Column; public string Code; public string Message; public string Assembly;
        }

        private static readonly List<Entry> Entries = new List<Entry>();
        private static string _startedAt;
        private static string _finishedAt;
        private static bool _everCaptured;
        private static int _dropped;

        static MCPCompilationTools()
        {
            Load();
            CompilationPipeline.compilationStarted += OnStarted;
            CompilationPipeline.assemblyCompilationFinished += OnAssemblyFinished;
            CompilationPipeline.compilationFinished += OnFinished;
        }

        [InitializeOnLoadMethod]
        private static void RegisterTools()
        {
            MCPRegistry.RegisterTool("get_compilation_errors", "Lit les erreurs et avertissements de la dernière compilation (fichier, ligne, code)", "compile", "{}",
                (args, cb) => MCPSceneTools.Run(cb, () => Report(Args.Of(args))));
        }

        // ------------------------------------------------------------------ capture

        private static string StoreFile()
        {
            string dir = Path.Combine(Directory.GetCurrentDirectory(), "Library", "Prefably");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "compilation.json");
        }

        private static void OnStarted(object context)
        {
            Entries.Clear();
            _dropped = 0;
            _startedAt = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            _finishedAt = null;
            _everCaptured = true;
            Save();
        }

        private static void OnAssemblyFinished(string assemblyPath, CompilerMessage[] messages)
        {
            if (messages == null) return;
            _everCaptured = true;
            if (_startedAt == null) _startedAt = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            Record(Path.GetFileNameWithoutExtension(assemblyPath), messages);
            Save();
        }

        private static void OnFinished(object context)
        {
            _finishedAt = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            Save();
        }

        private static void Record(string assembly, CompilerMessage[] messages)
        {
            foreach (var m in messages)
            {
                if (m.type == CompilerMessageType.Info) continue;
                if (Entries.Count >= StoredMax) { _dropped++; continue; }
                var code = CodePattern.Match(m.message ?? "");
                Entries.Add(new Entry
                {
                    Severity = m.type == CompilerMessageType.Error ? "error" : "warning",
                    File = (m.file ?? "").Replace('\\', '/'),
                    Line = m.line, Column = m.column,
                    Code = code.Success ? code.Value : null,
                    Message = PrefixPattern.Replace((m.message ?? "").Trim(), ""),
                    Assembly = assembly
                });
            }
        }

        // ------------------------------------------------------------------ persistance

        private static void Save()
        {
            try
            {
                var doc = SceneTools.Obj(
                    "startedAt", _startedAt, "finishedAt", _finishedAt, "dropped", (long)_dropped,
                    "entries", Entries.Select(e => (object)SceneTools.Obj("severity", e.Severity, "file", e.File, "line", (long)e.Line, "column", (long)e.Column,
                        "code", e.Code, "message", e.Message, "assembly", e.Assembly)).ToList());
                File.WriteAllText(StoreFile(), MiniJson.Serialize(doc), Encoding.UTF8);
            }
            catch (Exception) { /* le cache est un confort : sans lui, l'outil rapporte ce qu'il a en mémoire */ }
        }

        private static void Load()
        {
            try
            {
                string file = StoreFile();
                if (!File.Exists(file)) return;
                if (!(MiniJson.Parse(File.ReadAllText(file, Encoding.UTF8)) is Dictionary<string, object> doc)) return;
                _startedAt = doc.TryGetValue("startedAt", out var s) ? s as string : null;
                _finishedAt = doc.TryGetValue("finishedAt", out var f) ? f as string : null;
                _dropped = (int)ToLong(doc, "dropped");
                if (doc.TryGetValue("entries", out var list) && list is List<object> items)
                {
                    foreach (var item in items)
                    {
                        if (!(item is Dictionary<string, object> d)) continue;
                        Entries.Add(new Entry
                        {
                            Severity = Args.Str(d, "severity"), File = Args.Str(d, "file"), Line = (int)ToLong(d, "line"), Column = (int)ToLong(d, "column"),
                            Code = d.TryGetValue("code", out var c) ? c as string : null, Message = Args.Str(d, "message"), Assembly = Args.Str(d, "assembly")
                        });
                    }
                }
                _everCaptured = _startedAt != null;
                // Une compilation réussie a eu lieu depuis (par exemple au démarrage, avant le chargement du plugin) :
                // les erreurs gardées appartiennent à une compilation révolue, on ne les rapporte plus comme actuelles.
                if (!EditorUtility.scriptCompilationFailed) Entries.RemoveAll(e => e.Severity == "error");
            }
            catch (Exception) { Entries.Clear(); _everCaptured = false; }
        }

        private static long ToLong(Dictionary<string, object> d, string key)
        {
            if (!d.TryGetValue(key, out var v) || v == null) return 0;
            if (v is long l) return l;
            if (v is double x) return (long)x;
            return long.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), out long parsed) ? parsed : 0;
        }

        // ------------------------------------------------------------------ l'outil

        private static object Report(Dictionary<string, object> a)
        {
            string severity = Args.Str(a, "severity", "all");
            if (severity != "all" && severity != "error" && severity != "warning") throw new ToolError("severity : all, error ou warning");
            int max = Math.Max(1, Math.Min(HardMax, Args.Int(a, "maxItems", DefaultMax)));
            string assembly = Args.Str(a, "assembly");
            string codeFilter = Args.Str(a, "code");

            int errors = Entries.Count(e => e.Severity == "error");
            int warnings = Entries.Count(e => e.Severity == "warning");
            bool failed = EditorUtility.scriptCompilationFailed;
            bool compiling = EditorApplication.isCompiling;

            IEnumerable<Entry> selected = Entries;
            if (severity != "all") selected = selected.Where(e => e.Severity == severity);
            if (assembly.Length > 0) selected = selected.Where(e => string.Equals(e.Assembly, assembly, StringComparison.OrdinalIgnoreCase));
            if (codeFilter.Length > 0) selected = selected.Where(e => string.Equals(e.Code, codeFilter, StringComparison.OrdinalIgnoreCase));
            // Les erreurs d'abord : ce sont elles qui bloquent.
            var ordered = selected.OrderBy(e => e.Severity == "error" ? 0 : 1).ToList();
            var items = ordered.Take(max).Select(e => (object)SceneTools.Obj(
                "severity", e.Severity, "file", e.File, "line", (long)e.Line, "column", (long)e.Column, "code", e.Code, "message", e.Message, "assembly", e.Assembly)).ToList();

            var limitations = new List<object>
            {
                "Les messages sont capturés quand le compilateur les produit : une compilation antérieure au chargement du plugin n'est pas visible."
            };
            // Un échec sans erreur capturée n'est pas « zéro erreur » : on le dit.
            bool failedUncaptured = failed && errors == 0;
            if (failedUncaptured)
                limitations.Add("La compilation est en échec mais aucune erreur n'a été capturée (elle a eu lieu avant le chargement du plugin). Lancez compile_scripts pour la reproduire.");
            if (!_everCaptured) limitations.Add("Aucune compilation n'a encore été observée depuis l'installation du plugin dans ce projet.");
            if (_dropped > 0) limitations.Add(_dropped + " messages au-delà de " + StoredMax + " n'ont pas été conservés.");
            if (compiling) limitations.Add("Une compilation est en cours : le résultat peut être incomplet.");

            return SceneTools.Obj(
                "compiling", compiling,
                "failed", failed,
                "captured", _everCaptured && !failedUncaptured,
                "errorCount", (long)errors,
                "warningCount", (long)warnings,
                "matched", (long)ordered.Count,
                "returned", (long)items.Count,
                "truncated", ordered.Count > items.Count,
                "startedAt", _startedAt,
                "finishedAt", _finishedAt,
                "messages", items,
                "limitations", limitations);
        }

        // Pour l'auto-test : ce que contient le cache, sans passer par le compilateur.
        internal static void ResetForTests() { Entries.Clear(); _startedAt = null; _finishedAt = null; _everCaptured = false; _dropped = 0; }
    }
}
