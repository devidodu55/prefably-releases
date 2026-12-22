using Prefably;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using TerrainEngine;
using UnityEditor;
using UnityEngine;

namespace ProceduralTerrainAAA.Editor
{
    /// <summary>
    /// Session de génération de l'éditeur. Le moteur est du C# pur : il tourne dans un thread de travail pendant que
    /// l'éditeur reste utilisable, et son pipeline (avec son cache) est conservé d'une génération à l'autre, de sorte
    /// qu'un réglage modifié ne recalcule que les étapes concernées.
    /// </summary>
    public static class TerrainSession
    {
        public static readonly TerrainPipeline Pipeline = new TerrainPipeline();
        private static readonly object Gate = new object();
        private static volatile string _stage = "";
        private static volatile float _progress;
        private static volatile bool _cancel;

        public static bool Busy { get; private set; }

        /// <summary>Lance une génération en arrière-plan. <paramref name="done"/> est rappelé sur le thread principal.</summary>
        public static void Generate(WorldConfig config, Dictionary<string, Field> inputs, Action<TerrainEngine.World, Exception> done, bool showProgress = true)
        {
            Busy = true;
            _stage = Loc.T("tTerrainSession.preparing");
            _progress = 0f;
            _cancel = false;
            Task<TerrainEngine.World> task = Task.Run(() =>
            {
                lock (Gate)
                    return Pipeline.Generate(config, inputs, (stage, p) => { _stage = stage; _progress = p; }, () => _cancel);
            });
            EditorApplication.CallbackFunction poll = null;
            poll = () =>
            {
                if (!task.IsCompleted)
                {
                    // Le calcul tourne dans un thread de travail : l'éditeur reste réactif, et « Annuler » arrête la
                    // génération à la fin de la passe en cours.
                    if (showProgress && EditorUtility.DisplayCancelableProgressBar(Loc.T("tTerrainSession.terrainGeneration"), _cancel ? Loc.T("tTerrainSession.canceling") : Loc.T("tTerrainSession.step", _stage), _progress)) _cancel = true;
                    return;
                }
                EditorApplication.update -= poll;
                if (showProgress) EditorUtility.ClearProgressBar();
                Busy = false;
                Exception error = task.IsFaulted ? (task.Exception.InnerException ?? task.Exception) : null;
                done(error == null ? task.Result : null, error);
            };
            EditorApplication.update += poll;
        }

        /// <summary>Charge des images de masque (nom → chemin d'asset) pour les couches de masque de source « image ».</summary>
        public static Dictionary<string, Field> LoadMaskImages(Dictionary<string, object> images, List<string> warnings)
        {
            var result = new Dictionary<string, Field>(StringComparer.OrdinalIgnoreCase);
            if (images == null) return result;
            foreach (var kv in images)
            {
                string path = Convert.ToString(kv.Value);
                var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                if (tex == null)
                {
                    if (warnings != null) warnings.Add(Loc.T("tTerrainSession.maskImageNotFound", path, kv.Key));
                    continue;
                }
                result[kv.Key] = ToField(tex);
            }
            return result;
        }

        /// <summary>Lit la luminance d'une texture (même non lisible) dans un champ 0..1, première ligne au sud.</summary>
        public static Field ToField(Texture2D tex)
        {
            int w = Mathf.Min(tex.width, 2048), h = Mathf.Min(tex.height, 2048);
            RenderTexture rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            RenderTexture previous = RenderTexture.active;
            Graphics.Blit(tex, rt);
            RenderTexture.active = rt;
            var copy = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
            copy.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            copy.Apply();
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(rt);
            Color32[] px = copy.GetPixels32();
            UnityEngine.Object.DestroyImmediate(copy);
            var f = new Field(w, h);
            for (int i = 0; i < px.Length; i++) f.D[i] = (px[i].r * 0.299f + px[i].g * 0.587f + px[i].b * 0.114f) / 255f;
            return f;
        }

        public static Texture2D ToTexture(TerrainEngine.Image image)
        {
            var tex = new Texture2D(image.W, image.H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            // Le moteur met le nord en haut ; Unity range les lignes de bas en haut.
            var flipped = new byte[image.Rgba.Length];
            int stride = image.W * 4;
            for (int y = 0; y < image.H; y++) Buffer.BlockCopy(image.Rgba, y * stride, flipped, (image.H - 1 - y) * stride, stride);
            tex.LoadRawTextureData(flipped);
            tex.Apply();
            return tex;
        }
    }

    /// <summary>
    /// Enregistre un monde généré dans le projet : données de terrain, couches, textures, maillages d'eau, et les cartes
    /// destinées aux autres outils (heightmap RAW, biomes, masques, splatmaps, rivières et lacs, métadonnées).
    /// </summary>
    public static class WorldAssetWriter
    {
        public const string RootFolder = "Assets/Generated/Terrains";

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        public static string SafeName(string name)
        {
            var chars = (string.IsNullOrWhiteSpace(name) ? Loc.T("tTerrainSession.world") : name.Trim()).ToCharArray();
            for (int i = 0; i < chars.Length; i++)
                if (!char.IsLetterOrDigit(chars[i]) && chars[i] != '_' && chars[i] != '-') chars[i] = '_';
            string s = new string(chars);
            return s.Length > 60 ? s.Substring(0, 60) : s;
        }

