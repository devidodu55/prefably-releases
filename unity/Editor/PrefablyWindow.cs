using System;
using System.Collections.Generic;
using System.IO;
using Prefably.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Prefably
{
    /// <summary>
    /// Panneau « Prefably » (design « Plugin Unity », boards PU-*), en UI Toolkit (UXML + USS dans Editor/UI/).
    ///  - Arrivées : les livraisons de Prefably dans ce projet, groupées par jour, avec filtres, recherche, liste ou grille.
    ///  - Fiche d'un asset, « Pour ta sélection », génération en cours et notification d'arrivée.
    ///  - Composeur toujours visible en bas : sélection Unity, description, type, variantes, style verrouillé, coût réel.
    ///  - Feuille « ⋯ » : état de la liaison, pause, jeton, déliaison. Premier lancement : saisie du code d'association.
    /// La connexion elle-même (PrefablyConnection) tourne fenêtre fermée ; ce fichier ne fait que la présenter.
    /// Découpage : ce fichier (noyau, en-tête, responsive, feuille, premier lancement) ; PrefablyWindow.Views.cs
    /// (arrivées, fiche, sélection, composeur).
    /// </summary>
    public partial class PrefablyWindow : EditorWindow
    {
        private enum Mode { Arrivals, Selection, Detail, Pair }

        private static PrefablyWindow _instance;

        // éléments du squelette (PrefablyWindow.uxml)
        private VisualElement _pp, _header, _main, _views, _cmpHost, _toastHost, _overlay, _sheet;
        private VisualElement _viewArrivals;
        private ScrollView _viewSelection, _viewDetail, _viewPair;

        private Mode _mode = Mode.Arrivals;
        private bool _sheetOpen;
        private bool _technical;
        private string _detailPath;       // fiche ouverte (null : liste)
        private Arrival _detail;
        private bool _built;

        private string _backendUrl = InstallationTokenProvider.DefaultBackendUrl;
        private bool _isPairing;
        private string _pairError;
        private bool _rotating;
        private string _sheetMessage;

        private AccountDto _account;
        private readonly PrefablyPricing _pricing = new PrefablyPricing();
        private double _accountAt = -999;
        private bool _accountBusy;

        private static readonly string[] Classes = { "narrow", "very-narrow", "short", "horizontal" };

        // Un seul sous-menu « Window › Prefably » : un chemin ne doit jamais être à la fois une entrée et un
        // sous-menu (Unity afficherait l'entrée deux fois).
        [MenuItem("Window/Prefably/Main Window", false, 0)]
        [MenuItem("Tools/Prefably/Main Window")]
        public static void ShowWindow()
        {
            _instance = GetWindow<PrefablyWindow>();
            _instance.titleContent = new GUIContent("Prefably");
            _instance.minSize = new Vector2(PrefablyLayout.MinWidth, PrefablyLayout.MinHeight);
            _instance.Show();
        }

        private void OnEnable()
        {
            _instance = this;
            titleContent = new GUIContent("Prefably");
            minSize = new Vector2(PrefablyLayout.MinWidth, PrefablyLayout.MinHeight);
            _backendUrl = PrefablyConnection.BackendUrl;
            PrefablyConnection.Changed -= OnConnectionChanged;
            PrefablyConnection.Changed += OnConnectionChanged;
            Selection.selectionChanged -= OnSelectionChanged;
            Selection.selectionChanged += OnSelectionChanged;
            TerrainRetouch.Changed -= OnRetouchChanged;
            TerrainRetouch.Changed += OnRetouchChanged;
        }

        private void OnRetouchChanged()
        {
            if (_built) rootVisualElement.schedule.Execute(() => { BuildRetouchPanel(); RefreshComposer(); });
        }

        private void OnDisable()
        {
            PrefablyConnection.Changed -= OnConnectionChanged;
            Selection.selectionChanged -= OnSelectionChanged;
            TerrainRetouch.Changed -= OnRetouchChanged;
            TerrainRetouch.SetActive(false);
            if (_tpvTex != null) { DestroyImmediate(_tpvTex); _tpvTex = null; }
            if (_tpvBig != null) { DestroyImmediate(_tpvBig); _tpvBig = null; }
            // Fermer la fenêtre n'arrête PAS la connexion : elle continue en arrière-plan.
        }

        // ------------------------------------------------------------------ construction
        private T LoadAsset<T>(string name) where T : UnityEngine.Object
        {
            foreach (var guid in AssetDatabase.FindAssets(name + " t:" + typeof(T).Name))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (path.Replace('\\', '/').Contains("/Editor/UI/") && Path.GetFileNameWithoutExtension(path) == name)
                    return AssetDatabase.LoadAssetAtPath<T>(path);
            }
            return null;
        }

        private void CreateGUI()
        {
            var root = rootVisualElement;
            root.Clear();
            _built = false;
            root.style.flexGrow = 1;
            var uss = LoadAsset<StyleSheet>("Prefably");
            var uxml = LoadAsset<VisualTreeAsset>("PrefablyWindow");
            if (uss == null || uxml == null)
            {
                root.Add(new Label(Loc.T("winMain.prefablyInterfaceFilesEditor")));
                return;
            }
            root.styleSheets.Add(uss);
            uxml.CloneTree(root);
            _pp = root.Q<VisualElement>("pp");
            _header = root.Q<VisualElement>("header");
            _main = root.Q<VisualElement>("main");
            _views = root.Q<VisualElement>("views");
            _cmpHost = root.Q<VisualElement>("cmp-host");
            _toastHost = root.Q<VisualElement>("toast-host");
            _overlay = root.Q<VisualElement>("overlay");
            _sheet = root.Q<VisualElement>("sheet");
            _viewArrivals = root.Q<VisualElement>("view-arrivals");
            _viewSelection = root.Q<ScrollView>("view-selection");
            _viewDetail = root.Q<ScrollView>("view-detail");
            _viewPair = root.Q<ScrollView>("view-pair");
            _pp.style.flexGrow = 1;
            PUI.Click(_overlay, CloseSheet);
            _overlay.style.display = DisplayStyle.None;
            _sheet.style.display = DisplayStyle.None;

            BuildHeader();
            BuildArrivals();
            BuildComposer();
            BuildSelection();
            BuildDetail();
            BuildPair();
            _built = true;

            root.RegisterCallback<GeometryChangedEvent>(OnGeometry);
            // The user is working here: the fallback poll goes back to its normal rhythm (PollingSchedule).
            root.RegisterCallback<PointerDownEvent>(_ => PrefablyConnection.NoteUserActivity(), TrickleDown.TrickleDown);
            root.RegisterCallback<PointerMoveEvent>(_ => PrefablyConnection.NoteUserActivity(), TrickleDown.TrickleDown);
            root.RegisterCallback<WheelEvent>(_ => PrefablyConnection.NoteUserActivity(), TrickleDown.TrickleDown);
            root.RegisterCallback<KeyDownEvent>(_ => PrefablyConnection.NoteUserActivity(), TrickleDown.TrickleDown);
            root.schedule.Execute(Tick).Every(1000);
            root.schedule.Execute(TerrainPreviewTick).Every(150);
            ApplyLayout();
            RefreshAll();
            RequestAccount(true);
        }

        // ------------------------------------------------------------------ responsive
        private void OnGeometry(GeometryChangedEvent evt)
        {
            if (!_built) return;
            ApplyLayout();
        }

        private float PanelW { get { return rootVisualElement.resolvedStyle.width; } }
        private float PanelH { get { return rootVisualElement.resolvedStyle.height; } }

        private bool Has(string cls) { return _pp != null && _pp.ClassListContains(cls); }

        private void ApplyLayout()
        {
            float w = PanelW, h = PanelH;
            if (float.IsNaN(w) || float.IsNaN(h) || w <= 0 || h <= 0) return;
            var wanted = PrefablyLayout.Classes(w, h);
            bool changed = false;
            foreach (var c in Classes)
            {
                bool on = wanted.Contains(c);
                if (_pp.ClassListContains(c) != on) { PUI.SetClass(_pp, c, on); changed = true; }
            }
            if (changed)
            {
                RelayoutDependents();
                RefreshListColumns();
            }
            ApplyGeometryDependents();
        }

        /// <summary>Ce que USS ne sait pas faire seul : lignes d'action empilées en étroit, position de la notification.</summary>
        private void RelayoutDependents()
        {
            // Proposition C : l'action (« Apply », un coût) reste à droite à toutes les largeurs (maquette PluginC2 à 320 px,
            // largeur minimale 300 px) ; l'empilement reste disponible pour une fin plus large.
            bool stacked = false;
            _pp.Query<VisualElement>(className: "ac").ForEach(el =>
            {
                var row = el.userData as PUI.ActionRow;
                if (row != null) row.SetStacked(stacked);
            });
        }

        private void ApplyGeometryDependents()
        {
            // l'aperçu de la fiche a une hauteur fixe (200 px, maquette PluginC3)
            if (_viewPair != null)
            {
                // le bouton « Connect » reste en bas : le contenu occupe au moins la hauteur visible
                float vh = _viewPair.contentViewport.resolvedStyle.height;
                if (!float.IsNaN(vh) && vh > 0) _viewPair.contentContainer.style.minHeight = vh;
            }
            PositionToast();
            if (_sheetOpen) _sheet.style.maxHeight = Mathf.Max(120, PanelH - 70);
        }

        // ------------------------------------------------------------------ en-tête
        private VisualElement _chipProject, _chipCredits, _btnMore, _chipState;

        private void BuildHeader()
        {
            _header.Clear();
            var logo = PUI.V("lg");
            logo.Add(PUI.Logo());
            logo.tooltip = "Prefably";
            _header.Add(logo);

            _chipState = PUI.V("chip", "chip-state");   // « Not connected »
            _header.Add(_chipState);

            _chipProject = PUI.V("chip", "chip-pj");
            PUI.Click(_chipProject, ToggleSheet, Loc.T("winMain.projectLinkSettings"));
            _header.Add(_chipProject);

            _chipCredits = PUI.V("chip", "chip-cr");
            PUI.Click(_chipCredits, () => OpenWeb("/#/credits/facturation"), Loc.T("winMain.creditBalanceOpenBilling"));
            _header.Add(_chipCredits);

            _btnMore = PUI.Ib("more", ToggleSheet, Loc.T("winMain.linkSettings"));
            _btnMore.style.marginLeft = 4;
            _header.Add(_btnMore);
        }

        private string ProjectName()
        {
            if (_account != null && !string.IsNullOrEmpty(_account.projectName)) return _account.projectName;
            return new DirectoryInfo(Directory.GetCurrentDirectory()).Name;
        }

        private static string DotClass(HubConnectionState s)
        {
            switch (s)
            {
                case HubConnectionState.Online: return "";
                case HubConnectionState.Connecting:
                case HubConnectionState.Retrying:
                case HubConnectionState.Paused: return "w";
                case HubConnectionState.Suspended: return "e";
                default: return "off";
            }
        }

        private static string StateLabel(HubConnectionState s)
        {
            switch (s)
            {
                case HubConnectionState.Online: return Loc.T("winMain.connected");
                case HubConnectionState.Connecting: return Loc.T("winMain.connecting");
                case HubConnectionState.Retrying: return Loc.T("pc.stateUnreachable");
                case HubConnectionState.Suspended: return Loc.T("winMain.disconnected");
                case HubConnectionState.Paused: return Loc.T("pc.statePaused");
                default: return Loc.T("winMain.notLinked");
            }
        }

        private void RefreshHeader()
        {
            var paired = InstallationTokenProvider.HasToken();
            var state = PrefablyConnection.State;
            PUI.Show(_chipState, !paired);
            PUI.Show(_chipProject, paired);
            PUI.SetClass(_btnMore, "on", _sheetOpen);
            bool hasCredits = paired && _account != null && _account.credits >= 0;
            PUI.ShowUnlessCss(_chipCredits, hasCredits);
            if (!paired)
            {
                PUI.Chip(_chipState, null, Loc.T("pc.notConnected"));
                return;
            }
            PUI.Chip(_chipProject, DotClass(state), ProjectName());
            _chipProject.Add(new PIcon("chevron", 12));
            _chipProject.tooltip = ProjectName() + " · " + StateLabel(state);
            if (hasCredits)
            {
                _chipCredits.Clear();
                _chipCredits.Add(PUI.T(PrefablyFormat.Credits(_account.credits), "chip-label"));
            }
            PUI.SetClass(_btnMore, "on", _sheetOpen);
        }

        // ------------------------------------------------------------------ cycle de rafraîchissement
        private void OnConnectionChanged()
        {
            if (!_built) return;
            rootVisualElement.schedule.Execute(() =>
            {
                RefreshAll();
                RequestAccount(false);
            });
        }

        private void OnSelectionChanged()
        {
            if (!_built) return;
            rootVisualElement.schedule.Execute(() =>
            {
                if (_mode == Mode.Detail) { RefreshComposer(); return; }
                RefreshAll();
            });
        }

        private void Tick()
        {
            if (!_built) return;
            if (EditorApplication.timeSinceStartup - _accountAt > 30) RequestAccount(false);
            TickArrivals();
            if (_sheetOpen) RefreshSheet();
            if (Thumbs.AnyLoading) { Thumbs.AnyLoading = false; RefreshThumbs(); }
        }

        private void RequestAccount(bool force)
        {
            if (_accountBusy) return;
            if (!InstallationTokenProvider.HasToken()) return;
            if (!force && PrefablyConnection.State != HubConnectionState.Online) return;
            _accountBusy = true;
            _accountAt = EditorApplication.timeSinceStartup;
            UnityCommandPoller.FetchAccount(PrefablyConnection.BackendUrl, (ok, body) =>
            {
                _accountBusy = false;
                if (!ok || string.IsNullOrEmpty(body) || !_built) return;
                try
                {
                    var dto = JsonUtility.FromJson<AccountDto>(body);
                    if (dto == null) return;
                    _account = dto;
                    if (dto.costs != null)
                    {
                        _pricing.ImagePerMegapixel = dto.costs.image_per_megapixel;
                        _pricing.Model3DPrototype = dto.costs.model3d_prototype;
                        _pricing.Model3DHd = dto.costs.model3d_hd;
                        _pricing.Script = dto.costs.text_generation;
                        _pricing.Music = dto.costs.music;
                        _pricing.SoundSecondsPerCredit = dto.costs.sound_effect_seconds_per_credit;
                        _pricing.SpeechCharactersPerCredit = dto.costs.speech_characters_per_credit;
                    }
                    RefreshAll();
                }
                catch (Exception) { }
            });
        }

        /// <summary>Choisit l'écran affiché (premier lancement, fiche, sélection ou arrivées) et rafraîchit ce qui change.</summary>
        private void RefreshAll()
        {
            if (!_built) return;
            var paired = InstallationTokenProvider.HasToken();
            Mode wanted;
            if (!paired) wanted = Mode.Pair;
            else if (_detailPath != null) wanted = Mode.Detail;
            else if (SceneSelection().Count > 0) wanted = Mode.Selection;
            else wanted = Mode.Arrivals;
            _mode = wanted;
            PUI.Show(_viewArrivals, _mode == Mode.Arrivals);
            PUI.Show(_viewSelection, _mode == Mode.Selection);
            PUI.Show(_viewDetail, _mode == Mode.Detail);
            PUI.Show(_viewPair, _mode == Mode.Pair);
            PUI.Show(_cmpHost, _mode == Mode.Arrivals || _mode == Mode.Selection);
            RefreshHeader();
            if (_mode == Mode.Arrivals) RefreshArrivals();
            else if (_mode == Mode.Selection) RefreshSelection();
            else if (_mode == Mode.Detail) RefreshDetail();
            else RefreshPair();
            if (_mode == Mode.Arrivals || _mode == Mode.Selection) RefreshComposer();
            if (_sheetOpen && paired != _sheetPaired) CloseSheet();
            RelayoutDependents();
            ApplyGeometryDependents();
        }

        // ------------------------------------------------------------------ feuille « ⋯ »
        private void ToggleSheet()
        {
            if (_sheetOpen) CloseSheet(); else OpenSheet();
        }

        private bool _sheetPaired;

        private void OpenSheet()
        {
            // Sans liaison, la feuille montre seulement Ouvrir Prefably et les réglages avancés (adresse du serveur, journal).
            _sheetPaired = InstallationTokenProvider.HasToken();
            _sheetOpen = true;
            _sheetMessage = null;
            _overlay.style.display = DisplayStyle.Flex;
            _sheet.style.display = DisplayStyle.Flex;
            BuildSheet();
            RefreshHeader();
            ApplyGeometryDependents();
        }

        private void CloseSheet()
        {
            _sheetOpen = false;
            _overlay.style.display = DisplayStyle.None;
            _sheet.style.display = DisplayStyle.None;
            if (_built) RefreshHeader();
        }

        private void RefreshSheet()
        {
            // Reconstruit seulement quand la liaison change : le champ de saisie ne perd pas le focus à chaque seconde.
            if (_sheetKey != SheetKey()) BuildSheet();
            else UpdateSheetLive();
        }

        private string _sheetKey;
        private TextElement _sheetSub;
        private string SheetKey()
        {
            return PrefablyConnection.State + "|" + InstallationTokenProvider.HasToken() + "|" + _rotating + "|" + _technical + "|" + _sheetMessage + "|" + ProjectName() + "|" + LastDeliveryFolder() + "|" + (_account != null ? _account.credits : -1);
        }

        private void UpdateSheetLive()
        {
            if (_sheetSub == null) return;
            bool show = SheetLiveShown(PrefablyConnection.State);
            PUI.Show(_sheetSub, show);
            if (show) _sheetSub.text = SheetLiveText(PrefablyConnection.State);
        }

        private static bool SheetLiveShown(HubConnectionState s)
        {
            return InstallationTokenProvider.HasToken()
                && (s == HubConnectionState.Retrying || s == HubConnectionState.Suspended || s == HubConnectionState.Paused);
        }

        /// <summary>« Serveur injoignable · nouvel essai dans 4 s » : le détail dit déjà l'état quand on réessaie.</summary>
        private string SheetLiveText(HubConnectionState s)
        {
            return s == HubConnectionState.Retrying ? LinkDetail() : StateLabel(s) + " · " + LinkDetail();
        }

        private string LinkDetail()
        {
            var state = PrefablyConnection.State;
            double since = PrefablyConnection.SecondsSinceLastSuccess;
            var contact = since < 0 ? Loc.T("winMain.noContactYet") : Loc.T("conn.lastContact", Mathf.RoundToInt((float)since));
            switch (state)
            {
                case HubConnectionState.Online:
                    return (PrefablyConnection.RealtimeActive ? Loc.T("winMain.realtimeActive") : Loc.T("conn.polling", PrefablyConnection.CurrentPollSeconds.ToString("0.#"))) + " · " + contact;
                case HubConnectionState.Retrying:
                    return Loc.T("conn.retryIn", Mathf.CeilToInt((float)PrefablyConnection.SecondsUntilNextAttempt));
                case HubConnectionState.Suspended:
                    return Loc.T("winMain.sessionClosedPrefablySign");
                case HubConnectionState.Paused:
                    return Loc.T("winMain.nothingArrivesWhilePaused");
                case HubConnectionState.Connecting:
                    return Loc.T("winMain.connecting2");
                default:
                    return Loc.T("winMain.projectNotLinked");
            }
        }

        private string LastDeliveryFolder()
        {
            string best = null; DateTime bestT = DateTime.MinValue;
            foreach (var a in _arrivals)
            {
                if (a.Kind == ArrivalKind.Terrain || string.IsNullOrEmpty(a.Path)) continue;
                if (a.Time >= bestT) { bestT = a.Time; best = PrefablyFormat.FolderOf(a.Path); }
            }
            return best;
        }

        /// <summary>Une ligne de la feuille : titre, sous-titre, élément de fin (action en texte, interrupteur ou chevron).</summary>
        private static VisualElement SheetRow(string title, string sub, VisualElement end, Action click, bool first = false)
        {
            var row = PUI.V("rowkk");
            row.style.flexDirection = FlexDirection.Row;
            if (first) row.AddToClassList("first");
            var k = PUI.V("rowkk-k");
            k.Add(PUI.T(title, "rowkk-t"));
            if (!string.IsNullOrEmpty(sub)) k.Add(PUI.T(sub, "rowkk-s", "nw1"));
            row.Add(k);
            if (end != null) row.Add(end);
            if (click != null) PUI.Click(row, click);
            return row;
        }

        private static string Initials(string name)
        {
            var parts = (name ?? "").Split(new[] { ' ', '-', '_', '.' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return "P";
            if (parts.Length == 1) return parts[0].Substring(0, Math.Min(2, parts[0].Length)).ToUpperInvariant();
            return (parts[0].Substring(0, 1) + parts[1].Substring(0, 1)).ToUpperInvariant();
        }

        private static string UnityFolderName() { return new DirectoryInfo(Directory.GetCurrentDirectory()).Name; }

        private void BuildSheet()
        {
            _sheetKey = SheetKey();
            _sheet.Clear();
            var state = PrefablyConnection.State;
            bool paired = InstallationTokenProvider.HasToken();
            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.style.flexGrow = 0;
            _sheet.Add(scroll);
            var c = scroll.contentContainer;

            // en-tête : tuile projet, nom, solde et dossier Unity lié
            var head = PUI.V("sheet-head");
            head.style.flexDirection = FlexDirection.Row;
            var av = PUI.V("sheet-av");
            if (!paired || state == HubConnectionState.NotPaired || state == HubConnectionState.Suspended) { av.AddToClassList("off"); av.Add(new PIcon("unity", 16)); }
            else if (state != HubConnectionState.Online) { av.AddToClassList("warn"); av.Add(new PIcon("link", 16)); }
            else av.Add(PUI.T(Initials(ProjectName()), "sheet-av-t"));
            head.Add(av);
            var main = PUI.V("sheet-main");
            main.Add(PUI.T(paired ? ProjectName() : Loc.T("pc.notConnected"), "sheet-t", "nw1"));
            string sub;
            if (!paired) sub = Loc.T("pc.pairWithCode");
            else if (_account != null && _account.credits >= 0) sub = Loc.T("pc.creditsLinkedTo", PrefablyFormat.Credits(_account.credits, false), UnityFolderName());
            else sub = Loc.T("pc.linkedTo", UnityFolderName());
            main.Add(PUI.T(sub, "sheet-s", "nw1"));
            // ligne d'état seulement s'il y a un problème (PluginC4 : deux lignes quand tout va bien)
            bool live = paired && SheetLiveShown(state);
            _sheetSub = PUI.T(live ? SheetLiveText(state) : "", "sheet-live", "nw1");
            PUI.Show(_sheetSub, live);
            main.Add(_sheetSub);
            head.Add(main);
            c.Add(head);

            if (paired && !string.IsNullOrEmpty(PrefablyConnection.LastError) && state != HubConnectionState.Online)
            {
                var err = PUI.T(Loc.T("winMain.lastError", PrefablyConnection.LastError), "sheet-err");
                err.style.paddingTop = 10;
                c.Add(err);
            }

            bool first = true;
            if (paired)
            {
                // dossier de livraison : celui des dernières arrivées (le serveur le choisit) ; le clic l'affiche dans le projet
                var folder = LastDeliveryFolder();
                c.Add(SheetRow(Loc.T("winMain.deliveryFolder"), folder ?? "Assets", PUI.T(Loc.T("pc.show"), "rowkk-a"), () =>
                {
                    var target = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(folder ?? "Assets");
                    if (target != null) { Selection.activeObject = target; EditorGUIUtility.PingObject(target); }
                }, first));
                first = false;

                c.Add(SheetRow(Loc.T("pc.pauseDeliveries"), Loc.T("winMain.nothingArrivesWhilePaused2"), PUI.Switch(state == HubConnectionState.Paused, on =>
                {
                    if (on) PrefablyConnection.Pause(); else PrefablyConnection.Resume();
                }), null));

                // réessayer (serveur injoignable, session fermée)
                if (state == HubConnectionState.Retrying || state == HubConnectionState.Suspended)
                    c.Add(SheetRow(Loc.T("winMain.tryAgainNow"), Loc.T("winMain.reconnectsWithoutWaiting"), PUI.T(Loc.T("pc.retry"), "rowkk-a"), () => PrefablyConnection.RetryNow()));
            }

            c.Add(SheetRow(Loc.T("winMain.openPrefably"), Loc.T("pc.appOrBrowser"), PUI.T(Loc.T("pc.open"), "rowkk-a"), () => OpenWeb("/"), first));

            // réglages techniques (adresse du serveur, intervalle, journal)
            var chev = new PIcon("right", 14);
            chev.style.rotate = new Rotate(_technical ? new Angle(90f) : new Angle(0f));
            c.Add(SheetRow(Loc.T("pc.advanced"), Loc.T("pc.serverAddressLog"), chev, () => { _technical = !_technical; BuildSheet(); }));
            if (_technical) BuildTechnical(c);

            if (paired)
            {
                // renouveler le jeton / délier
                var btns = PUI.V("sheet-btns");
                btns.style.flexDirection = FlexDirection.Row;
                btns.Add(PUI.Btn(_rotating ? Loc.T("winMain.renewing") : Loc.T("pc.renewToken"), null, RotateToken, _rotating ? "dis" : null));
                btns.Add(PUI.Btn(Loc.T("pc.unlinkProject"), null, Unlink, "dg"));
                c.Add(btns);
            }
            else
            {
                var sp = PUI.V();
                sp.style.height = 12;
                c.Add(sp);
            }
            if (!string.IsNullOrEmpty(_sheetMessage)) c.Add(PUI.T(_sheetMessage, "sheet-err"));
            c.Add(PUI.T(Loc.T("winMain.unityPlugin", Application.unityVersion, UnityCommandPoller.PluginVersion), "sheet-foot"));
            RelayoutDependents();
        }

        private void BuildTechnical(VisualElement c)
        {
            var box = PUI.V("tech-box");
            box.Add(PUI.T(Loc.T("winMain.prefablyServerAddress"), "rowkk-s"));
            var url = new TextField { value = _backendUrl, isDelayed = true };
            url.AddToClassList("tech-field");
            url.RegisterValueChangedCallback(e =>
            {
                _backendUrl = e.newValue;
                InstallationTokenProvider.SetBackendUrlManually(_backendUrl);
                _backendUrl = PrefablyConnection.BackendUrl;
                PrefablyConnection.RetryNow();
            });
            box.Add(url);
            if (InstallationTokenProvider.IsBackendUrlDiscovered())
                box.Add(PUI.T(Loc.T("winMain.addressFoundAutomaticallyDesktop"), "rowkk-s"));
            box.Add(PUI.T(Loc.T("winMain.pollingIntervalS"), "rowkk-s"));
            var interval = new FloatField { value = PrefablyConnection.PollingInterval };
            interval.AddToClassList("tech-field");
            interval.RegisterValueChangedCallback(e => PrefablyConnection.PollingInterval = e.newValue);
            box.Add(interval);
            var logHead = PUI.Row();
            logHead.style.justifyContent = Justify.SpaceBetween;
            logHead.style.marginTop = 8;
            logHead.Add(PUI.T(Loc.T("winMain.log"), "rowkk-s"));
            var clear = PUI.T(Loc.T("winMain.clear"), "rowkk-s");
            PUI.Click(clear, () => { PrefablyConnection.ClearLog(); BuildSheet(); });
            clear.pickingMode = PickingMode.Position;
            logHead.Add(clear);
            box.Add(logHead);
            var log = new ScrollView(ScrollViewMode.Vertical);
            log.AddToClassList("sheet-log");
            var entries = PrefablyConnection.Log;
            if (entries.Count == 0) log.Add(PUI.T(Loc.T("winMain.noCommandReceivedYet"), "rowkk-s"));
            foreach (var entry in entries)
            {
                var line = PUI.T(entry, "log-l");
                if (entry.Contains("[ERROR]")) line.AddToClassList("e");
                else if (entry.Contains("[SUCCESS]")) line.AddToClassList("ok");
                else if (entry.Contains("[WARN]")) line.AddToClassList("w");
                log.Add(line);
            }
            box.Add(log);
            c.Add(box);
        }

        private void RotateToken()
        {
            if (_rotating) return;
            _rotating = true;
            _sheetMessage = null;
            BuildSheet();
            UnityCommandPoller.RotateInstallationToken(PrefablyConnection.BackendUrl, (success, error) =>
            {
                _rotating = false;
                _sheetMessage = success ? null : Loc.T("winMain.renewalFailed", error);
                PrefablyConnection.AddLog(success ? Loc.T("winMain.successInstallationTokenRenewed") : "[ERROR] Renouvellement du jeton impossible : " + error);
                if (_built && _sheetOpen) BuildSheet();
            });
        }

        private void Unlink()
        {
            if (!EditorUtility.DisplayDialog(Loc.T("winMain.unlinkProjectPrefably"),
                Loc.T("winMain.installationsTokenWillRemoved"),
                Loc.T("winMain.unlink"), Loc.T("winMain.cancel"))) return;
            PrefablyConnection.Forget();
            CloseSheet();
            _pairError = null;
            _account = null;
            RefreshAll();
        }

        private void OpenWeb(string path)
        {
            var baseUrl = (PrefablyConnection.BackendUrl ?? "").TrimEnd('/');
            if (string.IsNullOrEmpty(baseUrl)) return;
            AppLauncher.Open(baseUrl, path);
        }

        // ------------------------------------------------------------------ premier lancement
        private readonly List<TextField> _codeCells = new List<TextField>();
        private TextElement _pairErrEl, _pairBtnLabel, _urlNote;
        private VisualElement _pairBtn;
        private readonly List<VisualElement> _codeBoxes = new List<VisualElement>();
        private const int CodeLength = 8;       // longueur réelle du code (backend/unity-supabase.js, PAIRING_CODE_LENGTH)
        private const string CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

        private void BuildPair()
        {
            _viewPair.Clear();
            var c = _viewPair.contentContainer;
            c.AddToClassList("pair-in");
            var body = PUI.V("pair-body");
            c.Add(body);

            // en-tête : tuile Unity grise, « Connect <dossier Unity> »
            var headRow = PUI.V("pair-headrow");
            headRow.style.flexDirection = FlexDirection.Row;
            var ico = PUI.V("pair-ico");
            ico.Add(new PIcon("unity", 16));
            headRow.Add(ico);
            var headCopy = PUI.V();
            headCopy.style.flexShrink = 1; headCopy.style.minWidth = 0;
            headCopy.Add(PUI.T(Loc.T("pc.connect", UnityFolderName()), "pair-h", "nw1"));
            headCopy.Add(PUI.T(Loc.T("pc.toYourAccount"), "pair-p"));
            headRow.Add(headCopy);
            body.Add(headRow);

            // code d'association : 8 cases (le collage remplit tout)
            body.Add(PUI.Cap(Loc.T("pc.pairingCode"), "first"));
            body.Q<TextElement>(className: "cap").style.marginTop = 0;
            var code = PUI.V("code");
            code.style.flexDirection = FlexDirection.Row;
            _codeCells.Clear();
            _codeBoxes.Clear();
            for (int i = 0; i < CodeLength; i++)
            {
                int index = i;
                if (i == CodeLength / 2) code.Add(PUI.T("-", "code-dash"));
                var cell = PUI.V("code-c");
                if (i == CodeLength - 1) cell.AddToClassList("last");
                var tf = new TextField();
                tf.AddToClassList("code-f");
                tf.RegisterValueChangedCallback(e => OnCodeCell(index, e.newValue));
                tf.RegisterCallback<KeyDownEvent>(e =>
                {
                    if (e.keyCode == KeyCode.Backspace && string.IsNullOrEmpty(tf.value) && index > 0)
                    {
                        _codeCells[index - 1].value = "";
                        _codeCells[index - 1].Focus();
                    }
                    else if ((e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) && CodeComplete()) Pair();
                });
                tf.RegisterCallback<FocusInEvent>(_ => cell.AddToClassList("f"));
                tf.RegisterCallback<FocusOutEvent>(_ => cell.RemoveFromClassList("f"));
                // la case entière est cliquable (le champ ne couvre que la zone du caractère, centrée)
                cell.RegisterCallback<MouseDownEvent>(e => _codeCells[index].Focus());
                cell.Add(tf);
                code.Add(cell);
                _codeCells.Add(tf);
                _codeBoxes.Add(cell);
            }
            body.Add(code);

            _pairErrEl = PUI.T("", "pair-err");
            _pairErrEl.style.display = DisplayStyle.None;
            body.Add(_pairErrEl);
            // étapes : où trouver le code dans l'app
            var help = PUI.T(Loc.T("pc.pairHelp", CodeLength), "pair-help");
            body.Add(help);

            // serveur : pas de champ visible. L'adresse ne peut être posée que par le presse-papier
            // (« CODE@adresse », bouton Copier de l'app) : coller le code la lit et l'installe tout seul.
            _urlNote = PUI.T(Loc.T("winMain.onlyIfAppIsnt"), "pair-field-note");
            _urlNote.style.display = DisplayStyle.None;
            body.Add(_urlNote);

            // aide : carte claire
            var light = PUI.V("light");
            var lh = PUI.V("light-h");
            lh.style.flexDirection = FlexDirection.Row;
            lh.Add(PUI.T(Loc.T("pc.wontConnect"), "light-t"));
            lh.Add(PUI.T(Loc.T("pc.help"), "light-badge"));
            light.Add(lh);
            light.Add(PUI.T(Loc.T("pc.wontConnectHelp"), "light-p"));
            // pas de bouton dans la carte (PluginC0) : « Ouvrir Prefably » reste dans la feuille ⋯
            body.Add(light);

            c.Add(PUI.V("pair-sp"));

            // bouton vert pleine largeur en bas
            var foot = PUI.V("pair-foot");
            _pairBtn = PUI.V("go", "big");
            _pairBtn.style.flexDirection = FlexDirection.Row;
            _pairBtnLabel = PUI.T(Loc.T("pc.connectBtn"), "go-l");
            _pairBtn.Add(_pairBtnLabel);
            _pairBtn.Add(PUI.T(Loc.T("winViews.free"), "go-c"));
            PUI.Click(_pairBtn, () =>
            {
                if (_isPairing) return;
                if (!CodeComplete()) { _pairError = Loc.T("winMain.enterCharactersCodeShown", CodeLength); RefreshPair(); return; }
                Pair();
            });
            foot.Add(_pairBtn);
            c.Add(foot);
        }

        private string CodeValue()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var cell in _codeCells) sb.Append(cell.value ?? "");
            return sb.ToString();
        }

        private bool CodeComplete() { return CodeValue().Length == CodeLength; }

        private bool _codeBusy, _pairFocused;
        private void OnCodeCell(int index, string value)
        {
            if (_codeBusy) return;
            _codeBusy = true;
            try
            {
                // « CODE@adresse » (bouton Copier de l'app) : l'adresse du serveur est lue, l'utilisateur n'a rien à saisir.
                if (value != null && value.IndexOf('@') > 0)
                {
                    var at = value.IndexOf('@');
                    var address = value.Substring(at + 1).Trim();
                    value = value.Substring(0, at);
                    if (address.StartsWith("http://") || address.StartsWith("https://"))
                    {
                        InstallationTokenProvider.SetBackendUrlManually(address);
                        _backendUrl = PrefablyConnection.BackendUrl;
                    }
                }
                // Collage (ou saisie rapide) : on garde les caractères valides et on les répartit dans les cases suivantes.
                var clean = new System.Text.StringBuilder();
                foreach (var ch in (value ?? "").ToUpperInvariant())
                    if (CodeAlphabet.IndexOf(ch) >= 0) clean.Append(ch);
                var s = clean.ToString();
                if (s.Length == 0) { _codeCells[index].SetValueWithoutNotify(""); }
                else
                {
                    int pos = index;
                    foreach (var ch in s)
                    {
                        if (pos >= CodeLength) break;
                        _codeCells[pos].SetValueWithoutNotify(ch.ToString());
                        pos++;
                    }
                    if (pos < CodeLength) _codeCells[pos].Focus();
                    else _codeCells[CodeLength - 1].Focus();
                }
            }
            finally { _codeBusy = false; }
            _pairError = null;
            RefreshPair();
        }

        private void RefreshPair()
        {
            if (_pairBtn == null) return;
            PUI.SetClass(_pairBtn, "dis", _isPairing);
            _pairBtnLabel.text = _isPairing ? Loc.T("winMain.pairing") : Loc.T("pc.connectBtn");
            _pairErrEl.text = _pairError ?? "";
            bool err = !string.IsNullOrEmpty(_pairError);
            PUI.Show(_pairErrEl, err);
            foreach (var box in _codeBoxes) PUI.SetClass(box, "bad", err);
            if (!_pairFocused && _viewPair.resolvedStyle.display != DisplayStyle.None) { _pairFocused = true; _codeCells[0].schedule.Execute(() => _codeCells[0].Focus()); }
        }

        private void Pair()
        {
            _isPairing = true;
            _pairError = null;
            RefreshPair();
            string code = CodeValue();
            UnityCommandPoller.PairWithCode(PrefablyConnection.BackendUrl, code, Application.unityVersion, (success, error) =>
            {
                _isPairing = false;
                if (success)
                {
                    foreach (var cell in _codeCells) cell.SetValueWithoutNotify("");
                    PrefablyConnection.OnPaired();
                    RequestAccount(true);
                }
                else
                {
                    if (_urlNote != null) _urlNote.style.display = DisplayStyle.Flex;
                    _pairError = Loc.T("winMain.pairingFailedAddressUsed", error, PrefablyConnection.BackendUrl);
                    PrefablyConnection.AddLog("[ERROR] Association impossible : " + error);
                }
                if (_built) RefreshAll();
            });
        }

        // ------------------------------------------------------------------ journal (utilisé par CommandHandler)
        public void AddLogEntry(string message)
        {
            PrefablyConnection.AddLog(message);
        }

        // Ajoute une ligne au journal depuis n'importe où.
        public static void AddGlobalLogEntry(string message)
        {
            PrefablyConnection.AddLog(message);
        }
    }
}
