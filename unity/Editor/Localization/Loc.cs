using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEditor;
using UnityEngine;

namespace Prefably
{
    /// <summary>
    /// Textes du plugin en anglais et en français (clés dans Localization/en.json et fr.json, compilées dans LocData.cs
    /// par scripts de génération : voir docs/I18N_AVANCEMENT.md). Loc.T("clé", arguments…) renvoie le texte de la langue choisie.
    /// Langue : le choix enregistré (EditorPrefs, menu Tools ▸ Prefably ▸ Language), sinon la langue du système (français ou
    /// anglais, anglais pour toute autre). Les arguments se placent avec {0}, {1}… ; les pluriels ont une clé par forme
    /// (key.one / key.other) choisie avec Loc.Plural.
    /// </summary>
    public static class Loc
    {
        const string PrefKey = "Prefably.Language";
        static string _lang;

        public static string Language
        {
            get
            {
                if (_lang != null) return _lang;
                string saved = EditorPrefs.GetString(PrefKey, "");
                _lang = saved == "fr" || saved == "en" ? saved : Detect();
                return _lang;
            }
            set
            {
                _lang = value == "fr" ? "fr" : "en";
                EditorPrefs.SetString(PrefKey, _lang);
                LanguageChanged?.Invoke();
            }
        }

        public static event Action LanguageChanged;

        static string Detect()
        {
            return Application.systemLanguage == SystemLanguage.French ? "fr" : "en";
        }

        public static CultureInfo Culture
        {
            get { return Language == "fr" ? new CultureInfo("fr-FR") : new CultureInfo("en-US"); }
        }

        public static string T(string key, params object[] args)
        {
            Dictionary<string, string> table = Language == "fr" ? LocData.Fr : LocData.En;
            string text;
            if (!table.TryGetValue(key, out text) && !LocData.En.TryGetValue(key, out text)) return key;
            if (args == null || args.Length == 0) return text;
            try { return string.Format(Culture, text, args); }
            catch (FormatException) { return text; }
        }

        /// <summary>Choisit la forme « one » ou « other » : Loc.Plural("assets.count", n, n).</summary>
        public static string Plural(string key, long count, params object[] args)
        {
            return T(key + (count == 1 || (Language == "fr" && count == 0) ? ".one" : ".other"), args);
        }

        [MenuItem("Tools/Prefably/Language/English")]
        static void UseEnglish() { Language = "en"; }

        [MenuItem("Tools/Prefably/Language/Français")]
        static void UseFrench() { Language = "fr"; }
    }
}
