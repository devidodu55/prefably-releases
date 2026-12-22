using System;
using System.Collections.Generic;
using System.Globalization;
using Prefably.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Prefably
{
    /// <summary>
    /// Composeur du bas. Il s'adapte au type d'asset :
    ///  - assets écrits par l'IA (icône, texture, 3D, script, menu « Écrit par l'IA », musique, bruitage, voix) :
    ///    description, variantes, style verrouillé, coût en crédits ;
    ///  - terrain : calculé dans Unity, gratuit, sans description : biome, seed et réglages du moteur ;
    ///  - menu « Modèle · gratuit » : le choix d'un modèle de départ (un par genre), sans description.
    /// Les cinq types les plus courants sont visibles ; une flèche déplie Menu, Musique, Bruitage et Voix.
    /// </summary>
    public partial class PrefablyWindow
    {
        // Propriété (et non champ statique) : Loc.T lit EditorPrefs, interdit pendant la sérialisation.
        private static string[] TypeNames => new[]
        {
            Loc.T("pc.typeIcon"), Loc.T("pc.typeTexture"), "3D", Loc.T("pc.typeTerrain"), Loc.T("pc.typeScript"),
            Loc.T("pc.typeMenu"), Loc.T("pc.typeMusic"), Loc.T("pc.typeSound"), Loc.T("pc.typeVoice")
        };
        private static readonly string[] TypeIcons = { "icon", "texture", "cube", "terrain", "code", "menu", "music", "sound", "voice" };
        // Libellé du bouton quand des objets sont sélectionnés dans Unity (« Generate texture », maquette PluginC2).
        private static readonly string[] GenerateForKeys = { "pc.genIcon", "pc.genTexture", "pc.genModel3d", null, "winComposer.generateScript", "winComposer.generateMenu", "pc.genMusic", "pc.genSound", "pc.genVoice" };
        // Identifiants du plugin Atelier de l'app (backend/public/js/atelier-engine.js, TYPES).
        private static readonly string[] TypeIds = { "icon", "texture", "model3d", "terrain", "script", "menu", "music", "sound", "voice" };
        // Propriété (et non champ statique) : Loc.T lit EditorPrefs, interdit pendant la sérialisation (initialiseur de type).
        private static string[] Placeholders => new[]
        {
            Loc.T("winComposer.describeWhatWantGenerate"), Loc.T("winComposer.describeWhatWantGenerate"), Loc.T("winComposer.describeWhatWantGenerate"),
            "", Loc.T("winComposer.describeScriptsBehavior"),
            Loc.T("winComposer.describeMenuGameGenre"), Loc.T("winComposer.describeMusicMoodInstruments"),
            Loc.T("winComposer.describeSoundEffectHeavy"), Loc.T("winComposer.writeLineSpeak")
        };
        private const int PrimaryTypes = 5;

        // Genres de menus = modèles de départ gratuits (backend/public/js/atelier-engine.js, MENU_KINDS).
        private static string[][] MenuKinds => new[]
        {
            new[] { "main", Loc.T("winComposer.mainMenu") }, new[] { "pause", Loc.T("winComposer.pauseMenu") }, new[] { "settings", Loc.T("winComposer.settings") }, new[] { "hud", "HUD" },
            new[] { "inventory", Loc.T("winComposer.inventory") }, new[] { "gameover", Loc.T("winComposer.gameOver") }, new[] { "dialogue", Loc.T("winComposer.dialogue") }, new[] { "loading", Loc.T("winComposer.loading") }
        };
        private static readonly string[][] MenuResolutions = { new[] { "1920x1080", "1920" }, new[] { "1280x720", "1280" }, new[] { "2560x1440", "2560" }, new[] { "1080x1920", "Mobile" } };

        // Réglages du terrain montrés d'emblée, puis ceux du dépliant « Plus de réglages » (identifiants de ParamCatalog).
        private static readonly string[] TerrainMain = { "map.size", "map.maxElevation", "relief.amplitude", "hydrology.waterAmount" };
        private static readonly string[] TerrainMore = { "relief.mountainAmount", "erosion.strength", "climate.temperature", "climate.rainfall", "biomes.forestAmount", "hydrology.rivers", "hydrology.lakes", "output.quality" };

        private string _prompt = "";
        private int _typeIndex = (int)GenType.Model3D;
        private int _variants = 1;
        private bool _moreTypes;
        private string _menuKind = "main";
        private string _menuSource = "template";     // template (gratuit) ou ai
        private string _menuResolution = "1920x1080";
        private bool _terrainMoreOpen;
        [SerializeField] private string _profileId = "mountain_island";
        [SerializeField] private string _terrainConfigJson;
        [SerializeField] private bool _terrainNewSeed = true;
        private TerrainEngine.WorldConfig _terrainConfig;
        private string _composerMessage;
        private bool _composerMessageErr;

        private TextField _tx;
        private PIcon _selIcon;
        private bool _selRightClears;
        private TextElement _txPh, _selRight, _goLabel, _goCost, _variantsLabel, _note, _lockLabel;
        private VisualElement _selMain, _selLine, _txBox, _tps, _tps2, _tpsMore, _stepper, _lock, _go, _terrainPanel, _menuPanel, _cmp;
        private readonly List<VisualElement> _typeButtons = new List<VisualElement>();

        private GenType CurrentType { get { return (GenType)_typeIndex; } }
        private bool MenuIsTemplate { get { return CurrentType == GenType.Menu && _menuSource == "template"; } }

        private static string SceneLabel()
        {
            var name = SceneManager.GetActiveScene().name;
            return string.IsNullOrEmpty(name) ? Loc.T("winComposer.untitled") : name;
        }

        private static string Shorten(string s, int max)
        {
            s = (s ?? "").Trim();
            return s.Length <= max ? s : s.Substring(0, max - 1) + "…";
        }

        // ------------------------------------------------------------------ construction
        private void BuildComposer()
        {
            _cmpHost.Clear();
            // ombre vers le haut (aplats translucides : UI Toolkit n'a pas de box-shadow)
            var shadow = PUI.V("cmp-shadow");
            shadow.pickingMode = PickingMode.Ignore;
            foreach (var layer in new[] { "a", "b", "c" }) { var l = PUI.V("cmp-shadow-l", layer); l.pickingMode = PickingMode.Ignore; shadow.Add(l); }
            _cmpHost.Add(shadow);
            _cmp = PUI.V("cmp");
            _cmpHost.Add(_cmp);

            // ligne de contexte : objets sélectionnés dans Unity (« Clear »), scène du terrain
            _selLine = PUI.V("sel", "sel-line");
            _selLine.style.flexDirection = FlexDirection.Row;
            _selIcon = new PIcon("unity", 14);
            _selLine.Add(_selIcon);
            _selMain = PUI.V("sel-main");
            _selMain.style.flexDirection = FlexDirection.Row;
            _selLine.Add(_selMain);
            _selRight = PUI.T("", "sel-r");
            _selRight.pickingMode = PickingMode.Position;
            PUI.Click(_selRight, () => { if (_selRightClears) Selection.objects = new UnityEngine.Object[0]; });
            _selLine.Add(_selRight);
            _cmp.Add(_selLine);

            // description (types écrits par l'IA)
            _txBox = PUI.V("tx", "cmp-sec");
            _tx = new TextField { multiline = true, value = _prompt };
            _tx.RegisterValueChangedCallback(e => { _prompt = e.newValue ?? ""; UpdatePlaceholder(); });
            _txPh = PUI.T("", "tx-ph");
            _txBox.Add(_tx);
            _txBox.Add(_txPh);
            _cmp.Add(_txBox);

            // réglages propres au terrain et au menu : ils remplacent la description
            _terrainPanel = PUI.V("cmp-sec", "panel");
            _cmp.Add(_terrainPanel);
            _menuPanel = PUI.V("cmp-sec", "panel");
            _cmp.Add(_menuPanel);

            // types : cinq visibles, une flèche pour les autres
            _tps = PUI.V("tps", "cmp-sec", "types");
            _tps.style.flexDirection = FlexDirection.Row;
            _tps2 = PUI.V("tps", "tps2", "types");
            _tps2.style.flexDirection = FlexDirection.Row;
            _typeButtons.Clear();
            var typeNames = TypeNames;
            for (int i = 0; i < typeNames.Length; i++)
            {
                int index = i;
                var tp = PUI.V("tp");
                tp.style.flexDirection = FlexDirection.Row;
                tp.Add(new PIcon(TypeIcons[i], 16));
                tp.Add(PUI.T(typeNames[i], "tp-l"));   // masqué par USS : le nom est dans l'infobulle
                PUI.Click(tp, () => { _typeIndex = index; _composerMessage = null; if (index >= PrimaryTypes) _moreTypes = true; RefreshComposer(); }, typeNames[i]);
                if (i == 0 || i == PrimaryTypes) tp.AddToClassList("first");
                _typeButtons.Add(tp);
                (i < PrimaryTypes ? _tps : _tps2).Add(tp);
            }
            _tpsMore = PUI.V("tp", "tp-more");
            _tpsMore.Add(new PIcon("chevron", 15));
            PUI.Click(_tpsMore, () => { _moreTypes = !_moreTypes; RefreshComposer(); }, Loc.T("winComposer.moreTypesMenuMusic"));
            _tps.Add(_tpsMore);
            for (int i = typeNames.Length - PrimaryTypes; i < PrimaryTypes + 1; i++)
            {
                var gap = PUI.V("tp");
                gap.style.visibility = Visibility.Hidden;
                _tps2.Add(gap);
            }
            _cmp.Add(_tps);
            _cmp.Add(_tps2);

            // variantes, style, générer
            var cb = PUI.V("cb");
            cb.style.flexDirection = FlexDirection.Row;
            _stepper = PUI.V("stp");
            _stepper.style.flexDirection = FlexDirection.Row;
            var minus = PUI.T("−", "stp-b");
            minus.pickingMode = PickingMode.Position;
            PUI.Click(minus, () => { _variants = Math.Max(1, _variants - 1); RefreshComposer(); }, Loc.T("winComposer.fewerVariations"));
            _variantsLabel = PUI.T("×1", "stp-v");
            var plus = PUI.T("+", "stp-b");
            plus.pickingMode = PickingMode.Position;
            PUI.Click(plus, () => { _variants = Math.Min(PrefablyPricing.MaxVariants, _variants + 1); RefreshComposer(); }, Loc.T("winComposer.moreVariations"));
            _stepper.Add(minus); _stepper.Add(_variantsLabel); _stepper.Add(plus);
            cb.Add(_stepper);

            _lock = PUI.V("lk", "lk-style", "noimg");
            _lock.style.flexDirection = FlexDirection.Row;
            _lockLabel = PUI.T(Loc.T("winComposer.style"), "lk-t");
            _lock.Add(_lockLabel);
            _lock.Add(new PIcon("lock", 13));
            _lock.tooltip = Loc.T("winComposer.projectsLockedStyleApplied");
            cb.Add(_lock);

            _go = PUI.V("go");
            _go.style.flexDirection = FlexDirection.Row;
            _goLabel = PUI.T(Loc.T("winComposer.generate"), "go-l");
            _goCost = PUI.T("", "go-c");
            _go.Add(_goLabel);
            _go.Add(_goCost);
            PUI.Click(_go, OnGenerate);
            cb.Add(_go);
            _cmp.Add(cb);

            _note = PUI.T("", "cmp-note");
            _cmp.Add(_note);
            BuildTerrainPanel();
            BuildMenuPanel();
            UpdatePlaceholder();
        }

        private void UpdatePlaceholder()
        {
            if (_txPh != null) _txPh.style.display = string.IsNullOrEmpty(_tx.value) ? DisplayStyle.Flex : DisplayStyle.None;
        }

        // ------------------------------------------------------------------ terrain : réglages du moteur
        private TerrainEngine.WorldConfig TerrainConfig()
        {
            if (_terrainConfig != null) return _terrainConfig;
            try
            {
                if (!string.IsNullOrEmpty(_terrainConfigJson))
                    _terrainConfig = TerrainEngine.ConfigResolver.FromJson("{\"fullConfig\":" + _terrainConfigJson + "}");
            }
            catch (Exception) { _terrainConfig = null; }
            if (_terrainConfig == null)
            {
                var info = CurrentProfile();
                _terrainConfig = TerrainEngine.Profiles.Create(info != null ? info.Id : "mountain_island");
                _terrainConfig.Seed = ProceduralTerrainAAA.Editor.TerrainSettingsGUI.RandomSeed();
            }
            return _terrainConfig;
        }

        private void SaveTerrainConfig()
        {
            _terrainConfigJson = TerrainEngine.Json.Write(TerrainEngine.JsonMapper.ToJson(TerrainConfig()));
        }

        private TerrainEngine.Profiles.Info CurrentProfile()
        {
            foreach (var p in TerrainEngine.Profiles.All) if (string.Equals(p.Id, _profileId, StringComparison.OrdinalIgnoreCase)) return p;
            return TerrainEngine.Profiles.All.Count > 0 ? TerrainEngine.Profiles.All[0] : null;
        }

        private void ChooseBiome()
        {
            var menu = new GenericMenu();
            foreach (var p in TerrainEngine.Profiles.All)
            {
                var info = p;
                menu.AddItem(new GUIContent(info.Name), string.Equals(info.Id, _profileId, StringComparison.OrdinalIgnoreCase), () =>
                {
                    // Un autre biome repart de ses propres valeurs, en gardant la seed.
                    int seed = TerrainConfig().Seed;
                    _profileId = info.Id;
                    _terrainConfig = TerrainEngine.Profiles.Create(info.Id);
                    _terrainConfig.Seed = seed;
                    SaveTerrainConfig();
                    BuildTerrainPanel();
                    RefreshComposer();
                });
            }
            menu.ShowAsContext();
        }

        private static string NumberText(ParamInfoView v)
        {
            return v.Integer ? Mathf.RoundToInt(v.Value).ToString(CultureInfo.InvariantCulture) + v.Unit : v.Value.ToString("0.##", CultureInfo.InvariantCulture) + v.Unit;
        }

        private struct ParamInfoView { public bool Integer; public float Value; public string Unit; }

        /// <summary>Une ligne de réglage du moteur (curseur, interrupteur ou choix), lue et écrite dans ParamCatalog.</summary>
        private VisualElement ParamRow(string id)
        {
            var p = TerrainEngine.ParamCatalog.Find(id);
            if (p == null) return null;
            var config = TerrainConfig();
            var row = PUI.V("prow");
            var head = PUI.V("prow-h");
            head.style.flexDirection = FlexDirection.Row;
            var label = PUI.T(p.Label, "prow-l", "nw1");
            label.tooltip = p.Help;
            head.Add(label);
            var current = TerrainEngine.ParamCatalog.Get(config, p);
            if (p.Type == "boolean")
            {
                head.Add(PUI.Switch(current is bool && (bool)current, on =>
                {
                    TerrainEngine.ParamCatalog.Set(TerrainConfig(), p, on);
                    SaveTerrainConfig();
                    RequestTerrainPreview(false);
                }));
                row.Add(head);
                return row;
            }
            if (p.Type == "enum" && p.Options != null)
            {
                row.Add(head);
                var seg = PUI.V("tps", "pseg");
                seg.style.flexDirection = FlexDirection.Row;
                var buttons = new List<VisualElement>();
                string selected = current as string;
                foreach (var option in p.Options)
                {
                    var opt = option;
                    var b = PUI.V("tp");
                    b.style.flexDirection = FlexDirection.Row;
                    b.Add(PUI.T(EnumLabel(opt), "tp-l"));
                    if (buttons.Count == 0) b.AddToClassList("first");
                    PUI.SetClass(b, "on", string.Equals(opt, selected, StringComparison.OrdinalIgnoreCase));
                    PUI.Click(b, () =>
                    {
                        TerrainEngine.ParamCatalog.Set(TerrainConfig(), p, opt);
                        SaveTerrainConfig();
                        RequestTerrainPreview(false);
                        foreach (var other in buttons) PUI.SetClass(other, "on", other == b);
                    });
                    buttons.Add(b);
                    seg.Add(b);
                }
                row.Add(seg);
                return row;
            }
            bool integer = p.Type == "integer";
            float min = float.IsNaN(p.Min) ? 0f : p.Min, max = float.IsNaN(p.Max) ? 1f : p.Max;
            float value = Convert.ToSingle(current, CultureInfo.InvariantCulture);
            string unit = string.IsNullOrEmpty(p.Unit) ? "" : " " + p.Unit;
            var valueLabel = PUI.T(NumberText(new ParamInfoView { Integer = integer, Value = value, Unit = unit }), "prow-v");
            head.Add(valueLabel);
            row.Add(head);
            var slider = new PSlider(min, max, value);
            slider.Changed += raw =>
            {
                float v = integer ? Mathf.Round(raw) : raw;
                TerrainEngine.ParamCatalog.Set(TerrainConfig(), p, v);
                valueLabel.text = NumberText(new ParamInfoView { Integer = integer, Value = v, Unit = unit });
                SaveTerrainConfig();
                RequestTerrainPreview(false);
            };
            row.Add(slider);
            return row;
        }

        private static string EnumLabel(string option)
        {
            switch ((option ?? "").ToLowerInvariant())
            {
                case "low": return "Basse";
                case "medium": return "Moyenne";
                case "ultra": return "Ultra";
                default: return option;
            }
        }

        private int _terrainMode;                 // 0 : générer, 1 : retoucher un terrain déjà généré
        private VisualElement _genBox, _retouchBox;

        private void BuildTerrainPanel()
        {
            _terrainPanel.Clear();
            var modeSeg = PUI.V("tps", "pseg");
            modeSeg.style.flexDirection = FlexDirection.Row;
            modeSeg.style.marginBottom = 10;
            var modeButtons = new List<VisualElement>();
            string[] modeNames = { Loc.T("winComposer.generate"), Loc.T("winComposer.edit") };
            for (int i = 0; i < modeNames.Length; i++)
            {
                int mode = i;
                var b = PUI.V("tp");
                if (i == 0) b.AddToClassList("first");
                b.style.flexDirection = FlexDirection.Row;
                b.Add(new PIcon(i == 0 ? "terrain" : "pencil", 14));
                b.Add(PUI.T(modeNames[i], "tp-l"));
                PUI.SetClass(b, "on", i == _terrainMode);
                PUI.Click(b, () =>
                {
                    _terrainMode = mode;
                    _composerMessage = null;
                    foreach (var other in modeButtons) PUI.SetClass(other, "on", other == b);
                    RefreshComposer();
                });
                modeButtons.Add(b);
                modeSeg.Add(b);
            }
            _terrainPanel.Add(modeSeg);
            _genBox = PUI.V();
            _retouchBox = PUI.V();
            _terrainPanel.Add(_genBox);
            _terrainPanel.Add(_retouchBox);
            BuildRetouchPanel();
            var config = TerrainConfig();
            var info = CurrentProfile();

            // aperçu « terrain final » (petit) + biome + seed
            var top = PUI.V("tpv-top");
            top.style.flexDirection = FlexDirection.Row;
            var tile = PUI.V("tpv");
            _tpvImg = PUI.V("tpv-img");
            tile.Add(_tpvImg);
            _tpvBadge = PUI.T(Loc.T("winComposer.preview"), "tpv-badge");
            tile.Add(_tpvBadge);
            PUI.Click(tile, () => RequestTerrainPreview(true), Loc.T("winComposer.finalTerrainPreviewClick"));
            var expand = PUI.V("tpv-expand");
            expand.Add(new PIcon("collider", 12));
            PUI.Click(expand, OpenTerrainLightbox, Loc.T("winComposer.seePreviewLarger"));
            tile.Add(expand);
            if (_tpvTex != null) _tpvImg.style.backgroundImage = new StyleBackground(Background.FromTexture2D(_tpvTex));
            top.Add(tile);
            var col = PUI.V("tpv-col");
            var biome = PUI.V("lk", "lk-biome", "noimg");
            biome.style.flexDirection = FlexDirection.Row;
            biome.Add(PUI.T(Loc.T("winComposer.biome") + (info != null ? info.Name : "—"), "lk-t"));
            biome.Add(new PIcon("chevron", 12));
            PUI.Click(biome, ChooseBiome, Loc.T("winComposer.chooseBiome"));
            col.Add(biome);
            var seed = PUI.V("lk", "noimg");
            seed.style.flexDirection = FlexDirection.Row;
            var seedText = PUI.T(Loc.T("winComposer.seed", config.Seed), "lk-t");
            seed.Add(seedText);
            seed.Add(new PIcon("refresh", 13));
            PUI.Click(seed, () =>
            {
                TerrainConfig().Seed = ProceduralTerrainAAA.Editor.TerrainSettingsGUI.RandomSeed();
                SaveTerrainConfig();
                seedText.text = Loc.T("winComposer.seed2") + TerrainConfig().Seed;
                RequestTerrainPreview(false);
            }, Loc.T("winComposer.drawAnotherSeed"));
            col.Add(seed);
            top.Add(col);
            _genBox.Add(top);

            var rows = new ScrollView(ScrollViewMode.Vertical);
            rows.AddToClassList("panel-scroll");
            foreach (var id in TerrainMain) { var r = ParamRow(id); if (r != null) rows.Add(r); }

            var more = PUI.V("prow-more");
            more.style.flexDirection = FlexDirection.Row;
            var chev = new PIcon("right", 13);
            more.Add(chev);
            more.Add(PUI.T(Loc.T("winComposer.moreSettings"), "prow-more-t"));
            var extra = PUI.V();
            PUI.Show(extra, _terrainMoreOpen);
            chev.style.rotate = new Rotate(new Angle(_terrainMoreOpen ? 90f : 0f));
            PUI.Click(more, () =>
            {
                _terrainMoreOpen = !_terrainMoreOpen;
                PUI.Show(extra, _terrainMoreOpen);
                chev.style.rotate = new Rotate(new Angle(_terrainMoreOpen ? 90f : 0f));
            });
            rows.Add(more);
            foreach (var id in TerrainMore) { var r = ParamRow(id); if (r != null) extra.Add(r); }
            var seedRow = PUI.V("prow");
            var seedHead = PUI.V("prow-h");
            seedHead.style.flexDirection = FlexDirection.Row;
            seedHead.Add(PUI.T(Loc.T("winComposer.newSeedEachGeneration"), "prow-l", "nw1"));
            seedHead.Add(PUI.Switch(_terrainNewSeed, on => _terrainNewSeed = on));
            seedRow.Add(seedHead);
            extra.Add(seedRow);
            var full = PUI.Btn(Loc.T("winComposer.allSettings"), "external", () => ProceduralTerrainAAA.Editor.WorldGeneratorWindow.Open(), "sm", "prow-full");
            extra.Add(full);
            rows.Add(extra);
            _genBox.Add(rows);
            RequestTerrainPreview(false);
        }

        // ------------------------------------------------------------------ retouche manuelle
        private VisualElement ChoiceChip(string label, bool on, Action click)
        {
            var chip = PUI.V("fc", "kind-chip");
            chip.Add(PUI.T(label, "fc-l"));
            PUI.SetClass(chip, "on", on);
            PUI.Click(chip, click);
            return chip;
        }

        private VisualElement PSliderRow(string label, string valueText, float min, float max, float value, Action<float, TextElement> changed)
        {
            var row = PUI.V("prow");
            var head = PUI.V("prow-h");
            head.style.flexDirection = FlexDirection.Row;
            head.Add(PUI.T(label, "prow-l", "nw1"));
            var v = PUI.T(valueText, "prow-v");
            head.Add(v);
            row.Add(head);
            var slider = new PSlider(min, max, value);
            slider.Changed += raw => changed(raw, v);
            row.Add(slider);
            return row;
        }

        private void BuildRetouchPanel()
        {
            if (_retouchBox == null) return;
            _retouchBox.Clear();
            var world = TerrainRetouch.Selected();
            var cfg = TerrainRetouch.Config(world);
            if (world == null || cfg == null)
            {
                var card = PUI.V("card", "retouch-empty");
                card.Add(PUI.T(world == null ? Loc.T("winComposer.noTerrainSelected") : Loc.T("winComposer.terrainCantEdited"), "empty-t"));
                card.Add(PUI.T(world == null
                    ? Loc.T("winComposer.selectGeneratedTerrainScene")
                    : Loc.T("winComposer.hasNoSavedConfiguration"), "empty-s"));
                var last = TerrainRetouch.LastInScene();
                if (world == null && last != null)
                {
                    var pick = PUI.Btn(Loc.T("winComposer.choose", last.name), "pin", () => { Selection.activeGameObject = last.gameObject; }, "sm");
                    pick.style.marginTop = 10; pick.style.alignSelf = Align.FlexStart;
                    card.Add(pick);
                }
                _retouchBox.Add(card);
                return;
            }

            // outil
            var tools = PUI.V("kinds");
            tools.style.flexDirection = FlexDirection.Row; tools.style.flexWrap = Wrap.Wrap;
            for (int i = 0; i < TerrainRetouch.Tools.Length; i++)
            {
                int index = i;
                tools.Add(ChoiceChip(TerrainRetouch.Tools[i], TerrainRetouch.Tool == i, () => { TerrainRetouch.Tool = index; BuildRetouchPanel(); RefreshComposer(); }));
            }
            _retouchBox.Add(tools);

            if (TerrainRetouch.Tool == 0)
            {
                _retouchBox.Add(PUI.T(Loc.T("winComposer.action"), "cap", "panel-cap"));
                var actions = PUI.V("kinds");
                actions.style.flexDirection = FlexDirection.Row; actions.style.flexWrap = Wrap.Wrap;
                for (int i = 0; i < TerrainRetouch.HeightLabels.Length; i++)
                {
                    int index = i;
                    actions.Add(ChoiceChip(TerrainRetouch.HeightLabels[i], TerrainRetouch.HeightTool == i, () =>
                    {
                        TerrainRetouch.HeightTool = index;
                        // La force change d'unité (mètres, ou 0 à 1) : on repart d'une valeur adaptée.
                        TerrainRetouch.Strength = TerrainRetouch.StrengthInMeters ? 20f : 0.5f;
                        BuildRetouchPanel();
                    }));
                }
                _retouchBox.Add(actions);
                bool meters = TerrainRetouch.StrengthInMeters;
                float minS = meters ? 0.5f : 0.05f, maxS = meters ? 400f : 1f;
                _retouchBox.Add(PSliderRow(meters ? Loc.T("winComposer.strength") : Loc.T("winComposer.strength"), (meters ? Mathf.Round(TerrainRetouch.Strength) + " m" : TerrainRetouch.Strength.ToString("0.##", CultureInfo.InvariantCulture)),
                    minS, maxS, Mathf.Clamp(TerrainRetouch.Strength, minS, maxS), (raw, label) =>
                    {
                        TerrainRetouch.Strength = raw;
                        label.text = meters ? Mathf.Round(raw) + " m" : raw.ToString("0.##", CultureInfo.InvariantCulture);
                    }));
            }
            else if (TerrainRetouch.Tool == 1 || TerrainRetouch.Tool == 2)
            {
                bool biome = TerrainRetouch.Tool == 1;
                var ids = biome ? TerrainRetouch.BiomeIds() : TerrainRetouch.MaterialIds();
                int current = Mathf.Clamp(biome ? TerrainRetouch.BiomeChoice : TerrainRetouch.MaterialChoice, 0, Math.Max(0, ids.Length - 1));
                _retouchBox.Add(PUI.T(biome ? Loc.T("winComposer.biomePaint") : Loc.T("winComposer.materialPaint"), "cap", "panel-cap"));
                var pick = PUI.V("lk", "noimg");
                pick.style.flexDirection = FlexDirection.Row; pick.style.alignSelf = Align.FlexStart;
                pick.Add(PUI.T(ids.Length > 0 ? ids[current] : "—", "lk-t"));
                pick.Add(new PIcon("chevron", 12));
                PUI.Click(pick, () =>
                {
                    var menu = new GenericMenu();
                    for (int i = 0; i < ids.Length; i++)
                    {
                        int index = i;
                        menu.AddItem(new GUIContent(ids[i]), i == current, () =>
                        {
                            if (biome) TerrainRetouch.BiomeChoice = index; else TerrainRetouch.MaterialChoice = index;
                            BuildRetouchPanel();
                        });
                    }
                    menu.ShowAsContext();
                }, biome ? Loc.T("winComposer.chooseBiome") : Loc.T("winComposer.chooseMaterial"));
                _retouchBox.Add(pick);
            }
            else if (TerrainRetouch.Tool == 3)
            {
                _retouchBox.Add(PUI.T(Loc.T("winComposer.maskName"), "cap", "panel-cap"));
                var field = new TextField { value = TerrainRetouch.MaskName };
                field.AddToClassList("tech-field");
                field.RegisterValueChangedCallback(e => TerrainRetouch.MaskName = e.newValue);
                _retouchBox.Add(field);
            }
            else
            {
                _retouchBox.Add(PSliderRow(Loc.T("winComposer.riverWidth"), Mathf.Round(TerrainRetouch.RiverWidth) + " m", 2f, 80f, TerrainRetouch.RiverWidth, (raw, label) =>
                {
                    TerrainRetouch.RiverWidth = raw;
                    label.text = Mathf.Round(raw) + " m";
                }));
                var riverRow = PUI.V();
                riverRow.style.flexDirection = FlexDirection.Row; riverRow.style.marginTop = 10;
                var finish = PUI.Btn(Loc.T("winComposer.finishRiver"), null, TerrainRetouch.FinishRiver, "sm", TerrainRetouch.RiverPointCount < 2 ? "dis" : null);
                var cancel = PUI.Btn(Loc.T("winComposer.cancelStroke"), null, TerrainRetouch.CancelRiver, "sm");
                cancel.style.marginLeft = 6;
                riverRow.Add(finish); riverRow.Add(cancel);
                _retouchBox.Add(riverRow);
                _retouchBox.Add(PUI.T(TerrainRetouch.RiverPointCount + " point" + (TerrainRetouch.RiverPointCount > 1 ? "s" : "") + Loc.T("winComposer.placed") + (TerrainRetouch.RiverPointCount > 1 ? "s" : "") + Loc.T("winComposer.clickSceneUpstreamDownstream"), "rowkk-s"));
            }

            if (TerrainRetouch.Tool != 4)
                _retouchBox.Add(PSliderRow(Loc.T("winComposer.brushRadius"), Mathf.Round(TerrainRetouch.Radius) + " m", 5f, 1500f, Mathf.Clamp(TerrainRetouch.Radius, 5f, 1500f), (raw, label) =>
                {
                    TerrainRetouch.Radius = raw;
                    label.text = Mathf.Round(raw) + " m";
                }));

            _retouchBox.Add(PUI.T(TerrainRetouch.Tool == 4
                ? Loc.T("winComposer.clickSceneViewPlace")
                : Loc.T("winComposer.holdLeftClickScene"), "rowkk-s", "retouch-hint"));

            var info = PUI.V("retouch-info");
            info.style.flexDirection = FlexDirection.Row;
            info.Add(PUI.T(world.name + " · " + TerrainRetouch.EditCount(world) + " retouche" + (TerrainRetouch.EditCount(world) > 1 ? "s" : ""), "prow-l", "nw1"));
            var clear = PUI.T(Loc.T("winComposer.clear"), "prow-more-t");
            clear.pickingMode = PickingMode.Position;
            PUI.Click(clear, () =>
            {
                if (EditorUtility.DisplayDialog(Loc.T("winComposer.clearEdits"), Loc.T("winComposer.deleteAllManualEdits"), Loc.T("winComposer.clear"), Loc.T("winComposer.cancel")))
                    TerrainRetouch.ClearEdits(world);
            });
            clear.style.marginLeft = 10;
            info.Add(clear);
            _retouchBox.Add(info);
            _retouchBox.Add(PUI.T(TerrainRetouch.Counts(world), "rowkk-s"));
        }

        private void UpdateTerrainRetouch()
        {
            bool retouch = _built && CurrentType == GenType.Terrain && _terrainMode == 1;
            TerrainRetouch.SetActive(retouch && TerrainRetouch.Selected() != null);
            if (_genBox != null) PUI.Show(_genBox, _terrainMode == 0);
            if (_retouchBox != null) PUI.Show(_retouchBox, _terrainMode == 1);
        }

        private void RegenerateRetouched()
        {
            var world = TerrainRetouch.Selected();
            if (world == null) { _composerMessage = Loc.T("winComposer.firstSelectGeneratedTerrain"); _composerMessageErr = true; RefreshComposer(); return; }
            _composerMessage = Loc.T("winComposer.updatingTerrain");
            _composerMessageErr = false;
            RefreshComposer();
            TerrainRetouch.Regenerate(world, (ok, message) =>
            {
                _composerMessage = message;
                _composerMessageErr = !ok;
                PrefablyConnection.AddLog(ok ? "[SUCCESS] " + message : "[ERROR] " + message);
                if (_built) { BuildRetouchPanel(); RefreshComposer(); }
            });
        }

        // ------------------------------------------------------------------ aperçu « terrain final »
        private VisualElement _tpvImg;
        private TextElement _tpvBadge;
        private Texture2D _tpvTex;
        private bool _tpvBusy;

        /// <summary>
        /// Recalcule en petit le « terrain final » (vue « final » du moteur) avec les réglages courants : qualité basse,
        /// en arrière-plan, après une courte pause pour ne pas relancer le calcul à chaque pas d'un curseur.
        /// </summary>
        private void RequestTerrainPreview(bool now)
        {
            _tpvDueAt = EditorApplication.timeSinceStartup + (now ? 0.0 : 0.5);
        }

        private double _tpvDueAt = -1;

        /// <summary>Appelé par la fenêtre toutes les 150 ms : lance le calcul quand la pause est écoulée.</summary>
        private void TerrainPreviewTick()
        {
            if (_tpvDueAt < 0 || EditorApplication.timeSinceStartup < _tpvDueAt) return;
            if (!_built || CurrentType != GenType.Terrain) return;
            _tpvDueAt = -1;
            RunTerrainPreview();
        }

        private void RunTerrainPreview()
        {
            if (!_built || CurrentType != GenType.Terrain) return;
            if (_tpvBusy || ProceduralTerrainAAA.Editor.TerrainSession.Busy) { RequestTerrainPreview(false); return; }
            _tpvBusy = true;
            if (_tpvBadge != null) _tpvBadge.text = "calcul…";
            RenderTerrainPreview(257, tex =>
            {
                _tpvBusy = false;
                if (tex == null) { if (_tpvBadge != null) _tpvBadge.text = "indisponible"; return; }
                if (_tpvTex != null) DestroyImmediate(_tpvTex);
                _tpvTex = tex;
                if (_tpvImg != null) _tpvImg.style.backgroundImage = new StyleBackground(Background.FromTexture2D(tex));
                if (_tpvBadge != null) _tpvBadge.text = Loc.T("winComposer.preview");
            });
        }

        /// <summary>Calcule la vue « terrain final » des réglages courants (qualité basse, grille <paramref name="resolution"/>) ; null si impossible.</summary>
        private void RenderTerrainPreview(int resolution, Action<Texture2D> done)
        {
            TerrainEngine.WorldConfig config;
            try
            {
                SaveTerrainConfig();
                config = TerrainEngine.ConfigResolver.FromJson("{\"fullConfig\":" + _terrainConfigJson + "}");
                config.Output.Quality = TerrainEngine.Quality.Low;
                config.Output.Resolution = resolution;
                config.Output.Tiles = 1;
            }
            catch (Exception) { done(null); return; }
            ProceduralTerrainAAA.Editor.TerrainSession.Generate(config, null, (world, error) =>
            {
                if (!_built || world == null || error != null) { done(null); return; }
                try { done(ProceduralTerrainAAA.Editor.TerrainSession.ToTexture(TerrainEngine.Views.Render(world, "final"))); }
                catch (Exception) { done(null); }
            }, false);
        }

        // ------------------------------------------------------------------ aperçu en grand
        private VisualElement _lightbox;
        private Texture2D _tpvBig;

        private void CloseTerrainLightbox()
        {
            if (_lightbox != null) { _lightbox.RemoveFromHierarchy(); _lightbox = null; }
            if (_tpvBig != null) { DestroyImmediate(_tpvBig); _tpvBig = null; }
        }

        /// <summary>Affiche l'aperçu en grand par-dessus le panneau, puis le recalcule plus fin (grille 513) en arrière-plan.</summary>
        private void OpenTerrainLightbox()
        {
            if (_lightbox != null || _pp == null) return;
            var box = PUI.V("lightbox");
            _lightbox = box;
            var head = PUI.V("lightbox-head");
            head.style.flexDirection = FlexDirection.Row;
            head.Add(PUI.T(Loc.T("winComposer.finalTerrain"), "lightbox-t"));
            head.Add(PUI.V("sh-sp"));
            head.Add(PUI.Ib("close", CloseTerrainLightbox, Loc.T("winComposer.close"), false, "sub"));
            box.Add(head);
            float side = Mathf.Max(120f, Mathf.Min(PanelW - 32f, PanelH - 130f));
            var img = PUI.V("lightbox-img");
            img.style.width = side; img.style.height = side;
            if (_tpvTex != null) img.style.backgroundImage = new StyleBackground(Background.FromTexture2D(_tpvTex));
            box.Add(img);
            var cap = PUI.T(Loc.T("winComposer.seedPreviewLowQuality", TerrainConfig().Seed), "lightbox-cap");
            box.Add(cap);
            PUI.Click(box, CloseTerrainLightbox);
            box.RegisterCallback<KeyDownEvent>(e => { if (e.keyCode == KeyCode.Escape) CloseTerrainLightbox(); });
            _pp.Add(box);
            box.Focus();
            // Suit l'aperçu (peut ne pas être prêt), puis calcule une version plus fine (grille 513) quand le moteur est libre.
            bool bigRequested = false;
            cap.text = Loc.T("winComposer.computingPreview");
            box.schedule.Execute(() =>
            {
                if (_lightbox != box) return;
                if (_tpvBig == null && _tpvTex != null && img.resolvedStyle.backgroundImage.texture == null)
                    img.style.backgroundImage = new StyleBackground(Background.FromTexture2D(_tpvTex));
                if (!bigRequested && _tpvTex != null && !_tpvBusy && !ProceduralTerrainAAA.Editor.TerrainSession.Busy)
                {
                    bigRequested = true;
                    cap.text = Loc.T("winComposer.computingFinerVersion");
                    RenderTerrainPreview(513, tex =>
                    {
                        string note = Loc.T("winComposer.seedPreviewLowQuality", TerrainConfig().Seed);
                        if (_lightbox != box) { if (tex != null) DestroyImmediate(tex); return; }
                        if (tex != null) { _tpvBig = tex; img.style.backgroundImage = new StyleBackground(Background.FromTexture2D(tex)); }
                        cap.text = note;
                    });
                }
            }).Every(300);
        }

        // ------------------------------------------------------------------ menu : modèles de départ
        private void BuildMenuPanel()
        {
            _menuPanel.Clear();
            // départ : modèle gratuit ou menu écrit par l'IA
            var source = PUI.V("tps", "pseg");
            source.style.flexDirection = FlexDirection.Row;
            var bTemplate = PUI.V("tp", "first");
            bTemplate.style.flexDirection = FlexDirection.Row;
            bTemplate.Add(PUI.T(Loc.T("winComposer.templateFree"), "tp-l"));
            var bAi = PUI.V("tp");
            bAi.style.flexDirection = FlexDirection.Row;
            bAi.Add(PUI.T(Loc.T("winComposer.writtenAi") + PrefablyFormat.Credits(_pricing.CostOf(GenType.Menu, 1)), "tp-l"));
            PUI.SetClass(bTemplate, "on", _menuSource == "template");
            PUI.SetClass(bAi, "on", _menuSource == "ai");
            PUI.Click(bTemplate, () => { _menuSource = "template"; _composerMessage = null; BuildMenuPanel(); RefreshComposer(); });
            PUI.Click(bAi, () => { _menuSource = "ai"; _composerMessage = null; BuildMenuPanel(); RefreshComposer(); });
            source.Add(bTemplate); source.Add(bAi);
            _menuPanel.Add(source);

            _menuPanel.Add(PUI.T(_menuSource == "template" ? "MODÈLES DE DÉPART" : "GENRE", "cap", "panel-cap"));
            var kinds = PUI.V("kinds");
            kinds.style.flexDirection = FlexDirection.Row;
            kinds.style.flexWrap = Wrap.Wrap;
            foreach (var k in MenuKinds)
            {
                var id = k[0];
                var chip = PUI.V("fc", "kind-chip");
                chip.Add(new PIcon("menu", 13));
                chip.Add(PUI.T(k[1], "fc-l"));
                PUI.SetClass(chip, "on", id == _menuKind);
                PUI.Click(chip, () => { _menuKind = id; BuildMenuPanel(); RefreshComposer(); });
                kinds.Add(chip);
            }
            _menuPanel.Add(kinds);

            _menuPanel.Add(PUI.T(Loc.T("winComposer.resolution"), "cap", "panel-cap"));
            var sizes = PUI.V();
            sizes.style.flexDirection = FlexDirection.Row;
            foreach (var r in MenuResolutions)
            {
                var res = r[0];
                var chip = PUI.V("fc");
                chip.Add(PUI.T(r[1], "fc-l"));
                PUI.SetClass(chip, "on", res == _menuResolution);
                PUI.Click(chip, () => { _menuResolution = res; BuildMenuPanel(); });
                sizes.Add(chip);
            }
            _menuPanel.Add(sizes);
        }

        // ------------------------------------------------------------------ état
        private void RefreshComposer()
        {
            if (!_built || _cmpHost == null) return;
            var type = CurrentType;
            bool terrain = type == GenType.Terrain;
            bool menu = type == GenType.Menu;
            bool template = MenuIsTemplate;
            var sel = SceneSelection();

            // ligne de sélection
            // Proposition C : pas de ligne quand rien n'est sélectionné (maquette PluginC1) ;
            // « 3 objects selected in Unity · Clear » avec une sélection (PluginC2) ; la scène visée pour le terrain.
            _selMain.Clear();
            _selRight.text = "";
            _selRightClears = false;
            bool retouch = terrain && _terrainMode == 1;
            bool showSel = true;
            if (retouch)
            {
                var target = TerrainRetouch.Selected();
                _selIcon.Set("pencil");
                _selMain.Add(PUI.T(Loc.T("winComposer.edit2"), "sel-t"));
                _selMain.Add(PUI.T(target != null ? target.name : Loc.T("winComposer.noTerrainSelected2"), "sel-b", "nw1"));
            }
            else if (terrain)
            {
                _selIcon.Set("terrain");
                _selMain.Add(PUI.T(Loc.T("winComposer.appliedOpenScene"), "sel-t"));
                _selMain.Add(PUI.T(SceneLabel(), "sel-b", "nw1"));
            }
            else if (sel.Count == 0)
            {
                showSel = false;
            }
            else
            {
                _selIcon.Set("unity");
                _selMain.Add(PUI.T(ObjectsCount(sel.Count), "sel-b"));
                _selMain.Add(PUI.T(Loc.T("pc.selectedInUnity"), "sel-t", "nw1"));
                _selRight.text = Loc.T("winMain.clear");
                _selRightClears = true;
            }
            PUI.Show(_selLine, showSel);

            // types : les cinq premiers, les autres derrière la flèche
            if (_typeIndex >= PrimaryTypes) _moreTypes = true;
            for (int i = 0; i < _typeButtons.Count; i++) PUI.SetClass(_typeButtons[i], "on", i == _typeIndex);
            PUI.Show(_tps2, _moreTypes);
            _tpsMore.Q<PIcon>().style.rotate = new Rotate(new Angle(_moreTypes ? 180f : 0f));
            PUI.SetClass(_tpsMore, "on", _moreTypes && _typeIndex >= PrimaryTypes);

            // ce que le type montre à la place de la description
            PUI.Show(_txBox, !terrain && !template);
            PUI.Show(_terrainPanel, terrain);
            if (terrain && _terrainMode == 1) BuildRetouchPanel();
            UpdateTerrainRetouch();
            if (terrain && _terrainMode == 0 && _tpvTex == null && !_tpvBusy && _tpvDueAt < 0) RequestTerrainPreview(false);
            PUI.Show(_menuPanel, menu);
            _txPh.text = Placeholders[_typeIndex];
            UpdatePlaceholder();

            // variantes / style
            bool aiType = !terrain && !menu;
            PUI.Show(_stepper, aiType);
            if (menu) _variants = 1;
            _variantsLabel.text = "×" + _variants;
            var style = _account != null ? _account.styleName : null;
            PUI.Show(_lock, (aiType || (menu && !template)) && !string.IsNullOrEmpty(style));
            if (!string.IsNullOrEmpty(style)) _lockLabel.text = Loc.T("winComposer.style2", style);

            // bouton principal et coût réel
            int cost = _pricing.CostOf(type, _variants, template, (_prompt ?? "").Length);
            int credits = _account != null ? _account.credits : -1;
            bool free = terrain || template;
            bool short_ = !free && credits >= 0 && cost > credits;
            string label;
            if (retouch) label = Loc.T("winComposer.updateTerrain");
            else if (terrain) label = Loc.T("winComposer.generateTerrain");
            else if (template) label = Loc.T("winComposer.createApp");
            else if (menu) label = Loc.T("winComposer.generateMenu");
            else if (sel.Count > 0 && GenerateForKeys[_typeIndex] != null) label = Loc.T(GenerateForKeys[_typeIndex]);
            else label = Loc.T("winComposer.generate");
            if (short_) { _goLabel.text = Loc.T("winComposer.reload"); _goCost.text = Loc.T("winComposer.missing", PrefablyFormat.Credits(cost - credits)); }
            else { _goLabel.text = label; _goCost.text = free ? Loc.T("winComposer.free") : PrefablyFormat.Credits(cost); }
            PUI.SetClass(_go, "dis", short_);

            // note
            string note; string noteClass = null;
            if (!string.IsNullOrEmpty(_composerMessage)) { note = _composerMessage; noteClass = _composerMessageErr ? "err" : "ok"; }
            else if (retouch) note = Loc.T("winComposer.eachEditKeptTerrain");
            else if (terrain) note = Loc.T("winComposer.computedUnityNoCredit");
            else if (template) note = Loc.T("winComposer.modelCreatedPrefablyFree");
            else if (type == GenType.Music || type == GenType.Sound || type == GenType.Voice) note = Loc.T("winComposer.durationLoopVoiceSet");
            else if (short_) note = Loc.T("winComposer.notEnoughBalanceTop");
            else note = "";
            _note.text = note;
            PUI.Show(_note, note.Length > 0);
            PUI.SetClass(_note, "err", noteClass == "err");
            PUI.SetClass(_note, "ok", noteClass == "ok");
            ApplyGeometryDependents();
        }

        // ------------------------------------------------------------------ générer
        private void OnGenerate()
        {
            var type = CurrentType;
            if (type == GenType.Terrain) { if (_terrainMode == 1) RegenerateRetouched(); else GenerateTerrain(); return; }
            bool template = MenuIsTemplate;
            int cost = _pricing.CostOf(type, _variants, template, (_prompt ?? "").Length);
            int credits = _account != null ? _account.credits : -1;
            if (!template && credits >= 0 && cost > credits) { OpenWeb("/#/credits/facturation"); return; }
            var prompt = (_prompt ?? "").Trim();
            if (prompt.Length == 0 && !template)
            {
                var sel = SceneSelection();
                prompt = sel.Count > 0 ? sel[0].name : "";
            }
            if (prompt.Length == 0 && !template)
            {
                _composerMessage = type == GenType.Voice ? Loc.T("winComposer.writeLineSpeak2") : Loc.T("winComposer.describeWhatWantGenerate2");
                _composerMessageErr = true;
                RefreshComposer();
                return;
            }
            OpenAtelierFor(type, _variants, prompt, type == GenType.Menu ? "&kind=" + _menuKind + "&source=" + _menuSource : null);
        }

        /// <summary>
        /// Les générations se lancent dans Prefably (style verrouillé, coût affiché, remboursement en cas d'échec) : le bouton
        /// ouvre l'Atelier avec le type, la description et, pour un menu, le modèle ; la carte « En cours » attend la livraison.
        /// </summary>
        private void OpenAtelierFor(GenType type, int variants, string prompt, string extraQuery = null)
        {
            var baseUrl = (PrefablyConnection.BackendUrl ?? "").TrimEnd('/');
            if (string.IsNullOrEmpty(baseUrl))
            {
                _composerMessage = Loc.T("winComposer.prefablyAddressUnknownSee");
                _composerMessageErr = true;
                RefreshComposer();
                return;
            }
            var query = "type=" + TypeIds[(int)type] + "&count=" + variants;
            if (!string.IsNullOrEmpty(prompt)) query += "&prompt=" + Uri.EscapeDataString(prompt);
            if (!string.IsNullOrEmpty(extraQuery)) query += extraQuery;
            AppLauncher.Open(baseUrl, "/#/?" + query);

            var baseline = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in _arrivals) if (!string.IsNullOrEmpty(a.Path)) baseline.Add(a.Path);
            bool template = type == GenType.Menu && extraQuery != null && extraQuery.Contains("source=template");
            string what = type == GenType.Menu ? KindLabelOf(extraQuery) : Shorten(prompt, 32);
            _runs.Add(new RunInfo
            {
                Title = what + " · " + variants + (variants > 1 ? " variantes" : " variante"),
                Type = type,
                Total = variants,
                Cost = _pricing.CostOf(type, variants, template, (prompt ?? "").Length),
                Start = DateTime.Now,
                Baseline = baseline
            });
            _composerMessage = Loc.T("winComposer.prefablysStudioOpenBrowser");
            _composerMessageErr = false;
            if (_detailPath != null) BackToList(); else RefreshAll();
        }

        private static string KindLabelOf(string extraQuery)
        {
            foreach (var k in MenuKinds) if (extraQuery != null && extraQuery.Contains("kind=" + k[0] + "&")) return k[1];
            return "Menu";
        }

        // ------------------------------------------------------------------ terrain (calculé dans Unity, gratuit)
        private void GenerateTerrain()
        {
            var config = TerrainConfig();
            if (_terrainNewSeed) config.Seed = ProceduralTerrainAAA.Editor.TerrainSettingsGUI.RandomSeed();
            SaveTerrainConfig();
            var seed = config.Seed;
            var name = "Terrain_" + seed;
            var quality = config.Output.Quality.ToString().ToLowerInvariant();
            var payload = TerrainEngine.Json.Write(new Dictionary<string, object>
            {
                { "fullConfig", TerrainEngine.JsonMapper.ToJson(config) },
                { "target", "new" },
                { "terrainName", name }
            });
            var command = new UnityCommand { id = "local-" + Guid.NewGuid().ToString("N"), type = "generate_terrain_aaa", payloadJson = payload };
            _composerMessage = Loc.T("winComposer.generatingTerrain");
            _composerMessageErr = false;
            RefreshComposer();
            ProceduralTerrainAAACommandHandler.HandleGenerate(command, (cmd, success, message) =>
            {
                if (success) ArrivalStore.AddTerrain(name, SceneManager.GetActiveScene().name, seed);
                _composerMessage = success ? Loc.T("winComposer.terrainAddedOpenScene", name, seed, quality) : Loc.T("winComposer.terrainFailed", message);
                _composerMessageErr = !success;
                PrefablyConnection.AddLog(success ? Loc.T("winComposer.successTerrainGenerated") + name : "[ERROR] Terrain : " + message);
                if (_built)
                {
                    BuildTerrainPanel();
                    _arrivals = Arrivals.Load();
                    RefreshAll();
                }
            });
        }
    }
}
