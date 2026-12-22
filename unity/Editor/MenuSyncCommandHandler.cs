using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UIElements;

namespace Prefably
{
    /// <summary>
    /// Menus de jeu envoyés par Prefably (commandes « menu_sync » et « menu_pull »).
    ///
    /// menu_sync écrit les fichiers du menu dans son dossier (UXML, USS, contrôleur C# généré ; le fichier C# de
    /// l'utilisateur une seule fois), télécharge ses images, et, à la première livraison, crée dans la scène un
    /// GameObject avec un UIDocument (PanelSettings « Scale With Screen Size » à la résolution du menu) puis y ajoute le
    /// contrôleur dès qu'Unity l'a compilé. En direct (mode « live »), seuls les fichiers qui ont changé sont réécrits et
    /// les UIDocument qui affichent le menu sont reconstruits (en Play Mode, le contrôleur est rebranché).
    ///
    /// Un fichier modifié dans Unity (UI Builder, éditeur de texte) depuis le dernier envoi n'est jamais écrasé sans
    /// accord : la commande répond « UNITY_EDITED » et Prefably propose de relire le menu (menu_pull) ou d'écraser
    /// (force). Les empreintes des fichiers écrits sont gardées dans Library/PrefablyMenus.json.
    /// </summary>
    public static class MenuSyncCommandHandler
    {
        private const string StatePath = "Library/PrefablyMenus.json";
        private const string PendingKey = "Prefably.PendingMenuControllers";
        private const string ThemePath = "Assets/UI Toolkit/UnityThemes/UnityDefaultRuntimeTheme.tss";

        [Serializable] private class MenuFile { public string path; public string content; public string sha256; }
        [Serializable] private class MenuImage { public string path; public string url; }
        [Serializable] private class MenuScene { public bool create; public int width; public int height; public string name; }
        [Serializable]
        private class MenuSyncPayload
        {
            public string menuId; public string menuKey; public string mode; public string folder; public string @base; public string className; public string @namespace;
            public bool force; public MenuFile[] files; public MenuFile userFile; public MenuImage[] images; public MenuScene scene;
        }
        [Serializable] private class MenuPullPayload { public string menuId; public string folder; public string @base; }

        [Serializable] private class StateEntry { public string path; public string sha256; public string menuId; public string menuKey; }
        [Serializable] private class StateFile { public List<StateEntry> files = new List<StateEntry>(); }
        [Serializable] private class PendingController { public string uxmlPath; public string typeName; }
        [Serializable] private class PendingList { public List<PendingController> items = new List<PendingController>(); }

        /// <summary>Un menu ecrit dans ce projet par Prefably : son .uxml et le menu de l'app dont il vient.</summary>
        public struct SyncedMenu { public string Path; public string MenuId; }

