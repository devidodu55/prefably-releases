using UnityEditor;
using UnityEngine;
using System;
using System.Collections.Generic;

namespace Prefably
{
    public enum HubConnectionState
    {
        /// <summary>No installation token on this machine: a pairing code is needed.</summary>
        NotPaired,
        /// <summary>Token present, first poll in flight.</summary>
        Connecting,
        /// <summary>The server accepts the token and commands are polled.</summary>
        Online,
        /// <summary>Transient failure (network, 5xx, server restarting): retrying with a growing delay. The token is kept.</summary>
        Retrying,
        /// <summary>The owner signed out of the web app: polling slows down until the same account signs in again. The token is kept.</summary>
        Suspended,
        /// <summary>Paused by the user from the window (until the next editor restart or "Reprendre").</summary>
        Paused,
    }

    /// <summary>
    /// Background link between the editor and Prefably. Starts on editor load
    /// whenever an installation token exists, whether or not the window is open, and
    /// survives script recompilation (domain reload restarts it from EditorPrefs).
    /// Only an explicit refusal of the token (revoked, expired, unknown, installation
    /// revoked) erases it; every other failure is retried with backoff (2 s → 60 s).
    /// </summary>
    [InitializeOnLoad]
    public static class PrefablyConnection
    {
        private const string PREFS_POLL_INTERVAL = "Prefably.PollingInterval";
        private const string SESSION_PAUSED = "Prefably.Paused";
        private const double SuspendedPollSeconds = 30;
        private const double MinBackoffSeconds = 2;
        private const double MaxBackoffSeconds = 60;
        private const int MaxLogEntries = 50;
        private const int MaxRememberedCommands = 200;
        // While the realtime link is open, HTTP polling is only a safety net (missed push,
        // token refused later on) and keeps last_seen_at fresh with the link's heartbeat.
        private const double SafetyPollSeconds = 30;

        // Codes for which the token is dead for good (current server + older server versions).
        private static readonly HashSet<string> DefinitiveCodes = new HashSet<string>
        {
            "TOKEN_REVOKED", "TOKEN_EXPIRED", "TOKEN_INVALID", "INSTALLATION_REVOKED",
            "REVOKED", "EXPIRED", "INVALID_TOKEN", "INVALID_INSTALLATION",
        };

        private static HubConnectionState _state = HubConnectionState.NotPaired;
        private static bool _requestInFlight;
        private static double _nextPollTime;
        private static double _lastActivityTime; // editor time of the last command / job / user action (PollingSchedule)
        private static string _lastChannelFailure;
        private static double _backoffSeconds;
        private static double _lastSuccessTime = -1;
        private static string _lastError;
        private static double _nextChannelAttempt;
        private static double _channelBackoff;
        private static bool _channelWasOpen;

        private static readonly List<UnityCommand> _queue = new List<UnityCommand>();
        private static readonly HashSet<string> _knownCommandIds = new HashSet<string>();
        private static readonly Queue<string> _knownCommandOrder = new Queue<string>();
        private static bool _processing;

        private static readonly List<string> _log = new List<string>();

        /// <summary>Raised whenever the state or the log changes (the window repaints).</summary>
        public static event Action Changed;

        public static HubConnectionState State => _state;
        public static string LastError => _lastError;
        public static IReadOnlyList<string> Log => _log;
        public static double SecondsSinceLastSuccess
        {
            get
            {
                double last = Math.Max(_lastSuccessTime, HubChannel.IsOpen ? HubChannel.LastReceived : -1);
                return last < 0 ? -1 : EditorApplication.timeSinceStartup - last;
            }
        }
        public static double SecondsUntilNextAttempt => Math.Max(0, _nextPollTime - EditorApplication.timeSinceStartup);

        public static string BackendUrl
        {
            get => InstallationTokenProvider.GetBackendUrl();
            set => InstallationTokenProvider.SetBackendUrl(value);
        }

        public static float PollingInterval
        {
            get => Mathf.Clamp(EditorPrefs.GetFloat(PREFS_POLL_INTERVAL, 2f), 0.5f, 10f);
            set => EditorPrefs.SetFloat(PREFS_POLL_INTERVAL, Mathf.Clamp(value, 0.5f, 10f));
        }

        /// <summary>Seconds between two polls right now: 30 with the realtime link open, else the quiet-aware fallback rhythm (shown in the window).</summary>
        public static double CurrentPollSeconds => HubChannel.IsOpen
            ? SafetyPollSeconds
            : PollingSchedule.Interval(PollingInterval, Math.Max(0, EditorApplication.timeSinceStartup - _lastActivityTime));

