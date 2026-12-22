using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using ProceduralTerrainAAA;
using ProceduralTerrainAAA.Editor;
using TerrainEngine;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;

namespace Prefably
{
    /// <summary>
    /// Commandes « generate_terrain_aaa » et « preview_terrain_aaa » envoyées par le hub (nœud de workflow, Atelier,
    /// fenêtre du plugin). La demande est un JSON : profil, graine, quelques réglages simples et, facultativement, un
    /// objet « config » de réglages avancés. Les demandes de l'ancien générateur (mode, biome, worldType…) sont
    /// converties par le moteur : les workflows déjà enregistrés continuent de fonctionner.
    ///
    /// Le résultat est renvoyé sous forme de JSON (nom du terrain, dossier des cartes, statistiques, diagnostics,
    /// configuration complète) pour que les nœuds suivants du workflow puissent s'en servir.
    /// </summary>
    public static class ProceduralTerrainAAACommandHandler
    {
        private static Dictionary<string, object> ParseRequest(UnityCommand command)
        {
            object parsed = Json.Parse(string.IsNullOrEmpty(command.payloadJson) ? "{}" : command.payloadJson);
            Dictionary<string, object> request = Json.Obj(parsed);
            if (request == null) throw new ArgumentException("La demande de terrain doit être un objet JSON.");
            return new Dictionary<string, object>(request, StringComparer.OrdinalIgnoreCase);
        }

        private static string Text(Dictionary<string, object> request, string key, string fallback)
        {
            object v;
            return request.TryGetValue(key, out v) && v != null && Convert.ToString(v).Trim().Length > 0 ? Convert.ToString(v).Trim() : fallback;
        }

        private static List<object> Diagnostics(TerrainEngine.World world, List<string> warnings)
        {
            var list = new List<object>();
            foreach (string w in warnings)
                list.Add(new Dictionary<string, object> { { "level", "warning" }, { "code", "request" }, { "message", w } });
            foreach (Diagnostic d in world.Diagnostics)
                list.Add(new Dictionary<string, object> { { "level", d.Level.ToString().ToLowerInvariant() }, { "code", d.Code }, { "message", d.Message } });
            return list;
        }

        public static void HandleGenerate(UnityCommand command, CommandHandler.CommandCompleteCallback callback)
        {
            try
            {
                Dictionary<string, object> request = ParseRequest(command);
                var warnings = new List<string>();
                WorldConfig config = ConfigResolver.FromRequest(request, warnings);
                object images;
                request.TryGetValue("maskImages", out images);
                Dictionary<string, Field> inputs = TerrainSession.LoadMaskImages(Json.Obj(images), warnings);

                string name = Text(request, "terrainName", null) ?? Text(request, "rootName", "Monde_" + config.Seed);
                // « selected » : remplace le monde généré sélectionné, s'il y en a un ; sinon un nouveau monde est créé.
                GeneratedWorld replace = null;
                if (Text(request, "target", "new").ToLowerInvariant() == "selected" && Selection.activeGameObject != null)
                    replace = Selection.activeGameObject.GetComponentInParent<GeneratedWorld>();

                WorldAssetWriter.GenerateIntoScene(config, inputs, name, replace, (result, world, folder, error) =>
                {
                    if (error != null)
                    {
                        callback?.Invoke(command, false, error is OperationCanceledException ? Loc.T("tProceduralTerrainAAACommandHandler.terrainGenerationCanceledUnity") : Loc.T("tProceduralTerrainAAACommandHandler.terrainGenerationFailed", error.Message));
                        return;
                    }
                    var answer = new Dictionary<string, object>
                    {
                        { "message", Loc.T("tProceduralTerrainAAACommandHandler.terrainCreated", result.Root.name) + Exporter.Summary(world) },
                        { "terrainName", result.Root.name },
                        { "assetFolder", folder },
                        { "profile", world.Config.Profile },
                        { "seed", (double)world.Config.Seed },
                        { "quality", world.Config.Output.Quality.ToString().ToLowerInvariant() },
                        { "resolution", (double)world.N },
                        { "size", (double)world.Size },
                        { "tiles", (double)result.TileCount },
                        { "tileResolution", (double)result.TileResolution },
                        { "heightRange", new List<object> { (double)result.MinHeight, (double)result.MaxHeight } },
                        { "maps", new Dictionary<string, object>
                            {
                                { "heightmap", folder + "/Cartes/heightmap_" + world.N + ".raw" },
                                { "biomes", folder + "/Cartes/biomes.png" },
                                { "features", folder + "/Cartes/caracteristiques.png" },
                                { "vegetation", folder + "/Cartes/vegetation.png" },
                                { "forest", folder + "/Cartes/foret.png" },
                                { "moisture", folder + "/Cartes/humidite.png" },
                                { "slope", folder + "/Cartes/pente.png" },
                                { "rivers", folder + "/Cartes/rivieres.png" },
                                { "lakes", folder + "/Cartes/lacs.png" },
                                { "metadata", folder + "/metadata.json" },
                                { "config", folder + "/config.json" }
                            }
                        },
                        { "stats", world.Stats },
                        { "diagnostics", Diagnostics(world, warnings) },
                        { "config", JsonMapper.ToJson(world.Config) }
                    };
                    callback?.Invoke(command, true, Json.Write(answer));
                });
            }
            catch (Exception exception)
            {
                callback?.Invoke(command, false, Loc.T("tProceduralTerrainAAACommandHandler.terrainGenerationFailed", exception.Message));
            }
        }

