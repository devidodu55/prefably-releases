using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Prefably
{
    /// <summary>
    /// Tells the server what happens in the Editor (Document 10, point 9): a scene saved, a compilation finished, assets
    /// imported. The workflows listening to these events start on the server (POST /api/unity/events).
    ///
    /// Three things keep it quiet and safe:
    ///  - imports arrive in bursts (a re-import is hundreds of files): they are gathered for a short moment and sent as
    ///    one event listing at most 100 paths;
    ///  - what the Hub itself just did (a command it sent, and the import or compilation that follows) is not reported:
    ///    a workflow that writes a file would otherwise start itself;
    ///  - nothing is kept for long: an event older than two minutes is dropped, so a workflow never starts for a save
    ///    made long ago, and what is pending survives a domain reload (a compilation reloads the scripts) in SessionState.
    /// Only the kind of event and paths under Assets/ are sent. Menu: Tools/Prefably/Report Editor Events.
    /// </summary>
    [InitializeOnLoad]
    public static class UnityEventReporter
    {
        private const string EnabledKey = "Prefably.ReportEditorEvents";
        private const string PendingKey = "Prefably.PendingEditorEvents";
        private const string MenuPath = "Tools/Prefably/Report Editor Events";
        private const double ImportQuietSeconds = 2.0;
        private const double RetryDelaySeconds = 15.0;

        [Serializable]
        private class EventItem
        {
            public string kind;
            public string[] paths = new string[0];
            public bool success;
            public int errorCount;
            public long queuedAtMs;
        }

        [Serializable]
        private class EventEnvelope
        {
            public EventItem[] events;
        }

        private static readonly List<EventItem> Pending = new List<EventItem>();
        private static readonly List<string> ImportBuffer = new List<string>();
        private static bool _bufferFromHub;
        private static double _importFlushAt;
        private static double _retryAt;
        private static bool _sending;
        private static int _compileErrors;

        static UnityEventReporter()
        {
            EditorSceneManager.sceneSaved += OnSceneSaved;
            CompilationPipeline.compilationStarted += OnCompilationStarted;
            CompilationPipeline.assemblyCompilationFinished += OnAssemblyCompiled;
            CompilationPipeline.compilationFinished += OnCompilationFinished;
            EditorApplication.update += Tick;
            LoadPending();
        }

        /// <summary>Reporting is on by default; the menu turns it off.</summary>
        public static bool Enabled
        {
            get { return EditorPrefs.GetBool(EnabledKey, true); }
            set { EditorPrefs.SetBool(EnabledKey, value); }
        }

        [MenuItem(MenuPath)]
        private static void ToggleEnabled()
        {
            Enabled = !Enabled;
        }

        [MenuItem(MenuPath, true)]
        private static bool ToggleEnabledValidate()
        {
            Menu.SetChecked(MenuPath, Enabled);
            return true;
        }

        private static long NowMs()
        {
            return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        }

        private static bool CausedByHub(string kind)
        {
            return UnityEventRules.IsCausedByHub(kind, NowMs(), HubCommandActivity.IsRunning(), HubCommandActivity.LastEndMs());
        }

        // ------------------------------------------------------------------ what Unity reports

        private static void OnSceneSaved(Scene scene)
        {
            if (!Enabled || CausedByHub(UnityEventRules.SceneSaved)) return;
            var path = UnityEventRules.NormalizePath(scene.path);
            if (path == null) return;
            Enqueue(new EventItem { kind = UnityEventRules.SceneSaved, paths = new[] { path } });
        }

        private static void OnCompilationStarted(object context)
        {
            _compileErrors = 0;
        }

        private static void OnAssemblyCompiled(string assembly, CompilerMessage[] messages)
        {
            if (messages == null) return;
            foreach (var message in messages)
            {
                if (message.type == CompilerMessageType.Error) _compileErrors++;
            }
        }

        private static void OnCompilationFinished(object context)
        {
            if (!Enabled || CausedByHub(UnityEventRules.CompilationFinished)) return;
            Enqueue(new EventItem { kind = UnityEventRules.CompilationFinished, success = _compileErrors == 0, errorCount = _compileErrors });
        }

        /// <summary>Called by <see cref="UnityEventAssetListener"/> after every import and move.</summary>
        internal static void OnAssetsImported(string[] imported, string[] moved)
        {
            if (!Enabled) return;
            var files = new List<string>();
            AddFiles(files, imported);
            AddFiles(files, moved);
            if (files.Count == 0) return;
            // One path caused by the Hub is enough to leave the whole burst out: the cost of a missed event is small,
            // the cost of a workflow that starts itself is not.
            if (CausedByHub(UnityEventRules.AssetImported)) _bufferFromHub = true;
            UnityEventRules.AddPaths(ImportBuffer, files);
            _importFlushAt = EditorApplication.timeSinceStartup + ImportQuietSeconds;
        }

        private static void AddFiles(List<string> files, string[] paths)
        {
            if (paths == null) return;
            foreach (var path in paths)
            {
                if (UnityEventRules.NormalizePath(path) == null || AssetDatabase.IsValidFolder(path)) continue;
                files.Add(path);
            }
        }

        // ------------------------------------------------------------------ sending

        private static void Enqueue(EventItem item)
        {
            item.queuedAtMs = NowMs();
            Pending.Add(item);
            UnityEventRules.TrimPending(Pending);
            SavePending();
            _retryAt = 0;
        }

        private static void Tick()
        {
            if (ImportBuffer.Count > 0 && EditorApplication.timeSinceStartup >= _importFlushAt)
            {
                var paths = ImportBuffer.ToArray();
                bool fromHub = _bufferFromHub;
                ImportBuffer.Clear();
                _bufferFromHub = false;
                if (!fromHub && Enabled) Enqueue(new EventItem { kind = UnityEventRules.AssetImported, paths = paths });
            }
            if (Pending.Count == 0 || _sending || EditorApplication.timeSinceStartup < _retryAt) return;
            Flush();
        }

        private static void Flush()
        {
            Pending.RemoveAll(item => UnityEventRules.IsStale(item.queuedAtMs, NowMs()));
            if (Pending.Count == 0) { SavePending(); return; }
            if (!InstallationTokenProvider.HasToken()) return;
            var backendUrl = InstallationTokenProvider.GetBackendUrl();
            if (string.IsNullOrWhiteSpace(backendUrl)) return;

            var batch = Pending.ToArray();
            var json = JsonUtility.ToJson(new EventEnvelope { events = batch });
            _sending = true;
            UnityCommandPoller.SendEvents(backendUrl.TrimEnd('/'), json, (ok, error) =>
            {
                _sending = false;
                if (ok)
                {
                    Pending.RemoveRange(0, Math.Min(batch.Length, Pending.Count));
                    SavePending();
                    return;
                }
                _retryAt = EditorApplication.timeSinceStartup + RetryDelaySeconds;
                Debug.LogWarning("[Prefably] Événements de l'éditeur non transmis (nouvel essai dans " + RetryDelaySeconds + " s) : " + error);
            });
        }

        // ------------------------------------------------------------------ survives a domain reload

        private static void SavePending()
        {
            SessionState.SetString(PendingKey, Pending.Count == 0 ? "" : JsonUtility.ToJson(new EventEnvelope { events = Pending.ToArray() }));
        }

        private static void LoadPending()
        {
            try
            {
                var json = SessionState.GetString(PendingKey, "");
                if (string.IsNullOrEmpty(json)) return;
                var envelope = JsonUtility.FromJson<EventEnvelope>(json);
                if (envelope == null || envelope.events == null) return;
                Pending.AddRange(envelope.events);
                UnityEventRules.TrimPending(Pending);
            }
            catch (Exception)
            {
                SessionState.EraseString(PendingKey);
            }
        }
    }

    /// <summary>Forwards the assets Unity imported or moved to <see cref="UnityEventReporter"/>.</summary>
    public class UnityEventAssetListener : AssetPostprocessor
    {
        private static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
        {
            UnityEventReporter.OnAssetsImported(importedAssets, movedAssets);
        }
    }

    /// <summary>
    /// When the Hub itself acts in the Editor. The connection marks the start and the end of every command it runs, so
    /// <see cref="UnityEventReporter"/> can leave out what those commands cause. Kept in SessionState: a command that
    /// writes a script reloads the domain before it reports.
    /// </summary>
    public static class HubCommandActivity
    {
        private const string BeginKey = "Prefably.HubCommandBeginMs";
        private const string EndKey = "Prefably.HubCommandEndMs";

        private static long Now()
        {
            return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        }

        private static long Read(string key)
        {
            long value;
            return long.TryParse(SessionState.GetString(key, "0"), out value) ? value : 0;
        }

        public static void Begin()
        {
            SessionState.SetString(BeginKey, Now().ToString());
        }

        public static void End()
        {
            SessionState.SetString(EndKey, Now().ToString());
        }

        public static long LastEndMs()
        {
            return Read(EndKey);
        }

        public static bool IsRunning()
        {
            return UnityEventRules.IsCommandRunning(Read(BeginKey), Read(EndKey), Now());
        }
    }
}
