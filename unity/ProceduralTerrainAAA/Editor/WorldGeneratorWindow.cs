using Prefably;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using TerrainEngine;
using UnityEditor;
using UnityEngine;

namespace ProceduralTerrainAAA.Editor
{
    /// <summary>
    /// Fenêtre du générateur de mondes (Window > Prefably > Générateur de mondes).
    ///   Simple   : un profil, la seed, la qualité (Low, Medium, Ultra), la résolution, les options d'eau et quelques curseurs.
    ///   Avancé   : tous les paramètres du catalogue, rangés par catégorie, plus les listes (régions, couches de bruit,
    ///              filtres, modificateurs par masque).
    ///   Aperçu   : rendu rapide avec choix de la vue (terrain, biomes, humidité, réseau hydrographique…), statistiques
    ///              et diagnostics.
    ///   Pinceaux : sculpture, peinture de biomes, de matériaux et de masques, tracé de rivières, directement dans la scène.
    /// L'interface est entièrement construite à partir du catalogue du moteur : un paramètre ajouté au moteur apparaît ici
    /// sans toucher à ce fichier.
    /// </summary>
    public class WorldGeneratorWindow : EditorWindow
    {
        private static readonly string[] Tabs = { "Simple", "Avancé", "Pinceaux" };
        private static readonly string[] HeightTools = { "raise", "lower", "smooth", "flatten", "mountain", "valley", "erode" };
        private static readonly string[] HeightToolLabels = { "Élever", "Abaisser", "Lisser", "Aplanir", "Montagne", "Vallée", "Éroder" };
        /// <summary>Résolution de l'aperçu : la qualité choisie est conservée, sur une grille réduite pour rester instantané.</summary>
        public const int PreviewResolution = 257;

        private static readonly string[] BrushModes = { "Sculpter", "Peindre un biome", "Peindre un matériau", "Peindre un masque", "Tracer une rivière" };

        [SerializeField] private string _configJson;
        [SerializeField] private int _tab;
        [SerializeField] private int _view;
        [SerializeField] private string _terrainName = "Monde";
        [SerializeField] private bool _autoPreview = true;
        [SerializeField] private int _brushMode, _heightTool, _biomeChoice, _materialChoice;
        [SerializeField] private float _brushRadius = 120f, _brushStrength = 20f, _riverWidth = 12f;
        [SerializeField] private string _maskName = "masque";

        private WorldConfig _config;
        private TerrainEngine.World _preview;
        private Texture2D _previewTexture;
        private Vector2 _scroll;
        private readonly Dictionary<string, bool> _foldouts = new Dictionary<string, bool>();
        private bool _dirty, _painting;
        private double _dirtyAt;
        private string _status = "";
        private bool _statusError;
        private readonly List<float> _riverPoints = new List<float>();
        private readonly List<Terrain> _touched = new List<Terrain>();

        [MenuItem("Window/Prefably/Générateur de mondes")]
        public static void Open()
        {
            var window = GetWindow<WorldGeneratorWindow>(Loc.T("tWorldGeneratorWindow.worldGenerator"));
            window.minSize = new Vector2(440, 620);
            window.Show();
        }

        private WorldConfig Config
        {
            get
            {
                if (_config != null) return _config;
                _config = string.IsNullOrEmpty(_configJson) ? Profiles.Create("mountain_island") : ConfigResolver.FromJson("{\"fullConfig\":" + _configJson + "}");
                return _config;
            }
        }

        private void Touch()
        {
            _configJson = Json.Write(JsonMapper.ToJson(Config));
            _dirty = true;
            _dirtyAt = EditorApplication.timeSinceStartup;
        }

        private void OnEnable()
        {
            SceneView.duringSceneGui += OnSceneGui;
            EditorApplication.update += Tick;
            _dirty = true;
        }

