using UnityEditor;
using UnityEngine;
using System;
using System.Collections.Generic;
using System.IO;

namespace Prefably
{
    /// <summary>
    /// Keeps the "Livré" status of the web app true to what this Unity project has
    /// (Document 4, LIV-04). Files imported by the plugin (import_file) and paths the server
    /// asks about (check_delivery_status) are watched; when one is deleted, moved or comes
    /// back, the change is reported to POST /api/unity/delivery-status.
    /// The watched list lives in Library/ (per project, kept across script reloads and
    /// plugin updates, never committed).
    /// </summary>
    [InitializeOnLoad]
    public class DeliveryStatusWatcher : AssetPostprocessor
    {
        private const int MaxTrackedPaths = 2000;
        private const int MaxPendingChanges = 500;
        private const double RetryDelaySeconds = 15;

        private static readonly HashSet<string> Tracked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Watched paths currently missing in Unity: their return is reported, a plain reimport is not.
        private static readonly HashSet<string> Missing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<DeliveryChange> Pending = new List<DeliveryChange>();
        private static bool _loaded;
        private static bool _sending;
        private static double _retryAt;

        static DeliveryStatusWatcher()
        {
            EditorApplication.delayCall += Load;
            EditorApplication.update += RetryPending;
        }

        /// <summary>Fichiers livrés par Prefably dans ce projet (onglet « Arrivées » de la fenêtre), copie en lecture.</summary>
        public static List<string> DeliveredPaths()
        {
            Load();
            return new List<string>(Tracked);
        }

        /// <summary>Vrai si ce fichier livré a été supprimé ou déplacé dans Unity.</summary>
        public static bool IsMissing(string assetPath)
        {
            var path = Normalize(assetPath);
            return path != null && Missing.Contains(path);
        }

        private static string StorePath
        {
            get { return Path.Combine(Directory.GetCurrentDirectory(), "Library", "Prefably", "delivered-paths.txt"); }
        }

