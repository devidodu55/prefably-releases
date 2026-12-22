using Prefably;
using System;
using System.Collections.Generic;
using TerrainEngine;
using UnityEditor;
using UnityEngine;

namespace ProceduralTerrainAAA.Editor
{
    /// <summary>
    /// Réglages de génération dessinés à partir du catalogue du moteur. Partagés par le Générateur de mondes et par la
    /// fenêtre Prefably : les deux affichent les mêmes réglages, avec les mêmes libellés et les mêmes aides.
    /// </summary>
    public static class TerrainSettingsGUI
    {
        public static readonly string[] QualityLabels = { "Low", "Medium", "Ultra" };
        public static readonly string[] QualityHelp =
        {
            Loc.T("tTerrainSettingsGUI.geographicStructureLargeShapes"),
            Loc.T("tTerrainSettingsGUI.detailedTerrainRiverValleys"),
            Loc.T("tTerrainSettingsGUI.fullGeomorphologyErosionComputed")
        };

        /// <summary>Réglages de taille et de profondeur de l'eau, montrés à part (section dépliable).</summary>
        public static readonly string[] WaterShape = { "hydrology.riverWidth", "hydrology.riverDepth", "hydrology.meander", "hydrology.lakeSize", "hydrology.lakeDepth" };

        /// <summary>Choix du profil. Changer de profil repart de sa configuration, en gardant seed, qualité et résolution.</summary>
        public static WorldConfig DrawProfile(WorldConfig c, string label, bool showDescription)
        {
            var ids = new List<string>();
            var names = new List<string>();
            int current = 0;
            foreach (Profiles.Info p in Profiles.All)
            {
                if (p.Id == c.Profile) current = ids.Count;
                ids.Add(p.Id);
                names.Add(p.Name);
            }
            int chosen = EditorGUILayout.Popup(new GUIContent(label, Loc.T("tTerrainSettingsGUI.completeStartingPointMap")), current, names.ToArray());
            if (chosen != current)
            {
                c = Rebase(c, ids[chosen]);
                GUI.changed = true;
            }
            if (showDescription) EditorGUILayout.HelpBox(Profiles.All[chosen].Description, MessageType.None);
            return c;
        }

        /// <summary>Configuration du profil, avec la seed, la qualité et la résolution de <paramref name="c"/>.</summary>
        public static WorldConfig Rebase(WorldConfig c, string profile)
        {
            WorldConfig next = Profiles.Create(profile);
            next.Seed = c.Seed;
            next.Output.Quality = c.Output.Quality;
            next.Output.Resolution = c.Output.Resolution;
            return next;
        }

        public static void Header(string title)
        {
            GUILayout.Space(8);
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
        }

        public static void Place(WorldConfig c, HashSet<string> placed, params string[] ids)
        {
            foreach (string id in ids)
            {
                ParamInfo p = ParamCatalog.Find(id);
                if (p == null) continue;
                DrawParam(c, p);
                placed.Add(id);
            }
        }

        public static void DrawSeed(WorldConfig c)
        {
            EditorGUILayout.BeginHorizontal();
            c.Seed = EditorGUILayout.IntField(new GUIContent(Loc.T("tTerrainSettingsGUI.seed"), Loc.T("tTerrainSettingsGUI.seedDrivesEverythingProcedural")), c.Seed);
            if (GUILayout.Button(new GUIContent(Loc.T("tTerrainSettingsGUI.random"), Loc.T("tTerrainSettingsGUI.drawsNewSeed")), GUILayout.Width(70)))
            {
                c.Seed = RandomSeed();
                GUI.changed = true;
                GUI.FocusControl(null);
            }
            if (GUILayout.Button(new GUIContent(Loc.T("tTerrainSettingsGUI.copy"), Loc.T("tTerrainSettingsGUI.copiesSeedClipboard")), GUILayout.Width(54)))
                EditorGUIUtility.systemCopyBuffer = c.Seed.ToString();
            EditorGUILayout.EndHorizontal();
        }

        public static int RandomSeed()
        {
            return new System.Random().Next(1, 999999999);
        }