        private void OnDisable()
        {
            SceneView.duringSceneGui -= OnSceneGui;
            EditorApplication.update -= Tick;
            if (_previewTexture != null) DestroyImmediate(_previewTexture);
        }

        private void Tick()
        {
            // Aperçu automatique, différé d'une demi-seconde après le dernier réglage.
            if (!_dirty || !_autoPreview || TerrainSession.Busy || _painting) return;
            if (EditorApplication.timeSinceStartup - _dirtyAt < 0.5) return;
            RefreshPreview();
        }

        // ------------------------------------------------------------------------------------------ Interface

        private void OnGUI()
        {
            WorldConfig c = Config;
            _tab = GUILayout.Toolbar(_tab, Tabs);
            DrawPreview();
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            EditorGUI.BeginChangeCheck();
            if (_tab == 0) DrawSimple(c);
            else if (_tab == 1) DrawAdvanced(c);
            else DrawBrushes(c);
            if (EditorGUI.EndChangeCheck()) Touch();
            EditorGUILayout.EndScrollView();
            DrawFooter(c);
        }

        private void DrawPreview()
        {
            EditorGUILayout.BeginHorizontal();
            var labels = new string[Views.Names.Length];
            for (int i = 0; i < labels.Length; i++) labels[i] = Views.Labels[Views.Names[i]];
            int view = EditorGUILayout.Popup(_view, labels);
            if (view != _view)
            {
                _view = view;
                RenderView();
            }
            _autoPreview = GUILayout.Toggle(_autoPreview, new GUIContent("Auto", Loc.T("tWorldGeneratorWindow.recomputesPreviewAfterEvery")), "Button", GUILayout.Width(48));
            using (new EditorGUI.DisabledScope(TerrainSession.Busy))
                if (GUILayout.Button(Loc.T("tWorldGeneratorWindow.preview"), GUILayout.Width(64))) RefreshPreview();
            EditorGUILayout.EndHorizontal();

            float side = Mathf.Min(position.width - 12f, 320f);
            Rect rect = GUILayoutUtility.GetRect(side, side, GUILayout.ExpandWidth(false));
            rect.x = (position.width - side) * 0.5f;
            if (_previewTexture != null) GUI.DrawTexture(rect, _previewTexture, ScaleMode.ScaleToFit);
            else EditorGUI.HelpBox(rect, TerrainSession.Busy ? Loc.T("tWorldGeneratorWindow.computingPreview") : Loc.T("tWorldGeneratorWindow.clickPreview"), MessageType.None);

            if (_preview != null)
            {
                EditorGUILayout.LabelField(Exporter.Summary(_preview), EditorStyles.miniLabel);
                foreach (Diagnostic d in _preview.Diagnostics)
                    EditorGUILayout.HelpBox(d.Message, d.Level == Severity.Error ? MessageType.Error : d.Level == Severity.Warning ? MessageType.Warning : MessageType.Info);
            }
        }

        private void DrawSimple(WorldConfig c)
        {
            _config = c = TerrainSettingsGUI.DrawProfile(c, Loc.T("tWorldGeneratorWindow.profile"), true);
            TerrainSettingsGUI.DrawMain(c, _foldouts);
        }

        private void DrawAdvanced(WorldConfig c)
        {
            TerrainSettingsGUI.DrawSeed(c);
            TerrainSettingsGUI.DrawSections(c, null, _foldouts);
            DrawList(Loc.T("tWorldGeneratorWindow.geographicRegions"), c.Regions, typeof(RegionSpec));
            DrawList(Loc.T("tWorldGeneratorWindow.noiseLayers"), c.Noise, typeof(NoiseLayer));
            DrawList(Loc.T("tWorldGeneratorWindow.filters"), c.Filters, typeof(FilterSpec));
            DrawList(Loc.T("tWorldGeneratorWindow.maskModifiers"), c.Modifiers, typeof(Modifier));
            if (Foldout("weights", Loc.T("tWorldGeneratorWindow.biomeWeightsMaterialAmounts")))
            {
                EditorGUILayout.HelpBox(Loc.T("tWorldGeneratorWindow.1Neutral0Forbidden"), MessageType.None);
                DrawWeights(Loc.T("tWorldGeneratorWindow.biomes"), c.Biomes.Weights, BiomeIds(false));
                DrawWeights(Loc.T("tWorldGeneratorWindow.materials"), c.Materials.Amounts, MaterialIds());
            }
        }