        /// <summary>The user acts in the Prefably window: a slowed-down fallback poll returns to its normal rhythm at once.</summary>
        public static void NoteUserActivity()
        {
            double now = EditorApplication.timeSinceStartup;
            _lastActivityTime = now;
            if (HubChannel.IsOpen || _state != HubConnectionState.Online) return;
            // Only a long wait is shortened; a retry backoff or the normal rhythm is left alone.
            _nextPollTime = Math.Min(_nextPollTime, now + PollingInterval);
        }

        public static bool IsOnline => _state == HubConnectionState.Online;
        /// <summary>True while commands arrive over the realtime link (else: HTTP polling only).</summary>
        public static bool RealtimeActive => HubChannel.IsOpen;

        static PrefablyConnection()
        {
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
            HubChannel.CommandsReceived -= OnChannelCommands;
            HubChannel.CommandsReceived += OnChannelCommands;
            HubChannel.StatusChanged -= OnChannelStatus;
            HubChannel.StatusChanged += OnChannelStatus;
            Selection.selectionChanged -= OnSelectionChanged;
            Selection.selectionChanged += OnSelectionChanged;
            // Wait for the editor to finish loading before the first request.
            EditorApplication.delayCall += Start;
        }

        /// <summary>Starts (or restarts) polling when a token exists and the user has not paused.</summary>
        public static void Start()
        {
            if (!InstallationTokenProvider.HasToken())
            {
                SetState(HubConnectionState.NotPaired);
                return;
            }
            if (SessionState.GetBool(SESSION_PAUSED, false))
            {
                SetState(HubConnectionState.Paused);
                return;
            }
            _backoffSeconds = 0;
            _nextPollTime = 0;
            _lastActivityTime = EditorApplication.timeSinceStartup;
            if (_state != HubConnectionState.Online) SetState(HubConnectionState.Connecting);
        }

        /// <summary>Called right after a successful pairing.</summary>
        public static void OnPaired()
        {
            SessionState.SetBool(SESSION_PAUSED, false);
            AddLog(Loc.T("connection.successUnityPairedArchive"));
            Start();
        }

        public static void Pause()
        {
            SessionState.SetBool(SESSION_PAUSED, true);
            ClearQueue();
            UnitySelectionSender.Reset();
            SetState(HubConnectionState.Paused);
            AddLog(Loc.T("connection.infoConnectionPausedUntil"));
        }

        public static void Resume()
        {
            SessionState.SetBool(SESSION_PAUSED, false);
            AddLog(Loc.T("connection.infoResumingConnection"));
            Start();
        }

        /// <summary>"Oublier": erases the token on this machine. A new pairing code will be needed.</summary>
        public static void Forget()
        {
            InstallationTokenProvider.ClearToken();
            ClearQueue();
            UnitySelectionSender.Reset();
            SetState(HubConnectionState.NotPaired);
            AddLog(Loc.T("connection.infoInstallationTokenRemoved"));
        }

        /// <summary>Poll now instead of waiting for the backoff delay.</summary>
        public static void RetryNow()
        {
            _nextPollTime = 0;
        }

        private static void Tick()
        {
            HubChannel.Update();
            if (_state == HubConnectionState.Online && HubChannel.Status == HubChannel.LinkStatus.Closed &&
                EditorApplication.timeSinceStartup >= _nextChannelAttempt)
            {
                // A failed attempt is retried later (2 s → 60 s); polling covers the gap.
                _nextChannelAttempt = EditorApplication.timeSinceStartup + NextChannelDelay();
                HubChannel.Connect(BackendUrl, InstallationTokenProvider.GetToken());
            }
            if (_requestInFlight) return;
            if (_state == HubConnectionState.NotPaired || _state == HubConnectionState.Paused) return;
            if (EditorApplication.timeSinceStartup < _nextPollTime) return;
            Poll();
        }

        private static void Poll()
        {
            string url = BackendUrl;
            if (string.IsNullOrWhiteSpace(url) || !(url.StartsWith("http://") || url.StartsWith("https://")))
            {
                _lastError = Loc.T("connection.invalidServerUrl");
                ScheduleRetry();
                return;
            }
            _requestInFlight = true;
            UnityCommandPoller.CheckForCommands(url, (commands, failure) =>
            {
                _requestInFlight = false;
                if (failure == null) OnPollSuccess(commands);
                else OnPollFailure(failure);
            });
        }