        public static void DrawQuality(WorldConfig c)
        {
            int quality = (int)c.Output.Quality;
            int chosen = GUILayout.Toolbar(quality, QualityLabels, GUILayout.Height(24));
            if (chosen != quality) { c.Output.Quality = (Quality)chosen; GUI.changed = true; }
            EditorGUILayout.HelpBox(QualityHelp[chosen], MessageType.None);

            int[] choices = WorldConfig.ResolutionChoices;
            int auto = WorldConfig.AutoResolution(c.Output.Quality, c.Map.Size);
            var labels = new GUIContent[choices.Length];
            int current = 0;
            for (int i = 0; i < choices.Length; i++)
            {
                labels[i] = new GUIContent(choices[i] == 0 ? Loc.T("tTerrainSettingsGUI.automatic", auto, auto) : choices[i] + " × " + choices[i]);
                if (choices[i] == c.Output.Resolution) current = i;
            }
            // Une résolution hors liste (réglée en mode avancé ou par un workflow) est ramenée au choix le plus proche.
            if (c.Output.Resolution > 0 && choices[current] != c.Output.Resolution)
                for (int i = 1; i < choices.Length; i++) if (choices[i] >= c.Output.Resolution) { current = i; break; }
            int picked = EditorGUILayout.Popup(new GUIContent(Loc.T("tTerrainSettingsGUI.resolution"), Loc.T("tTerrainSettingsGUI.numberPointsPerSide")), current, labels);
            if (picked != current) { c.Output.Resolution = choices[picked]; GUI.changed = true; }
            int n = c.SimResolution();
            float cell = c.Map.Size / (n - 1);
            double memoryMb = n * (double)n * 4 * 60 / (1024 * 1024);
            string info = Loc.T("tTerrainSettingsGUI.gridOnePointEvery", n, n) + cell.ToString(cell < 10f ? "0.0" : "0") + Loc.T("tTerrainSettingsGUI.mMemory") + (memoryMb < 1000 ? memoryMb.ToString("0") + " Mo" : (memoryMb / 1024).ToString("0.0") + " Go");
            EditorGUILayout.LabelField(info, EditorStyles.miniLabel);
            if (n >= 4097)
                EditorGUILayout.HelpBox(Loc.T("tTerrainSettingsGUI.40974097NeedsSeveral"), MessageType.Warning);
            else if (cell > 12f && c.Output.Quality != Quality.Low)
                EditorGUILayout.HelpBox(Loc.T("tTerrainSettingsGUI.onePointEvery") + cell.ToString("0") + Loc.T("tTerrainSettingsGUI.mFinestRavinesRock"), MessageType.Info);
        }

        /// <summary>Eau : quantité générale, rivières et lacs activables avec leur quantité.</summary>
        public static void DrawWater(WorldConfig c, HashSet<string> placed)
        {
            HydrologySettings h = c.Hydrology;
            Place(c, placed, "hydrology.waterAmount");
            h.Rivers = EditorGUILayout.ToggleLeft(new GUIContent(Loc.T("tTerrainSettingsGUI.rivers"), Loc.T("tTerrainSettingsGUI.offNoRiverNetwork")), h.Rivers);
            using (new EditorGUI.DisabledScope(!h.Rivers))
            {
                EditorGUI.indentLevel++;
                h.RiverDensity = EditorGUILayout.Slider(new GUIContent(Loc.T("tTerrainSettingsGUI.amount"), Loc.T("tTerrainSettingsGUI.0OnlyMajorRivers")), h.RiverDensity, 0f, 1f);
                EditorGUI.indentLevel--;
            }
            h.Lakes = EditorGUILayout.ToggleLeft(new GUIContent(Loc.T("tTerrainSettingsGUI.lakes"), Loc.T("tTerrainSettingsGUI.offNoBasinDug")), h.Lakes);
            using (new EditorGUI.DisabledScope(!h.Lakes))
            {
                EditorGUI.indentLevel++;
                h.LakeAmount = EditorGUILayout.Slider(new GUIContent(Loc.T("tTerrainSettingsGUI.amount"), Loc.T("tTerrainSettingsGUI.numberLakesDugValleys")), h.LakeAmount, 0f, 1f);
                EditorGUI.indentLevel--;
            }
            foreach (string id in new[] { "hydrology.rivers", "hydrology.riverDensity", "hydrology.lakes", "hydrology.lakeAmount" }) placed.Add(id);
        }