        private bool Foldout(string key, string label)
        {
            return TerrainSettingsGUI.Foldout(_foldouts, key, label);
        }

        private static void DrawParam(WorldConfig c, ParamInfo p)
        {
            TerrainSettingsGUI.DrawParam(c, p);
        }

        // ------------------------------------------------------------------------------------------ Listes (par réflexion)

        private void DrawList(string label, IList list, Type itemType)
        {
            if (!Foldout("list." + label, label + " (" + list.Count + ")")) return;
            int remove = -1;
            for (int i = 0; i < list.Count; i++)
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.BeginHorizontal();
                string key = "item." + label + "." + i;
                bool open = Foldout(key, Describe(list[i], i));
                if (GUILayout.Button(Loc.T("tWorldGeneratorWindow.remove"), EditorStyles.miniButton, GUILayout.Width(60))) remove = i;
                EditorGUILayout.EndHorizontal();
                if (open) DrawObject(list[i], key);
                EditorGUILayout.EndVertical();
            }
            if (remove >= 0)
            {
                list.RemoveAt(remove);
                GUI.changed = true;
            }
            if (GUILayout.Button(Loc.T("tWorldGeneratorWindow.add")))
            {
                list.Add(Activator.CreateInstance(itemType));
                GUI.changed = true;
            }
        }

        private static string Describe(object item, int index)
        {
            var region = item as RegionSpec;
            if (region != null) return (string.IsNullOrEmpty(region.Name) ? Loc.T("tWorldGeneratorWindow.region") + (index + 1) : region.Name) + " · " + region.Kind;
            var layer = item as NoiseLayer;
            if (layer != null) return layer.Name + " · " + layer.Fractal + " " + layer.Basis;
            var filter = item as FilterSpec;
            if (filter != null) return filter.Type + " · " + filter.When;
            var modifier = item as Modifier;
            if (modifier != null) return modifier.Target + " × " + modifier.Amount;
            var mask = item as MaskLayer;
            if (mask != null) return mask.Source + " · " + mask.Op;
            return item.GetType().Name + " " + (index + 1);
        }

        /// <summary>Éditeur générique d'un objet de configuration : un champ par membre public.</summary>
        private void DrawObject(object target, string key)
        {
            EditorGUI.indentLevel++;
            foreach (FieldInfo f in target.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                object value = f.GetValue(target);
                var label = new GUIContent(ObjectNames.NicifyVariableName(f.Name));
                Type t = f.FieldType;
                if (t == typeof(float)) f.SetValue(target, EditorGUILayout.FloatField(label, (float)value));
                else if (t == typeof(int)) f.SetValue(target, EditorGUILayout.IntField(label, (int)value));
                else if (t == typeof(bool)) f.SetValue(target, EditorGUILayout.Toggle(label, (bool)value));
                else if (t == typeof(string)) f.SetValue(target, EditorGUILayout.TextField(label, (string)value ?? ""));
                else if (t.IsEnum) f.SetValue(target, EditorGUILayout.EnumPopup(label, (Enum)value));
                else if (t == typeof(MaskStack))
                {
                    var stack = (MaskStack)value;
                    bool has = EditorGUILayout.Toggle(new GUIContent(Loc.T("tWorldGeneratorWindow.limitArea", label.text)), stack != null);
                    if (has && stack == null) { stack = new MaskStack(); f.SetValue(target, stack); }
                    if (!has && stack != null) { stack = null; f.SetValue(target, null); }
                    if (stack != null) DrawList(Loc.T("tWorldGeneratorWindow.maskLayers"), stack.Layers, typeof(MaskLayer));
                }
                else if (t == typeof(Dictionary<string, float>))
                {
                    bool biomes = f.Name == "Biomes";
                    DrawWeights(label.text, (Dictionary<string, float>)value, biomes ? BiomeIds(true) : null);
                }
            }
            EditorGUI.indentLevel--;
        }