        private static void Load()
        {
            if (_loaded) return;
            _loaded = true;
            try
            {
                if (!File.Exists(StorePath)) return;
                foreach (var line in File.ReadAllLines(StorePath))
                {
                    var path = line.Trim();
                    if (path.Length == 0) continue;
                    if (path.StartsWith("!"))
                    {
                        path = Normalize(path.Substring(1));
                        if (path != null) { Tracked.Add(path); Missing.Add(path); }
                    }
                    else
                    {
                        path = Normalize(path);
                        if (path != null) Tracked.Add(path);
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Prefably] Liste des assets livrés illisible : " + ex.Message);
            }
        }

        private static void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(StorePath));
                var lines = new List<string>();
                foreach (var path in Tracked) lines.Add(Missing.Contains(path) ? "!" + path : path);
                lines.Sort(StringComparer.OrdinalIgnoreCase);
                File.WriteAllLines(StorePath, lines.ToArray());
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Prefably] Liste des assets livrés non enregistrée : " + ex.Message);
            }
        }

        /// <summary>
        /// Watches a path under Assets/ (called after a successful import_file and for each
        /// path of check_delivery_status).
        /// </summary>
        public static void Track(string assetPath)
        {
            Load();
            var path = Normalize(assetPath);
            if (path == null || Tracked.Contains(path) || Tracked.Count >= MaxTrackedPaths) return;
            Tracked.Add(path);
            Save();
        }

        /// <summary>True when the path is watched.</summary>
        public static bool IsTracked(string assetPath)
        {
            Load();
            var path = Normalize(assetPath);
            return path != null && Tracked.Contains(path);
        }

        /// <summary>
        /// Answer to check_delivery_status: watches every path and tells whether each one
        /// exists in this project. Returns {"paths":[{"path":"Assets/…","exists":true}]}.
        /// </summary>
        public static string CheckPaths(string[] paths)
        {
            Load();
            var result = new CheckResult { paths = new List<PathPresence>() };
            if (paths != null)
            {
                foreach (var raw in paths)
                {
                    var path = Normalize(raw);
                    if (path == null) continue;
                    bool exists = Exists(path);
                    if (Tracked.Count < MaxTrackedPaths) Tracked.Add(path);
                    if (exists) Missing.Remove(path); else Missing.Add(path);
                    result.paths.Add(new PathPresence { path = path, exists = exists });
                }
                Save();
            }
            return JsonUtility.ToJson(result);
        }

        private static bool Exists(string assetPath)
        {
            var full = Path.Combine(Directory.GetCurrentDirectory(), assetPath);
            return File.Exists(full) || Directory.Exists(full);
        }

        // Called by Unity after every import, deletion and move in the project.
        private static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
        {
            Load();
            if (Tracked.Count == 0) return;
            bool changed = false;

            foreach (var raw in deletedAssets)
            {
                var path = Normalize(raw);
                if (path == null || !Tracked.Contains(path) || Missing.Contains(path)) continue;
                Missing.Add(path);
                Queue(new DeliveryChange { path = path, status = "deleted_in_unity" });
                changed = true;
            }

            for (int i = 0; i < movedAssets.Length && i < movedFromAssetPaths.Length; i++)
            {
                var from = Normalize(movedFromAssetPaths[i]);
                var to = Normalize(movedAssets[i]);
                if (from == null || to == null || !Tracked.Contains(from)) continue;
                // The new path is watched instead of the old one (a later move or deletion is
                // reported against it, which is the path the server now knows).
                Tracked.Remove(from);
                Missing.Remove(from);
                Tracked.Add(to);
                Queue(new DeliveryChange { path = from, status = "moved_in_unity", newPath = to });
                changed = true;
            }

            foreach (var raw in importedAssets)
            {
                var path = Normalize(raw);
                if (path == null || !Missing.Contains(path)) continue;
                Missing.Remove(path);
                Queue(new DeliveryChange { path = path, status = "reimported_in_unity" });
                changed = true;
            }

            if (!changed) return;
            Save();
            Flush();
        }

        private static void Queue(DeliveryChange change)
        {
            if (Pending.Count >= MaxPendingChanges) Pending.RemoveAt(0);
            Pending.Add(change);
        }

        // Sends what is pending. Offline or rejected: kept and retried later; a revoked
        // installation has no token any more and nothing is sent.
        private static void Flush()
        {
            if (_sending || Pending.Count == 0) return;
            if (!InstallationTokenProvider.HasToken()) return;
            var backendUrl = InstallationTokenProvider.GetBackendUrl();
            if (string.IsNullOrWhiteSpace(backendUrl)) return;

            var batch = Pending.ToArray();
            var json = JsonUtility.ToJson(new DeliveryStatusPayload { changes = batch });
            _sending = true;
            UnityCommandPoller.SendDeliveryStatus(backendUrl.TrimEnd('/'), json, (ok, error) =>
            {
                _sending = false;
                if (ok)
                {
                    Pending.RemoveRange(0, Math.Min(batch.Length, Pending.Count));
                    return;
                }
                _retryAt = EditorApplication.timeSinceStartup + RetryDelaySeconds;
                Debug.LogWarning("[Prefably] Statut de livraison non transmis (nouvel essai dans " + RetryDelaySeconds + " s) : " + error);
            });
        }

        private static void RetryPending()
        {
            if (Pending.Count == 0 || _sending || EditorApplication.timeSinceStartup < _retryAt) return;
            _retryAt = EditorApplication.timeSinceStartup + RetryDelaySeconds;
            Flush();
        }

        // "Assets/…" with forward slashes; null for anything outside Assets/ or with "..".
        internal static string Normalize(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            var p = path.Trim().Replace('\\', '/');
            if (!p.StartsWith("Assets/", StringComparison.Ordinal) || p.Contains("..")) return null;
            return p.TrimEnd('/');
        }

        [Serializable]
        private class DeliveryChange
        {
            public string path;
            public string status;
            public string newPath;
        }

        [Serializable]
        private class DeliveryStatusPayload
        {
            public DeliveryChange[] changes;
        }

        [Serializable]
        private class PathPresence
        {
            public string path;
            public bool exists;
        }

        [Serializable]
        private class CheckResult
        {
            public List<PathPresence> paths;
        }
    }
}
