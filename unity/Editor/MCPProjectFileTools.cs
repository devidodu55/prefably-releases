using UnityEditor;
using UnityEngine;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Prefably
{
    // Règles de chemin des outils « fichiers du projet » (Document 10, point 15). Pures (aucune API Unity) pour être testées.
    // Le serveur applique les mêmes règles avant d'envoyer l'appel (backend/project-files.js) ; le plugin les réapplique, car
    // c'est lui qui touche au disque : un chemin reste sous Assets/, ne remonte nulle part, et un fichier écrit est un petit
    // fichier texte d'un type connu.
    public static class ProjectFilePaths
    {
        public const int MaxReadBytes = 1000000;
        public const int MaxWriteBytes = 1000000;
        public const int MaxList = 1000;

        private static readonly HashSet<string> TextExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".txt", ".md", ".json", ".csv", ".xml", ".yaml", ".yml", ".cs", ".shader", ".hlsl", ".cginc", ".uss", ".uxml", ".asmdef", ".asmref"
        };

        public static bool IsTextFile(string path)
        {
            return TextExtensions.Contains(Path.GetExtension(path ?? ""));
        }

        // « Dossier/fichier.json » → « Assets/Dossier/fichier.json ». Lève une ArgumentException lisible sinon.
        public static string Normalize(string raw, bool allowRoot)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                if (allowRoot) return "Assets";
                throw new ArgumentException("Chemin manquant");
            }
            if (raw.IndexOf('\0') >= 0) throw new ArgumentException("Chemin invalide");
            string path = Regex.Replace(raw.Trim().Replace('\\', '/'), "/{2,}", "/").TrimEnd('/');
            if (Regex.IsMatch(path, "^[A-Za-z]:") || path.StartsWith("/") || path.StartsWith("~"))
                throw new ArgumentException("Chemin absolu refusé : donnez un chemin relatif à Assets/");
            if (!Regex.IsMatch(path, "^Assets(/|$)"))
            {
                if (Regex.IsMatch(path, "^(Packages|ProjectSettings|Library|Temp|Logs|UserSettings)(/|$)"))
                    throw new ArgumentException("Seul le dossier Assets/ est accessible");
                path = "Assets/" + path;
            }
            foreach (var part in path.Split('/'))
            {
                if (part.Length == 0 || part == "." || part == "..") throw new ArgumentException("Chemin invalide : « .. » est refusé");
                if (part.IndexOfAny(new[] { '<', '>', ':', '"', '|', '?', '*' }) >= 0) throw new ArgumentException("Chemin invalide : caractères interdits");
            }
            if (path == "Assets" && !allowRoot) throw new ArgumentException("Donnez un fichier, pas le dossier Assets lui-même");
            if (path.Length > 240) throw new ArgumentException("Chemin trop long");
            return path;
        }

        // Le chemin sur le disque, après vérification qu'il reste bien dans le dossier Assets du projet.
        public static string ToFullPath(string assetPath, string projectRoot)
        {
            string assetsRoot = Path.GetFullPath(Path.Combine(projectRoot, "Assets"));
            string full = Path.GetFullPath(Path.Combine(projectRoot, assetPath));
            bool inside = full == assetsRoot || full.StartsWith(assetsRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal);
            if (!inside) throw new ArgumentException("Le chemin sort du dossier Assets");
            return full;
        }

        // Motif « *.json » / « item_??.txt » → expression régulière (nom de fichier seulement).
        public static Regex PatternToRegex(string pattern)
        {
            if (string.IsNullOrEmpty(pattern)) return null;
            if (pattern.Length > 80 || pattern.IndexOfAny(new[] { '/', '\\' }) >= 0) throw new ArgumentException("Motif : un nom de fichier avec * et ?, sans dossier");
            string expression = "^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$";
            return new Regex(expression, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }
    }

    // Outils MCP « fichiers du projet » : lister, lire, écrire. Écrire demande une confirmation côté serveur ; ici, le plugin
    // refuse en plus de remplacer un fichier existant sans overwrite=true.
    public static class MCPProjectFileTools
    {
        [InitializeOnLoadMethod]
        private static void RegisterTools()
        {
            MCPRegistry.RegisterTool("list_project_files", "Liste les fichiers du projet sous Assets/", "assets", "{}",
                (args, cb) => MCPSceneTools.Run(cb, () => List(Args.Of(args))));
            MCPRegistry.RegisterTool("read_project_file", "Lit un fichier texte du projet", "assets", "{}",
                (args, cb) => MCPSceneTools.Run(cb, () => Read(Args.Of(args))));
            MCPRegistry.RegisterTool("write_project_file", "Écrit un fichier texte du projet sous Assets/", "assets", "{}",
                (args, cb) => MCPSceneTools.Run(cb, () => Write(Args.Of(args))));
        }

        private static string ProjectRoot()
        {
            return Directory.GetParent(Application.dataPath).FullName;
        }

        private static string Resolve(string raw, bool allowRoot, out string assetPath)
        {
            try
            {
                assetPath = ProjectFilePaths.Normalize(raw, allowRoot);
                return ProjectFilePaths.ToFullPath(assetPath, ProjectRoot());
            }
            catch (ArgumentException ex) { throw new ToolError(ex.Message); }
        }

        private static string AssetPathOf(string fullPath)
        {
            string assetsRoot = Path.GetFullPath(Path.Combine(ProjectRoot(), "Assets"));
            return "Assets/" + fullPath.Substring(assetsRoot.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Replace('\\', '/');
        }

        private static object List(Dictionary<string, object> a)
        {
            string folderPath;
            string folder = Resolve(Args.Str(a, "folder"), true, out folderPath);
            if (!Directory.Exists(folder)) throw new ToolError("Dossier introuvable : " + folderPath);
            bool recursive = Args.Bool(a, "recursive", true);
            int limit = Math.Max(1, Math.Min(ProjectFilePaths.MaxList, Args.Int(a, "limit", 200)));
            Regex pattern;
            try { pattern = ProjectFilePaths.PatternToRegex(Args.Str(a, "pattern")); }
            catch (ArgumentException ex) { throw new ToolError(ex.Message); }

            var files = Directory.EnumerateFiles(folder, "*", recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly)
                .Where(f => !f.EndsWith(".meta", StringComparison.OrdinalIgnoreCase))
                .Where(f => pattern == null || pattern.IsMatch(Path.GetFileName(f)))
                .Select(AssetPathOf)
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var shown = new List<object>();
            foreach (var path in files.Take(limit))
            {
                var info = new FileInfo(ProjectFilePaths.ToFullPath(path, ProjectRoot()));
                shown.Add(SceneTools.Obj("path", path, "size", info.Length, "modified", info.LastWriteTimeUtc.ToString("o")));
            }
            return SceneTools.Obj("folder", folderPath, "total", files.Count, "truncated", files.Count > limit, "files", shown);
        }

        private static object Read(Dictionary<string, object> a)
        {
            string path;
            string full = Resolve(Args.Str(a, "path"), false, out path);
            if (!ProjectFilePaths.IsTextFile(path)) throw new ToolError("Seuls les fichiers texte se lisent");
            if (!File.Exists(full)) throw new ToolError("Fichier introuvable : " + path);
            int maxBytes = Math.Max(1, Math.Min(ProjectFilePaths.MaxReadBytes, Args.Int(a, "maxBytes", 100000)));
            long size = new FileInfo(full).Length;
            int toRead = (int)Math.Min(size, maxBytes);
            var buffer = new byte[toRead];
            using (var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                int done = 0;
                while (done < toRead)
                {
                    int n = stream.Read(buffer, done, toRead - done);
                    if (n <= 0) break;
                    done += n;
                }
            }
            return SceneTools.Obj("path", path, "size", size, "truncated", size > maxBytes, "content", new UTF8Encoding(false).GetString(buffer));
        }

        private static object Write(Dictionary<string, object> a)
        {
            string path;
            string full = Resolve(Args.Str(a, "path"), false, out path);
            if (!ProjectFilePaths.IsTextFile(path)) throw new ToolError("Seuls les fichiers texte s'écrivent");
            if (!a.ContainsKey("content") || !(a["content"] is string)) throw new ToolError("content doit être un texte");
            string content = (string)a["content"];
            var encoding = new UTF8Encoding(false);
            int bytes = encoding.GetByteCount(content);
            if (bytes > ProjectFilePaths.MaxWriteBytes) throw new ToolError("Contenu trop long (1 Mo au plus)");
            bool existed = File.Exists(full);
            if (existed && !Args.Bool(a, "overwrite", false))
                throw new ToolError("Le fichier existe déjà : passez overwrite à true pour le remplacer");
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            File.WriteAllText(full, content, encoding);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            return SceneTools.Obj("path", path, "created", !existed, "bytes", bytes);
        }
    }
}