        /// <summary>Enregistre tout et renvoie le dossier d'assets (ex. « Assets/Generated/Terrains/Ile »).</summary>
        public static string Persist(WorldSceneBuilder.Result result, TerrainEngine.World w, string name)
        {
            EnsureFolder(RootFolder);
            string folder = AssetDatabase.GenerateUniqueAssetPath(RootFolder + "/" + SafeName(name));
            EnsureFolder(folder);
            // Enregistrer un TerrainData remet ses splatmaps à zéro (tout sur la première couche : terrain d'une seule
            // couleur). Les poids sont donc relevés avant, puis réécrits sur l'asset enregistré.
            var splats = new List<float[,,]>();
            foreach (TerrainData d in result.Data)
                splats.Add(d.terrainLayers.Length > 0 ? d.GetAlphamaps(0, 0, d.alphamapWidth, d.alphamapHeight) : null);
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (Texture2D t in result.Textures) AssetDatabase.CreateAsset(t, folder + "/" + t.name + ".asset");
                foreach (TerrainLayer l in result.Layers) AssetDatabase.CreateAsset(l, folder + "/" + l.name + ".terrainlayer");
                foreach (TerrainData d in result.Data) AssetDatabase.CreateAsset(d, folder + "/" + SafeName(d.name) + ".asset");
                if (result.WaterMaterial != null) AssetDatabase.CreateAsset(result.WaterMaterial, folder + "/Eau.mat");
                foreach (Mesh m in result.Meshes) AssetDatabase.CreateAsset(m, folder + "/Eau_" + m.name + ".asset");
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
            for (int i = 0; i < result.Data.Count; i++)
            {
                if (splats[i] == null) continue;
                result.Data[i].SetAlphamaps(0, 0, splats[i]);
                EditorUtility.SetDirty(result.Data[i]);
            }
            WriteMaps(w, folder);
            var info = result.Root.GetComponent<GeneratedWorld>();
            if (info != null) info.AssetFolder = folder;
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            return folder;
        }

        /// <summary>Cartes et données d'échange, lisibles par n'importe quel outil.</summary>
        public static void WriteMaps(TerrainEngine.World w, string assetFolder)
        {
            string dir = Path.GetFullPath(assetFolder);
            string masks = Path.Combine(dir, "Cartes");
            Directory.CreateDirectory(masks);
            float lo, hi;
            File.WriteAllBytes(Path.Combine(masks, "heightmap_" + w.N + ".raw"), Exporter.HeightRaw16(w, out lo, out hi));
            File.WriteAllBytes(Path.Combine(masks, "biomes.png"), Exporter.IndexPng(w, false));
            File.WriteAllBytes(Path.Combine(masks, "caracteristiques.png"), Exporter.IndexPng(w, true));
            File.WriteAllBytes(Path.Combine(masks, "vegetation.png"), Exporter.MaskPng(w.Vegetation));
            File.WriteAllBytes(Path.Combine(masks, "foret.png"), Exporter.MaskPng(w.Forest));
            File.WriteAllBytes(Path.Combine(masks, "humidite.png"), Exporter.MaskPng(w.Moisture));
            File.WriteAllBytes(Path.Combine(masks, "pente.png"), Exporter.MaskPng(w.Slope, 0f, 90f));
            File.WriteAllBytes(Path.Combine(masks, "rivieres.png"), Exporter.MaskPng(w.RiverMask));
            File.WriteAllBytes(Path.Combine(masks, "lacs.png"), Exporter.MaskPng(w.LakeDepth, 0f, 0.01f));
            File.WriteAllBytes(Path.Combine(masks, "neige.png"), Exporter.MaskPng(w.Snow));
            for (int m = 0; m < w.MaterialTable.Count; m++)
                if (w.MaterialWeights[m] != null)
                    File.WriteAllBytes(Path.Combine(masks, "materiau_" + w.MaterialTable[m].Id + ".png"), Exporter.MaskPng(w.MaterialWeights[m]));
            File.WriteAllBytes(Path.Combine(masks, "apercu.png"), Views.Render(w, "final").ToPng());
            File.WriteAllText(Path.Combine(dir, "metadata.json"), Json.Write(Exporter.Metadata(w), true));
            File.WriteAllText(Path.Combine(dir, "config.json"), Json.Write(JsonMapper.ToJson(w.Config), true));
        }

        /// <summary>
        /// Génère puis construit le monde dans la scène ouverte. Si <paramref name="replace"/> est fourni, le nouveau monde
        /// prend sa place (même position) et l'ancien est supprimé, avec annulation possible.
        /// </summary>
        public static void GenerateIntoScene(WorldConfig config, Dictionary<string, Field> inputs, string name, GeneratedWorld replace, Action<WorldSceneBuilder.Result, TerrainEngine.World, string, Exception> done)
        {
            TerrainSession.Generate(config, inputs, (world, error) =>
            {
                if (error != null) { done(null, null, null, error); return; }
                try
                {
                    EditorUtility.DisplayProgressBar(Loc.T("tTerrainSession.terrainGeneration"), Loc.T("tTerrainSession.buildingUnity"), 0.95f);
                    WorldSceneBuilder.Result result = WorldSceneBuilder.Build(world, SafeName(name));
                    string folder = Persist(result, world, name);
                    Undo.RegisterCreatedObjectUndo(result.Root, Loc.T("tTerrainSession.generateTerrain"));
                    if (replace != null)
                    {
                        result.Root.transform.SetPositionAndRotation(replace.transform.position, replace.transform.rotation);
                        result.Root.transform.SetSiblingIndex(replace.transform.GetSiblingIndex());
                        Undo.DestroyObjectImmediate(replace.gameObject);
                    }
                    Selection.activeGameObject = result.Root;
                    done(result, world, folder, null);
                }
                catch (Exception e)
                {
                    done(null, null, null, e);
                }
                finally
                {
                    EditorUtility.ClearProgressBar();
                }
            });
        }
    }
}
