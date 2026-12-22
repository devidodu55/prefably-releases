using UnityEngine;
using UnityEngine.Networking;
using UnityEditor;
using System;
using System.Collections;

namespace Prefably
{
    /// <summary>
    /// Data class for Unity commands received from backend
    /// </summary>
    [Serializable]
    public class UnityCommand
    {
        public string id;
        public string type;
        public string payloadJson; // Store payload as JSON string since it can be any type
        public string status;
        public string createdAt;
        public string completedAt;
        public ResultData result;
    }
    
    /// <summary>
    /// Result data for command completion
    /// </summary>
    [Serializable]
    public class ResultData
    {
        public string status;
        public string message;
        public string timestamp;
    }
    
    /// <summary>
    /// Response class for command complete endpoint
    /// </summary>
    [Serializable]
    public class CompleteCommandResponse
    {
        public string status;
        public string message;
    }

    [Serializable]
    public class PairingRequest
    {
        public string pairingCode;
        public string unityVersion;
        public string pluginVersion;
    }

    [Serializable]
    public class PairingResponse
    {
        public string installationId;
        public string installationToken;
        public string tokenExpiry;
        public string status;
    }

    [Serializable]
    public class ErrorResponse
    {
        public string error;
        public string code;
    }

    /// <summary>
    /// Helper class for deserializing arrays with JsonUtility
    /// Unity's JsonUtility cannot deserialize arrays directly, so we wrap them
    /// </summary>
    [Serializable]
    public class JsonArrayWrapper<T>
    {
        public T[] array;
    }

    /// <summary>
    /// JSON utility helpers for Unity
    /// </summary>
    public static class JsonHelper
    {
        /// <summary>
        /// Helper method to deserialize JSON arrays
        /// Unity's JsonUtility cannot deserialize arrays directly
        /// </summary>
        public static T[] FromJsonArray<T>(string json)
        {
            if (string.IsNullOrEmpty(json))
            {
                return new T[0];
            }
            
            // Wrap the JSON array in an object
            string wrappedJson = $"{{\"array\":{json}}}";
            JsonArrayWrapper<T> wrapper = JsonUtility.FromJson<JsonArrayWrapper<T>>(wrappedJson);
            return wrapper.array ?? new T[0];
        }
    }

    /// <summary>
    /// Why a poll failed. Status 0 means no HTTP answer (network down, server stopped).
    /// Code is the server's explicit error code (e.g. TOKEN_REVOKED, INSTALLATION_SUSPENDED).
    /// </summary>
    public class PollFailure
    {
        public long Status;
        public string Code;
        public string Message;
    }

    /// <summary>
    /// Handles HTTP polling for Unity commands from the backend
    /// </summary>
    public static class UnityCommandPoller
    {
        /// <summary>
        /// Test connection to backend
        /// </summary>
        public static void TestConnection(string backendUrl, Action<bool, string> callback)
        {
            string url = $"{backendUrl}/api/health";

            var request = new UnityWebRequestWrapper(url, "GET");
            request.Send((success, response, error) =>
            {
                callback?.Invoke(success, error);
            });
        }

        /// <summary>
        /// Check for pending commands from the backend.
        /// If an installation token is configured, it is sent as a Bearer token.
        /// </summary>
        public static void CheckForCommands(string backendUrl, Action<UnityCommand[], PollFailure> callback)
        {
            string url = $"{backendUrl}/api/unity/commands/pending";

            var request = new UnityWebRequestWrapper(url, "GET");
            ApplyInstallationToken(request);
            request.Send((success, response, error) =>
            {
                if (!success)
                {
                    callback?.Invoke(null, new PollFailure
                    {
                        Status = request.ResponseCode,
                        Code = request.ErrorCode,
                        Message = error ?? "Request failed"
                    });
                    return;
                }
                try
                {
                    var commands = JsonHelper.FromJsonArray<UnityCommand>(response);
                    if (commands != null && commands.Length > 0)
                    {
                        foreach (var cmd in commands)
                        {
                            // Store payload as JSON string for later parsing
                            cmd.payloadJson = cmd.payloadJson ?? "{}";
                        }
                    }
                    callback?.Invoke(commands, null);
                }
                catch (Exception ex)
                {
                    // Unreadable answer (proxy page, server starting): transient, never a token problem.
                    callback?.Invoke(null, new PollFailure { Status = 0, Code = null, Message = ex.Message });
                }
            });
        }

