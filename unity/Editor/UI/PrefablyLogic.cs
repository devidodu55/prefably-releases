using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Prefably.UI
{
    /// <summary>
    /// Seuils responsive du panneau (design « Plugin Unity », PLUGIN_DEVELOPPEMENT.md §2). USS n'a pas de media queries :
    /// la fenêtre écoute GeometryChangedEvent et pose ces classes sur la racine.
    /// </summary>
    public static class PrefablyLayout
    {
        public const float MinWidth = 300f;
        public const float MinHeight = 420f;
        public const float NarrowMaxWidth = 420f;
        public const float VeryNarrowMaxWidth = 340f;
        public const float ShortMaxHeight = 760f;
        public const float HorizontalMinWidth = 760f;
        public const float HorizontalMaxHeight = 560f;

        public static bool IsNarrow(float w, float h) { return w <= NarrowMaxWidth; }
        public static bool IsVeryNarrow(float w, float h) { return w <= VeryNarrowMaxWidth; }
        public static bool IsShort(float w, float h) { return h <= ShortMaxHeight; }
        public static bool IsHorizontal(float w, float h) { return w >= HorizontalMinWidth && h <= HorizontalMaxHeight; }

        /// <summary>Classes USS à poser sur la racine pour cette taille.</summary>
        public static List<string> Classes(float w, float h)
        {
            var list = new List<string>();
            if (IsNarrow(w, h)) list.Add("narrow");
            if (IsVeryNarrow(w, h)) list.Add("very-narrow");
            if (IsShort(w, h)) list.Add("short");
            if (IsHorizontal(w, h)) list.Add("horizontal");
            return list;
        }

        /// <summary>Nombre de colonnes des arrivées : 1 en liste, plusieurs en mode horizontal (grille de 260 px minimum).</summary>
        public static int ListColumns(float listWidth, bool horizontal)
        {
            if (!horizontal) return 1;
            return Math.Max(1, (int)Math.Floor(listWidth / 260f));
        }
    }

    public enum ArrivalKind { Model3D, Icon, Texture, Terrain, Script, Menu, Audio, Other }

    /// <summary>Types de génération du composeur, dans l'ordre des maquettes.</summary>
    public enum GenType { Icon = 0, Texture = 1, Model3D = 2, Terrain = 3, Script = 4, Menu = 5, Music = 6, Sound = 7, Voice = 8 }

    /// <summary>
    /// Barème des crédits : les valeurs de <c>backend/credit-costs.js</c> (seul endroit où le serveur les écrit). Le plugin les relit
    /// depuis <c>GET /api/unity/account</c> ; ces valeurs ne servent que tant que le serveur n'a pas répondu.
    /// </summary>
    public class PrefablyPricing
    {
        public int ImagePerMegapixel = 3;
        public int Model3DPrototype = 5;
        public int Model3DHd = 75;
        public int Script = 1;
        public int Music = 20;
        public int SoundSecondsPerCredit = 2;          // 1 credit par tranche de 2 s
        public int SpeechCharactersPerCredit = 400;    // 1 credit par tranche de 400 caracteres

        public const int MaxVariants = 4;
        public const int DefaultSoundSeconds = 5;

        /// <summary>Coût d'une génération ; 0 pour le terrain (calculé dans Unity, gratuit).</summary>
        public int CostOf(GenType type, int variants, bool menuTemplate = false, int characters = 0)
        {
            variants = Math.Max(1, Math.Min(MaxVariants, variants));
            switch (type)
            {
                case GenType.Icon: return ImagePerMegapixel * variants;
                case GenType.Texture: return ImagePerMegapixel * variants;
                case GenType.Model3D: return Model3DPrototype * variants;
                case GenType.Script: return Script * variants;
                case GenType.Menu: return menuTemplate ? 0 : Script * variants;   // modele de depart : gratuit ; sinon un texte ecrit par l'IA
                case GenType.Music: return Music * variants;
                case GenType.Sound: return Math.Max(1, (DefaultSoundSeconds + SoundSecondsPerCredit - 1) / Math.Max(1, SoundSecondsPerCredit)) * variants;
                case GenType.Voice: return Math.Max(1, (Math.Max(1, characters) + SpeechCharactersPerCredit - 1) / Math.Max(1, SpeechCharactersPerCredit)) * variants;
                default: return 0;
            }
        }

        /// <summary>Coût de variantes d'un asset existant (« Variantes · 4 versions »).</summary>
        public int VariantsCost(ArrivalKind kind, int variants)
        {
            switch (kind)
            {
                case ArrivalKind.Model3D: return CostOf(GenType.Model3D, variants);
                case ArrivalKind.Icon: return CostOf(GenType.Icon, variants);
                case ArrivalKind.Texture: return CostOf(GenType.Texture, variants);
                case ArrivalKind.Script: return CostOf(GenType.Script, variants);
                case ArrivalKind.Audio: return CostOf(GenType.Sound, variants);
                default: return 0;
            }
        }
    }

    public static class PrefablyFormat
    {
        private static readonly string[] Months = { "janvier", "février", "mars", "avril", "mai", "juin", "juillet", "août", "septembre", "octobre", "novembre", "décembre" };
        private static readonly string[] MonthsShort = { "janv.", "févr.", "mars", "avr.", "mai", "juin", "juil.", "août", "sept.", "oct.", "nov.", "déc." };

        /// <summary>Crédits, avec une espace pour les milliers : « 1 240 cr. ».</summary>
        public static string Credits(int value, bool unit = true)
        {
            var digits = Math.Abs(value).ToString(CultureInfo.InvariantCulture);
            var sb = new StringBuilder();
            for (int i = 0; i < digits.Length; i++)
            {
                if (i > 0 && (digits.Length - i) % 3 == 0) sb.Append(' ');
                sb.Append(digits[i]);
            }
            return (value < 0 ? "-" : "") + sb + (unit ? " cr." : "");
        }

        /// <summary>Titre de groupe : Aujourd'hui, Hier, puis la date.</summary>
        public static string DayHeader(DateTime local, DateTime now)
        {
            if (local.Date == now.Date) return Loc.T("prefablyLogic.today");
            if (local.Date == now.Date.AddDays(-1)) return Loc.T("prefablyLogic.yesterday");
            return local.Day + " " + Months[local.Month - 1] + (local.Year == now.Year ? "" : " " + local.Year);
        }

        /// <summary>Heure relative : « 14:02 » aujourd'hui, « hier » hier, sinon « 12 nov. ».</summary>
        public static string RelativeTime(DateTime local, DateTime now)
        {
            if (local.Date == now.Date) return local.ToString("HH:mm", CultureInfo.InvariantCulture);
            if (local.Date == now.Date.AddDays(-1)) return Loc.T("prefablyLogic.yesterday2");
            return local.Day + " " + MonthsShort[local.Month - 1] + (local.Year == now.Year ? "" : " " + local.Year);
        }

        public static string KindLabel(ArrivalKind kind)
        {
            switch (kind)
            {
                case ArrivalKind.Model3D: return "3D";
                case ArrivalKind.Icon: return Loc.T("prefablyLogic.icon");
                case ArrivalKind.Texture: return Loc.T("prefablyLogic.texture");
                case ArrivalKind.Terrain: return Loc.T("prefablyLogic.terrain");
                case ArrivalKind.Script: return Loc.T("prefablyLogic.script");
                case ArrivalKind.Menu: return Loc.T("prefablyLogic.menu");
                case ArrivalKind.Audio: return Loc.T("prefablyLogic.sound");
                default: return Loc.T("prefablyLogic.file");
            }
        }

        /// <summary>Type d'une arrivée d'après son extension et son dossier.</summary>
        public static ArrivalKind KindOf(string assetPath)
        {
            var path = (assetPath ?? "").Replace('\\', '/');
            var ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            var name = System.IO.Path.GetFileNameWithoutExtension(path);
            if (ext == ".cs") return ArrivalKind.Script;
            if (ext == ".uxml") return ArrivalKind.Menu;
            if (ext == ".wav" || ext == ".mp3" || ext == ".ogg" || ext == ".aif" || ext == ".aiff") return ArrivalKind.Audio;
            if (ext == ".fbx" || ext == ".obj" || ext == ".glb" || ext == ".gltf" || ext == ".prefab" || ext == ".blend") return ArrivalKind.Model3D;
            if (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".tga" || ext == ".psd" || ext == ".exr" || ext == ".mat" || ext == ".webp")
            {
                var lower = path.ToLowerInvariant();
                if (name.StartsWith("ICO_", StringComparison.OrdinalIgnoreCase) || lower.Contains("/icons/") || lower.Contains("/icon/") || lower.Contains("/icônes/"))
                    return ArrivalKind.Icon;
                return ArrivalKind.Texture;
            }
            return ArrivalKind.Other;
        }

        /// <summary>Dossier d'un chemin d'asset (« Assets/Prefably/Props »).</summary>
        public static string FolderOf(string assetPath)
        {
            var path = (assetPath ?? "").Replace('\\', '/');
            var i = path.LastIndexOf('/');
            return i > 0 ? path.Substring(0, i) : path;
        }
    }
}