        private static void OnPollSuccess(UnityCommand[] commands)
        {
            var previous = _state;
            _backoffSeconds = 0;
            _lastError = null;
            _lastSuccessTime = EditorApplication.timeSinceStartup;
            _nextPollTime = EditorApplication.timeSinceStartup + CurrentPollSeconds;
            if (previous != HubConnectionState.Online)
            {
                SetState(HubConnectionState.Online);
                AddLog(previous == HubConnectionState.Suspended
                    ? Loc.T("connection.successWebSessionRestored")
                    : Loc.T("connection.successConnectedArchiveStudio"));
                // The selection may have changed while offline.
                OnSelectionChanged();
            }
            AcceptCommands(commands, "");
        }

        // Pushed by the server over the realtime link.
        private static void OnChannelCommands(UnityCommand[] commands)
        {
            if (_state != HubConnectionState.Online) return;
            AcceptCommands(commands, Loc.T("connection.realtime"));
        }

        private static void OnChannelStatus(bool open, string reason)
        {
            if (open)
            {
                _channelBackoff = 0;
                _channelWasOpen = true;
                _lastChannelFailure = null;
                // The link carries the commands now: the next poll is only a safety net.
                _nextPollTime = Math.Max(_nextPollTime, EditorApplication.timeSinceStartup + SafetyPollSeconds);
                AddLog(Loc.T("connection.successRealtimeLinkActive"));
                return;
            }
            if (_state != HubConnectionState.Online) return;
            // Dropped or refused: poll at once (catches up, and reads any explicit token code).
            _nextPollTime = 0;
            if (!_channelWasOpen)
            {
                // A failed attempt: polling goes on, but say why (once per distinct reason) so it is visible in the log and the Console.
                var why = string.IsNullOrEmpty(reason) ? "unknown" : reason;
                if (why != _lastChannelFailure)
                {
                    _lastChannelFailure = why;
                    AddLog("[WARN] Liaison temps réel impossible, interrogation HTTP utilisée (" + why + ")");
                    Debug.LogWarning("[Prefably] Realtime link could not open (" + why + "). Falling back to HTTP polling. Server: " + HubChannel.ToChannelUrl(BackendUrl));
                }
                return;
            }
            _channelWasOpen = false;
            AddLog(Loc.T("connection.warnRealtimeLinkLost", reason));
        }

        private static double NextChannelDelay()
        {
            _channelBackoff = _channelBackoff <= 0 ? MinBackoffSeconds : Math.Min(_channelBackoff * 2, MaxBackoffSeconds);
            return _channelBackoff;
        }

        private static void AcceptCommands(UnityCommand[] commands, string origin)
        {
            if (commands == null || commands.Length == 0) return;

            int added = 0;
            foreach (var command in commands)
            {
                if (command == null || string.IsNullOrEmpty(command.id) || _knownCommandIds.Contains(command.id)) continue;
                RememberCommand(command.id);
                _queue.Add(command);
                added++;
            }
            if (added > 0)
            {
                _lastActivityTime = EditorApplication.timeSinceStartup; // a command arrived: back to the normal rhythm
                AddLog(Loc.T("connection.infoCommandSReceived", added, origin));
                ProcessNext();
            }
        }

        private static void OnPollFailure(PollFailure failure)
        {
            _lastError = failure.Message;
            if (failure.Status == 401 && DefinitiveCodes.Contains(failure.Code ?? ""))
            {
                InstallationTokenProvider.ClearToken();
                ClearQueue();
                UnitySelectionSender.Reset();
                SetState(HubConnectionState.NotPaired);
                AddLog(Loc.T("connection.errorInstallationRevokedToken", failure.Code));
                return;
            }
            if (failure.Status == 403 && failure.Code == "INSTALLATION_SUSPENDED")
            {
                _backoffSeconds = 0;
                _nextPollTime = EditorApplication.timeSinceStartup + SuspendedPollSeconds;
                if (_state != HubConnectionState.Suspended)
                {
                    ClearQueue();
                    SetState(HubConnectionState.Suspended);
                    AddLog(Loc.T("connection.warnDisconnectedSignAgain"));
                }
                return;
            }
            ScheduleRetry();
        }

        private static void ScheduleRetry()
        {
            _backoffSeconds = _backoffSeconds <= 0 ? MinBackoffSeconds : Math.Min(_backoffSeconds * 2, MaxBackoffSeconds);
            _nextPollTime = EditorApplication.timeSinceStartup + _backoffSeconds;
            if (_state != HubConnectionState.Retrying)
            {
                SetState(HubConnectionState.Retrying);
                AddLog("[WARN] Serveur injoignable (" + (_lastError ?? Loc.T("connection.error")) + Loc.T("connection.automaticRetryTokenKept"));
            }
            else
            {
                Changed?.Invoke();
            }
        }