        /// <summary>
        /// Account read by the panel header: credit balance, Prefably project name and the real price list
        /// (GET /api/unity/account, installation token). The answer is the raw JSON.
        /// </summary>
        public static void FetchAccount(string backendUrl, Action<bool, string> callback)
        {
            var request = new UnityWebRequestWrapper($"{backendUrl}/api/unity/account", "GET");
            ApplyInstallationToken(request);
            request.Send((success, response, error) => callback?.Invoke(success, success ? response : error));
        }

        /// <summary>
        /// Assets the user put in the app's trash, with the Unity paths they were delivered to
        /// (GET /api/unity/trashed, installation token): the panel hides them from « Arrivées ».
        /// The answer is {"assetIds":[…],"paths":[…]}.
        /// </summary>
        public static void FetchTrashed(string backendUrl, Action<bool, string> callback)
        {
            var request = new UnityWebRequestWrapper($"{backendUrl}/api/unity/trashed", "GET");
            ApplyInstallationToken(request);
            request.Send((success, response, error) => callback?.Invoke(success, success ? response : error));
        }

        /// <summary>
        /// Mark a command as completed.
        /// If an installation token is configured, it is sent as a Bearer token.
        /// </summary>
        public static void MarkCommandAsComplete(string backendUrl, string commandId, string status, string message, Action<bool, string> callback)
        {
            string url = $"{backendUrl}/api/unity/commands/{commandId}/complete";

            var payload = new CompleteCommandResponse
            {
                status = status,
                message = message
            };

            string jsonPayload = JsonUtility.ToJson(payload);

            var request = new UnityWebRequestWrapper(url, "POST", jsonPayload);
            request.SetHeader("Content-Type", "application/json");
            ApplyInstallationToken(request);

            request.Send((success, response, error) =>
            {
                callback?.Invoke(success, error);
            });
        }

        /// <summary>
        /// Report changes on delivered assets (deleted, moved, back) to the backend
        /// (Document 4, LIV-04). Body: {"changes":[{"path","status","newPath"}]}.
        /// </summary>
        public static void SendDeliveryStatus(string backendUrl, string changesJson, Action<bool, string> callback)
        {
            if (!IsTransportAllowed(backendUrl))
            {
                callback?.Invoke(false, "HTTPS is required outside localhost");
                return;
            }
            var request = new UnityWebRequestWrapper($"{backendUrl}/api/unity/delivery-status", "POST", changesJson);
            request.SetHeader("Content-Type", "application/json");
            ApplyInstallationToken(request);
            request.Send((success, response, error) => callback?.Invoke(success, error));
        }

        /// <summary>
        /// Reports Editor events (scene saved, compilation finished, assets imported) so the workflows
        /// listening to them start (Document 10, point 9). Body: {"events":[{kind, paths, success, errorCount}]}.
        /// </summary>
        public static void SendEvents(string backendUrl, string eventsJson, Action<bool, string> callback)
        {
            if (!IsTransportAllowed(backendUrl))
            {
                callback?.Invoke(false, "HTTPS is required outside localhost");
                return;
            }
            var request = new UnityWebRequestWrapper($"{backendUrl}/api/unity/events", "POST", eventsJson);
            request.SetHeader("Content-Type", "application/json");
            ApplyInstallationToken(request);
            request.Send((success, response, error) => callback?.Invoke(success, error));
        }

        /// <summary>
        /// Push Unity Editor selection to the backend.
        /// </summary>
        public static void PushSelection(string backendUrl, string selectionJson, Action<bool, string> callback)
        {
            string url = $"{backendUrl}/api/unity/selection";

            var request = new UnityWebRequestWrapper(url, "POST", selectionJson);
            request.SetHeader("Content-Type", "application/json");
            ApplyInstallationToken(request);

            request.Send((success, response, error) =>
            {
                callback?.Invoke(success, error);
            });
        }