        private static string[] BiomeIds(bool withFamilies)
        {
            var ids = new List<string>();
            if (withFamilies) ids.AddRange(new[] { "forest", "grass", "arid", "mountain", "cold", "wet" });
            foreach (BiomeDef d in BiomeLibrary.All) if (!d.Local) ids.Add(d.Id);
            return ids.ToArray();
        }

        private static string[] MaterialIds()
        {
            var ids = new List<string>();
            foreach (MaterialDef d in MaterialLibrary.All) ids.Add(d.Id);
            return ids.ToArray();
        }

        private void DrawWeights(string label, Dictionary<string, float> weights, string[] choices)
        {
            EditorGUILayout.LabelField(label, EditorStyles.boldLabel);
            string remove = null;
            foreach (string key in new List<string>(weights.Keys))
            {
                EditorGUILayout.BeginHorizontal();
                weights[key] = EditorGUILayout.FloatField(key, weights[key]);
                if (GUILayout.Button("×", EditorStyles.miniButton, GUILayout.Width(22))) remove = key;
                EditorGUILayout.EndHorizontal();
            }
            if (remove != null)
            {
                weights.Remove(remove);
                GUI.changed = true;
            }
            EditorGUILayout.BeginHorizontal();
            if (choices != null)
            {
                int pick = EditorGUILayout.Popup(Loc.T("tWorldGeneratorWindow.add"), -1, choices);
                if (pick >= 0 && !weights.ContainsKey(choices[pick])) { weights[choices[pick]] = 1f; GUI.changed = true; }
            }
            else
            {
                string id = EditorGUILayout.DelayedTextField(Loc.T("tWorldGeneratorWindow.addIdentifier"), "");
                if (!string.IsNullOrEmpty(id) && !weights.ContainsKey(id)) { weights[id] = 1f; GUI.changed = true; }
            }
            EditorGUILayout.EndHorizontal();
        }

        // ------------------------------------------------------------------------------------------ Pinceaux

