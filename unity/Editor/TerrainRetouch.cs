using System;
using System.Collections.Generic;
using ProceduralTerrainAAA;
using ProceduralTerrainAAA.Editor;
using TerrainEngine;
using UnityEditor;
using UnityEngine;

namespace Prefably
{
    /// <summary>
    /// Retouche manuelle d'un terrain généré (panneau Prefably › Terrain › Retoucher). Les mêmes pinceaux que le Générateur de
    /// mondes : sculpter (élever, abaisser, lisser, aplanir, montagne, vallée, éroder), peindre un biome, un matériau ou un masque,
    /// tracer une rivière. La sculpture est visible tout de suite ; chaque retouche est gardée dans la configuration du terrain
    /// (<see cref="GeneratedWorld.ConfigJson"/>) et rejouée à chaque « Mettre à jour », qui régénère le terrain.
    /// </summary>
    public static class TerrainRetouch
    {
        public static readonly string[] Tools = { "Sculpter", "Biome", "Matériau", "Masque", "Rivière" };
        public static readonly string[] HeightIds = { "raise", "lower", "smooth", "flatten", "mountain", "valley", "erode" };
        public static readonly string[] HeightLabels = { "Élever", "Abaisser", "Lisser", "Aplanir", "Montagne", "Vallée", "Éroder" };

        public static int Tool, HeightTool, BiomeChoice, MaterialChoice;
        public static float Radius = 120f, Strength = 20f, RiverWidth = 12f;
        public static string MaskName = "masque";

        /// <summary>Levé quand une retouche est enregistrée ou qu'un tracé change : le panneau se met à jour.</summary>
        public static event Action Changed;

        private static bool _active, _painting;
        private static GeneratedWorld _world;
        private static WorldConfig _config;
        private static readonly List<float> RiverPoints = new List<float>();
        private static readonly List<Terrain> Touched = new List<Terrain>();

        public static int RiverPointCount { get { return RiverPoints.Count / 2; } }

        /// <summary>La force se compte en mètres pour élever, abaisser, montagne et vallée ; sinon de 0 à 1.</summary>
        public static bool StrengthInMeters { get { return Tool == 0 && HeightTool != 2 && HeightTool != 3 && HeightTool != 6; } }

        public static GeneratedWorld Selected()
        {
            var go = Selection.activeGameObject;
            return go == null ? null : go.GetComponentInParent<GeneratedWorld>();
        }

        /// <summary>Le terrain généré le plus récent de la scène ouverte (pour « Choisir le dernier terrain »).</summary>
        public static GeneratedWorld LastInScene()
        {
            GeneratedWorld best = null;
            foreach (var w in UnityApiCompat.FindAll<GeneratedWorld>()) best = w;
            return best;
        }

        public static string[] BiomeIds()
        {
            var ids = new List<string>();
            foreach (BiomeDef d in BiomeLibrary.All) if (!d.Local) ids.Add(d.Id);
            return ids.ToArray();
        }

        public static string[] MaterialIds()
        {
            var ids = new List<string>();
            foreach (MaterialDef d in MaterialLibrary.All) ids.Add(d.Id);
            return ids.ToArray();
        }

        /// <summary>Configuration du terrain, gardée en mémoire pendant la retouche ; null si ce terrain n'en a pas.</summary>
        public static WorldConfig Config(GeneratedWorld world)
        {
            if (world == null) return null;
            if (world == _world && _config != null) return _config;
            if (string.IsNullOrEmpty(world.ConfigJson)) return null;
            try { _config = ConfigResolver.FromJson("{\"fullConfig\":" + world.ConfigJson + "}"); _world = world; }
            catch (Exception) { _config = null; _world = null; }
            return _config;
        }

        public static string Counts(GeneratedWorld world)
        {
            var c = Config(world);
            if (c == null) return "";
            return Loc.T("tTerrainRetouch.sculptsBiomesMaterialsMasks", c.Edits.Height.Count, c.Edits.Biomes.Count, c.Edits.Materials.Count, c.Edits.Masks.Count, c.Edits.Rivers.Count);
        }

        public static int EditCount(GeneratedWorld world)
        {
            var c = Config(world);
            return c == null ? 0 : c.Edits.Height.Count + c.Edits.Biomes.Count + c.Edits.Materials.Count + c.Edits.Masks.Count + c.Edits.Rivers.Count;
        }

        /// <summary>Active ou coupe le pinceau dans la vue Scène.</summary>
        public static void SetActive(bool active)
        {
            if (_active == active) return;
            _active = active;
            SceneView.duringSceneGui -= OnSceneGui;
            if (active) SceneView.duringSceneGui += OnSceneGui;
            else { RiverPoints.Clear(); _painting = false; }
            SceneView.RepaintAll();
        }

        public static void FinishRiver()
        {
            var c = Config(Selected());
            if (c == null || RiverPoints.Count < 4) return;
            var river = new ManualRiver { Width = RiverWidth };
            river.Points.AddRange(RiverPoints);
            c.Edits.Rivers.Add(river);
            RiverPoints.Clear();
            Save();
        }

        public static void CancelRiver()
        {
            RiverPoints.Clear();
            RaiseChanged();
        }

        public static void ClearEdits(GeneratedWorld world)
        {
            var c = Config(world);
            if (c == null) return;
            c.Edits = new EditData();
            RiverPoints.Clear();
            Save();
        }

        private static void Save()
        {
            if (_world != null && _config != null)
            {
                _world.ConfigJson = Json.Write(JsonMapper.ToJson(_config));
                EditorUtility.SetDirty(_world);
            }
            RaiseChanged();
        }