        /// <summary>
        /// Upload prefab catalog JSON to the backend.
        /// </summary>
        public static void UploadPrefabCatalog(string backendUrl, string catalogJson, Action<bool, string, string> callback)
        {
            string url = $"{backendUrl}/api/prefab-catalog/upload";

            var request = new UnityWebRequestWrapper(url, "POST", catalogJson);
            request.SetHeader("Content-Type", "application/json");
            ApplyInstallationToken(request);

            request.Send((success, response, error) =>
            {
                callback?.Invoke(success, response, error);
            });
        }

        /// <summary>
        /// Upload project analysis JSON to the backend.
        /// </summary>
        public static void UploadProjectAnalysis(string backendUrl, string reportJson, Action<bool, string, string> callback)
        {
            string url = $"{backendUrl}/api/project-analysis/upload";

            var request = new UnityWebRequestWrapper(url, "POST", reportJson);
            request.SetHeader("Content-Type", "application/json");
            ApplyInstallationToken(request);

            request.Send((success, response, error) =>
            {
                callback?.Invoke(success, response, error);
            });
        }

        /// <summary>
        /// Upload preview image to the backend.
        /// </summary>
        public static void UploadPreview(string backendUrl, string imageBase64, string filename, Action<bool, string, string> callback)
        {
            string url = $"{backendUrl}/api/preview/upload";

            string payload = $"{{\"imageBase64\":\"{imageBase64}\",\"filename\":\"{filename}\"}}";
            var request = new UnityWebRequestWrapper(url, "POST", payload);
            request.SetHeader("Content-Type", "application/json");
            ApplyInstallationToken(request);

            request.Send((success, response, error) =>
            {
                callback?.Invoke(success, response, error);
            });
        }

        /// <summary>
        /// Apply the installation token as a Bearer header if one is configured.
        /// </summary>
        private static void ApplyInstallationToken(UnityWebRequestWrapper request)
        {
            string token = InstallationTokenProvider.GetToken();
            if (!string.IsNullOrEmpty(token))
            {
                request.SetHeader("Authorization", "Bearer " + token);
            }
        }

        public const string PluginVersion = "1.7.4";

        // Tokens must not travel in clear text except to a local development backend.
        private static bool IsTransportAllowed(string backendUrl)
        {
            if (string.IsNullOrEmpty(backendUrl)) return false;
            if (backendUrl.StartsWith("https://")) return true;
            return backendUrl.StartsWith("http://localhost") || backendUrl.StartsWith("http://127.0.0.1");
        }

        /// <summary>
        /// Exchange the one-time pairing code shown in the web app for an installation token.
        /// Only the token (never the code) is stored, in EditorPrefs.
        /// </summary>
        public static void PairWithCode(string backendUrl, string pairingCode, string unityVersion, Action<bool, string> callback)
        {
            if (!IsTransportAllowed(backendUrl))
            {
                callback?.Invoke(false, "HTTPS is required outside localhost");
                return;
            }
            var body = JsonUtility.ToJson(new PairingRequest
            {
                pairingCode = pairingCode,
                unityVersion = unityVersion,
                pluginVersion = PluginVersion
            });
            var request = new UnityWebRequestWrapper($"{backendUrl}/api/unity/pair", "POST", body);
            request.SetHeader("Content-Type", "application/json");
            request.Send((success, response, error) =>
            {
                if (!success)
                {
                    callback?.Invoke(false, ExtractError(response, error));
                    return;
                }
                try
                {
                    var parsed = JsonUtility.FromJson<PairingResponse>(response);
                    if (parsed == null || string.IsNullOrEmpty(parsed.installationToken))
                    {
                        callback?.Invoke(false, "Invalid pairing response");
                        return;
                    }
                    InstallationTokenProvider.SetToken(parsed.installationToken, backendUrl);
                    callback?.Invoke(true, null);
                }
                catch (Exception ex)
                {
                    callback?.Invoke(false, ex.Message);
                }
            });
        }

