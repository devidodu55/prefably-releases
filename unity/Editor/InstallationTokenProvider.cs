using UnityEditor;
using UnityEngine;
using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Prefably
{
    /// <summary>
    /// Manages installation tokens for authenticating Unity plugin requests to the backend.
    /// Tokens are stored in the system credential store when available (Windows DPAPI via
    /// EditorPrefs-encrypted blob), with transparent migration from the legacy XOR-obfuscated
    /// EditorPrefs storage. The token is NOT stored in clear text anywhere.
    /// </summary>
    public static class InstallationTokenProvider
    {
        private const string PREFS_KEY_TOKEN = "Prefably.InstallationToken";
        private const string PREFS_KEY_TOKEN_SECURE = "Prefably.InstallationToken.Secure";
        private const string PREFS_KEY_URL = "Prefably.BackendUrl";
        // Set when the user typed the address: it is then used as is, never replaced by the
        // desktop app's discovered address.
        private const string PREFS_KEY_URL_PINNED = "Prefably.BackendUrlPinned";
        // The hosted server. A local one (development) is found by BackendDiscovery or set by pasting CODE@address.
        public const string DefaultBackendUrl = "https://app.prefably.app";

        private static bool _secureAvailable;
        private static bool _secureChecked;

        /// <summary>
        /// Store the installation token and backend URL.
        /// The token is encrypted with DPAPI on Windows before being written to EditorPrefs.
        /// </summary>
        public static void SetToken(string token, string backendUrl)
        {
            if (!string.IsNullOrEmpty(token))
            {
                if (EnsureSecureAvailable() && SetSecureToken(token))
                {
                    EditorPrefs.DeleteKey(PREFS_KEY_TOKEN);
                }
                else
                {
                    EditorPrefs.SetString(PREFS_KEY_TOKEN, Obfuscate(token));
                }
            }
            else
            {
                ClearSecureToken();
                EditorPrefs.DeleteKey(PREFS_KEY_TOKEN);
            }

            SetBackendUrl(backendUrl);
        }

        /// <summary>
        /// Store the backend URL (trimmed, without trailing slash). The token is not bound to
        /// the host name: localhost and 127.0.0.1 reach the same server and the same token.
        /// </summary>
        public static void SetBackendUrl(string backendUrl)
        {
            if (string.IsNullOrWhiteSpace(backendUrl)) return;
            EditorPrefs.SetString(PREFS_KEY_URL, backendUrl.Trim().TrimEnd('/'));
        }

        /// <summary>
        /// Address typed by the user in the window: kept as is (pinned). An empty value goes back
        /// to automatic: the desktop app's address when it is known, else the default. While connected to a local
        /// server its address stays stored, so that its token is never sent to the hosted one.
        /// </summary>
        public static void SetBackendUrlManually(string backendUrl)
        {
            if (string.IsNullOrWhiteSpace(backendUrl))
            {
                if (!HasToken() || !BackendDiscovery.IsLoopback(EditorPrefs.GetString(PREFS_KEY_URL, null)))
                    EditorPrefs.DeleteKey(PREFS_KEY_URL);
                EditorPrefs.DeleteKey(PREFS_KEY_URL_PINNED);
                return;
            }
            SetBackendUrl(backendUrl);
            EditorPrefs.SetBool(PREFS_KEY_URL_PINNED, true);
        }

        /// <summary>True when the address in use comes from the desktop app's discovery file.</summary>
        public static bool IsBackendUrlDiscovered()
        {
            string stored = EditorPrefs.GetString(PREFS_KEY_URL, null);
            if (EditorPrefs.GetBool(PREFS_KEY_URL_PINNED, false)) return false;
            if (!string.IsNullOrEmpty(stored) && !BackendDiscovery.IsLoopback(stored)) return false;
            return BackendDiscovery.TryGetUrl(out var discovered) && GetBackendUrl() == discovered;
        }

        /// <summary>
        /// Get the stored installation token (decrypted if secure storage was used),
        /// or null if not set. Migrates legacy EditorPrefs tokens to secure storage transparently.
        /// </summary>
        public static string GetToken()
        {
            if (EnsureSecureAvailable())
            {
                string secure = GetSecureToken();
                if (!string.IsNullOrEmpty(secure)) return secure;
            }

            string legacy = EditorPrefs.GetString(PREFS_KEY_TOKEN, null);
            if (!string.IsNullOrEmpty(legacy))
            {
                string token = Deobfuscate(legacy);
                if (!string.IsNullOrEmpty(token))
                {
                    // Migrate legacy token to secure storage
                    if (EnsureSecureAvailable() && SetSecureToken(token))
                    {
                        EditorPrefs.DeleteKey(PREFS_KEY_TOKEN);
                    }
                    return token;
                }
            }

            return null;
        }

        /// <summary>
        /// The server address. A remote address (or one typed by the user) is used as is. Without one, or
        /// with a local one (localhost / 127.0.0.1), the desktop app's address is used when it is known
        /// (Document 4, ELE-02): the port of a local server changes between launches and no address has
        /// to be typed. Else the hosted server, https://app.prefably.app.
        /// </summary>
        public static string GetBackendUrl()
        {
            string stored = EditorPrefs.GetString(PREFS_KEY_URL, null);
            bool pinned = EditorPrefs.GetBool(PREFS_KEY_URL_PINNED, false);
            BackendDiscovery.TryGetUrl(out var discovered);
            return ResolveBackendUrl(stored, pinned, discovered, HasToken);
        }

        /// <summary>
        /// Order of the addresses (pure: testable without the editor): typed by the user, detected, stored, default.
        /// A token obtained from a local server stays with it: it is never sent to the hosted server.
        /// </summary>
        public static string ResolveBackendUrl(string stored, bool pinned, string discovered, Func<bool> hasToken)
        {
            bool empty = string.IsNullOrEmpty(stored);
            if (!pinned && !string.IsNullOrEmpty(discovered) && (empty || BackendDiscovery.IsLoopback(stored)))
            {
                if (empty || BackendDiscovery.IsLoopback(discovered) || !hasToken()) return discovered;
            }
            return empty ? DefaultBackendUrl : stored;
        }

        /// <summary>
        /// Clear the stored token (logout).
        /// </summary>
        public static void ClearToken()
        {
            ClearSecureToken();
            EditorPrefs.DeleteKey(PREFS_KEY_TOKEN);
        }

        /// <summary>
        /// Check if an installation token is configured.
        /// </summary>
        public static bool HasToken()
        {
            return !string.IsNullOrEmpty(GetToken());
        }

        // ------------------------------------------------------------ secure storage (Windows DPAPI)

        private static bool EnsureSecureAvailable()
        {
            if (_secureChecked) return _secureAvailable;
            _secureChecked = true;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            _secureAvailable = true;
#else
            _secureAvailable = false;
#endif
            return _secureAvailable;
        }

        private static bool SetSecureToken(string token)
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            try
            {
                byte[] plain = Encoding.UTF8.GetBytes(token);
                var blobIn = new DataBlob { cbData = plain.Length, pbData = Marshal.AllocHGlobal(plain.Length) };
                Marshal.Copy(plain, 0, blobIn.pbData, plain.Length);
                var blobOut = new DataBlob();
                bool ok = CryptProtectData(
                    ref blobIn,
                    "Prefably installation token",
                    IntPtr.Zero,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    0x01, // CRYPTPROTECT_UI_FORBIDDEN
                    ref blobOut);
                if (!ok) return false;
                byte[] encrypted = new byte[blobOut.cbData];
                Marshal.Copy(blobOut.pbData, encrypted, 0, blobOut.cbData);
                LocalFree(blobOut.pbData);
                Marshal.FreeHGlobal(blobIn.pbData);
                EditorPrefs.SetString(PREFS_KEY_TOKEN_SECURE, Convert.ToBase64String(encrypted));
                return true;
            }
            catch (Exception)
            {
                return false;
            }
#else
            return false;
#endif
        }

        private static string GetSecureToken()
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            try
            {
                string stored = EditorPrefs.GetString(PREFS_KEY_TOKEN_SECURE, null);
                if (string.IsNullOrEmpty(stored)) return null;
                byte[] encrypted = Convert.FromBase64String(stored);
                var blobIn = new DataBlob { cbData = encrypted.Length, pbData = Marshal.AllocHGlobal(encrypted.Length) };
                Marshal.Copy(encrypted, 0, blobIn.pbData, encrypted.Length);
                var blobOut = new DataBlob();
                bool ok = CryptUnprotectData(
                    ref blobIn,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    0x01, // CRYPTPROTECT_UI_FORBIDDEN
                    ref blobOut);
                if (!ok) return null;
                byte[] decrypted = new byte[blobOut.cbData];
                Marshal.Copy(blobOut.pbData, decrypted, 0, blobOut.cbData);
                LocalFree(blobOut.pbData);
                Marshal.FreeHGlobal(blobIn.pbData);
                return Encoding.UTF8.GetString(decrypted);
            }
            catch (Exception)
            {
                return null;
            }
#else
            return null;
#endif
        }

        private static void ClearSecureToken()
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            try { EditorPrefs.DeleteKey(PREFS_KEY_TOKEN_SECURE); } catch { }
#endif
        }

        // ------------------------------------------------------------ legacy XOR obfuscation (fallback)

        /// <summary>
        /// Simple XOR-based obfuscation for EditorPrefs storage.
        /// Not cryptographically secure; kept only as a fallback and for migration.
        /// </summary>
        private static string Obfuscate(string input)
        {
            if (string.IsNullOrEmpty(input)) return input;
            byte key = 0xA5;
            byte[] bytes = Encoding.UTF8.GetBytes(input);
            for (int i = 0; i < bytes.Length; i++)
            {
                bytes[i] ^= (byte)(key + (i % 13));
            }
            return Convert.ToBase64String(bytes);
        }

        private static string Deobfuscate(string input)
        {
            if (string.IsNullOrEmpty(input)) return input;
            try
            {
                byte[] bytes = Convert.FromBase64String(input);
                byte key = 0xA5;
                for (int i = 0; i < bytes.Length; i++)
                {
                    bytes[i] ^= (byte)(key + (i % 13));
                }
                return Encoding.UTF8.GetString(bytes);
            }
            catch (Exception)
            {
                return null;
            }
        }

        // ------------------------------------------------------------ DPAPI P/Invoke (Windows)

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DataBlob
        {
            public int cbData;
            public IntPtr pbData;
        }

        [DllImport("crypt32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CryptProtectData(
            ref DataBlob pDataIn,
            string szDataDescr,
            IntPtr pOptionalEntropy,
            IntPtr pvReserved,
            IntPtr pPromptStruct,
            int dwFlags,
            ref DataBlob pDataOut);

        [DllImport("crypt32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CryptUnprotectData(
            ref DataBlob pDataIn,
            IntPtr ppszDataDescr,
            IntPtr pOptionalEntropy,
            IntPtr pvReserved,
            IntPtr pPromptStruct,
            int dwFlags,
            ref DataBlob pDataOut);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr LocalFree(IntPtr hMem);
    }
}