        private void DrawBrushes(WorldConfig c)
        {
            GeneratedWorld target = SelectedWorld();
            if (target == null)
            {
                EditorGUILayout.HelpBox(Loc.T("tWorldGeneratorWindow.selectGeneratedWorldScene"), MessageType.Info);
                return;
            }
            _brushMode = EditorGUILayout.Popup(Loc.T("tWorldGeneratorWindow.tool"), _brushMode, BrushModes);
            if (_brushMode == 0)
            {
                _heightTool = EditorGUILayout.Popup(Loc.T("tWorldGeneratorWindow.action"), _heightTool, HeightToolLabels);
                bool meters = _heightTool != 2 && _heightTool != 3 && _heightTool != 6;
                _brushStrength = meters ? EditorGUILayout.Slider(Loc.T("tWorldGeneratorWindow.strengthM"), _brushStrength, 0.5f, 400f) : EditorGUILayout.Slider(Loc.T("tWorldGeneratorWindow.strength"), Mathf.Clamp01(_brushStrength), 0.05f, 1f);
            }
            else if (_brushMode == 1) _biomeChoice = EditorGUILayout.Popup(Loc.T("tWorldGeneratorWindow.biome"), _biomeChoice, BiomeIds(false));
            else if (_brushMode == 2) _materialChoice = EditorGUILayout.Popup(Loc.T("tWorldGeneratorWindow.material"), _materialChoice, MaterialIds());
            else if (_brushMode == 3) _maskName = EditorGUILayout.TextField(new GUIContent(Loc.T("tWorldGeneratorWindow.maskName"), Loc.T("tWorldGeneratorWindow.reuseMaskLayerPainted")), _maskName);
            else
            {
                _riverWidth = EditorGUILayout.Slider(Loc.T("tWorldGeneratorWindow.widthM"), _riverWidth, 2f, 80f);
                EditorGUILayout.HelpBox(Loc.T("tWorldGeneratorWindow.clickScenePlacePoints") + Loc.T("tWorldGeneratorWindow.placed", _riverPoints.Count / 2), MessageType.None);
                EditorGUILayout.BeginHorizontal();
                using (new EditorGUI.DisabledScope(_riverPoints.Count < 4))
                    if (GUILayout.Button(Loc.T("tWorldGeneratorWindow.finishRiver")))
                    {
                        var river = new ManualRiver { Width = _riverWidth };
                        river.Points.AddRange(_riverPoints);
                        c.Edits.Rivers.Add(river);
                        _riverPoints.Clear();
                        GUI.changed = true;
                    }
                if (GUILayout.Button(Loc.T("tWorldGeneratorWindow.cancelStroke"))) _riverPoints.Clear();
                EditorGUILayout.EndHorizontal();
            }
            if (_brushMode != 4) _brushRadius = EditorGUILayout.Slider(Loc.T("tWorldGeneratorWindow.radiusM"), _brushRadius, 5f, 1500f);
            EditorGUILayout.HelpBox(Loc.T("tWorldGeneratorWindow.holdLeftClickScene"), MessageType.None);

            EditorGUILayout.LabelField(Loc.T("tWorldGeneratorWindow.savedEditsSculptsBiomes", c.Edits.Height.Count, c.Edits.Biomes.Count, c.Edits.Materials.Count, c.Edits.Masks.Count, c.Edits.Rivers.Count), EditorStyles.wordWrappedMiniLabel);
            if (GUILayout.Button(Loc.T("tWorldGeneratorWindow.clearAllEdits")) && EditorUtility.DisplayDialog(Loc.T("tWorldGeneratorWindow.clearEdits"), Loc.T("tWorldGeneratorWindow.deleteAllManualEdits"), Loc.T("tWorldGeneratorWindow.clear"), Loc.T("tWorldGeneratorWindow.cancel")))
            {
                c.Edits = new EditData();
                GUI.changed = true;
            }
        }

        private static GeneratedWorld SelectedWorld()
        {
            GameObject go = Selection.activeGameObject;
            return go == null ? null : go.GetComponentInParent<GeneratedWorld>();
        }

        private void OnSceneGui(SceneView view)
        {
            if (_tab != 2) return;
            GeneratedWorld target = SelectedWorld();
            if (target == null) return;
            Event e = Event.current;
            Ray ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
            Vector3 hit = Vector3.zero;
            bool found = false;
            float best = float.MaxValue;
            foreach (TerrainCollider col in target.GetComponentsInChildren<TerrainCollider>())
            {
                RaycastHit info;
                if (col.Raycast(ray, out info, 100000f) && info.distance < best)
                {
                    best = info.distance;
                    hit = info.point;
                    found = true;
                }
            }
            if (!found) return;

            Handles.color = new Color(1f, 0.85f, 0.2f, 0.9f);
            Handles.DrawWireDisc(hit, Vector3.up, _brushMode == 4 ? _riverWidth * 0.5f : _brushRadius);
            for (int p = 0; p + 3 < _riverPoints.Count; p += 2)
                Handles.DrawLine(target.transform.TransformPoint(new Vector3(_riverPoints[p], 0, _riverPoints[p + 1])) + Vector3.up * hit.y,
                    target.transform.TransformPoint(new Vector3(_riverPoints[p + 2], 0, _riverPoints[p + 3])) + Vector3.up * hit.y);
            view.Repaint();

            int control = GUIUtility.GetControlID(FocusType.Passive);
            bool click = e.type == EventType.MouseDown && e.button == 0 && !e.alt;
            bool drag = e.type == EventType.MouseDrag && e.button == 0 && !e.alt && _painting;
            if (e.type == EventType.Layout) HandleUtility.AddDefaultControl(control);
            if (click || drag)
            {
                Vector3 local = target.transform.InverseTransformPoint(hit);
                if (_brushMode == 4)
                {
                    if (click) { _riverPoints.Add(local.x); _riverPoints.Add(local.z); Repaint(); }
                }
                else
                {
                    _painting = true;
                    AddStroke(target, local.x, local.z);
                }
                e.Use();
            }
            if (e.type == EventType.MouseUp && e.button == 0 && _painting)
            {
                _painting = false;
                foreach (Terrain t in _touched) if (t != null) t.terrainData.SyncHeightmap();
                _touched.Clear();
                Touch();
                Repaint();
            }
        }