        /// <summary>
        /// Replace the current installation token with a fresh one (the old one is revoked server-side).
        /// </summary>
        public static void RotateInstallationToken(string backendUrl, Action<bool, string> callback)
        {
            if (!IsTransportAllowed(backendUrl))
            {
                callback?.Invoke(false, "HTTPS is required outside localhost");
                return;
            }
            var request = new UnityWebRequestWrapper($"{backendUrl}/api/unity/token/rotate", "POST", "{}");
            request.SetHeader("Content-Type", "application/json");
            ApplyInstallationToken(request);
            request.Send((success, response, error) =>
            {
                if (!success)
                {
                    callback?.Invoke(false, ExtractError(response, error));
                    return;
                }
                try
                {
                    var parsed = JsonUtility.FromJson<PairingResponse>(response);
                    if (parsed == null || string.IsNullOrEmpty(parsed.installationToken))
                    {
                        callback?.Invoke(false, "Invalid rotation response");
                        return;
                    }
                    InstallationTokenProvider.SetToken(parsed.installationToken, backendUrl);
                    callback?.Invoke(true, null);
                }
                catch (Exception ex)
                {
                    callback?.Invoke(false, ex.Message);
                }
            });
        }

        private static string ExtractError(string response, string fallback)
        {
            if (!string.IsNullOrEmpty(response))
            {
                try
                {
                    var parsed = JsonUtility.FromJson<ErrorResponse>(response);
                    if (parsed != null && !string.IsNullOrEmpty(parsed.error)) return parsed.error;
                }
                catch (Exception) { }
            }
            return string.IsNullOrEmpty(fallback) ? "Request failed" : fallback;
        }
    }
    
    /// <summary>
    /// Wrapper for UnityWebRequest with callback support
    /// </summary>
    public class UnityWebRequestWrapper
    {
        private readonly string _url;
        private readonly string _method;
        private readonly string _body;
        private readonly System.Collections.Generic.Dictionary<string, string> _headers;
        
        private UnityWebRequest _request;
        private EditorCoroutineUtility.EditorCoroutine _coroutine;

        /// <summary>HTTP status of the answer, 0 when the server could not be reached.</summary>
        public long ResponseCode { get; private set; }
        /// <summary>Explicit error code from the server body ({ error: { code } } or { code }), if any.</summary>
        public string ErrorCode { get; private set; }

        private static readonly System.Text.RegularExpressions.Regex CodePattern =
            new System.Text.RegularExpressions.Regex(@"""code""\s*:\s*""([A-Z0-9_]+)""");
        private static readonly System.Text.RegularExpressions.Regex MessagePattern =
            new System.Text.RegularExpressions.Regex(@"""(?:message|error)""\s*:\s*""((?:[^""\\]|\\.)*)""");
        
        public UnityWebRequestWrapper(string url, string method, string body = null)
        {
            _url = url;
            _method = method;
            _body = body;
            _headers = new System.Collections.Generic.Dictionary<string, string>();
        }
        
        public void SetHeader(string key, string value)
        {
            _headers[key] = value;
        }
        
        public void Send(Action<bool, string, string> callback)
        {
            // Create request on main thread
            _request = new UnityWebRequest(_url, _method);
            
            // Set headers
            foreach (var header in _headers)
            {
                _request.SetRequestHeader(header.Key, header.Value);
            }
            
            // Set body if present
            if (!string.IsNullOrEmpty(_body))
            {
                byte[] bodyBytes = System.Text.Encoding.UTF8.GetBytes(_body);
                _request.uploadHandler = new UploadHandlerRaw(bodyBytes);
            }
            
            // Set download handler for response
            _request.downloadHandler = new DownloadHandlerBuffer();
            
            // Start request in a coroutine
            _coroutine = EditorCoroutineUtility.StartCoroutine(ExecuteRequest(callback));
        }
        