        /// <summary>
        /// Aperçu : calcule le monde en qualité rapide, rend la vue demandée (terrain final par défaut) et l'envoie au hub.
        /// Rien n'est créé dans la scène.
        /// </summary>
        public static void HandleGeneratePreview(UnityCommand command, CommandHandler.CommandCompleteCallback callback)
        {
            try
            {
                Dictionary<string, object> request = ParseRequest(command);
                var warnings = new List<string>();
                WorldConfig config = ConfigResolver.FromRequest(request, warnings);
                config.Output.Resolution = WorldGeneratorWindow.PreviewResolution;
                string view = Text(request, "view", "final").ToLowerInvariant();
                if (!view.StartsWith("mask:") && Array.IndexOf(Views.Names, view) < 0)
                {
                    warnings.Add(Loc.T("tProceduralTerrainAAACommandHandler.unknownViewFinalView", view) + string.Join(", ", Views.Names) + ".");
                    view = "final";
                }
                object images;
                request.TryGetValue("maskImages", out images);
                Dictionary<string, Field> inputs = TerrainSession.LoadMaskImages(Json.Obj(images), warnings);

                TerrainSession.Generate(config, inputs, (world, error) =>
                {
                    if (error != null)
                    {
                        callback?.Invoke(command, false, Loc.T("tProceduralTerrainAAACommandHandler.terrainPreviewFailed", error.Message));
                        return;
                    }
                    byte[] png = Views.Render(world, view).ToPng();
                    var answer = new Dictionary<string, object>
                    {
                        { "message", Loc.T("tProceduralTerrainAAACommandHandler.previewComputed") + Exporter.Summary(world) },
                        { "view", view },
                        { "profile", world.Config.Profile },
                        { "seed", (double)world.Config.Seed },
                        { "quality", world.Config.Output.Quality.ToString().ToLowerInvariant() },
                        { "stats", world.Stats },
                        { "diagnostics", Diagnostics(world, warnings) },
                        { "config", JsonMapper.ToJson(world.Config) }
                    };
                    EditorCoroutineUtility.StartCoroutine(UploadPreview(InstallationTokenProvider.GetBackendUrl(), png, "terrain_preview_" + command.id + ".png", answer, command, callback));
                });
            }
            catch (Exception ex)
            {
                callback?.Invoke(command, false, Loc.T("tProceduralTerrainAAACommandHandler.terrainPreviewFailed", ex.Message));
            }
        }

        private static IEnumerator UploadPreview(string backendUrl, byte[] pngData, string filename, Dictionary<string, object> answer,
            UnityCommand command, CommandHandler.CommandCompleteCallback callback)
        {
            string installationToken = InstallationTokenProvider.GetToken();
            if (string.IsNullOrEmpty(installationToken))
            {
                callback?.Invoke(command, false, Loc.T("tProceduralTerrainAAACommandHandler.installationTokenMissingReconnect"));
                yield break;
            }
            string json = Json.Write(new Dictionary<string, object>
            {
                { "imageBase64", "data:image/png;base64," + Convert.ToBase64String(pngData) },
                { "filename", filename }
            });
            using (var request = new UnityWebRequest(backendUrl + "/api/preview/upload", "POST"))
            {
                request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
                request.downloadHandler = new DownloadHandlerBuffer();
                request.SetRequestHeader("Content-Type", "application/json");
                request.SetRequestHeader("Authorization", "Bearer " + installationToken);
                yield return request.SendWebRequest();

                if (request.result != UnityWebRequest.Result.Success)
                {
                    callback?.Invoke(command, false, Loc.T("tProceduralTerrainAAACommandHandler.couldntSendPreview", request.error));
                    yield break;
                }
                string url = "";
                try
                {
                    Dictionary<string, object> response = Json.Obj(Json.Parse(request.downloadHandler.text));
                    object v;
                    if (response != null && response.TryGetValue("url", out v) && v != null) url = Convert.ToString(v);
                }
                catch (FormatException) { }
                answer["previewUrl"] = url;
                callback?.Invoke(command, true, Json.Write(answer));
            }
        }
    }
}
