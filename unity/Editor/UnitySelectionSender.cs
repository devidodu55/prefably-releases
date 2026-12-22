using UnityEditor;
using UnityEngine;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Prefably
{
    /// <summary>
    /// Pushes the current Unity Editor selection to the backend so the frontend
    /// can display it as a badge above the MCP chat input.
    /// This bypasses the Unity command queue entirely (fire and forget POST).
    /// </summary>
    public static class UnitySelectionSender
    {
        /// <summary>
        /// True when a POST is already in flight, so rapid selection changes
        /// cannot arrive out of order at the backend.
        /// </summary>
        private static bool _inFlight = false;

        /// <summary>
        /// Newest payload waiting for the in-flight request to complete.
        /// </summary>
        private static string _pendingJson = null;
        private static string _pendingUrl = null;

        /// <summary>
        /// Drops any coalesced payload (called on disconnect).
        /// </summary>
        public static void Reset()
        {
            _pendingJson = null;
            _pendingUrl = null;
        }

        /// <summary>
        /// Monotonically increasing revision, echoed back by the backend so a
        /// stale payload is identifiable if pushes ever race.
        /// </summary>
        private static int _revision = 0;

        public static void Send(string backendUrl, GameObject go, UnityEngine.Object activeObj)
        {
            if (go == null && activeObj == null)
            {
                SendClear(backendUrl);
                return;
            }

            var payload = new SelectionPayload
            {
                revision = ++_revision
            };

            if (go != null)
            {
                payload.type = "GameObject";
                payload.name = go.name;
                payload.path = GetScenePath(go.transform);
                payload.tag = go.tag;
                payload.layer = LayerMask.LayerToName(go.layer);
                payload.active = go.activeInHierarchy;
                payload.instanceID = UnityApiCompat.InstanceIdInt(go);

                var comps = go.GetComponents<Component>();
                payload.componentTypes = comps
                    .Where(c => c != null)
                    .Select(c => c.GetType().Name)
                    .ToArray();
            }
            else
            {
                payload.type = "Asset";
                payload.name = activeObj.name;
                payload.path = AssetDatabase.GetAssetPath(activeObj);
                payload.typeFullName = activeObj.GetType().FullName;
                payload.instanceID = UnityApiCompat.InstanceIdInt(activeObj);
            }

            SendSelection(backendUrl, JsonUtility.ToJson(payload));
        }

        public static void SendClear(string backendUrl)
        {
            var payload = new SelectionPayload
            {
                revision = ++_revision,
                type = "none",
                name = "",
                path = ""
            };
            SendSelection(backendUrl, JsonUtility.ToJson(payload));
        }

        private static void SendSelection(string backendUrl, string json)
        {
            if (string.IsNullOrEmpty(backendUrl)) return;

            if (_inFlight)
            {
                // Coalesce: only the newest selection matters, and this keeps
                // POSTs strictly ordered so a stale selection can never
                // overwrite a newer one at the backend.
                _pendingJson = json;
                _pendingUrl = backendUrl;
                return;
            }

            Dispatch(backendUrl, json);
        }

        private static void Dispatch(string backendUrl, string json)
        {
            _inFlight = true;
            string url = backendUrl.TrimEnd('/') + "/api/unity/selection";
            var request = new UnityWebRequestWrapper(url, "POST", json);
            request.SetHeader("Content-Type", "application/json");
            request.Send((success, response, error) =>
            {
                _inFlight = false;
                // Failures are silent: the connection state is already surfaced
                // by the main window log.
                if (_pendingJson != null)
                {
                    string nextJson = _pendingJson;
                    string nextUrl = _pendingUrl;
                    _pendingJson = null;
                    _pendingUrl = null;
                    Dispatch(nextUrl, nextJson);
                }
            });
        }

        private static string GetScenePath(Transform t)
        {
            if (t == null) return "";
            var parts = new List<string>();
            while (t != null) { parts.Add(t.name); t = t.parent; }
            parts.Reverse();
            return string.Join("/", parts);
        }

        [Serializable]
        public class SelectionPayload
        {
            public int revision;
            public string type;
            public string name;
            public string path;
            public string tag;
            public string layer;
            public bool active;
            public int instanceID;
            public string typeFullName;
            public string[] componentTypes;
        }
    }
}
