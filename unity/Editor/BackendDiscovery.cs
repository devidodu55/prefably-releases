using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Prefably
{
    /// <summary>
    /// Finds the server of the Prefably desktop app (Document 4, ELE-02): the app writes its address to
    ///   Windows: %APPDATA%\Prefably\server.json
    ///   macOS:   ~/Library/Application Support/Prefably/server.json
    /// Distributed app: {"url":"https://app.prefably.app","remote":true,…}. Development app, which runs its own
    /// server on a port chosen at launch: {"url":"http://127.0.0.1:52341","pid":1234,…}.
    /// Only the official address (exact match) or a loopback address of a running process is accepted,
    /// so the file can never send the installation token elsewhere.
    /// </summary>
    public static class BackendDiscovery
    {
        private const double CacheSeconds = 2;
        private static readonly Regex LoopbackUrl = new Regex(@"^http://127\.0\.0\.1:(\d{2,5})$");

        private static double _cachedAt = -1;
        private static string _cachedUrl;

        [Serializable]
        private class DiscoveryFile
        {
            public string url;
            public int pid;
            public bool remote;
        }

        public static string FilePath
        {
            get
            {
                string folder = Application.platform == RuntimePlatform.OSXEditor
                    ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Personal), "Library", "Application Support")
                    : Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                return Path.Combine(folder, "Prefably", "server.json");
            }
        }

        /// <summary>True for http://localhost… and http://127.0.0.1… (a server on this machine).</summary>
        public static bool IsLoopback(string url)
        {
            if (string.IsNullOrEmpty(url)) return false;
            return url.StartsWith("http://localhost", StringComparison.OrdinalIgnoreCase) ||
                   url.StartsWith("http://127.0.0.1", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The desktop app's address, when it is running.</summary>
        public static bool TryGetUrl(out string url)
        {
            double now = UnityEditor.EditorApplication.timeSinceStartup;
            if (_cachedAt >= 0 && now - _cachedAt < CacheSeconds)
            {
                url = _cachedUrl;
                return url != null;
            }
            _cachedAt = now;
            _cachedUrl = Read(FilePath, IsRunning);
            url = _cachedUrl;
            return url != null;
        }

        /// <summary>Parses and checks a discovery file (pure: testable without the editor).</summary>
        public static string Read(string path, Func<int, bool> isRunning)
        {
            try
            {
                if (!File.Exists(path)) return null;
                var info = new FileInfo(path);
                if (info.Length > 4096) return null;
                var file = JsonUtility.FromJson<DiscoveryFile>(File.ReadAllText(path));
                return file != null ? Validate(file.url, file.pid, isRunning, file.remote) : null;
            }
            catch (Exception)
            {
                return null; // being rewritten, unreadable: the stored address is used meanwhile
            }
        }

        public static string Validate(string url, int pid, Func<int, bool> isRunning, bool remote = false)
        {
            if (string.IsNullOrEmpty(url)) return null;
            // Hosted server: no process to check, but no other remote address is ever trusted.
            if (remote && string.Equals(url, InstallationTokenProvider.DefaultBackendUrl, StringComparison.Ordinal)) return url;
            var match = LoopbackUrl.Match(url.Trim());
            if (!match.Success) return null;
            int port = int.Parse(match.Groups[1].Value);
            if (port < 1024 || port > 65535) return null;
            if (pid <= 0 || (isRunning != null && !isRunning(pid))) return null; // stale file
            return url.Trim();
        }

        private static bool IsRunning(int pid)
        {
            try
            {
                using (var process = Process.GetProcessById(pid)) return !process.HasExited;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