        // ------------------------------------------------------------ commands

        private static void RememberCommand(string id)
        {
            _knownCommandIds.Add(id);
            _knownCommandOrder.Enqueue(id);
            while (_knownCommandOrder.Count > MaxRememberedCommands)
            {
                _knownCommandIds.Remove(_knownCommandOrder.Dequeue());
            }
        }

        private static void ClearQueue()
        {
            _queue.Clear();
        }

        // Commands run ONE AT A TIME: several depend on the previous one having fully completed
        // (create_3d_prefab needs import_3d_model's download; import_file for a model's
        // .mtl/texture needs create_folder to exist).
        private static void ProcessNext()
        {
            if (_processing || _queue.Count == 0) return;
            if (_state != HubConnectionState.Online) return;
            _processing = true;
            var command = _queue[0];
            _queue.RemoveAt(0);
            Dispatch(command);
        }

        private static void Dispatch(UnityCommand command)
        {
            _lastActivityTime = EditorApplication.timeSinceStartup; // a job step started
            AddLog("[INFO] Commande " + command.type + " [" + ShortId(command.id) + "]");
            HubCommandActivity.Begin(); // what this command causes in the Editor is not reported as an event
            try
            {
                switch (command.type)
                {
                    case "import_file": CommandHandler.HandleImportFile(command, OnCommandComplete); break;
                    case "create_folder": CommandHandler.HandleCreateFolder(command, OnCommandComplete); break;
                    case "create_file": CommandHandler.HandleCreateFile(command, OnCommandComplete); break;
                    case "create_prefab": CommandHandler.HandleCreatePrefab(command, OnCommandComplete); break;
                    case "import_3d_model": CommandHandler.HandleImport3DModel(command, OnCommandComplete); break;
                    case "create_3d_prefab": CommandHandler.HandleCreate3DPrefab(command, OnCommandComplete); break;
                    case "auto_collider": CommandHandler.HandleAutoCollider(command, OnCommandComplete); break;
                    case "generate_terrain_aaa": ProceduralTerrainAAACommandHandler.HandleGenerate(command, OnCommandComplete); break;
                    case "preview_terrain_aaa": ProceduralTerrainAAACommandHandler.HandleGeneratePreview(command, OnCommandComplete); break;
                    case "menu_sync": MenuSyncCommandHandler.HandleSync(command, OnCommandComplete); break;
                    case "menu_pull": MenuSyncCommandHandler.HandlePull(command, OnCommandComplete); break;
                    case "scan_prefab_catalog": CommandHandler.HandleScanPrefabCatalog(command, OnCommandComplete); break;
                    case "analyze_project": CommandHandler.HandleAnalyzeProject(command, OnCommandComplete); break;
                    case "delete_asset": CommandHandler.HandleDeleteAsset(command, OnCommandComplete); break;
                    case "archive_asset": CommandHandler.HandleArchiveAsset(command, OnCommandComplete); break;
                    case "mcp_test": CommandHandler.HandleMCPTest(command, OnCommandComplete); break;
                    case "mcp_list_tools": CommandHandler.HandleMCPListTools(command, OnCommandComplete); break;
                    case "mcp_call_tool":
                    case "mcp_execute":
                        CommandHandler.HandleMCPCallTool(command, OnCommandComplete); break;
                    case "inspect_asset": HandleInspectFolder(command); break;
                    case "check_delivery_status": HandleCheckDeliveryStatus(command); break;
                    default:
                        OnCommandComplete(command, false, "Unknown command type");
                        break;
                }
            }
            catch (Exception ex)
            {
                OnCommandComplete(command, false, ex.Message);
            }
        }

        private static void OnCommandComplete(UnityCommand command, bool success, string message)
        {
            AddLog((success ? "[SUCCESS] " : "[ERROR] ") + command.type + " [" + ShortId(command.id) + "] " + message);
            HubCommandActivity.End();
            if (success && command.type == "import_file") TrackImported(command);
            UnityCommandPoller.MarkCommandAsComplete(BackendUrl, command.id, success ? "success" : "error", message, (ok, error) =>
            {
                if (!ok) AddLog(Loc.T("connection.warnResultNotSent", ShortId(command.id), error));
            });
            _processing = false;
            ProcessNext();
        }