        /// <summary>Les menus livres dans ce projet (un .uxml par menu), d'apres l'etat garde dans Library/PrefablyMenus.json.</summary>
        public static List<SyncedMenu> SyncedMenus()
        {
            var list = new List<SyncedMenu>();
            foreach (var e in LoadState().files)
                if (e != null && !string.IsNullOrEmpty(e.path) && e.path.EndsWith(".uxml", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(e.menuId))
                    list.Add(new SyncedMenu { Path = e.path, MenuId = e.menuId });
            return list;
        }

        // ------------------------------------------------------------------ menu_sync

        public static void HandleSync(UnityCommand command, CommandHandler.CommandCompleteCallback callback)
        {
            MenuSyncPayload p;
            try { p = JsonUtility.FromJson<MenuSyncPayload>(command.payloadJson ?? "{}"); }
            catch (Exception ex) { callback?.Invoke(command, false, Answer(Loc.T("menuSync.unreadableMenu", ex.Message), null)); return; }
            try
            {
                string folder = CleanFolder(p != null ? p.folder : null);
                if (folder == null) { callback?.Invoke(command, false, Answer(Loc.T("menuSync.menuFolderMustUnder"), null)); return; }
                if (string.IsNullOrEmpty(p.@base) || !SafeName(p.@base + ".uxml")) { callback?.Invoke(command, false, Answer(Loc.T("menuSync.menuNameRejected"), null)); return; }
                if (p.files == null || p.files.Length == 0) { callback?.Invoke(command, false, Answer(Loc.T("menuSync.menuContainsNoFile"), null)); return; }
                foreach (var f in p.files) if (!SafeName(f.path)) { callback?.Invoke(command, false, Answer(Loc.T("menuSync.fileNameRejected", f.path), null)); return; }

                var state = LoadState();
                // L'identité du menu (la même pour toutes ses versions) ; un serveur plus ancien n'envoie que l'asset.
                string key = string.IsNullOrEmpty(p.menuKey) ? p.menuId : p.menuKey;
                // 1. Un AUTRE menu (même nom dans Unity) occupe-t-il déjà ce dossier ? Puis : ce qui a été modifié dans Unity.
                if (!p.force)
                {
                    var others = p.files.Select(f => folder + "/" + f.path)
                        .Where(path => File.Exists(FullPath(path)) && state.files.Any(e => e.path == path && !string.IsNullOrEmpty(e.menuKey) && e.menuKey != key))
                        .ToList();
                    if (others.Count > 0)
                    {
                        var taken = new Dictionary<string, object>
                        {
                            { "code", "OTHER_MENU" },
                            { "message", Loc.T("menuSync.anotherPrefablyMenuAlready", folder) },
                            { "files", others }
                        };
                        callback?.Invoke(command, false, MiniJson(taken));
                        return;
                    }

                    var edited = new List<string>();
                    foreach (var f in p.files)
                    {
                        string assetPath = folder + "/" + f.path;
                        string disk = DiskHash(assetPath);
                        if (disk == null || disk == f.sha256) continue;
                        var known = state.files.FirstOrDefault(e => e.path == assetPath);
                        if (known == null || known.sha256 != disk) edited.Add(assetPath);
                    }
                    if (edited.Count > 0)
                    {
                        var conflict = new Dictionary<string, object>
                        {
                            { "code", "UNITY_EDITED" },
                            { "message", "Le menu a été modifié dans Unity depuis le dernier envoi (" + string.Join(", ", edited.Select(Path.GetFileName)) + ")." },
                            { "files", edited }
                        };
                        callback?.Invoke(command, false, MiniJson(conflict));
                        return;
                    }
                }

                // 2. Les images d'abord (l'USS les référence), téléchargées seulement si elles manquent.
                EnsureFolder(folder);
                var images = (p.images ?? new MenuImage[0]).Where(i => i != null && SafeName(i.path) && !string.IsNullOrEmpty(i.url)).ToList();
                EditorCoroutineUtility.StartCoroutine(DownloadImages(folder, images, (warnings, downloaded) =>
                {
                    try
                    {
                        // 3. Les fichiers qui changent (identiques : rien n'est réécrit, rien n'est recompilé).
                        var written = new List<string>();
                        var skipped = new List<string>();
                        foreach (var f in p.files)
                        {
                            string assetPath = folder + "/" + f.path;
                            string full = FullPath(assetPath);
                            string hash = Sha256(Encoding.UTF8.GetBytes(f.content ?? ""));
                            if (File.Exists(full) && DiskHash(assetPath) == hash) { skipped.Add(assetPath); Remember(state, assetPath, hash, p.menuId, key); continue; }
                            File.WriteAllText(full, f.content ?? "", new UTF8Encoding(false));
                            Remember(state, assetPath, hash, p.menuId, key);
                            written.Add(assetPath);
                        }
                        // Le fichier de l'utilisateur : écrit une fois, jamais remplacé.
                        if (p.userFile != null && SafeName(p.userFile.path))
                        {
                            string userPath = folder + "/" + p.userFile.path;
                            if (!File.Exists(FullPath(userPath)))
                            {
                                File.WriteAllText(FullPath(userPath), p.userFile.content ?? "", new UTF8Encoding(false));
                                written.Add(userPath);
                            }
                        }
                        SaveState(state);
                        // Dans l'ordre des dépendances : l'USS avant l'UXML qui le référence, le C# en dernier (il recompile).
                        foreach (var path in written.OrderBy(ImportRank)) AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);

                        string uxmlPath = folder + "/" + p.@base + ".uxml";
                        bool scriptsChanged = written.Any(w => w.EndsWith(".cs", StringComparison.OrdinalIgnoreCase));
                        string typeName = (string.IsNullOrEmpty(p.@namespace) ? "" : p.@namespace + ".") + p.className;

                        // 4. La scène (première livraison) et l'affichage des UIDocument du menu.
                        var sceneInfo = new Dictionary<string, object>();
                        if (p.scene != null && p.scene.create) PlaceInScene(folder, uxmlPath, p, typeName, scriptsChanged, warnings, sceneInfo);
                        else if (scriptsChanged) RememberController(uxmlPath, typeName);
                        int refreshed = RefreshDocuments(uxmlPath, written.Count > 0 || downloaded > 0);
                        if (p.scene != null && p.scene.width > 0 && p.scene.height > 0) SetBuilderCanvas(uxmlPath, p.scene.width, p.scene.height, warnings);
                        string text = p.mode == "live"
                            ? (written.Count == 0 ? Loc.T("menuSync.menuAlreadyUpDate") : Loc.T("menuSync.menuUpdatedLiveFile", written.Count) + (written.Count > 1 ? "s" : "") + ", " + refreshed + " affichage" + (refreshed > 1 ? "s" : "") + ").")
                            : Loc.T(sceneInfo.ContainsKey("gameObject") ? "menuSync.deliveredScene" : "menuSync.delivered", p.@base, folder);
                        var answer = new Dictionary<string, object>
                        {
                            { "message", text },
                            { "written", written }, { "skipped", skipped }, { "warnings", warnings },
                            { "uxml", uxmlPath }, { "scene", sceneInfo.Count > 0 ? (object)sceneInfo : null }
                        };
                        callback?.Invoke(command, true, MiniJson(answer));
                    }
                    catch (Exception ex)
                    {
                        callback?.Invoke(command, false, Answer(Loc.T("menuSync.couldntWriteMenu", ex.Message), null));
                    }
                }));
            }
            catch (Exception ex)
            {
                callback?.Invoke(command, false, Answer(Loc.T("menuSync.couldntWriteMenu", ex.Message), null));
            }
        }

