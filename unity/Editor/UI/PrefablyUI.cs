using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Prefably.UI
{
    /// <summary>Fabriques d'éléments UI Toolkit pour le panneau : texte, boutons, puces, interrupteur.</summary>
    public static class PUI
    {
        /// <summary>Texte (TextElement : pas de marges par défaut d'Unity). Les classes USS donnent police, taille et couleur.</summary>
        public static TextElement T(string text, params string[] classes)
        {
            var t = new TextElement { text = text };
            t.AddToClassList("t");
            t.pickingMode = PickingMode.Ignore;
            foreach (var c in classes) if (!string.IsNullOrEmpty(c)) t.AddToClassList(c);
            return t;
        }

        public static VisualElement V(params string[] classes)
        {
            var v = new VisualElement();
            foreach (var c in classes) if (!string.IsNullOrEmpty(c)) v.AddToClassList(c);
            return v;
        }

        public static VisualElement Row(params string[] classes)
        {
            var v = V(classes);
            v.style.flexDirection = FlexDirection.Row;
            return v;
        }

        /// <summary>Élément cliquable, focalisable au clavier (Entrée / Espace).</summary>
        public static VisualElement Click(VisualElement el, Action onClick, string tooltip = null)
        {
            el.focusable = true;
            el.pickingMode = PickingMode.Position;
            if (!string.IsNullOrEmpty(tooltip)) el.tooltip = tooltip;
            el.AddManipulator(new Clickable(() => { if (onClick != null) onClick(); }));
            el.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter || e.keyCode == KeyCode.Space)
                {
                    if (onClick != null) onClick();
                    e.StopPropagation();
                }
            });
            return el;
        }

        /// <summary>Bouton : classes « bt » + variantes (w = blanc, dg = danger, sm = petit).</summary>
        public static VisualElement Btn(string label, string icon, Action onClick, params string[] variants)
        {
            var b = V("bt");
            foreach (var c in variants) if (!string.IsNullOrEmpty(c)) b.AddToClassList(c);
            if (!string.IsNullOrEmpty(icon)) b.Add(new PIcon(icon, 16));
            b.Add(T(label, "bt-l"));
            return Click(b, onClick);
        }

        public static VisualElement Ib(string icon, Action onClick, string tooltip, bool on = false, params string[] extra)
        {
            var b = V("ib");
            if (on) b.AddToClassList("on");
            foreach (var c in extra) if (!string.IsNullOrEmpty(c)) b.AddToClassList(c);
            b.Add(new PIcon(icon, icon == "more" ? 18 : 16));
            return Click(b, onClick, tooltip);
        }

        public static void SetClass(VisualElement el, string cls, bool on)
        {
            if (on) el.AddToClassList(cls); else el.RemoveFromClassList(cls);
        }

        /// <summary>Comme Show, mais laisse les règles USS (responsive) décider quand l'élément est visible.</summary>
        public static void ShowUnlessCss(VisualElement el, bool visible)
        {
            el.style.display = visible ? new StyleEnum<DisplayStyle>(StyleKeyword.Null) : new StyleEnum<DisplayStyle>(DisplayStyle.None);
        }

        public static void Show(VisualElement el, bool visible)
        {
            el.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// <summary>Ligne d'action (icône, titre, sous-titre, élément de fin). En mode étroit, la fin passe sous le texte.</summary>
        public class ActionRow
        {
            public readonly VisualElement Root = V("ac");
            private readonly VisualElement _end;
            private readonly VisualElement _row = Row("ac-row");
            private readonly VisualElement _sub = Row("ac-sub");
            private readonly VisualElement _endHolder = V("ac-end");
            public readonly TextElement Title, Subtitle;

            public ActionRow(string icon, string title, string subtitle, VisualElement end, bool first)
            {
                var ico = V("ac-ico");
                ico.Add(new PIcon(icon, 16));
                Title = T(title, "ac-t");
                Subtitle = T(subtitle, "ac-s");
                var main = V("ac-main");
                main.Add(Title);
                main.Add(Subtitle);
                _row.Add(ico);
                _row.Add(main);
                _end = end;
                _endHolder.Add(_end);
                _row.Add(_endHolder);
                Root.Add(_row);
                Root.Add(_sub);
                if (first) Root.AddToClassList("first");
                Root.userData = this;
            }

            /// <summary>Étroit : le coût (ou le bouton) passe sous le texte.</summary>
            public void SetStacked(bool stacked)
            {
                var parent = _end.parent;
                if (stacked && parent != _sub) { _sub.Add(_end); }
                else if (!stacked && parent != _endHolder) { _endHolder.Add(_end); }
                SetClass(Root, "stacked", stacked);
                if (stacked) { _sub.style.display = DisplayStyle.Flex; _endHolder.style.display = DisplayStyle.None; }
                else { _sub.style.display = DisplayStyle.None; _endHolder.style.display = DisplayStyle.Flex; }
            }
        }

        public static VisualElement Cost(string text, bool free)
        {
            return T(text, free ? "free" : "cost");
        }

        /// <summary>Action en texte vert à droite d'une ligne d'outil (« Apply », « Create ») : proposition C, maquette PluginC2.</summary>
        public static VisualElement Act(string label, Action onClick, bool enabled = true)
        {
            var a = T(label, "act");
            if (!enabled) a.AddToClassList("dis");
            a.pickingMode = PickingMode.Position;
            return Click(a, () => { if (enabled && onClick != null) onClick(); });
        }

        /// <summary>Petit titre de groupe : 11 px, gras, majuscules (USS n'a pas de text-transform).</summary>
        public static TextElement Cap(string text, params string[] extra)
        {
            var t = T((text ?? "").ToUpperInvariant(), "cap");
            foreach (var c in extra) if (!string.IsNullOrEmpty(c)) t.AddToClassList(c);
            return t;
        }

        /// <summary>Logo Prefably (Editor/UI/prefably-icone-44.png), affiché à 22 px, filtre bilinéaire.</summary>
        public static VisualElement Logo()
        {
            var el = V("lg-img");
            var tex = LogoTexture();
            if (tex != null) el.style.backgroundImage = new StyleBackground(Background.FromTexture2D(tex));
            return el;
        }

        private static Texture2D _logo;
        private static Texture2D LogoTexture()
        {
            if (_logo != null) return _logo;
            foreach (var guid in AssetDatabase.FindAssets("prefably-icone-44"))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.Replace('\\', '/').Contains("/Editor/UI/") || !path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    // Lu depuis le fichier : rendu net quels que soient les réglages d'import (pas de compression, pas de .meta livré).
                    var full = Path.GetFullPath(FileUtil.GetPhysicalPath(path));
                    var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
                    if (tex.LoadImage(File.ReadAllBytes(full)))
                    {
                        tex.filterMode = FilterMode.Bilinear;
                        tex.wrapMode = TextureWrapMode.Clamp;
                        _logo = tex;
                        return _logo;
                    }
                }
                catch (Exception) { }
                _logo = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                if (_logo != null) return _logo;
            }
            return null;
        }

        public static VisualElement Switch(bool on, Action<bool> changed)
        {
            var sw = V("sw");
            sw.Add(V("sw-k"));
            SetClass(sw, "on", on);
            Click(sw, () =>
            {
                on = !on;
                SetClass(sw, "on", on);
                if (changed != null) changed(on);
            });
            return sw;
        }

        public static void Chip(VisualElement chip, string dotClass, string label)
        {
            chip.Clear();
            if (dotClass != null)
            {
                var dot = V("chip-dot");
                if (dotClass.Length > 0) dot.AddToClassList(dotClass);
                chip.Add(dot);
            }
            chip.Add(T(label, "chip-label"));
        }
    }

    /// <summary>Curseur du panneau : piste, remplissage vert et pastille ronde (le Slider d'Unity ne se laisse pas habiller proprement).</summary>
    public class PSlider : VisualElement
    {
        public event Action<float> Changed;
        private readonly VisualElement _fill, _thumb;
        private readonly float _min, _max;
        private float _value;
        private bool _drag;

        public PSlider(float min, float max, float value)
        {
            _min = min; _max = max <= min ? min + 1f : max;
            AddToClassList("psl");
            focusable = true;
            var track = new VisualElement();
            track.AddToClassList("psl-track");
            track.pickingMode = PickingMode.Ignore;
            _fill = new VisualElement();
            _fill.AddToClassList("psl-fill");
            _fill.pickingMode = PickingMode.Ignore;
            track.Add(_fill);
            Add(track);
            _thumb = new VisualElement();
            _thumb.AddToClassList("psl-thumb");
            _thumb.pickingMode = PickingMode.Ignore;
            Add(_thumb);
            RegisterCallback<GeometryChangedEvent>(_ => Layout());
            RegisterCallback<PointerDownEvent>(e => { _drag = true; this.CapturePointer(e.pointerId); SetFrom(e.localPosition.x); e.StopPropagation(); });
            RegisterCallback<PointerMoveEvent>(e => { if (_drag) SetFrom(e.localPosition.x); });
            RegisterCallback<PointerUpEvent>(e => { if (_drag) { _drag = false; this.ReleasePointer(e.pointerId); } });
            RegisterCallback<KeyDownEvent>(e =>
            {
                float step = (_max - _min) / 20f;
                if (e.keyCode == KeyCode.LeftArrow) { Set(_value - step, true); e.StopPropagation(); }
                else if (e.keyCode == KeyCode.RightArrow) { Set(_value + step, true); e.StopPropagation(); }
            });
            _value = Mathf.Clamp(value, _min, _max);
        }

        private void SetFrom(float x)
        {
            float w = resolvedStyle.width - 14f;
            if (w <= 0) return;
            Set(_min + Mathf.Clamp01((x - 7f) / w) * (_max - _min), true);
        }

        private void Set(float v, bool notify)
        {
            _value = Mathf.Clamp(v, _min, _max);
            Layout();
            if (notify && Changed != null) Changed(_value);
        }

        private void Layout()
        {
            float w = resolvedStyle.width;
            if (float.IsNaN(w) || w <= 0) return;
            float t = (_value - _min) / (_max - _min);
            float x = t * (w - 14f);
            _thumb.style.left = x;
            _fill.style.width = x + 7f;
        }
    }

    /// <summary>Une arrivée : un fichier livré par Prefably dans ce projet, ou un terrain généré dans la scène.</summary>
    public class Arrival
    {
        public string Path;          // chemin d'asset (vide pour un terrain)
        public string Name;
        public ArrivalKind Kind;
        public DateTime Time;        // heure locale
        public bool IsNew;
        public string Scene;         // terrain : scène où il a été placé
        public string Seed;
        public bool Missing;
        public string MenuId;        // menu : identifiant du menu dans l'app (Modifier dans l'app)

        public string Key { get { return Kind == ArrivalKind.Terrain ? "terrain:" + Name + "@" + Time.Ticks : Path; } }
        public string Folder { get { return Kind == ArrivalKind.Terrain ? (string.IsNullOrEmpty(Scene) ? Loc.T("prefablyUi.openScene") : Loc.T("prefablyUi.inTheScene", Scene)) : PrefablyFormat.FolderOf(Path); } }
    }

    /// <summary>
    /// Mémoire du panneau, par projet (Library/Prefably/) : arrivées déjà ouvertes (la pastille « nouveau » s'éteint)
    /// et terrains générés (ils ne sont pas des fichiers livrés, la scène les porte).
    /// </summary>
    public static class ArrivalStore
    {
        private static HashSet<string> _seen;
        private static bool _initialised;
        private static List<Arrival> _terrains;

        private static string Dir { get { return Path.Combine(Directory.GetCurrentDirectory(), "Library", "Prefably"); } }
        private static string SeenFile { get { return Path.Combine(Dir, "prefably-seen.txt"); } }
        private static string TerrainFile { get { return Path.Combine(Dir, "prefably-terrains.txt"); } }

        private static void Load()
        {
            if (_seen != null) return;
            _seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _terrains = new List<Arrival>();
            try
            {
                if (File.Exists(SeenFile))
                    foreach (var l in File.ReadAllLines(SeenFile))
                        if (l.Trim().Length > 0) _seen.Add(l.Trim());
            }
            catch (Exception) { }
            try
            {
                if (File.Exists(TerrainFile))
                    foreach (var l in File.ReadAllLines(TerrainFile))
                    {
                        var p = l.Split('\t');
                        long ticks;
                        if (p.Length >= 4 && long.TryParse(p[0], out ticks))
                            _terrains.Add(new Arrival { Kind = ArrivalKind.Terrain, Time = new DateTime(ticks, DateTimeKind.Local), Name = p[1], Scene = p[2], Seed = p[3] });
                    }
            }
            catch (Exception) { }
        }

        /// <summary>Au tout premier affichage dans ce projet, tout ce qui est déjà là est considéré comme vu.</summary>
        public static void InitialiseIfFirstRun(IEnumerable<string> currentPaths)
        {
            Load();
            if (_initialised) return;
            _initialised = true;
            if (File.Exists(SeenFile)) return;
            foreach (var p in currentPaths) _seen.Add(p);
            SaveSeen();
        }

        public static bool IsSeen(string path) { Load(); return _seen.Contains(path); }

        public static void MarkSeen(string path)
        {
            Load();
            if (string.IsNullOrEmpty(path) || !_seen.Add(path)) return;
            SaveSeen();
        }

        public static void MarkAllSeen(IEnumerable<string> paths)
        {
            Load();
            bool changed = false;
            foreach (var p in paths) if (_seen.Add(p)) changed = true;
            if (changed) SaveSeen();
        }

        private static void SaveSeen()
        {
            try { Directory.CreateDirectory(Dir); File.WriteAllLines(SeenFile, new List<string>(_seen).ToArray()); } catch (Exception) { }
        }

        public static List<Arrival> Terrains() { Load(); return new List<Arrival>(_terrains); }

        public static void AddTerrain(string name, string scene, int seed)
        {
            Load();
            _terrains.Add(new Arrival { Kind = ArrivalKind.Terrain, Name = name, Scene = scene, Seed = seed.ToString(), Time = DateTime.Now });
            try
            {
                Directory.CreateDirectory(Dir);
                var lines = new List<string>();
                foreach (var t in _terrains) lines.Add(t.Time.Ticks + "\t" + t.Name + "\t" + (t.Scene ?? "") + "\t" + t.Seed);
                File.WriteAllLines(TerrainFile, lines.ToArray());
            }
            catch (Exception) { }
        }

        public static void RemoveTerrain(Arrival a)
        {
            Load();
            _terrains.RemoveAll(t => t.Time.Ticks == a.Time.Ticks && t.Name == a.Name);
        }
    }

    /// <summary>
    /// Les assets mis à la corbeille dans l'app : ils quittent la liste « Arrivées ». Leurs fichiers restent dans le projet
    /// (ils appartiennent à l'utilisateur) ; la liste vient du serveur (GET /api/unity/trashed), relue toutes les 20 s et
    /// gardée dans Library/ pour que le masquage tienne aussi hors ligne et après un redémarrage d'Unity.
    /// </summary>
    public static class TrashedFilter
    {
        [Serializable] private class Answer { public string[] assetIds; public string[] paths; public string[] deletePaths; }

        private const double RefreshEverySeconds = 20;
        private static readonly HashSet<string> Ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> Paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static bool _loaded;
        private static bool _fetching;
        private static double _nextAt;

        private static string StorePath { get { return Path.Combine(Directory.GetCurrentDirectory(), "Library", "Prefably", "trashed.json"); } }

        private static void Load()
        {
            if (_loaded) return;
            _loaded = true;
            try
            {
                if (!File.Exists(StorePath)) return;
                Apply(JsonUtility.FromJson<Answer>(File.ReadAllText(StorePath)));
            }
            catch (Exception) { /* liste absente ou illisible : relue depuis le serveur */ }
        }

        private static void Apply(Answer answer)
        {
            Ids.Clear(); Paths.Clear();
            if (answer == null) return;
            if (answer.assetIds != null) foreach (var id in answer.assetIds) if (!string.IsNullOrEmpty(id)) Ids.Add(id);
            if (answer.paths != null) foreach (var p in answer.paths) if (!string.IsNullOrEmpty(p)) Paths.Add(p.Replace('\\', '/'));
        }

        /// <summary>Relit la corbeille de l'app si la dernière lecture date (sans bloquer : le résultat sert au prochain affichage).</summary>
        public static void RefreshIfDue()
        {
            Load();
            if (_fetching || EditorApplication.timeSinceStartup < _nextAt) return;
            if (!InstallationTokenProvider.HasToken()) return;
            var backendUrl = InstallationTokenProvider.GetBackendUrl();
            if (string.IsNullOrWhiteSpace(backendUrl)) return;
            _fetching = true;
            _nextAt = EditorApplication.timeSinceStartup + RefreshEverySeconds;
            UnityCommandPoller.FetchTrashed(backendUrl.TrimEnd('/'), (ok, body) =>
            {
                _fetching = false;
                if (!ok) return; // hors ligne : la dernière liste reste en vigueur
                try
                {
                    var answer = JsonUtility.FromJson<Answer>(body);
                    if (answer == null) return;
                    Apply(answer);
                    DeleteFromProject(answer.deletePaths);
                    Directory.CreateDirectory(Path.GetDirectoryName(StorePath));
                    File.WriteAllText(StorePath, body);
                }
                catch (Exception) { /* réponse inattendue : on garde la liste précédente */ }
            });
        }

        /// <summary>
        /// L'utilisateur a choisi « Supprimer aussi de Unity » dans l'app : les fichiers livrés partent à la corbeille du projet.
        /// Un menu (Menus/&lt;Nom&gt;/…) est supprimé avec son dossier. Un fichier déjà absent est ignoré : l'opération se répète sans risque.
        /// </summary>
        private static void DeleteFromProject(string[] paths)
        {
            if (paths == null || paths.Length == 0) return;
            var removed = false;
            foreach (var raw in paths)
            {
                var p = (raw ?? "").Replace('\\', '/').Trim();
                if (!p.StartsWith("Assets/") || p.Contains("..")) continue;
                var target = p;
                if (p.Contains("/Menus/") && p.EndsWith(".uxml", StringComparison.OrdinalIgnoreCase))
                {
                    var dir = Path.GetDirectoryName(p).Replace('\\', '/');
                    if (dir != null && dir.Contains("/Menus/") && AssetDatabase.IsValidFolder(dir)) target = dir;
                }
                if (!File.Exists(Path.Combine(Directory.GetCurrentDirectory(), target)) && !AssetDatabase.IsValidFolder(target)) continue;
                try
                {
                    if (AssetDatabase.MoveAssetToTrash(target))
                    {
                        removed = true;
                        PrefablyConnection.AddLog(Loc.T("prefablyUi.infoDeletedUnityRequested", target));
                    }
                }
                catch (Exception e) { PrefablyConnection.AddLog(Loc.T("prefablyUi.warnCouldntDelete", target, e.Message)); }
            }
            if (removed) AssetDatabase.Refresh();
        }

        public static bool IsTrashed(Arrival a)
        {
            Load();
            if (a == null) return false;
            if (!string.IsNullOrEmpty(a.MenuId) && Ids.Contains(a.MenuId)) return true;
            return !string.IsNullOrEmpty(a.Path) && Paths.Contains(a.Path.Replace('\\', '/'));
        }
    }

    /// <summary>Les arrivées du projet, construites à partir des livraisons suivies par DeliveryStatusWatcher.</summary>
    public static class Arrivals
    {
        // Heure de chaque fichier livré, relue seulement quand le fichier change (Load tourne chaque seconde).
        private static readonly Dictionary<string, DateTime> TimeCache = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        // Date d'un fichier : écriture sur disque ; s'il n'existe pas, première fois vue (gardée entre les sessions),
        // jamais « maintenant » à chaque appel (sinon la liste se réordonne chaque seconde et tout s'affiche « aujourd'hui »).
        private static DateTime TimeOf(string p)
        {
            DateTime t;
            if (TimeCache.TryGetValue(p, out t)) return t;
            var key = "Prefably.FirstSeen." + p;
            try
            {
                var abs = Path.Combine(Directory.GetCurrentDirectory(), p);
                if (File.Exists(abs)) t = File.GetLastWriteTime(abs);
                else if (Directory.Exists(abs)) t = Directory.GetLastWriteTime(abs);
                else
                {
                    long ticks;
                    if (!long.TryParse(EditorPrefs.GetString(key, ""), out ticks)) { ticks = DateTime.Now.Ticks; EditorPrefs.SetString(key, ticks.ToString()); }
                    t = new DateTime(ticks);
                }
            }
            catch (Exception) { t = DateTime.Now; }
            TimeCache[p] = t;
            return t;
        }

        public static List<Arrival> Load()
        {
            var list = new List<Arrival>();
            foreach (var p in DeliveryStatusWatcher.DeliveredPaths())
            {
                // Un menu arrive en plusieurs fichiers (.uxml, .uss, controleurs, images) : un seul est une arrivee, le .uxml.
                if (p.Replace('\\', '/').Contains("/Menus/") && !p.EndsWith(".uxml", StringComparison.OrdinalIgnoreCase)) continue;
                var t = TimeOf(p);
                list.Add(new Arrival
                {
                    Path = p,
                    Name = Path.GetFileNameWithoutExtension(p),
                    Kind = PrefablyFormat.KindOf(p),
                    Time = t,
                    Missing = DeliveryStatusWatcher.IsMissing(p),
                    IsNew = !ArrivalStore.IsSeen(p)
                });
            }
            var menuIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in MenuSyncCommandHandler.SyncedMenus()) menuIds[m.Path] = m.MenuId;
            foreach (var a in list) { string id; if (a.Kind == ArrivalKind.Menu && menuIds.TryGetValue(a.Path, out id)) a.MenuId = id; }
            foreach (var m in menuIds)
            {
                if (list.Exists(a => string.Equals(a.Path, m.Key, StringComparison.OrdinalIgnoreCase))) continue;
                list.Add(new Arrival { Path = m.Key, Name = Path.GetFileNameWithoutExtension(m.Key), Kind = ArrivalKind.Menu, Time = TimeOf(m.Key), MenuId = m.Value, IsNew = !ArrivalStore.IsSeen(m.Key) });
            }
            list.AddRange(ArrivalStore.Terrains());
            list.RemoveAll(a => a.Missing);
            TrashedFilter.RefreshIfDue();
            list.RemoveAll(TrashedFilter.IsTrashed); // mis à la corbeille dans l'app
            // List.Sort n'est pas stable : à date égale on départage par chemin, pour que l'ordre ne bouge pas d'une seconde à l'autre.
            list.Sort((a, b) =>
            {
                var c = b.Time.CompareTo(a.Time);
                return c != 0 ? c : string.CompareOrdinal(a.Path ?? a.Name ?? "", b.Path ?? b.Name ?? "");
            });
            return list;
        }
    }

    /// <summary>Vignettes des assets : textures chargées telles quelles, le reste via AssetPreview (asynchrone).</summary>
    public static class Thumbs
    {
        public static bool AnyLoading;

        public static Texture Get(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath)) return null;
            var asset = AssetDatabase.LoadMainAssetAtPath(assetPath);
            if (asset == null) return null;
            var tex = asset as Texture2D;
            if (tex != null) return tex;
            var preview = AssetPreview.GetAssetPreview(asset);
            if (preview != null) return preview;
            if (AssetPreview.IsLoadingAssetPreviews()) AnyLoading = true;
            return AssetPreview.GetMiniThumbnail(asset);
        }

        public static void Apply(VisualElement el, string assetPath)
        {
            var t = Get(assetPath);
            var t2d = t as Texture2D;
            el.style.backgroundImage = t2d != null ? new StyleBackground(Background.FromTexture2D(t2d)) : new StyleBackground(StyleKeyword.None);
        }

    }

    /// <summary>Compte lu côté serveur (solde, projet, tarifs) : GET /api/unity/account.</summary>
    [Serializable]
    public class AccountCosts
    {
        public int image_per_megapixel = 3;
        public int model3d_prototype = 5;
        public int model3d_hd = 75;
        public int text_generation = 1;
        public int music = 20;
        public int sound_effect_seconds_per_credit = 2;
        public int speech_characters_per_credit = 400;
    }

    [Serializable]
    public class AccountDto
    {
        public int credits = -1;
        public string planId;
        public string projectName;
        public string styleName;
        public AccountCosts costs;
    }
}
