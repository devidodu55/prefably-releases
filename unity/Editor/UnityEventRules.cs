using System;
using System.Collections.Generic;

namespace Prefably
{
    /// <summary>
    /// Rules of the Editor events the plugin reports to the server (Document 10, point 9), kept apart from Unity's
    /// API so they can be tested: which paths are reported, when an event was caused by the Hub itself, when a
    /// pending event is too old to be worth sending. The server applies its own checks too (workflow-triggers.js).
    /// </summary>
    public static class UnityEventRules
    {
        public const string SceneSaved = "scene_saved";
        public const string CompilationFinished = "compilation_finished";
        public const string AssetImported = "asset_imported";

        /// <summary>Paths reported for one batch of imports (the server keeps 100 as well).</summary>
        public const int MaxPathsPerEvent = 100;

        /// <summary>Events waiting to be sent (offline, server down): the oldest are dropped first.</summary>
        public const int MaxPendingEvents = 100;

        /// <summary>An event older than this is dropped: a workflow must not start for a save made long ago.</summary>
        public const long MaxEventAgeMs = 120000;

        /// <summary>
        /// After a command from the Hub ends, the events it caused (imports, a recompile) are still to come. Files and
        /// scenes settle quickly; a compilation can take much longer, after a script was written.
        /// </summary>
        public const long HubFileQuietMs = 10000;
        public const long HubCompilationQuietMs = 60000;

        /// <summary>"Assets/…" with forward slashes; null for anything else (outside Assets/, "..", empty, a .meta).</summary>
        public static string NormalizePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            var p = path.Trim().Replace('\\', '/').TrimEnd('/');
            if (!p.StartsWith("Assets/", StringComparison.Ordinal)) return null;
            if (p.Length > 260 || p.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)) return null;
            foreach (var part in p.Split('/'))
            {
                if (part == ".." || part.Length == 0) return null;
            }
            return p;
        }

        /// <summary>
        /// Adds the new paths to those already waiting, without duplicates, keeping the order of arrival and at most
        /// <see cref="MaxPathsPerEvent"/> of them. Returns how many were added.
        /// </summary>
        public static int AddPaths(List<string> waiting, IEnumerable<string> incoming)
        {
            if (waiting == null || incoming == null) return 0;
            int added = 0;
            foreach (var raw in incoming)
            {
                if (waiting.Count >= MaxPathsPerEvent) break;
                var path = NormalizePath(raw);
                if (path == null || waiting.Contains(path)) continue;
                waiting.Add(path);
                added++;
            }
            return added;
        }

        /// <summary>A command that never reports its end (the domain reloaded under it) counts as running for this long at most.</summary>
        public const long HubCommandMaxMs = 120000;

        /// <summary>True when a command began after the last one ended, and not so long ago that its end was surely lost.</summary>
        public static bool IsCommandRunning(long beginMs, long endMs, long nowMs)
        {
            return beginMs > 0 && beginMs > endMs && nowMs - beginMs < HubCommandMaxMs;
        }

        /// <summary>
        /// True when a Hub command is running, or ended recently enough for its consequences to still be arriving.
        /// <paramref name="lastHubEndMs"/> is 0 when no command ever ran.
        /// </summary>
        public static bool IsCausedByHub(string kind, long nowMs, bool hubCommandRunning, long lastHubEndMs)
        {
            if (hubCommandRunning) return true;
            if (lastHubEndMs <= 0) return false;
            long quiet = kind == CompilationFinished ? HubCompilationQuietMs : HubFileQuietMs;
            return nowMs - lastHubEndMs < quiet;
        }

        /// <summary>True when an event queued at <paramref name="queuedAtMs"/> is too old to be sent.</summary>
        public static bool IsStale(long queuedAtMs, long nowMs)
        {
            return nowMs - queuedAtMs > MaxEventAgeMs;
        }

        /// <summary>Drops the oldest entries so that at most <see cref="MaxPendingEvents"/> remain. Returns how many were dropped.</summary>
        public static int TrimPending<T>(List<T> pending)
        {
            if (pending == null || pending.Count <= MaxPendingEvents) return 0;
            int extra = pending.Count - MaxPendingEvents;
            pending.RemoveRange(0, extra);
            return extra;
        }
    }
}