        // ------------------------------------------------------------------ menu_pull

        public static void HandlePull(UnityCommand command, CommandHandler.CommandCompleteCallback callback)
        {
            try
            {
                var p = JsonUtility.FromJson<MenuPullPayload>(command.payloadJson ?? "{}");
                string folder = CleanFolder(p != null ? p.folder : null);
                if (folder == null || !SafeName(p.@base + ".uxml")) { callback?.Invoke(command, false, Answer(Loc.T("menuSync.invalidMenuFolder"), null)); return; }
                string uxml = folder + "/" + p.@base + ".uxml";
                string uss = folder + "/" + p.@base + ".uss";
                if (!File.Exists(FullPath(uxml))) { callback?.Invoke(command, false, Answer("Ce menu n’est pas dans le projet Unity (" + uxml + ").", null)); return; }
                var answer = new Dictionary<string, object>
                {
                    { "message", Loc.T("menuSync.menuReloadedUnity") },
                    { "uxml", File.ReadAllText(FullPath(uxml)) },
                    { "uss", File.Exists(FullPath(uss)) ? File.ReadAllText(FullPath(uss)) : "" }
                };
                callback?.Invoke(command, true, MiniJson(answer));
            }
            catch (Exception ex)
            {
                callback?.Invoke(command, false, Answer(Loc.T("menuSync.couldntReadMenu", ex.Message), null));
            }
        }