        private IEnumerator ExecuteRequest(Action<bool, string, string> callback)
        {
            yield return _request.SendWebRequest();
            
            // ProtocolError (HTTP 4xx/5xx) falls through so the server's JSON error is surfaced.
            if (_request.result == UnityWebRequest.Result.ConnectionError ||
                _request.result == UnityWebRequest.Result.DataProcessingError)
            {
                ResponseCode = 0;
                callback?.Invoke(false, null, _request.error);
            }
            else
            {
                ResponseCode = _request.responseCode;
                if (_request.responseCode >= 200 && _request.responseCode < 300)
                {
                    callback?.Invoke(true, _request.downloadHandler.text, null);
                }
                else
                {
                    // Errors come as { error: "…", code } or { error: { code, message } }.
                    string body = _request.downloadHandler.text ?? "";
                    var codeMatch = CodePattern.Match(body);
                    ErrorCode = codeMatch.Success ? codeMatch.Groups[1].Value : null;
                    var messageMatch = MessagePattern.Match(body);
                    string errorMessage = messageMatch.Success ? System.Text.RegularExpressions.Regex.Unescape(messageMatch.Groups[1].Value) : body;
                    if (errorMessage.Length > 300) errorMessage = errorMessage.Substring(0, 300);
                    callback?.Invoke(false, null, $"HTTP {_request.responseCode}: {errorMessage}");
                }
            }
        }
    }
    
    
    /// <summary>
    /// Runs coroutines in the editor, outside Play mode, from EditorApplication.update.
    /// (The former runner used a MonoBehaviour + DontDestroyOnLoad, which Unity forbids
    /// outside Play mode: the first request threw, in the middle of OnGUI.)
    /// Supports: yield return null, an AsyncOperation (UnityWebRequest), a nested IEnumerator.
    /// </summary>
    public static class EditorCoroutineUtility
    {
        public sealed class EditorCoroutine
        {
            internal readonly System.Collections.Generic.Stack<IEnumerator> Stack = new System.Collections.Generic.Stack<IEnumerator>();
            internal AsyncOperation Waiting;
            public bool IsDone { get; internal set; }
        }

        private static readonly System.Collections.Generic.List<EditorCoroutine> Running = new System.Collections.Generic.List<EditorCoroutine>();
        private static bool _hooked;

        public static EditorCoroutine StartCoroutine(IEnumerator routine)
        {
            var coroutine = new EditorCoroutine();
            if (routine == null) { coroutine.IsDone = true; return coroutine; }
            coroutine.Stack.Push(routine);
            Running.Add(coroutine);
            if (!_hooked)
            {
                EditorApplication.update += Tick;
                _hooked = true;
            }
            return coroutine;
        }

        public static void StopAllCoroutines()
        {
            foreach (var c in Running) c.IsDone = true;
            Running.Clear();
        }

        private static void Tick()
        {
            // Copy: a step may start new coroutines.
            var snapshot = Running.ToArray();
            foreach (var coroutine in snapshot)
            {
                if (coroutine.IsDone) continue;
                try
                {
                    Step(coroutine);
                }
                catch (Exception ex)
                {
                    coroutine.IsDone = true;
                    Debug.LogException(ex);
                }
            }
            Running.RemoveAll(c => c.IsDone);
            if (Running.Count == 0 && _hooked)
            {
                EditorApplication.update -= Tick;
                _hooked = false;
            }
        }

        private static void Step(EditorCoroutine coroutine)
        {
            if (coroutine.Waiting != null)
            {
                if (!coroutine.Waiting.isDone) return;
                coroutine.Waiting = null;
            }
            while (coroutine.Stack.Count > 0)
            {
                var top = coroutine.Stack.Peek();
                if (!top.MoveNext())
                {
                    coroutine.Stack.Pop();
                    continue;
                }
                var current = top.Current;
                if (current is AsyncOperation operation)
                {
                    if (!operation.isDone) coroutine.Waiting = operation;
                    return;
                }
                if (current is IEnumerator nested)
                {
                    coroutine.Stack.Push(nested);
                    continue;
                }
                return; // null or anything else: resume on the next editor tick
            }
            coroutine.IsDone = true;
        }
    }
}