        private void AddStroke(GeneratedWorld target, float x, float z)
        {
            WorldConfig c = Config;
            var stroke = new Stroke { X = x, Y = z, Radius = _brushRadius, Hardness = 0.4f };
            switch (_brushMode)
            {
                case 0:
                    stroke.Tool = HeightTools[_heightTool];
                    bool meters = _heightTool != 2 && _heightTool != 3 && _heightTool != 6;
                    // En glissant, chaque pas n'apporte qu'une fraction de la force : le geste reste progressif.
                    stroke.Strength = meters ? _brushStrength * 0.25f : Mathf.Clamp01(_brushStrength) * 0.5f;
                    c.Edits.Height.Add(stroke);
                    ApplyToTerrains(target, stroke);
                    break;
                case 1: stroke.Tool = BiomeIds(false)[_biomeChoice]; stroke.Strength = 1f; stroke.Hardness = 0.8f; c.Edits.Biomes.Add(stroke); break;
                case 2: stroke.Tool = MaterialIds()[_materialChoice]; stroke.Strength = 1f; stroke.Hardness = 0.6f; c.Edits.Materials.Add(stroke); break;
                default: stroke.Tool = string.IsNullOrEmpty(_maskName) ? "masque" : _maskName; stroke.Strength = 1f; c.Edits.Masks.Add(stroke); break;
            }
        }