        // ------------------------------------------------------------------ scène

        private static void PlaceInScene(string folder, string uxmlPath, MenuSyncPayload p, string typeName, bool scriptsChanged, List<string> warnings, Dictionary<string, object> info)
        {
            var tree = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(uxmlPath);
            if (tree == null) { warnings.Add(Loc.T("menuSync.unityCouldntImport", uxmlPath)); return; }
            var existing = Documents(uxmlPath).FirstOrDefault();
            if (existing != null)
            {
                info["gameObject"] = existing.gameObject.name;
                info["created"] = false;
                AttachController(existing, typeName, scriptsChanged, uxmlPath);
                return;
            }
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                warnings.Add(Loc.T("menuSync.unityPlayModeMenu"));
                return;
            }
            var panel = EnsurePanelSettings(folder, p.@base, p.scene != null ? p.scene.width : 1920, p.scene != null ? p.scene.height : 1080, warnings);
            var go = new GameObject(p.className);
            Undo.RegisterCreatedObjectUndo(go, Loc.T("menuSync.prefablyAddMenu") + p.@base);
            var doc = go.AddComponent<UIDocument>();
            doc.panelSettings = panel;
            doc.visualTreeAsset = tree;
            EditorSceneManager.MarkSceneDirty(go.scene);
            Selection.activeGameObject = go;
            info["gameObject"] = go.name;
            info["created"] = true;
            info["scene"] = go.scene.name;
            AttachController(doc, typeName, scriptsChanged, uxmlPath);
        }

        private static void AttachController(UIDocument doc, string typeName, bool scriptsChanged, string uxmlPath)
        {
            var type = scriptsChanged ? null : FindType(typeName);
            if (type == null) { RememberController(uxmlPath, typeName); return; } // après la compilation (AttachPending)
            if (doc.GetComponent(type) == null) Undo.AddComponent(doc.gameObject, type);
        }

        private static PanelSettings EnsurePanelSettings(string folder, string baseName, int width, int height, List<string> warnings)
        {
            string path = folder + "/" + baseName + "PanelSettings.asset";
            var panel = AssetDatabase.LoadAssetAtPath<PanelSettings>(path);
            if (panel == null)
            {
                panel = ScriptableObject.CreateInstance<PanelSettings>();
                AssetDatabase.CreateAsset(panel, path);
            }
            panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panel.referenceResolution = new Vector2Int(Mathf.Max(320, width), Mathf.Max(320, height));
            panel.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            panel.match = 0.5f;
            if (panel.themeStyleSheet == null) panel.themeStyleSheet = EnsureTheme(warnings);
            EditorUtility.SetDirty(panel);
            AssetDatabase.SaveAssets();
            return panel;
        }

        // Le thème d'exécution d'UI Toolkit (celui qu'Unity crée avec ses premiers Panel Settings).
        private static ThemeStyleSheet EnsureTheme(List<string> warnings)
        {
            var found = AssetDatabase.FindAssets("t:ThemeStyleSheet").Select(AssetDatabase.GUIDToAssetPath).Where(p => p.StartsWith("Assets/")).ToList();
            if (found.Count > 0) return AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(found[0]);
            try
            {
                EnsureFolder(Path.GetDirectoryName(ThemePath).Replace('\\', '/'));
                File.WriteAllText(FullPath(ThemePath), "@import url(\"unity-theme://default\");\nVisualElement {}\n", new UTF8Encoding(false));
                AssetDatabase.ImportAsset(ThemePath, ImportAssetOptions.ForceUpdate);
                return AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(ThemePath);
            }
            catch (Exception ex)
            {
                warnings.Add(Loc.T("menuSync.uiToolkitThemeNot", ex.Message));
                return null;
            }
        }

