using System;
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace Prefably
{
    /// <summary>
    /// Realtime link to Prefably (Document 4, FIA-02): the server pushes new commands
    /// over a WebSocket (GET /api/unity/channel) as soon as they are created. HTTP polling stays
    /// the fallback and the authority on token errors: when the link drops or is refused, the
    /// connection polls again at once and reads the server's explicit code.
    /// Networking runs on a background task; everything Unity-related happens in Update(),
    /// called from the editor loop (main thread).
    /// </summary>
    public static class HubChannel
    {
        public enum LinkStatus { Closed, Connecting, Open }

        private const double HeartbeatSeconds = 10;
        private const int MaxMessageBytes = 4 * 1024 * 1024;

        private static ClientWebSocket _socket;
        private static CancellationTokenSource _cts;
        private static readonly ConcurrentQueue<string> Inbox = new ConcurrentQueue<string>();
        private static volatile LinkStatus _status = LinkStatus.Closed;
        private static volatile bool _closedSignal;
        private static string _closeReason;
        private static double _nextHeartbeat;
        private static int _generation;

        /// <summary>Commands pushed by the server (raised on the main thread).</summary>
        public static event Action<UnityCommand[]> CommandsReceived;
        /// <summary>The link opened (true) or dropped (false, with the reason).</summary>
        public static event Action<bool, string> StatusChanged;

        public static LinkStatus Status => _status;
        /// <summary>Editor time of the last message from the server (-1: none yet).</summary>
        public static double LastReceived { get; private set; } = -1;
        public static bool IsOpen => _status == LinkStatus.Open;

        static HubChannel()
        {
            AssemblyReloadEvents.beforeAssemblyReload += Close;
            EditorApplication.quitting += Close;
        }

        /// <summary>
        /// ws(s)://…/api/unity/channel for a backend URL, or null when the token may not travel
        /// there (clear text is allowed only to a local backend, like the HTTP calls).
        /// </summary>
        public static string ToChannelUrl(string backendUrl)
        {
            if (string.IsNullOrWhiteSpace(backendUrl)) return null;
            var url = backendUrl.Trim().TrimEnd('/');
            if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return "wss://" + url.Substring(8) + "/api/unity/channel";
            if (url.StartsWith("http://localhost", StringComparison.OrdinalIgnoreCase) ||
                url.StartsWith("http://127.0.0.1", StringComparison.OrdinalIgnoreCase))
                return "ws://" + url.Substring(7) + "/api/unity/channel";
            return null;
        }

        /// <summary>Opens the link (no-op when already open or opening).</summary>
        public static bool Connect(string backendUrl, string token)
        {
            if (_status != LinkStatus.Closed) return true;
            var url = ToChannelUrl(backendUrl);
            if (url == null || string.IsNullOrEmpty(token)) return false;

            _status = LinkStatus.Connecting;
            _closedSignal = false;
            _closeReason = null;
            var generation = ++_generation;
            var cts = new CancellationTokenSource();
            var socket = new ClientWebSocket();
            socket.Options.SetRequestHeader("Authorization", "Bearer " + token);
            socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
            _cts = cts;
            _socket = socket;
            Task.Run(() => Run(socket, new Uri(url), cts.Token, generation));
            return true;
        }

        /// <summary>Closes the link (state change, pause, reload, quit).</summary>
        public static void Close()
        {
            if (Teardown()) StatusChanged?.Invoke(false, Loc.T("hubChannel.closed"));
        }

        // Stops the background task and frees the socket; true when a link was open or opening.
        private static bool Teardown()
        {
            _generation++;
            var cts = _cts;
            var socket = _socket;
            _cts = null;
            _socket = null;
            var wasOpen = _status != LinkStatus.Closed;
            _status = LinkStatus.Closed;
            _closedSignal = false;
            while (Inbox.TryDequeue(out _)) { }
            if (cts != null) { try { cts.Cancel(); } catch (Exception) { } }
            if (socket != null)
            {
                try { socket.Abort(); } catch (Exception) { }
                try { socket.Dispose(); } catch (Exception) { }
            }
            return wasOpen;
        }

        /// <summary>Main-thread pump: delivers pushed commands, sends the heartbeat, reports a drop.</summary>
        public static void Update()
        {
            if (_closedSignal)
            {
                _closedSignal = false;
                var reason = _closeReason ?? "liaison interrompue";
                Teardown();
                StatusChanged?.Invoke(false, reason);
                return;
            }
            while (Inbox.TryDequeue(out var text)) Handle(text);
            if (_status == LinkStatus.Open && EditorApplication.timeSinceStartup >= _nextHeartbeat)
            {
                _nextHeartbeat = EditorApplication.timeSinceStartup + HeartbeatSeconds;
                Send("{\"type\":\"ping\"}");
            }
        }

        [Serializable]
        private class ChannelMessage
        {
            public string type;
            public UnityCommand[] commands;
            public string code;
            public string message;
        }

        private static void Handle(string text)
        {
            LastReceived = EditorApplication.timeSinceStartup;
            if (text == "\u0001open")
            {
                _status = LinkStatus.Open;
                _nextHeartbeat = EditorApplication.timeSinceStartup + HeartbeatSeconds;
                StatusChanged?.Invoke(true, null);
                return;
            }
            ChannelMessage message;
            try { message = JsonUtility.FromJson<ChannelMessage>(text); } catch (Exception) { return; }
            if (message == null) return;
            if (message.type == "commands" && message.commands != null && message.commands.Length > 0)
            {
                foreach (var command in message.commands) if (command != null) command.payloadJson = command.payloadJson ?? "{}";
                CommandsReceived?.Invoke(message.commands);
            }
            else if (message.type == "error")
            {
                _closeReason = message.code ?? message.message;
            }
        }

        private static void Send(string text)
        {
            var socket = _socket;
            var cts = _cts;
            if (socket == null || cts == null || socket.State != WebSocketState.Open) return;
            var bytes = Encoding.UTF8.GetBytes(text);
            socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, cts.Token)
                .ContinueWith(t => { if (t.IsFaulted) { var _ = t.Exception; } });
        }

        // Background task: connect, then read messages until the link closes.
        private static async Task Run(ClientWebSocket socket, Uri uri, CancellationToken token, int generation)
        {
            string reason = null;
            try
            {
                await socket.ConnectAsync(uri, token).ConfigureAwait(false);
                if (generation != _generation) return;
                Inbox.Enqueue("\u0001open");
                var buffer = new byte[16 * 1024];
                var message = new System.IO.MemoryStream();
                while (!token.IsCancellationRequested && socket.State == WebSocketState.Open)
                {
                    var result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), token).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        reason = string.IsNullOrEmpty(result.CloseStatusDescription)
                            ? Loc.T("hubChannel.closedServer") + (int?)result.CloseStatus + ")"
                            : result.CloseStatusDescription;
                        break;
                    }
                    message.Write(buffer, 0, result.Count);
                    if (message.Length > MaxMessageBytes) { reason = "message trop volumineux"; break; }
                    if (!result.EndOfMessage) continue;
                    if (result.MessageType == WebSocketMessageType.Text)
                        Inbox.Enqueue(Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length));
                    message.SetLength(0);
                }
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                reason = ex.InnerException != null ? ex.InnerException.Message : ex.Message;
            }
            if (generation != _generation) return;
            _closeReason = _closeReason ?? reason ?? "liaison interrompue";
            _closedSignal = true;
        }
    }
}
