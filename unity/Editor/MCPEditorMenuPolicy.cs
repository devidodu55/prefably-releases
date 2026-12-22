using System;

namespace Prefably
{
    // Audit C3 : les outils execute_editor_command / execute_custom ne lancent que des menus de cette liste blanche (la même que
    // celle du serveur : backend/unity-tool-policy.js). Un item de menu d'un plugin tiers (build, suppression…) n'est jamais lancé
    // sur la foi d'une chaîne fournie par le modèle. Étendre avec la variable d'environnement ASH_EDITOR_MENU_ALLOWLIST (entrées
    // séparées par des virgules ; un préfixe se termine par « / »). Pur (aucune API Unity) pour être testé.
    public static class MCPEditorMenuPolicy
    {
        private static readonly string[] Prefixes = { "Tools/Prefably/" };
        private static readonly string[] Exact = { "File/Save", "File/Save Project", "Assets/Refresh" };

        public static bool IsAllowed(string menuPath)
        {
            if (string.IsNullOrWhiteSpace(menuPath)) return false;
            string menu = menuPath.Trim();
            if (menu.Length > 200 || menu.IndexOf('\\') >= 0) return false;
            foreach (char c in menu)
            {
                if (c < ' ') return false;
            }
            foreach (string part in menu.Split('/'))
            {
                if (part.Trim().Length == 0 || part == "." || part == "..") return false;
            }
            foreach (string exact in Exact)
            {
                if (menu == exact) return true;
            }
            foreach (string prefix in Prefixes)
            {
                if (menu.StartsWith(prefix, StringComparison.Ordinal) && menu.Length > prefix.Length) return true;
            }
            string extra = Environment.GetEnvironmentVariable("ASH_EDITOR_MENU_ALLOWLIST");
            if (!string.IsNullOrEmpty(extra))
            {
                foreach (string raw in extra.Split(','))
                {
                    string entry = raw.Trim();
                    if (entry.Length == 0) continue;
                    if (entry.EndsWith("/", StringComparison.Ordinal))
                    {
                        if (menu.StartsWith(entry, StringComparison.Ordinal) && menu.Length > entry.Length) return true;
                    }
                    else if (menu == entry)
                    {
                        return true;
                    }
                }
            }
            return false;
        }
    }
}