        // Les UIDocument des scènes ouvertes qui affichent ce menu.
        private static List<UIDocument> Documents(string uxmlPath)
        {
            var list = new List<UIDocument>();
            foreach (var doc in Resources.FindObjectsOfTypeAll<UIDocument>())
            {
                if (doc == null || EditorUtility.IsPersistent(doc) || doc.visualTreeAsset == null) continue;
                if (!doc.gameObject.scene.IsValid()) continue;
                if (AssetDatabase.GetAssetPath(doc.visualTreeAsset) == uxmlPath) list.Add(doc);
            }
            return list;
        }

        // Reconstruit l'affichage des UIDocument du menu (structure ou styles changés) ; en Play Mode, rebranche le contrôleur.
        private static int RefreshDocuments(string uxmlPath, bool changed)
        {
            if (!changed) return 0;
            var docs = Documents(uxmlPath);
            foreach (var doc in docs)
            {
                if (!doc.isActiveAndEnabled) continue;
                doc.enabled = false;
                doc.enabled = true;
                if (Application.isPlaying) doc.gameObject.SendMessage("PrefablyRebind", SendMessageOptions.DontRequireReceiver);
            }
            EditorApplication.QueuePlayerLoopUpdate();
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
            return docs.Count;
        }

        // ------------------------------------------------------------------ canevas d'UI Builder

        [Serializable] private class BuilderCanvasFile { public string UxmlGuid; public string UxmlPath; public int CanvasWidth; public int CanvasHeight; public bool MatchGameView; public float ZoomScale = 0.5f; }