        /// <summary>Retour visuel immédiat de la sculpture : seules les cellules sous le pinceau sont mises à jour.</summary>
        private void ApplyToTerrains(GeneratedWorld world, Stroke s)
        {
            foreach (Terrain t in world.GetComponentsInChildren<Terrain>())
            {
                TerrainData data = t.terrainData;
                int res = data.heightmapResolution;
                float cell = data.size.x / (res - 1);
                Vector3 origin = world.transform.InverseTransformPoint(t.transform.position);
                float lx = s.X - origin.x, lz = s.Y - origin.z;
                int x0 = Mathf.Max(0, Mathf.FloorToInt((lx - s.Radius) / cell) - 2), x1 = Mathf.Min(res - 1, Mathf.CeilToInt((lx + s.Radius) / cell) + 2);
                int z0 = Mathf.Max(0, Mathf.FloorToInt((lz - s.Radius) / cell) - 2), z1 = Mathf.Min(res - 1, Mathf.CeilToInt((lz + s.Radius) / cell) + 2);
                if (x1 <= x0 || z1 <= z0) continue;
                int w = x1 - x0 + 1, h = z1 - z0 + 1;
                if (!_touched.Contains(t))
                {
                    Undo.RegisterCompleteObjectUndo(data, Loc.T("tWorldGeneratorWindow.sculptTerrain"));
                    _touched.Add(t);
                }
                float[,] heights = data.GetHeights(x0, z0, w, h);
                var field = new Field(w, h);
                float range = data.size.y;
                for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++) field.D[y * w + x] = heights[y, x] * range + world.MinHeight;
                TerrainEngine.Brush.ApplyHeight(field, cell, new Stroke { Tool = s.Tool, X = lx - x0 * cell, Y = lz - z0 * cell, Radius = s.Radius, Strength = s.Strength, Hardness = s.Hardness });
                for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++) heights[y, x] = Mathf.Clamp01((field.D[y * w + x] - world.MinHeight) / range);
                data.SetHeightsDelayLOD(x0, z0, heights);
            }
        }

        // ------------------------------------------------------------------------------------------ Actions

        private void DrawFooter(WorldConfig c)
        {
            GUILayout.Space(4);
            if (!string.IsNullOrEmpty(_status)) EditorGUILayout.HelpBox(_status, _statusError ? MessageType.Error : MessageType.Info);
            _terrainName = EditorGUILayout.TextField(Loc.T("tWorldGeneratorWindow.name"), _terrainName);
            GeneratedWorld selected = SelectedWorld();
            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(TerrainSession.Busy))
            {
                if (GUILayout.Button(Loc.T("tWorldGeneratorWindow.createTerrain"), GUILayout.Height(30))) Build(null);
                using (new EditorGUI.DisabledScope(selected == null))
                {
                    if (GUILayout.Button(new GUIContent(Loc.T("tWorldGeneratorWindow.update"), Loc.T("tWorldGeneratorWindow.regeneratesSelectedWorldCurrent")), GUILayout.Height(30))) Build(selected);
                    if (GUILayout.Button(new GUIContent(Loc.T("tWorldGeneratorWindow.load"), Loc.T("tWorldGeneratorWindow.loadsSettingsEditsSelected")), GUILayout.Height(30), GUILayout.Width(70)))
                    {
                        _configJson = selected.ConfigJson;
                        _config = null;
                        _terrainName = selected.name;
                        Touch();
                    }
                }
            }
            EditorGUILayout.EndHorizontal();
        }

        private void Build(GeneratedWorld replace)
        {
            WorldConfig config = JsonMapper.Clone(Config);
            _status = Loc.T("tWorldGeneratorWindow.generating");
            _statusError = false;
            WorldAssetWriter.GenerateIntoScene(config, null, _terrainName, replace, (result, world, folder, error) =>
            {
                bool cancelled = error is OperationCanceledException;
                _statusError = error != null && !cancelled;
                _status = cancelled ? Loc.T("tWorldGeneratorWindow.generationCanceled") : error != null ? Loc.T("tWorldGeneratorWindow.generationFailed") + error.Message
                    : Loc.T("tWorldGeneratorWindow.terrainCreatedSeedMaps", world.Config.Seed, world.Config.Output.Quality, Exporter.Summary(world), folder);
                if (error != null && !cancelled) Debug.LogException(error);
                Repaint();
            });
        }

        private void RefreshPreview()
        {
            if (TerrainSession.Busy) return;
            _dirty = false;
            // L'aperçu garde la qualité choisie mais se calcule sur une petite grille : il reste quasi instantané.
            WorldConfig config = JsonMapper.Clone(Config);
            config.Output.Resolution = PreviewResolution;
            TerrainSession.Generate(config, null, (world, error) =>
            {
                if (error != null)
                {
                    _status = Loc.T("tWorldGeneratorWindow.previewFailed", error.Message);
                    _statusError = true;
                    Debug.LogException(error);
                }
                else
                {
                    _preview = world;
                    RenderView();
                }
                Repaint();
            }, false);
        }

        private void RenderView()
        {
            // Pendant un calcul, le monde en mémoire est en cours de réécriture : la vue sera rendue à la fin.
            if (_preview == null || TerrainSession.Busy) return;
            if (_previewTexture != null) DestroyImmediate(_previewTexture);
            _previewTexture = TerrainSession.ToTexture(Views.Render(_preview, Views.Names[Mathf.Clamp(_view, 0, Views.Names.Length - 1)]));
        }
    }
}