        /// <summary>Taille et profondeur des rivières et des lacs (désactivées si l'eau correspondante l'est).</summary>
        public static void DrawWaterShape(WorldConfig c, HashSet<string> placed)
        {
            using (new EditorGUI.DisabledScope(!c.Hydrology.Rivers))
                foreach (string id in new[] { "hydrology.riverWidth", "hydrology.riverDepth", "hydrology.meander" }) DrawParam(c, ParamCatalog.Find(id));
            using (new EditorGUI.DisabledScope(!c.Hydrology.Lakes))
                foreach (string id in new[] { "hydrology.lakeSize", "hydrology.lakeDepth" }) DrawParam(c, ParamCatalog.Find(id));
            if (placed != null) foreach (string id in WaterShape) placed.Add(id);
        }

        /// <summary>
        /// Réglages principaux, dans l'ordre de la fenêtre : monde, qualité et résolution, relief, eau, climat et biomes.
        /// Renvoie les identifiants affichés ; un paramètre « simple » ajouté au moteur apparaît sous « Autres réglages ».
        /// </summary>
        public static HashSet<string> DrawMain(WorldConfig c, Dictionary<string, bool> foldouts)
        {
            var placed = new HashSet<string>();
            Header(Loc.T("tTerrainSettingsGUI.world"));
            DrawSeed(c);
            Place(c, placed, "map.size", "map.maxElevation");

            Header(Loc.T("tTerrainSettingsGUI.qualityResolution"));
            DrawQuality(c);
            placed.Add("output.quality");
            placed.Add("output.resolution");

            Header(Loc.T("tTerrainSettingsGUI.relief"));
            Place(c, placed, "relief.amplitude", "relief.mountainAmount", "erosion.strength", "detail.amount");

            Header(Loc.T("tTerrainSettingsGUI.water"));
            DrawWater(c, placed);
            if (Foldout(foldouts, "water.shape", Loc.T("tTerrainSettingsGUI.waterSizeDepth")))
            {
                EditorGUI.indentLevel++;
                DrawWaterShape(c, null);
                EditorGUI.indentLevel--;
            }
            foreach (string id in WaterShape) placed.Add(id);

            Header(Loc.T("tTerrainSettingsGUI.climateBiomes"));
            Place(c, placed, "climate.temperature", "climate.rainfall", "biomes.variety", "biomes.forestAmount");

            bool other = false;
            foreach (ParamInfo p in ParamCatalog.All)
            {
                if (p.Level != ParamLevel.Simple || placed.Contains(p.Id)) continue;
                if (!other) { Header(Loc.T("tTerrainSettingsGUI.otherSettings")); other = true; }
                DrawParam(c, p);
                placed.Add(p.Id);
            }
            return placed;
        }

        /// <summary>Tous les paramètres du catalogue qui ne sont pas dans <paramref name="skip"/>, rangés par section dépliable.</summary>
        public static void DrawSections(WorldConfig c, HashSet<string> skip, Dictionary<string, bool> foldouts)
        {
            string section = null;
            bool open = false;
            foreach (ParamInfo p in ParamCatalog.All)
            {
                if (skip != null && skip.Contains(p.Id)) continue;
                if (p.Section != section)
                {
                    section = p.Section;
                    open = Foldout(foldouts, "section." + section, p.SectionLabel);
                }
                if (open)
                {
                    EditorGUI.indentLevel++;
                    DrawParam(c, p);
                    EditorGUI.indentLevel--;
                }
            }
        }

        public static bool Foldout(Dictionary<string, bool> foldouts, string key, string label)
        {
            bool open;
            foldouts.TryGetValue(key, out open);
            bool next = EditorGUILayout.Foldout(open, label, true, EditorStyles.foldoutHeader);
            foldouts[key] = next;
            return next;
        }

        public static void DrawParam(WorldConfig c, ParamInfo p)
        {
            if (p == null) return;
            var label = new GUIContent(string.IsNullOrEmpty(p.Unit) ? p.Label : p.Label + " (" + p.Unit + ")", p.Help);
            object value = ParamCatalog.Get(c, p);
            object next = value;
            switch (p.Type)
            {
                case "boolean": next = EditorGUILayout.Toggle(label, (bool)value); break;
                case "integer": next = EditorGUILayout.IntSlider(label, (int)value, (int)p.Min, (int)p.Max); break;
                case "enum":
                {
                    int at = Mathf.Max(0, Array.IndexOf(p.Options, (string)value));
                    next = p.Options[EditorGUILayout.Popup(label, at, p.Options)];
                    break;
                }
                default: next = EditorGUILayout.Slider(label, (float)value, p.Min, p.Max); break;
            }
            if (!Equals(next, value)) ParamCatalog.Set(c, p, next);
        }
    }
}