        // UI Builder ouvre un UXML dans un canevas de 1053 × 689 par défaut : il prend ici la taille de référence du menu
        // (celle de Prefably et des Panel Settings). Réglage propre à UI Builder, gardé dans
        // Library/UIBuilder/DocumentSettings/<guid>.json ; on passe d'abord par son API (interne, donc par réflexion),
        // sinon on écrit ce fichier. Un document déjà ouvert dans UI Builder prend la taille à sa réouverture.
        private static void SetBuilderCanvas(string uxmlPath, int width, int height, List<string> warnings)
        {
            string guid = AssetDatabase.AssetPathToGUID(uxmlPath);
            if (string.IsNullOrEmpty(guid)) return;
            string file = Path.Combine("Library", "UIBuilder", "DocumentSettings", guid + ".json");
            bool existed = File.Exists(file);
            try
            {
                Type type = UnityApiCompat.FindType("Unity.UI.Builder.BuilderDocumentSettings", false);
                var create = type != null ? type.GetMethod("CreateOrLoadSettingsObject", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static) : null;
                var save = type != null ? type.GetMethod("SaveSettingsToDisk", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) : null;
                var widthField = type != null ? type.GetField("CanvasWidth") : null;
                var heightField = type != null ? type.GetField("CanvasHeight") : null;
                if (create != null && save != null && widthField != null && heightField != null)
                {
                    var settings = create.Invoke(null, new object[] { null, uxmlPath });
                    if (settings == null) throw new InvalidOperationException("réglages introuvables");
                    if ((int)widthField.GetValue(settings) == width && (int)heightField.GetValue(settings) == height) return;
                    widthField.SetValue(settings, width);
                    heightField.SetValue(settings, height);
                    var match = type.GetField("MatchGameView");
                    if (match != null) match.SetValue(settings, false);
                    var zoom = type.GetField("ZoomScale");
                    if (zoom != null && !existed) zoom.SetValue(settings, 0.5f); // 1920 × 1080 tient à l'écran à l'ouverture
                    save.Invoke(settings, null);
                    return;
                }
            }
            catch (Exception) { /* API d'UI Builder changée : on écrit le fichier */ }
            try
            {
                if (existed)
                {
                    // Les autres réglages de l'utilisateur (fond, zoom…) sont gardés : seuls la taille et le mode changent.
                    string json = File.ReadAllText(file);
                    json = System.Text.RegularExpressions.Regex.Replace(json, "\"CanvasWidth\"\\s*:\\s*-?\\d+", "\"CanvasWidth\": " + width);
                    json = System.Text.RegularExpressions.Regex.Replace(json, "\"CanvasHeight\"\\s*:\\s*-?\\d+", "\"CanvasHeight\": " + height);
                    json = System.Text.RegularExpressions.Regex.Replace(json, "\"MatchGameView\"\\s*:\\s*true", "\"MatchGameView\": false");
                    File.WriteAllText(file, json);
                }
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    File.WriteAllText(file, JsonUtility.ToJson(new BuilderCanvasFile { UxmlGuid = guid, UxmlPath = uxmlPath, CanvasWidth = width, CanvasHeight = height, MatchGameView = false }, true));
                }
            }
            catch (Exception ex) { warnings.Add(Loc.T("menuSync.uiBuilderCanvasSize", ex.Message)); }
        }

        // ------------------------------------------------------------------ contrôleur après compilation

        private static void RememberController(string uxmlPath, string typeName)
        {
            var list = LoadPending();
            if (!list.items.Any(i => i.uxmlPath == uxmlPath && i.typeName == typeName)) list.items.Add(new PendingController { uxmlPath = uxmlPath, typeName = typeName });
            SessionState.SetString(PendingKey, JsonUtility.ToJson(list));
        }

        private static PendingList LoadPending()
        {
            try { return JsonUtility.FromJson<PendingList>(SessionState.GetString(PendingKey, "")) ?? new PendingList(); }
            catch (Exception) { return new PendingList(); }
        }

        [UnityEditor.Callbacks.DidReloadScripts]
        private static void AttachPending()
        {
            var list = LoadPending();
            if (list.items.Count == 0) return;
            EditorApplication.delayCall += () =>
            {
                var left = new PendingList();
                foreach (var item in list.items)
                {
                    var type = FindType(item.typeName);
                    if (type == null) continue; // compilation en erreur : rien à brancher, rien à garder
                    foreach (var doc in Documents(item.uxmlPath))
                    {
                        if (doc.GetComponent(type) != null) continue;
                        if (Application.isPlaying) { left.items.Add(item); continue; }
                        Undo.AddComponent(doc.gameObject, type);
                        EditorSceneManager.MarkSceneDirty(doc.gameObject.scene);
                        Debug.Log("[Prefably] Contrôleur " + item.typeName + " ajouté à « " + doc.gameObject.name + " ».");
                    }
                }
                SessionState.SetString(PendingKey, JsonUtility.ToJson(left));
            };
        }

        private static Type FindType(string fullName)
        {
            if (string.IsNullOrEmpty(fullName)) return null;
            return UnityApiCompat.FindType(fullName, true);
        }

        // ------------------------------------------------------------------ images

        private static IEnumerator DownloadImages(string folder, List<MenuImage> images, Action<List<string>, int> done)
        {
            var warnings = new List<string>();
            int downloaded = 0;
            foreach (var image in images)
            {
                string assetPath = folder + "/" + image.path;
                if (File.Exists(FullPath(assetPath))) continue; // le nom contient l'asset : même nom, même image
                using (var request = UnityWebRequest.Get(image.url))
                {
                    yield return request.SendWebRequest();
                    if (request.result != UnityWebRequest.Result.Success || request.responseCode < 200 || request.responseCode >= 300)
                    {
                        warnings.Add(Loc.T("menuSync.imageNotDownloaded", image.path, request.error));
                        continue;
                    }
                    try
                    {
                        EnsureFolder(Path.GetDirectoryName(assetPath).Replace('\\', '/'));
                        File.WriteAllBytes(FullPath(assetPath), request.downloadHandler.data);
                        AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
                        downloaded++;
                    }
                    catch (Exception ex) { warnings.Add(Loc.T("menuSync.imageNotWritten", image.path, ex.Message)); }
                }
            }
            done(warnings, downloaded);
        }

        private static int ImportRank(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            return ext == ".uss" ? 0 : ext == ".uxml" ? 1 : 2;
        }

        // ------------------------------------------------------------------ fichiers et empreintes

        private static string CleanFolder(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder)) return null;
            string f = folder.Trim().Replace('\\', '/').TrimEnd('/');
            if (!(f == "Assets" || f.StartsWith("Assets/"))) return null;
            if (f.Split('/').Any(s => s == ".." || s == "." || s.Length == 0)) return null;
            if (f.IndexOfAny(new[] { ':', '*', '?', '"', '<', '>', '|' }) >= 0) return null;
            return f;
        }

        // Un nom de fichier du menu : « Menu.uxml » ou « Images/Fond.png », rien d'autre.
        private static bool SafeName(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length > 120) return false;
            var parts = name.Split('/');
            if (parts.Length > 2 || (parts.Length == 2 && parts[0] != "Images")) return false;
            string file = parts[parts.Length - 1];
            if (file.Length == 0 || file.StartsWith(".") || file.Contains("..")) return false;
            foreach (char c in file) if (!(char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == '.')) return false;
            string ext = Path.GetExtension(file).ToLowerInvariant();
            return ext == ".uxml" || ext == ".uss" || ext == ".cs" || ext == ".png";
        }

        private static string FullPath(string assetPath)
        {
            return Path.Combine(Directory.GetCurrentDirectory(), assetPath);
        }

        private static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;
            string parent = Path.GetDirectoryName(folder).Replace('\\', '/');
            if (!AssetDatabase.IsValidFolder(parent)) EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }

        private static string Sha256(byte[] bytes)
        {
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }

        private static string DiskHash(string assetPath)
        {
            try
            {
                string full = FullPath(assetPath);
                return File.Exists(full) ? Sha256(File.ReadAllBytes(full)) : null;
            }
            catch (Exception) { return null; }
        }

        private static StateFile LoadState()
        {
            try { return File.Exists(StatePath) ? (JsonUtility.FromJson<StateFile>(File.ReadAllText(StatePath)) ?? new StateFile()) : new StateFile(); }
            catch (Exception) { return new StateFile(); }
        }

        private static void SaveState(StateFile state)
        {
            try { File.WriteAllText(StatePath, JsonUtility.ToJson(state, true)); } catch (Exception ex) { Debug.LogWarning("[Prefably] État des menus non enregistré : " + ex.Message); }
        }

        private static void Remember(StateFile state, string path, string sha, string menuId, string menuKey)
        {
            var entry = state.files.FirstOrDefault(e => e.path == path);
            if (entry == null) state.files.Add(new StateEntry { path = path, sha256 = sha, menuId = menuId, menuKey = menuKey });
            else { entry.sha256 = sha; entry.menuId = menuId; entry.menuKey = menuKey; }
        }

        // ------------------------------------------------------------------ réponse (JSON lu par le serveur)

        private static string Answer(string message, Dictionary<string, object> extra)
        {
            var d = extra ?? new Dictionary<string, object>();
            d["message"] = message;
            return MiniJson(d);
        }

        internal static string MiniJson(object value)
        {
            var sb = new StringBuilder();
            Write(sb, value);
            return sb.ToString();
        }

        private static void Write(StringBuilder sb, object value)
        {
            if (value == null) { sb.Append("null"); return; }
            if (value is string s) { WriteString(sb, s); return; }
            if (value is bool b) { sb.Append(b ? "true" : "false"); return; }
            if (value is int || value is long || value is float || value is double) { sb.Append(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)); return; }
            if (value is IDictionary<string, object> dict)
            {
                sb.Append('{');
                bool first = true;
                foreach (var kv in dict) { if (!first) sb.Append(','); first = false; WriteString(sb, kv.Key); sb.Append(':'); Write(sb, kv.Value); }
                sb.Append('}');
                return;
            }
            if (value is IEnumerable list)
            {
                sb.Append('[');
                bool first = true;
                foreach (var item in list) { if (!first) sb.Append(','); first = false; Write(sb, item); }
                sb.Append(']');
                return;
            }
            WriteString(sb, value.ToString());
        }

        private static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4")); else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }
    }
}
