using System;
using UnityEngine;

namespace Prefably
{
    /// <summary>
    /// Ouvre une page de Prefably dans l'application de bureau quand elle est installée (lien prefably://, enregistré par
    /// l'application elle-même), sinon dans le navigateur.
    /// </summary>
    internal static class AppLauncher
    {
        public static void Open(string baseUrl, string path)
        {
            if (string.IsNullOrEmpty(path)) path = "/";
            if (IsAppInstalled())
            {
                Application.OpenURL("prefably://open?path=" + Uri.EscapeDataString(path));
                return;
            }
            Application.OpenURL((baseUrl ?? "").TrimEnd('/') + path);
        }

        // Windows : l'application déclare le protocole sous HKCU\Software\Classes\prefably. Ailleurs on ne peut pas le
        // savoir : le navigateur reste le choix sûr.
        private static bool IsAppInstalled()
        {
#if UNITY_EDITOR_WIN
            try
            {
                using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Classes\prefably\shell\open\command"))
                    if (key != null) return true;
                using (var key = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(@"prefably\shell\open\command"))
                    return key != null;
            }
            catch (Exception) { return false; }
#else
            return false;
#endif
        }
    }
}