        [Serializable]
        private class InspectPayload
        {
            public string path;
        }

        // Lists the files of a folder under Assets/ so the server can avoid name collisions
        // when delivering ("Livrer dans Unity"). Answer: {"assets":[{"path":"Assets/…"}]}.
        private static void HandleInspectFolder(UnityCommand command)
        {
            InspectPayload payload = null;
            try { payload = JsonUtility.FromJson<InspectPayload>(command.payloadJson ?? "{}"); } catch (Exception) { }
            string folder = payload != null && payload.path != null ? payload.path.Trim().TrimEnd('/') : "";
            if (!(folder == "Assets" || folder.StartsWith("Assets/")) || folder.Contains(".."))
            {
                OnCommandComplete(command, false, "inspect_asset: path must be under Assets/");
                return;
            }
            var json = new System.Text.StringBuilder("{\"assets\":[");
            if (AssetDatabase.IsValidFolder(folder))
            {
                string full = System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), folder);
                bool first = true;
                foreach (var file in System.IO.Directory.GetFiles(full))
                {
                    string name = System.IO.Path.GetFileName(file);
                    if (name.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)) continue;
                    string assetPath = (folder + "/" + name).Replace("\\", "\\\\").Replace("\"", "\\\"");
                    if (!first) json.Append(',');
                    json.Append("{\"path\":\"").Append(assetPath).Append("\"}");
                    first = false;
                }
            }
            json.Append("]}");
            OnCommandComplete(command, true, json.ToString());
        }

        [Serializable]
        private class CheckDeliveryPayload
        {
            public string[] paths;
        }

        // "Vérifier" in the web app (Document 4, LIV-04): tells whether each delivered path
        // still exists here, and watches it from now on.
        // Answer: {"paths":[{"path":"Assets/…","exists":true}]}.
        private static void HandleCheckDeliveryStatus(UnityCommand command)
        {
            CheckDeliveryPayload payload = null;
            try { payload = JsonUtility.FromJson<CheckDeliveryPayload>(command.payloadJson ?? "{}"); } catch (Exception) { }
            if (payload == null || payload.paths == null)
            {
                OnCommandComplete(command, false, "check_delivery_status: paths is required");
                return;
            }
            OnCommandComplete(command, true, DeliveryStatusWatcher.CheckPaths(payload.paths));
        }

        [Serializable]
        private class ImportedPayload
        {
            public string targetPath;
        }

        // Files the plugin imported are watched, so their deletion or move is reported.
        private static void TrackImported(UnityCommand command)
        {
            try
            {
                var payload = JsonUtility.FromJson<ImportedPayload>(command.payloadJson ?? "{}");
                if (payload != null) DeliveryStatusWatcher.Track(payload.targetPath);
            }
            catch (Exception) { }
        }

        private static string ShortId(string id)
        {
            return string.IsNullOrEmpty(id) ? "?" : id.Substring(0, Math.Min(8, id.Length));
        }

        // ------------------------------------------------------------ selection

        private static void OnSelectionChanged()
        {
            if (_state != HubConnectionState.Online) return;
            EditorApplication.delayCall -= PushSelection;
            EditorApplication.delayCall += PushSelection;
        }

        private static void PushSelection()
        {
            if (_state != HubConnectionState.Online) return;
            try
            {
                GameObject go = Selection.activeGameObject;
                UnityEngine.Object activeObj = Selection.activeObject;
                if (go == null && activeObj == null) UnitySelectionSender.SendClear(BackendUrl);
                else UnitySelectionSender.Send(BackendUrl, go, activeObj);
            }
            catch (Exception ex)
            {
                AddLog(Loc.T("connection.warnSelectionNotSent", ex.Message));
            }
        }

        // ------------------------------------------------------------ log

        public static void AddLog(string message)
        {
            _log.Insert(0, "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + message);
            if (_log.Count > MaxLogEntries) _log.RemoveAt(_log.Count - 1);
            Changed?.Invoke();
        }

        public static void ClearLog()
        {
            _log.Clear();
            Changed?.Invoke();
        }

        private static void SetState(HubConnectionState state)
        {
            if (_state == state) return;
            _state = state;
            if (state != HubConnectionState.Online)
            {
                // Paused, suspended, revoked or server unreachable: no link until Online again.
                HubChannel.Close();
                _channelWasOpen = false;
                _channelBackoff = 0;
                _nextChannelAttempt = 0;
            }
            Changed?.Invoke();
        }
    }
}
