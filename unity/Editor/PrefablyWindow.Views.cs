using System;
using System.Collections.Generic;
using System.IO;
using Prefably.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Prefably
{
    public partial class PrefablyWindow
    {
        private const string PrefabFolder = "Assets/Prefably/Prefabs";
        // Ordre de la maquette PluginC1 (All, 3D, Textures, Images, Terrains, Scripts), puis les types en plus de l'app.
        // Propriété (et non champ statique) : Loc.T lit EditorPrefs, interdit pendant la sérialisation.
        private static string[] FilterNames => new[]
        {
            Loc.T("pc.filterAll"), "3D", Loc.T("pc.filterTextures"), Loc.T("pc.filterIcons"), Loc.T("pc.filterTerrains"),
            Loc.T("pc.filterScripts"), Loc.T("pc.filterMenus"), Loc.T("pc.filterSounds")
        };
        private static readonly ArrivalKind?[] FilterKinds = { null, ArrivalKind.Model3D, ArrivalKind.Texture, ArrivalKind.Icon, ArrivalKind.Terrain, ArrivalKind.Script, ArrivalKind.Menu, ArrivalKind.Audio };

        // ================================================================== Arrivées
        private class Item
        {
            public bool Header, Run, First;
            public string Title;
            public List<Arrival> Cells;
        }

        private class RunInfo
        {
            public string Title;
            public GenType Type;
            public int Total, Cost;
            public DateTime Start;
            public HashSet<string> Baseline;
            public bool Failed;
        }

        private List<Arrival> _arrivals = new List<Arrival>();
        private readonly List<Item> _items = new List<Item>();
        private readonly List<RunInfo> _runs = new List<RunInfo>();
        private ScrollView _list;
        private VisualElement _spTop, _spBottom, _pool;
        private float[] _offsets = new float[1];
        private int _winA = -1, _winB = -1;
        private VisualElement _empty, _shNormal, _shSearchBox;
        private TextElement _shCount;
        private TextField _searchField;
        private VisualElement _btnSearch, _btnList, _btnGrid;
        private readonly List<VisualElement> _chips = new List<VisualElement>();
        private int _filter;
        private string _search = "";
        private bool _searchOpen, _grid;
        private int _columns = 1;
        private string _arrivalsSig;
        private HashSet<string> _knownKeys;

        private void BuildArrivals()
        {
            _viewArrivals.Clear();

            // titre + compteur + recherche + affichage
            var sh = PUI.V("sh");
            sh.style.flexDirection = FlexDirection.Row;
            _shNormal = PUI.V();
            _shNormal.style.flexDirection = FlexDirection.Row;
            _shNormal.style.alignItems = Align.Center;
            _shNormal.style.flexGrow = 1;
            _shNormal.Add(PUI.T(Loc.T("winViews.arrivals"), "sh-title"));
            _shCount = PUI.T("0", "sh-n");
            _shNormal.Add(_shCount);
            _shNormal.Add(PUI.V("sh-sp"));
            _btnSearch = PUI.Ib("search", ToggleSearch, Loc.T("winViews.searchArrivals"));
            _shNormal.Add(_btnSearch);
            _btnList = PUI.Ib("list", () => SetGrid(false), Loc.T("winViews.showList"), true, "v");
            _shNormal.Add(_btnList);
            _btnGrid = PUI.Ib("grid", () => SetGrid(true), Loc.T("winViews.showGrid"), false, "v");
            _shNormal.Add(_btnGrid);
            sh.Add(_shNormal);

            _shSearchBox = PUI.V("sh-search");
            _shSearchBox.style.marginLeft = 0;
            _shSearchBox.Add(new PIcon("search", 15));
            _searchField = new TextField();
            _searchField.RegisterValueChangedCallback(e => { _search = e.newValue ?? ""; RefreshArrivals(); });
            _searchField.RegisterCallback<KeyDownEvent>(e => { if (e.keyCode == KeyCode.Escape) ToggleSearch(); });
            _shSearchBox.Add(_searchField);
            _shSearchBox.Add(PUI.Ib("close", ToggleSearch, Loc.T("winViews.closeSearch"), false, "sub"));
            _shSearchBox.style.display = DisplayStyle.None;
            sh.Add(_shSearchBox);
            _viewArrivals.Add(sh);

            // filtres (défilent à l'horizontale)
            var flt = new ScrollView(ScrollViewMode.Horizontal);
            flt.AddToClassList("flt");
            flt.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            flt.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            flt.RegisterCallback<WheelEvent>(e =>
            {
                flt.scrollOffset = new Vector2(flt.scrollOffset.x + e.delta.y * 20f, 0);
                e.StopPropagation();
            });
            _chips.Clear();
            var filterNames = FilterNames;
            for (int i = 0; i < filterNames.Length; i++)
            {
                int index = i;
                var chip = PUI.V("fc");
                chip.Add(PUI.T(filterNames[i], "fc-l"));
                PUI.Click(chip, () => { _filter = index; RefreshArrivals(); });
                _chips.Add(chip);
                flt.Add(chip);
            }
            _viewArrivals.Add(flt);

            _empty = PUI.V("empty");
            _empty.Add(PUI.T("", "empty-t"));
            _empty.Add(PUI.T("", "empty-s"));
            _viewArrivals.Add(_empty);

            // Liste virtualisée : seules les lignes visibles existent. Hauteurs fixes par type d'élément (en-tête de jour,
            // ligne, carte « en cours », ligne de grille), donc défilement exact même avec des centaines d'arrivées.
            _list = new ScrollView(ScrollViewMode.Vertical);
            _list.AddToClassList("list");
            _list.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            _spTop = PUI.V(); _pool = PUI.V(); _spBottom = PUI.V();
            _list.Add(_spTop); _list.Add(_pool); _list.Add(_spBottom);
            _list.verticalScroller.valueChanged += _ => UpdateWindow(false);
            _list.RegisterCallback<GeometryChangedEvent>(_ => { RefreshListColumns(); UpdateWindow(true); });
            _viewArrivals.Add(_list);
        }

        private void ToggleSearch()
        {
            _searchOpen = !_searchOpen;
            _shNormal.style.display = _searchOpen ? DisplayStyle.None : DisplayStyle.Flex;
            _shSearchBox.style.display = _searchOpen ? DisplayStyle.Flex : DisplayStyle.None;
            if (_searchOpen) _searchField.Focus();
            else { _search = ""; _searchField.SetValueWithoutNotify(""); RefreshArrivals(); }
        }

        private void SetGrid(bool grid)
        {
            _grid = grid;
            RefreshArrivals();
        }

        private bool Matches(Arrival a)
        {
            var kind = FilterKinds[_filter];
            if (kind.HasValue && a.Kind != kind.Value) return false;
            var q = (_search ?? "").Trim();
            if (q.Length > 0)
            {
                if (a.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 && (a.Path ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) return false;
            }
            return true;
        }

        private void RefreshArrivals()
        {
            if (!_built) return;
            _arrivals = Arrivals.Load();
            ArrivalStore.InitialiseIfFirstRun(_arrivals.ConvertAll(a => a.Path ?? ""));
            if (_arrivalsSig == null)
            {
                // premier affichage de cette session : rien n'est « nouveau » depuis le dernier passage
                foreach (var a in _arrivals) if (a.Kind != ArrivalKind.Terrain) a.IsNew = !ArrivalStore.IsSeen(a.Path);
            }
            RebuildItems();
            _arrivalsSig = Signature();
            _knownKeys = new HashSet<string>(_arrivals.ConvertAll(a => a.Key));

            for (int i = 0; i < _chips.Count; i++) PUI.SetClass(_chips[i], "on", i == _filter);
            PUI.SetClass(_btnList, "on", !_grid);
            PUI.SetClass(_btnGrid, "on", _grid);
            var filtered = _arrivals.FindAll(Matches);
            _shCount.text = filtered.Count.ToString();

            bool empty = filtered.Count == 0 && _runs.Count == 0;
            PUI.Show(_empty, empty);
            PUI.Show(_list, !empty);
            if (empty)
            {
                var t = _empty.Query<TextElement>().ToList();
                bool none = _arrivals.Count == 0;
                t[0].text = none ? Loc.T("winViews.nothingHasArrivedYet") : Loc.T("winViews.noArrivalMatches");
                t[1].text = none
                    ? Loc.T("winViews.prefablyOpenLibraryClick")
                    : Loc.T("winViews.changeFilterClearSearch");
            }
            LayoutVirtual();
        }

        private string Signature()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(_arrivals.Count).Append('|').Append(_runs.Count).Append('|').Append(_filter).Append(_grid).Append(_search);
            foreach (var a in _arrivals) sb.Append(a.Key).Append(a.IsNew ? "!" : "").Append(a.Missing ? "x" : "");
            return sb.ToString();
        }

        private void RebuildItems()
        {
            _items.Clear();
            if (_runs.Count > 0)
            {
                _items.Add(new Item { Header = true, Title = Loc.T("winViews.inProgress"), First = true });
                foreach (var _ in _runs) _items.Add(new Item { Run = true });
            }
            var now = DateTime.Now;
            string lastDay = null;
            Item line = null;
            int per = _grid ? GridColumns() : _columns;
            foreach (var a in _arrivals)
            {
                if (!Matches(a)) continue;
                var day = PrefablyFormat.DayHeader(a.Time, now);
                if (day != lastDay)
                {
                    _items.Add(new Item { Header = true, Title = day, First = _items.Count == 0 });
                    lastDay = day;
                    line = null;
                }
                if (per <= 1 && !_grid) { _items.Add(new Item { Cells = new List<Arrival> { a } }); continue; }
                if (line == null || line.Cells.Count >= per) { line = new Item { Cells = new List<Arrival>() }; _items.Add(line); }
                line.Cells.Add(a);
            }
        }

        private float GridWidth()
        {
            float w = _list != null ? _list.resolvedStyle.width : 0;
            if (float.IsNaN(w) || w <= 0) w = PanelW;
            if (Has("horizontal")) w = Mathf.Max(200, w);
            return w - 8f; // barre de défilement
        }

        /// <summary>Grille style Library : au moins 3 colonnes, cartes d'environ 130 px, écart de 7 px.</summary>
        private int GridColumns()
        {
            float w = GridWidth();
            return Mathf.Max(3, Mathf.FloorToInt((w - 16f + 7f) / 137f));
        }

        private float GridTileWidth()
        {
            int cols = GridColumns();
            return Mathf.Max(60f, (GridWidth() - 16f - 7f * (cols - 1)) / cols);
        }

        private void RefreshListColumns()
        {
            if (!_built || _list == null) return;
            float w = _list.resolvedStyle.width;
            if (float.IsNaN(w) || w <= 0) return;
            int cols = PrefablyLayout.ListColumns(w, Has("horizontal"));
            int gridCols = GridColumns();
            if (cols != _columns || (_grid && gridCols != _gridCols))
            {
                _columns = cols; _gridCols = gridCols;
                RebuildItems();
                LayoutVirtual();
            }
        }
        private int _gridCols;

        // Hauteurs fixes de la liste virtualisée (maquette PluginC1) : ligne 56 px (vignette 44 + 5 + 5 + bordures),
        // petit titre de jour 32 px (38 px pour le premier, sous les filtres), carte « En cours » 160 px.
        private const float HeaderH = 32f, FirstHeaderH = 38f, RunH = 160f;
        private float RowH { get { return 56f; } }
        private float GridLineH { get { float w = GridTileWidth(); return Mathf.Round(w / 0.86f) + 7f; } }

        private float ItemHeight(Item it)
        {
            if (it.Header) return it.First ? FirstHeaderH : HeaderH;
            if (it.Run) return RunH;
            return _grid ? GridLineH : RowH;
        }

        /// <summary>Recalcule les positions de tous les éléments puis la fenêtre visible.</summary>
        private void LayoutVirtual()
        {
            _offsets = new float[_items.Count + 1];
            for (int i = 0; i < _items.Count; i++) _offsets[i + 1] = _offsets[i] + ItemHeight(_items[i]);
            _winA = _winB = -1;
            UpdateWindow(true);
        }

        private void UpdateWindow(bool force)
        {
            if (_list == null || _items.Count == 0)
            {
                if (_pool != null) { _pool.Clear(); _spTop.style.height = 0; _spBottom.style.height = 0; }
                return;
            }
            float vh = _list.resolvedStyle.height;
            if (float.IsNaN(vh) || vh <= 0) vh = 600f;
            float top = _list.scrollOffset.y;
            float margin = 160f;
            int a = 0;
            while (a < _items.Count - 1 && _offsets[a + 1] < top - margin) a++;
            int b = a;
            while (b < _items.Count - 1 && _offsets[b + 1] < top + vh + margin) b++;
            if (!force && a == _winA && b == _winB) return;
            _winA = a; _winB = b;
            _pool.Clear();
            for (int i = a; i <= b; i++)
            {
                var host = PUI.V("li");
                host.style.height = ItemHeight(_items[i]);
                BindItem(host, i);
                _pool.Add(host);
            }
            _spTop.style.height = _offsets[a];
            _spBottom.style.height = _offsets[_items.Count] - _offsets[b + 1];
        }

        private void BindItem(VisualElement el, int index)
        {
            el.Clear();
            if (index < 0 || index >= _items.Count) return;
            var item = _items[index];
            if (item.Header)
            {
                var h = PUI.T(item.Title.ToUpperInvariant(), "gl");
                if (item.First) h.AddToClassList("first");
                el.Add(h);
                return;
            }
            if (item.Run)
            {
                int runIndex = index - 1;
                var runs = _runs;
                // les cartes « en cours » suivent l'en-tête dans l'ordre de _runs
                int k = 0;
                for (int i = 0; i < index; i++) if (_items[i].Run) k++;
                if (k < runs.Count) el.Add(BuildRunCard(runs[k]));
                return;
            }
            var line = PUI.V("li-line");
            line.style.flexDirection = FlexDirection.Row;
            if (_grid)
            {
                line.AddToClassList("gridline");
                int per = GridColumns();
                for (int i = 0; i < per; i++)
                {
                    if (i < item.Cells.Count) line.Add(BuildTile(item.Cells[i], i == per - 1));
                    else { var sp = PUI.V("tile", "empty-cell"); if (i == per - 1) sp.AddToClassList("last"); line.Add(sp); }
                }
            }
            else if (_columns > 1)
            {
                line.AddToClassList("cols");
                for (int i = 0; i < _columns; i++)
                {
                    VisualElement cell = i < item.Cells.Count ? BuildRow(item.Cells[i]) : PUI.V("rw");
                    if (i == 0) cell.AddToClassList("first");
                    if (i >= item.Cells.Count) cell.pickingMode = PickingMode.Ignore;
                    cell.style.flexGrow = 1; cell.style.flexBasis = 0; cell.style.minWidth = 0;
                    line.Add(cell);
                }
            }
            else line.Add(BuildRow(item.Cells[0]));
            el.Add(line);
        }

        private VisualElement BuildThumb(Arrival a, float size)
        {
            var th = PUI.V("th");
            th.style.width = size; th.style.height = size;
            if (a.Kind == ArrivalKind.Terrain)
            {
                th.AddToClassList("terrain");
                th.Add(new PIcon("terrain", 20));
                return th;
            }
            if (a.Kind == ArrivalKind.Menu || a.Kind == ArrivalKind.Audio || a.Kind == ArrivalKind.Script)
            {
                th.Add(new PIcon(KindIcon(a.Kind), 20));
                return th;
            }
            var img = PUI.V("th-img");
            Thumbs.Apply(img, a.Path);
            th.Add(img);
            if (img.style.backgroundImage.keyword == StyleKeyword.None) th.Add(new PIcon("cube", 18));
            return th;
        }

        private static string KindIcon(ArrivalKind kind)
        {
            switch (kind)
            {
                case ArrivalKind.Menu: return "menu";
                case ArrivalKind.Audio: return "sound";
                case ArrivalKind.Script: return "code";
                case ArrivalKind.Terrain: return "terrain";
                case ArrivalKind.Icon: return "icon";
                case ArrivalKind.Texture: return "texture";
                default: return "cube";
            }
        }

        private VisualElement BuildRow(Arrival a)
        {
            var row = PUI.V("rw");
            if (_detailPath == null && Selection.activeObject != null && !string.IsNullOrEmpty(a.Path) && AssetDatabase.GetAssetPath(Selection.activeObject) == a.Path)
                row.AddToClassList("on");
            row.Add(BuildThumb(a, 44));
            var main = PUI.V("rw-main");
            main.Add(PUI.T(a.Name, "rw-name", "nw1"));
            var sub = PUI.V("rw-subline");
            sub.style.flexDirection = FlexDirection.Row;
            sub.Add(PUI.T(PrefablyFormat.KindLabel(a.Kind), "rw-sub", "kind"));
            // dossier sans « Assets/ » (maquette : « 3D · Generated/Models ») ; UI Toolkit ignore l'espace en tête : marge à gauche du point
            var folder = a.Folder ?? "";
            if (folder.StartsWith("Assets/", StringComparison.Ordinal)) folder = folder.Substring("Assets/".Length);
            var path = PUI.T("·\u00a0" + folder, "rw-sub", "rw-path", "nw1");
            path.style.flexShrink = 1;
            sub.Add(path);
            main.Add(sub);
            row.Add(main);
            var end = PUI.V("rw-end");
            if (a.IsNew)
            {
                var tag = PUI.V("new-tag");
                tag.Add(PUI.V("new-dot"));
                tag.Add(PUI.T(Loc.T("winViews.new"), "new-tag"));
                end.Add(tag);
            }
            else end.Add(PUI.T(PrefablyFormat.RelativeTime(a.Time, DateTime.Now), "ts"));
            row.Add(end);
            PUI.Click(row, () => OpenArrival(a));
            return row;
        }

        private VisualElement BuildTile(Arrival a, bool last)
        {
            var tile = PUI.V("tile");
            if (last) tile.AddToClassList("last");
            float tw = GridTileWidth();
            tile.style.height = Mathf.Round(tw / 0.86f);
            var img = PUI.V("tile-img");
            img.style.height = Mathf.Round(tw / 0.86f * 0.78f);
            if (a.Kind == ArrivalKind.Terrain || a.Kind == ArrivalKind.Menu || a.Kind == ArrivalKind.Audio || a.Kind == ArrivalKind.Script) img.Add(new PIcon(KindIcon(a.Kind), 22));
            else
            {
                var bg = PUI.V("th-img");
                Thumbs.Apply(bg, a.Path);
                img.Add(bg);
            }
            if (a.IsNew)
            {
                var dot = PUI.V("new-dot");
                dot.style.position = Position.Absolute; dot.style.right = 8; dot.style.top = 8; dot.style.marginRight = 0;
                img.Add(dot);
            }
            tile.Add(img);
            tile.Add(PUI.T(a.Name, "tile-name", "nw1"));
            tile.Add(PUI.T(PrefablyFormat.KindLabel(a.Kind), "tile-sub"));
            PUI.Click(tile, () => OpenArrival(a));
            return tile;
        }

        private void OpenArrival(Arrival a)
        {
            if (a.Kind == ArrivalKind.Terrain)
            {
                var go = GameObject.Find(a.Name);
                if (go != null) { Selection.activeGameObject = go; EditorGUIUtility.PingObject(go); }
                else ShowToast(a.Name, Loc.T("winViews.terrainNoLongerOpen"), null, null, null);
                return;
            }
            ArrivalStore.MarkSeen(a.Path);
            a.IsNew = false;
            _detailPath = a.Path;
            _detail = a;
            RefreshAll();
        }

        private void RefreshThumbs()
        {
            if (_mode == Mode.Arrivals && _list != null) UpdateWindow(true);
            if (_mode == Mode.Detail) RefreshDetail();
        }

        /// <summary>Chaque seconde : nouvelles arrivées (notification, cartes « en cours »), heures relatives.</summary>
        private void TickArrivals()
        {
            if (!InstallationTokenProvider.HasToken()) return;
            var latest = Arrivals.Load();
            var keys = new HashSet<string>(latest.ConvertAll(a => a.Key));
            Arrival fresh = null;
            if (_knownKeys != null)
                foreach (var a in latest) if (!_knownKeys.Contains(a.Key) && a.Kind != ArrivalKind.Terrain && (fresh == null || a.Time > fresh.Time)) fresh = a;
            bool runChanged = UpdateRuns(latest);
            string oldSig = _arrivalsSig;
            _arrivals = latest;
            var sig = Signature();
            if (sig != oldSig || runChanged)
            {
                _knownKeys = keys;
                if (_mode == Mode.Arrivals) RefreshArrivals();
                else { _arrivalsSig = sig; }
            }
            if (fresh != null)
            {
                var arrived = fresh;
                ShowToast(Loc.T("winViews.arrived", arrived.Name), arrived.Folder,
                    arrived.Path,
                    arrived.Kind == ArrivalKind.Model3D ? Loc.T("winViews.place") : Loc.T("winViews.open"),
                    () => { if (arrived.Kind == ArrivalKind.Model3D) PlaceInScene(arrived.Path); else OpenArrival(arrived); });
            }
        }

        // ------------------------------------------------------------------ génération en cours
        private bool UpdateRuns(List<Arrival> latest)
        {
            bool changed = false;
            for (int i = _runs.Count - 1; i >= 0; i--)
            {
                var run = _runs[i];
                int delivered = DeliveredFor(run, latest);
                if (delivered >= run.Total && (DateTime.Now - run.Start).TotalSeconds > 6) { _runs.RemoveAt(i); changed = true; }
                else if ((DateTime.Now - run.Start).TotalMinutes > 30) { _runs.RemoveAt(i); changed = true; }
                else if (_mode == Mode.Arrivals) changed = true;   // la barre avance
            }
            return changed;
        }

        private static int DeliveredFor(RunInfo run, List<Arrival> latest)
        {
            int n = 0;
            foreach (var a in latest)
            {
                if (a.Kind == ArrivalKind.Terrain || string.IsNullOrEmpty(a.Path) || run.Baseline.Contains(a.Path)) continue;
                if (a.Time >= run.Start.AddSeconds(-2) && KindMatches(run.Type, a.Kind)) n++;
            }
            return Math.Min(n, run.Total);
        }

        private static bool KindMatches(GenType t, ArrivalKind k)
        {
            switch (t)
            {
                case GenType.Icon: return k == ArrivalKind.Icon;
                case GenType.Texture: return k == ArrivalKind.Texture || k == ArrivalKind.Icon;
                case GenType.Model3D: return k == ArrivalKind.Model3D;
                case GenType.Script: return k == ArrivalKind.Script;
                case GenType.Menu: return k == ArrivalKind.Menu;
                case GenType.Music:
                case GenType.Sound:
                case GenType.Voice: return k == ArrivalKind.Audio;
                default: return false;
            }
        }

        private VisualElement BuildRunCard(RunInfo run)
        {
            var card = PUI.V("card", "run");
            if (run.Failed) card.AddToClassList("err");
            var head = PUI.V("run-head");
            head.style.flexDirection = FlexDirection.Row;
            var chip = PUI.V("chip", "run-chip");
            chip.Add(PUI.V("chip-dot"));
            chip.Add(PUI.T(run.Failed ? Loc.T("winViews.failed") : Loc.T("winViews.inProgress").ToLowerInvariant(), "chip-label"));
            head.Add(chip);
            head.Add(PUI.T(run.Title, "run-title", "nw1"));
            var cancel = PUI.T(Loc.T("winViews.cancel"), "run-cancel");
            cancel.pickingMode = PickingMode.Position;
            PUI.Click(cancel, () => { _runs.Remove(run); RefreshArrivals(); });
            head.Add(cancel);
            card.Add(head);

            var delivered = new List<Arrival>();
            foreach (var a in _arrivals)
                if (a.Kind != ArrivalKind.Terrain && !string.IsNullOrEmpty(a.Path) && !run.Baseline.Contains(a.Path) && a.Time >= run.Start.AddSeconds(-2) && KindMatches(run.Type, a.Kind)) delivered.Add(a);
            int n = Math.Min(delivered.Count, run.Total);
            var thumbs = PUI.V("run-thumbs");
            thumbs.style.flexDirection = FlexDirection.Row;
            for (int i = 0; i < Math.Min(run.Total, 4); i++)
            {
                var th = PUI.V("run-th");
                if (i == Math.Min(run.Total, 4) - 1) th.AddToClassList("last");
                if (i < n) { var img = PUI.V("th-img"); Thumbs.Apply(img, delivered[i].Path); th.Add(img); }
                else th.AddToClassList("sk");
                thumbs.Add(th);
            }
            card.Add(thumbs);
            var pb = PUI.V("pb");
            var fill = PUI.V("pb-i");
            fill.style.width = Length.Percent(run.Total > 0 ? 100f * n / run.Total : 0f);
            pb.Add(fill);
            card.Add(pb);
            var foot = PUI.V("run-foot");
            foot.style.flexDirection = FlexDirection.Row;
            foot.Add(PUI.T(run.Failed ? Loc.T("winViews.failedCreditsRefunded") : Loc.T("winViews.delivered", n, run.Total) + (n == 0 ? Loc.T("winViews.waitingStudio") : ""), "run-foot-l"));
            foot.Add(PUI.T(run.Cost > 0 ? PrefablyFormat.Credits(run.Cost) : Loc.T("winViews.free")));
            card.Add(foot);
            return card;
        }

        // ------------------------------------------------------------------ notification
        private VisualElement _toast;
        private IVisualElementScheduledItem _toastTimer;

        private void ShowToast(string title, string sub, string assetPath, string actionLabel, Action action)
        {
            if (_toastHost == null) return;
            if (_toast != null) { _toast.RemoveFromHierarchy(); _toast = null; }
            var toast = PUI.V("toast");
            var img = PUI.V("toast-img");
            if (!string.IsNullOrEmpty(assetPath)) Thumbs.Apply(img, assetPath);
            else img.style.display = DisplayStyle.None;
            toast.Add(img);
            var main = PUI.V("toast-main");
            main.Add(PUI.T(title, "toast-t", "nw1"));
            if (!string.IsNullOrEmpty(sub)) main.Add(PUI.T(sub, "toast-s", "nw1"));
            toast.Add(main);
            if (action != null)
            {
                var close = action;
                toast.Add(PUI.Btn(actionLabel, null, () => { close(); DismissToast(); }, "w", "sm"));
            }
            _toast = toast;
            _toastHost.Add(toast);
            PositionToast();
            _toastTimer?.Pause();
            _toastTimer = _toastHost.schedule.Execute(DismissToast);
            _toastTimer.ExecuteLater(6000);
        }

        private void DismissToast()
        {
            if (_toast != null) { _toast.RemoveFromHierarchy(); _toast = null; }
        }

        private void PositionToast()
        {
            if (_toast == null) return;
            if (Has("horizontal"))
            {
                _toast.style.left = StyleKeyword.Auto;
                _toast.style.right = 348;   // à gauche de la colonne du composeur (340 px)
                _toast.style.width = 320;
                _toast.style.bottom = 8;
            }
            else
            {
                _toast.style.left = 8; _toast.style.right = 8; _toast.style.width = StyleKeyword.Auto;
                float cmp = _cmpHost != null && _cmpHost.resolvedStyle.display == DisplayStyle.Flex ? _cmpHost.resolvedStyle.height : 0f;
                if (float.IsNaN(cmp)) cmp = 0;
                _toast.style.bottom = cmp + 8;
            }
        }

        // ================================================================== sélection Unity
        private static List<GameObject> SceneSelection()
        {
            var list = new List<GameObject>();
            foreach (var go in Selection.gameObjects) if (go != null && go.scene.IsValid()) list.Add(go);
            return list;
        }

        private static bool HasMesh(GameObject go)
        {
            return go.GetComponentInChildren<MeshFilter>() != null || go.GetComponentInChildren<SkinnedMeshRenderer>() != null;
        }

        private static bool HasCollider(GameObject go) { return go.GetComponentInChildren<Collider>() != null; }

        private void BuildSelection() { _viewSelection.Clear(); }

        private void RefreshSelection()
        {
            var sel = SceneSelection();
            var c = _viewSelection.contentContainer;
            c.Clear();
            c.AddToClassList("sel-view");

            // titre : « Your selection 3 objects »
            var sh = PUI.V("sh");
            sh.style.flexDirection = FlexDirection.Row;
            sh.style.paddingLeft = 0; sh.style.paddingRight = 0;
            sh.Add(PUI.T(Loc.T("pc.yourSelection"), "sh-title"));
            sh.Add(PUI.T(ObjectsCount(sel.Count), "sh-n"));
            c.Add(sh);

            // outils gratuits, calculés dans Unity
            int without = sel.FindAll(g => !HasCollider(g)).Count;
            c.Add(PUI.Cap(Loc.T("pc.forSelectionFree"), "first"));
            var tools = PUI.V("card");
            tools.Add(new PUI.ActionRow("collider", Loc.T("winViews.addColliders"),
                without == 0 ? Loc.T("winViews.allObjectsAlreadyHave") : (without + (without > 1 ? Loc.T("winViews.objectsHaveNone") : Loc.T("winViews.objectHasNone"))),
                PUI.Act(Loc.T("winViews.apply"), () => AddCollidersToSelection(), without > 0), true).Root);
            tools.Add(new PUI.ActionRow("cube", Loc.T("winViews.create").TrimEnd() + " " + sel.Count + (sel.Count > 1 ? " prefabs" : " prefab"), Loc.T("winViews.in", PrefabFolder),
                PUI.Act(Loc.T("winViews.create2"), () => CreatePrefabsFromSelection()), false).Root);
            c.Add(tools);

            // objets sélectionnés
            c.Add(PUI.Cap(Loc.T("pc.selected")));
            int shown = Math.Min(sel.Count, 100);
            for (int i = 0; i < shown; i++)
            {
                var go = sel[i];
                var row = PUI.V("rowk");
                row.style.flexDirection = FlexDirection.Row;
                row.Add(new PIcon("cube", 14));
                row.Add(PUI.T(go.name, "rowk-k", "nw1"));
                row.Add(PUI.T((HasMesh(go) ? "Mesh" : Loc.T("winViews.object")) + " · " + (HasCollider(go) ? "collider" : Loc.T("winViews.noCollider")), "rowk-r", "nw1"));
                c.Add(row);
            }
            if (sel.Count > shown)
            {
                var more = PUI.V("rowk");
                more.Add(PUI.T("+ " + (sel.Count - shown), "rowk-r"));
                c.Add(more);
            }

            // générer à partir de la sélection (payant : le coût réel à droite)
            c.Add(PUI.Cap(Loc.T("winViews.generateSelection")));
            var gen = PUI.V("card");
            gen.Add(new PUI.ActionRow("texture", Loc.T("winViews.newTexture"), Loc.T("winViews.for").TrimEnd() + " " + (sel.Count > 1 ? Loc.T("winViews.theObjects", sel.Count) : Loc.T("pc.thisObject")),
                CostLabel(GenType.Texture, 1), true).Root);
            PUI.Click(gen[0], () => OpenAtelierFor(GenType.Texture, 1, SelectionPrompt()));
            gen.Add(new PUI.ActionRow("variants", Loc.T("winViews.variationsTheseObjects"), Loc.T("winViews.2VersionsEachSame"),
                CostLabel(GenType.Model3D, sel.Count * 2), false).Root);
            PUI.Click(gen[1], () => OpenAtelierFor(GenType.Model3D, Math.Max(1, Math.Min(PrefablyPricing.MaxVariants, sel.Count * 2)), SelectionPrompt()));
            gen.Add(new PUI.ActionRow("code", Loc.T("winViews.behaviorScript"), Loc.T("winViews.for").TrimEnd() + " " + (sel.Count > 1 ? Loc.T("winViews.theObjects", sel.Count) : Loc.T("pc.thisObject")),
                CostLabel(GenType.Script, 1), false).Root);
            PUI.Click(gen[2], () => OpenAtelierFor(GenType.Script, 1, SelectionPrompt()));
            c.Add(gen);
            RelayoutDependents();
        }

        private static string ObjectsCount(int n)
        {
            return Loc.T(n > 1 ? "pc.objects" : "pc.object", n);
        }

        private VisualElement CostLabel(GenType type, int variants)
        {
            // Variantes d'un asset 3D sans plafond ici (jusqu'à N objets × 2) : le coût réel est calculé sans la limite des 4 du composeur.
            int cost = type == GenType.Model3D ? _pricing.Model3DPrototype * variants : _pricing.CostOf(type, variants);
            return PUI.Cost(cost > 0 ? PrefablyFormat.Credits(cost) : Loc.T("winViews.free"), cost == 0);
        }

        private string SelectionPrompt()
        {
            var p = (_prompt ?? "").Trim();
            if (p.Length > 0) return p;
            var sel = SceneSelection();
            return sel.Count > 0 ? sel[0].name : "";
        }

        private void AddCollidersToSelection()
        {
            var original = Selection.objects;
            var targets = SceneSelection().FindAll(g => !HasCollider(g));
            if (targets.Count == 0) return;
            Selection.objects = targets.ConvertAll(g => (UnityEngine.Object)g).ToArray();
            var command = new UnityCommand { id = "local-" + Guid.NewGuid().ToString("N"), type = "auto_collider", payloadJson = "{\"mode\":\"custom\",\"quality\":\"mid\"}" };
            CommandHandler.HandleAutoCollider(command, (cmd, success, message) =>
            {
                Selection.objects = original;
                ShowToast(success ? Loc.T("winViews.collidersAdded") : Loc.T("winViews.couldntAddColliders"), success ? ObjectsCount(targets.Count) + Loc.T("winViews.ofTheSelection") : message, null, null, null);
                PrefablyConnection.AddLog(success ? Loc.T("winViews.successCollidersAddedSelection") : "[ERROR] Colliders : " + message);
                RefreshAll();
            });
        }

        private void CreatePrefabsFromSelection()
        {
            var sel = SceneSelection();
            EnsureFolder(PrefabFolder);
            int created = 0; string firstError = null;
            foreach (var go in sel)
            {
                try
                {
                    var path = AssetDatabase.GenerateUniqueAssetPath(PrefabFolder + "/" + SafeName(go.name) + ".prefab");
                    PrefabUtility.SaveAsPrefabAssetAndConnect(go, path, InteractionMode.UserAction);
                    created++;
                }
                catch (Exception ex) { if (firstError == null) firstError = ex.Message; }
            }
            AssetDatabase.SaveAssets();
            ShowToast(created > 0 ? (created + (created > 1 ? Loc.T("winViews.prefabsCreated") : Loc.T("winViews.prefabCreated"))) : Loc.T("winViews.couldntCreatePrefabs"),
                created > 0 ? Loc.T("winViews.in2") + PrefabFolder : firstError, null, null, null);
            PrefablyConnection.AddLog(created > 0 ? Loc.T("winViews.successPrefabSCreated", created) + PrefabFolder : "[ERROR] Prefabs : " + firstError);
        }

        private static string SafeName(string name)
        {
            foreach (var ch in Path.GetInvalidFileNameChars()) name = name.Replace(ch, '_');
            return name;
        }

        private static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;
            var parts = folder.Split('/');
            var cur = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                var next = cur + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(cur, parts[i]);
                cur = next;
            }
        }

        // ================================================================== fiche d'un asset
        private VisualElement _detailHero;

        private void BuildDetail()
        {
            _viewDetail.Clear();
            _viewDetail.contentViewport.RegisterCallback<GeometryChangedEvent>(_ => ApplyGeometryDependents());
        }

        private void BackToList()
        {
            _detailPath = null;
            _detail = null;
            _detailHero = null;
            RefreshAll();
        }

        private void RefreshDetail()
        {
            var c = _viewDetail.contentContainer;
            c.Clear();
            c.style.paddingBottom = 14;
            var a = _detail;
            if (a == null || string.IsNullOrEmpty(_detailPath)) { BackToList(); return; }
            var asset = AssetDatabase.LoadMainAssetAtPath(_detailPath);
            bool missing = asset == null || DeliveryStatusWatcher.IsMissing(_detailPath);

            // en-tête : « ‹ Arrivals » et ⋯
            var head = PUI.V("dt-head");
            head.style.flexDirection = FlexDirection.Row;
            var back = PUI.V("dt-back");
            back.style.flexDirection = FlexDirection.Row;
            back.Add(new PIcon("back", 15));
            back.Add(PUI.T(Loc.T("winViews.arrivals"), "dt-back-t"));
            PUI.Click(back, BackToList);
            head.Add(back);
            head.Add(PUI.V("sh-sp"));
            head.Add(PUI.Ib("more", () => DetailMenu(a, asset), Loc.T("pc.moreActions")));
            c.Add(head);

            // aperçu de 200 px, badge d'état en haut à gauche
            var hero = PUI.V("dt-hero");
            _detailHero = hero;
            bool iconHero = a.Kind == ArrivalKind.Menu || a.Kind == ArrivalKind.Audio || a.Kind == ArrivalKind.Script;
            if (iconHero) hero.Add(new PIcon(KindIcon(a.Kind), 40));
            else
            {
                var img = PUI.V("dt-hero-img");
                Thumbs.Apply(img, _detailPath);
                hero.Add(img);
            }
            // pastille seulement si le fichier manque (PluginC3 : pas de pastille « livré » sur l'aperçu)
            if (missing)
            {
                var badge = PUI.V("dt-badge", "w");
                var dot = PUI.V("chip-dot", "w");
                badge.Add(dot);
                badge.Add(PUI.T(Loc.T("winViews.missingProject"), "chip-label"));
                hero.Add(badge);
            }
            c.Add(hero);

            // titre : nom, type · chemin complet, étiquettes
            var title = PUI.V("dt-title");
            title.Add(PUI.T(a.Name, "dt-name", "nw1"));
            title.Add(PUI.T(PrefablyFormat.KindLabel(a.Kind) + " · " + _detailPath, "dt-path"));
            var tags = PUI.V("tags");
            tags.style.flexDirection = FlexDirection.Row;
            tags.style.marginTop = 4;
            if (asset != null) BuildTags(tags, asset);
            title.Add(tags);
            c.Add(title);

            if (!missing)
            {
                // action principale (carte claire), puis deux boutons secondaires côte à côte
                var actions = PUI.V("dt-actions");
                VisualElement primary;
                switch (a.Kind)
                {
                    case ArrivalKind.Model3D: primary = PUI.Btn(Loc.T("pc.placeInScene"), "unity", () => PlaceInScene(_detailPath), "w"); break;
                    case ArrivalKind.Script: primary = PUI.Btn(Loc.T("winViews.openScript"), "code", () => AssetDatabase.OpenAsset(asset), "w"); break;
                    case ArrivalKind.Menu: primary = PUI.Btn(Loc.T("winViews.openUiBuilder"), "pencil", () => AssetDatabase.OpenAsset(asset), "w"); break;
                    default: primary = null; break;
                }
                var show = PUI.Btn(Loc.T("pc.showInProject"), null, () => ShowInProject(asset), primary == null ? "w" : "sec");
                VisualElement open;
                if (a.Kind == ArrivalKind.Menu)
                    // Le menu se modifie dans Design (éditeur visuel et IA) ; avec « Synchroniser en direct », Unity suit.
                    open = PUI.Btn(Loc.T("winViews.editApp"), null, () => EditMenuInApp(a), "sec", string.IsNullOrEmpty(a.MenuId) ? "dis" : null);
                else
                    open = PUI.Btn(Loc.T("pc.openInPrefably"), null, () => OpenWeb("/#/assets"), "sec");
                var two = PUI.V("two");
                two.style.flexDirection = FlexDirection.Row;
                if (primary != null)
                {
                    actions.Add(primary);
                    two.Add(show);
                    open.AddToClassList("second");
                    two.Add(open);
                }
                else
                {
                    actions.Add(show);
                    two.Add(open);
                }
                actions.Add(two);
                c.Add(actions);

                if (a.Kind == ArrivalKind.Model3D)
                {
                    var sec = PUI.V("dt-sec");
                    sec.Add(PUI.Cap(Loc.T("pc.unityToolsFree")));
                    var tools = PUI.V("card");
                    tools.Add(new PUI.ActionRow("collider", Loc.T("winViews.addCollider"), Loc.T("winViews.computedUnity"), PUI.Act(Loc.T("winViews.apply"), () => AddColliderToAsset(_detailPath)), true).Root);
                    tools.Add(new PUI.ActionRow("cube", Loc.T("winViews.createPrefab"), Loc.T("winViews.in", PrefabFolder), PUI.Act(Loc.T("winViews.create2"), () => CreatePrefabFromAsset(_detailPath)), false).Root);
                    sec.Add(tools);
                    c.Add(sec);
                }
                if (a.Kind == ArrivalKind.Menu)
                {
                    var sec = PUI.V("dt-sec");
                    sec.Add(PUI.T(Loc.T("winViews.appLiveSyncDesign"), "dt-note"));
                    sec.Q<TextElement>().style.marginTop = 0;
                    c.Add(sec);
                }
                if (a.Kind == ArrivalKind.Audio)
                {
                    var sec = PUI.V("dt-sec");
                    sec.Add(PUI.Cap(Loc.T("winViews.withPrefably")));
                    var snd = PUI.V("card");
                    snd.Add(new PUI.ActionRow("variants", Loc.T("winViews.variations"), Loc.T("winViews.versionsSameSoundSame", PrefablyPricing.MaxVariants),
                        PUI.Cost(PrefablyFormat.Credits(_pricing.CostOf(GenType.Sound, PrefablyPricing.MaxVariants)), false), true).Root);
                    PUI.Click(snd[0], () => OpenAtelierFor(GenType.Sound, PrefablyPricing.MaxVariants, a.Name));
                    sec.Add(snd);
                    c.Add(sec);
                }
                if (a.Kind == ArrivalKind.Model3D || a.Kind == ArrivalKind.Icon || a.Kind == ArrivalKind.Texture)
                {
                    var sec = PUI.V("dt-sec");
                    sec.Add(PUI.Cap(Loc.T("winViews.withPrefably")));
                    var ai = PUI.V("card");
                    var gt = a.Kind == ArrivalKind.Model3D ? GenType.Model3D : a.Kind == ArrivalKind.Icon ? GenType.Icon : GenType.Texture;
                    int variants = PrefablyPricing.MaxVariants;
                    ai.Add(new PUI.ActionRow("variants", Loc.T("winViews.variations"), Loc.T(a.Kind == ArrivalKind.Model3D ? "pc.versionsObject" : "pc.versionsVisual", variants),
                        PUI.Cost(PrefablyFormat.Credits(_pricing.CostOf(gt, variants)), false), true).Root);
                    PUI.Click(ai[0], () => OpenAtelierFor(gt, variants, a.Name));
                    if (a.Kind == ArrivalKind.Model3D)
                    {
                        ai.Add(new PUI.ActionRow("pencil", Loc.T("winViews.hdVersion"), Loc.T("winViews.detailedModelPrototype"),
                            PUI.Cost(PrefablyFormat.Credits(_pricing.Model3DHd), false), false).Root);
                        PUI.Click(ai[1], () => OpenAtelierFor(GenType.Model3D, 1, a.Name + " (HD)"));
                    }
                    sec.Add(ai);
                    c.Add(sec);
                }
            }
            else
            {
                c.Add(PUI.T(Loc.T("winViews.fileWasDeletedMoved"), "dt-foot"));
            }
            c.Add(PUI.T(Loc.T("pc.deliveredAt", PrefablyFormat.DayHeader(a.Time, DateTime.Now).ToLowerInvariant(), a.Time.ToString("HH:mm")), "dt-foot"));
            RelayoutDependents();
            ApplyGeometryDependents();
        }

        /// <summary>Menu ⋯ de la fiche : afficher dans le projet, ouvrir dans Prefably, copier le chemin.</summary>
        private void DetailMenu(Arrival a, UnityEngine.Object asset)
        {
            var menu = new GenericMenu();
            if (asset != null) menu.AddItem(new GUIContent(Loc.T("pc.showInProject")), false, () => ShowInProject(asset));
            menu.AddItem(new GUIContent(Loc.T("pc.openInPrefably")), false, () => { if (a.Kind == ArrivalKind.Menu && !string.IsNullOrEmpty(a.MenuId)) EditMenuInApp(a); else OpenWeb("/#/assets"); });
            menu.AddItem(new GUIContent(Loc.T("pc.copyPath")), false, () => EditorGUIUtility.systemCopyBuffer = _detailPath ?? "");
            menu.ShowAsContext();
        }

        private void BuildTags(VisualElement host, UnityEngine.Object asset)
        {
            host.Clear();
            var labels = new List<string>(AssetDatabase.GetLabels(asset));
            foreach (var l in labels)
            {
                var label = l;
                var tag = PUI.V("tag");
                tag.style.flexDirection = FlexDirection.Row;
                tag.Add(PUI.T(label, "tag-t"));
                var x = new PIcon("close", 11);
                x.AddToClassList("tag-x");
                x.pickingMode = PickingMode.Position;
                PUI.Click(x, () =>
                {
                    labels.Remove(label);
                    AssetDatabase.SetLabels(asset, labels.ToArray());
                    BuildTags(host, asset);
                }, Loc.T("winViews.removeLabel"));
                tag.Add(x);
                host.Add(tag);
            }
            var add = PUI.V("tag", "add");
            add.style.flexDirection = FlexDirection.Row;
            add.Add(new PIcon("plus", 12));
            add.Add(PUI.T(Loc.T("winViews.label"), "tag-t"));
            PUI.Click(add, () =>
            {
                var input = new TextField();
                input.AddToClassList("tag-input");
                Action commit = () =>
                {
                    var name = (input.value ?? "").Trim().Replace(' ', '-');
                    if (name.Length > 0 && !labels.Contains(name))
                    {
                        labels.Add(name);
                        AssetDatabase.SetLabels(asset, labels.ToArray());
                    }
                    BuildTags(host, asset);
                };
                input.RegisterCallback<KeyDownEvent>(e =>
                {
                    if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) { commit(); e.StopPropagation(); }
                    else if (e.keyCode == KeyCode.Escape) { BuildTags(host, asset); e.StopPropagation(); }
                });
                input.RegisterCallback<FocusOutEvent>(_ => commit());
                host.Insert(host.IndexOf(add), input);
                add.RemoveFromHierarchy();
                input.Focus();
            });
            host.Add(add);
        }

        /// <summary>Ouvre l'app sur ce menu, directement dans Design (#/assets/&lt;id&gt;?design=1).</summary>
        private void EditMenuInApp(Arrival a)
        {
            if (string.IsNullOrEmpty(a.MenuId)) { ShowToast(Loc.T("winViews.menuUnknownApp"), Loc.T("winViews.wasntDeliveredPrefablyNothing"), null, null, null); return; }
            OpenWeb("/#/assets/" + Uri.EscapeDataString(a.MenuId) + "?design=1");
        }

        private static void ShowInProject(UnityEngine.Object asset)
        {
            if (asset == null) return;
            Selection.activeObject = asset;
            EditorGUIUtility.PingObject(asset);
        }

        private GameObject PlaceInScene(string path)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null) { ShowToast(Loc.T("winViews.couldntPlace"), Loc.T("winViews.fileIsnt3dObject"), null, null, null); return null; }
            var instance = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
            if (instance == null) return null;
            Undo.RegisterCreatedObjectUndo(instance, Loc.T("winViews.place2", prefab.name));
            var view = SceneView.lastActiveSceneView;
            if (view != null) instance.transform.position = view.pivot;
            Selection.activeGameObject = instance;
            if (view != null) view.FrameSelected();
            ShowToast(Loc.T("winViews.placed", prefab.name), Loc.T("winViews.inTheScene", SceneLabel()), null, null, null);
            return instance;
        }

        private void AddColliderToAsset(string path)
        {
            var instance = PlaceInScene(path);
            if (instance == null) return;
            var command = new UnityCommand { id = "local-" + Guid.NewGuid().ToString("N"), type = "auto_collider", payloadJson = "{\"mode\":\"custom\",\"quality\":\"mid\"}" };
            CommandHandler.HandleAutoCollider(command, (cmd, success, message) =>
            {
                ShowToast(success ? Loc.T("winViews.colliderAdded") : Loc.T("winViews.couldntAddCollider"), success ? Loc.T("winViews.instancePlacedScene") : message, null, null, null);
                PrefablyConnection.AddLog(success ? Loc.T("winViews.successColliderAdded") + path : "[ERROR] Collider : " + message);
            });
        }

        private void CreatePrefabFromAsset(string path)
        {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (source == null) { ShowToast(Loc.T("winViews.couldntCreatePrefab"), Loc.T("winViews.fileIsnt3dObject"), null, null, null); return; }
            if (path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)) { ShowToast("C’est déjà un prefab", path, null, null, null); return; }
            EnsureFolder(PrefabFolder);
            var target = AssetDatabase.GenerateUniqueAssetPath(PrefabFolder + "/" + SafeName(source.name) + ".prefab");
            var temp = PrefabUtility.InstantiatePrefab(source) as GameObject;
            try
            {
                var saved = PrefabUtility.SaveAsPrefabAsset(temp, target);
                ShowToast(saved != null ? Loc.T("winViews.prefabCreated2") : Loc.T("winViews.couldntCreatePrefab"), saved != null ? target : Loc.T("winViews.unityCouldntSave"), null, null, null);
                PrefablyConnection.AddLog(saved != null ? Loc.T("winViews.successPrefabCreated") + target : "[ERROR] Prefab : enregistrement impossible");
            }
            finally { if (temp != null) DestroyImmediate(temp); }
        }
    }
}