        private static void RaiseChanged() { if (Changed != null) Changed(); }

        /// <summary>Régénère le terrain avec ses retouches (rivières, biomes et matériaux s'adaptent ; relief et érosion ne sont pas recalculés).</summary>
        public static void Regenerate(GeneratedWorld world, Action<bool, string> done)
        {
            var c = Config(world);
            if (c == null) { done(false, Loc.T("tTerrainRetouch.terrainHasNoConfiguration")); return; }
            if (TerrainSession.Busy) { done(false, Loc.T("tTerrainRetouch.terrainComputationAlreadyProgress")); return; }
            var clone = JsonMapper.Clone(c);
            var name = world.name;
            WorldAssetWriter.GenerateIntoScene(clone, null, name, world, (result, built, folder, error) =>
            {
                _world = null; _config = null;
                if (error is OperationCanceledException) { done(false, Loc.T("tTerrainRetouch.generationCanceled")); return; }
                if (error != null) { done(false, Loc.T("tTerrainRetouch.updateFailed", error.Message)); return; }
                done(true, Loc.T("tTerrainRetouch.terrainUpdatedSeed", built.Config.Seed));
            });
        }

        // ------------------------------------------------------------------ pinceau dans la vue Scène
        private static void OnSceneGui(SceneView view)
        {
            var target = Selected();
            if (target == null || Config(target) == null) return;
            Event e = Event.current;
            Ray ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
            Vector3 hit = Vector3.zero;
            bool found = false;
            float best = float.MaxValue;
            foreach (TerrainCollider col in target.GetComponentsInChildren<TerrainCollider>())
            {
                RaycastHit info;
                if (col.Raycast(ray, out info, 100000f) && info.distance < best) { best = info.distance; hit = info.point; found = true; }
            }
            if (!found) return;

            Handles.color = new Color(0.243f, 0.812f, 0.557f, 0.95f);   // l'accent de Prefably
            Handles.DrawWireDisc(hit, Vector3.up, Tool == 4 ? RiverWidth * 0.5f : Radius);
            for (int p = 0; p + 3 < RiverPoints.Count; p += 2)
                Handles.DrawLine(target.transform.TransformPoint(new Vector3(RiverPoints[p], 0, RiverPoints[p + 1])) + Vector3.up * hit.y,
                    target.transform.TransformPoint(new Vector3(RiverPoints[p + 2], 0, RiverPoints[p + 3])) + Vector3.up * hit.y);
            view.Repaint();

            int control = GUIUtility.GetControlID(FocusType.Passive);
            bool click = e.type == EventType.MouseDown && e.button == 0 && !e.alt;
            bool drag = e.type == EventType.MouseDrag && e.button == 0 && !e.alt && _painting;
            if (e.type == EventType.Layout) HandleUtility.AddDefaultControl(control);
            if (click || drag)
            {
                Vector3 local = target.transform.InverseTransformPoint(hit);
                if (Tool == 4)
                {
                    if (click) { RiverPoints.Add(local.x); RiverPoints.Add(local.z); RaiseChanged(); }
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
                foreach (Terrain t in Touched) if (t != null) t.terrainData.SyncHeightmap();
                Touched.Clear();
                Save();
            }
        }

        private static void AddStroke(GeneratedWorld target, float x, float z)
        {
            WorldConfig c = Config(target);
            var stroke = new Stroke { X = x, Y = z, Radius = Radius, Hardness = 0.4f };
            switch (Tool)
            {
                case 0:
                    stroke.Tool = HeightIds[HeightTool];
                    // En glissant, chaque pas n'apporte qu'une fraction de la force : le geste reste progressif.
                    stroke.Strength = StrengthInMeters ? Strength * 0.25f : Mathf.Clamp01(Strength) * 0.5f;
                    c.Edits.Height.Add(stroke);
                    ApplyToTerrains(target, stroke);
                    break;
                case 1: stroke.Tool = BiomeIds()[Mathf.Clamp(BiomeChoice, 0, BiomeIds().Length - 1)]; stroke.Strength = 1f; stroke.Hardness = 0.8f; c.Edits.Biomes.Add(stroke); break;
                case 2: stroke.Tool = MaterialIds()[Mathf.Clamp(MaterialChoice, 0, MaterialIds().Length - 1)]; stroke.Strength = 1f; stroke.Hardness = 0.6f; c.Edits.Materials.Add(stroke); break;
                default: stroke.Tool = string.IsNullOrEmpty(MaskName) ? "masque" : MaskName; stroke.Strength = 1f; c.Edits.Masks.Add(stroke); break;
            }
        }

        /// <summary>Retour visuel immédiat de la sculpture : seules les cellules sous le pinceau sont mises à jour.</summary>
        private static void ApplyToTerrains(GeneratedWorld world, Stroke s)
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
                if (!Touched.Contains(t))
                {
                    Undo.RegisterCompleteObjectUndo(data, Loc.T("tTerrainRetouch.sculptTerrain"));
                    Touched.Add(t);
                }
                float[,] heights = data.GetHeights(x0, z0, w, h);
                var field = new Field(w, h);
                float range = data.size.y;
                for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++) field.D[y * w + x] = heights[y, x] * range + world.MinHeight;
                Brush.ApplyHeight(field, cell, new Stroke { Tool = s.Tool, X = lx - x0 * cell, Y = lz - z0 * cell, Radius = s.Radius, Strength = s.Strength, Hardness = s.Hardness });
                for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++) heights[y, x] = Mathf.Clamp01((field.D[y * w + x] - world.MinHeight) / range);
                data.SetHeightsDelayLOD(x0, z0, heights);
            }
        }
    }
}
