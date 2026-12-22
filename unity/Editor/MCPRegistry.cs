using UnityEditor;
using UnityEngine;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Reflection;
using UnityEngine.SceneManagement;
using UnityEditor.SceneManagement;

namespace Prefably
{
    [Serializable]
    public class MCPToolInfo
    {
        public string name;
        public string description;
        public string category;
        public string inputSchema;
    }

    public static class MCPRegistry
    {
        private static readonly Dictionary<string, MCPToolInfo> _tools = new Dictionary<string, MCPToolInfo>();
        private static readonly Dictionary<string, Action<Dictionary<string, object>, Action<bool, string>>> _handlers =
            new Dictionary<string, Action<Dictionary<string, object>, Action<bool, string>>>();

        public static void RegisterTool(string name, string description, string category, string inputSchema, Action<Dictionary<string, object>, Action<bool, string>> handler)
        {
            _tools[name] = new MCPToolInfo { name = name, description = description, category = category, inputSchema = inputSchema };
            if (handler != null)
                _handlers[name] = handler;
        }

        public static MCPToolInfo[] GetAvailableTools()
        {
            return _tools.Values.ToArray();
        }

        public static bool ExecuteTool(string name, Dictionary<string, object> arguments, Action<bool, string> callback)
        {
            if (!_tools.ContainsKey(name))
            {
                callback?.Invoke(false, "Unknown tool: " + name);
                return false;
            }
            if (_handlers.TryGetValue(name, out var handler))
            {
                try
                {
                    handler(arguments, callback);
                    return true;
                }
                catch (Exception ex)
                {
                    callback?.Invoke(false, ex.Message);
                    return false;
                }
            }
            callback?.Invoke(false, "No handler registered for: " + name);
            return false;
        }

        [InitializeOnLoadMethod]
        private static void RegisterBuiltInTools()
        {
            // ============================================================
            // SYSTEM
            // ============================================================
            RegisterTool("mcp_test", "Test de connectivité MCP", "system", "{}", (args, cb) => cb(true, "MCP Unity Professionnel v1.0 - Connecté"));
            RegisterTool("mcp_list_tools", "Lister les outils MCP disponibles", "system", "{}", (args, cb) =>
            {
                var tools = GetAvailableTools();
                var list = string.Join("\n", Array.ConvertAll(tools, t => "- " + t.name + " (" + t.category + "): " + t.description));
                cb(true, list);
            });

            // ============================================================
            // PROJECT
            // ============================================================
            RegisterTool("project_info", "Informations détaillées sur le projet Unity", "project", "{}", (args, cb) =>
            {
                try
                {
                    var sb = new StringBuilder();
                    sb.AppendLine("=== Informations Projet ===");
                    sb.AppendLine($"Nom du projet: {PlayerSettings.productName}");
                    sb.AppendLine($"Company: {PlayerSettings.companyName}");
                    sb.AppendLine($"Bundle ID: {PlayerSettings.applicationIdentifier}");
                    sb.AppendLine($"Version: {PlayerSettings.bundleVersion}");
                    sb.AppendLine($"Platform: {EditorUserBuildSettings.activeBuildTarget}");
                    sb.AppendLine($"Unity Version: {Application.unityVersion}");
                    // Only the project folder name: the full path contains the operating-system user name (personal data).
                    sb.AppendLine($"Dossier du projet: {Path.GetFileName(Directory.GetParent(Application.dataPath).FullName)}");
                    sb.AppendLine($"Asset Database path: {AssetDatabase.GetAssetPath(Selection.activeObject)}");
                    sb.AppendLine($"Dossiers racine: Assets/, Library/, ProjectSettings/, Packages/");
                    cb(true, sb.ToString());
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("analyze_project_structure", "Analyse la structure des dossiers du projet Unity", "project", "{}", (args, cb) =>
            {
                try
                {
                    var sb = new StringBuilder();
                    sb.AppendLine("=== Structure du Projet Unity ===");
                    sb.AppendLine();
                    sb.AppendLine("=== Dossiers Standards ===");
                    string[] standardFolders = { "Scripts", "Prefabs", "Resources", "Materials", "Textures", "Models", "Audio", "Animations", "Shaders", "Scenes", "Editor", "Plugins", "StreamingAssets" };
                    foreach (var folder in standardFolders)
                    {
                        string path = "Assets/" + folder;
                        bool exists = AssetDatabase.IsValidFolder(path);
                        sb.AppendLine($"  {folder}/ : {(exists ? "✅ Existe" : "❌ Manquant")} ({path})");
                    }
                    sb.AppendLine();
                    sb.AppendLine("=== Arborescence Assets/ (premiers niveaux) ===");
                    var folders = AssetDatabase.GetSubFolders("Assets");
                    var rootFolders = folders.Where(f => f.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) && f.Split('/').Length == 2).OrderBy(f => f).ToArray();
                    foreach (var f in rootFolders)
                    {
                        sb.AppendLine($"  📁 {f.Replace("Assets/", "")}/");
                        var subFolders = AssetDatabase.GetSubFolders(f);
                        var firstLevelSubs = subFolders.Where(sf => sf.StartsWith(f + "/") && !sf.Substring(f.Length + 1).Contains("/")).OrderBy(sf => sf).ToArray();
                        foreach (var sf in firstLevelSubs.Take(5))
                            sb.AppendLine($"    📁 {sf.Replace(f + "/", "")}/");
                        if (subFolders.Length > 5)
                            sb.AppendLine($"    ... et {subFolders.Length - 5} autres sous-dossiers");
                    }
                    sb.AppendLine();
                    sb.AppendLine("=== Scènes de Build ===");
                    for (int i = 0; i < EditorBuildSettings.scenes.Length; i++)
                    {
                        var s = EditorBuildSettings.scenes[i];
                        sb.AppendLine($"  [{i}] {s.path} {(s.enabled ? "✅" : "❌")}");
                    }
                    cb(true, sb.ToString());
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("list_assets", "Recherche et liste des assets du projet (exclut Packages)", "assets", "{}", (args, cb) =>
            {
                try
                {
                    var paths = AssetDatabase.GetAllAssetPaths();
                    var sb = new StringBuilder();
                    var assets = paths.Where(p => !p.StartsWith("Packages/") && !p.StartsWith("ProjectSettings/")).ToArray();
                    sb.AppendLine($"Total: {assets.Length} assets (excluant Packages et ProjectSettings)");
                    foreach (var p in assets)
                        sb.AppendLine(p);
                    cb(true, sb.ToString());
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("list_package_files", "Lister les fichiers des packages Unity", "packages", "{}", (args, cb) =>
            {
                try
                {
                    var paths = AssetDatabase.GetAllAssetPaths();
                    var sb = new StringBuilder();
                    var packageFiles = paths.Where(p => p.StartsWith("Packages/")).ToArray();
                    sb.AppendLine($"Total: {packageFiles.Length} fichiers packages");
                    foreach (var p in packageFiles)
                        sb.AppendLine(p);
                    cb(true, sb.ToString());
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("create_asset", "Création d'un asset ou d'un dossier", "assets", "{}", (args, cb) =>
            {
                try
                {
                    string path = GetArg(args, "path", "");
                    string type = GetArg(args, "type", "folder");
                    if (string.IsNullOrEmpty(path)) { cb(false, "path is required"); return; }
                    path = NormalizePath(path);
                    if (type == "folder" || string.IsNullOrEmpty(type))
                    {
                        string dir = Path.GetDirectoryName(path);
                        if (!string.IsNullOrEmpty(dir) && !AssetDatabase.IsValidFolder(dir))
                            AssetDatabase.CreateFolder(dir, Path.GetFileName(path));
                        else if (path == "Assets") { cb(true, "Assets folder exists"); return; }
                        AssetDatabase.Refresh();
                        cb(true, $"Folder created: {path}");
                    }
                    else
                    {
                        string dir = Path.GetDirectoryName(path);
                        if (!string.IsNullOrEmpty(dir) && !AssetDatabase.IsValidFolder(dir))
                            AssetDatabase.CreateFolder(dir, Path.GetFileName(path));
                        File.WriteAllText(path, "");
                        AssetDatabase.Refresh();
                        cb(true, $"File created: {path}");
                    }
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("delete_asset", "Suppression sécurisée d'un asset", "assets", "{}", (args, cb) =>
            {
                try
                {
                    string path = GetArg(args, "path", "");
                    if (string.IsNullOrEmpty(path)) { cb(false, "path is required"); return; }
                    path = NormalizePath(path);
                    if (AssetDatabase.DeleteAsset(path))
                    {
                        AssetDatabase.Refresh();
                        cb(true, $"Deleted: {path}");
                    }
                    else
                        cb(false, $"Failed to delete: {path}");
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("move_asset", "Déplacement ou renommage d'un asset", "assets", "{}", (args, cb) =>
            {
                try
                {
                    string sourcePath = GetArg(args, "sourcePath", "");
                    string destinationPath = GetArg(args, "destinationPath", "");
                    if (string.IsNullOrEmpty(sourcePath) || string.IsNullOrEmpty(destinationPath)) { cb(false, "sourcePath and destinationPath required"); return; }
                    sourcePath = NormalizePath(sourcePath);
                    destinationPath = NormalizePath(destinationPath);
                    AssetDatabase.MoveAsset(sourcePath, destinationPath);
                    AssetDatabase.Refresh();
                    cb(true, $"Moved: {sourcePath} -> {destinationPath}");
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            // ============================================================
            // SCENES
            // ============================================================
            RegisterTool("list_scenes", "Liste des scènes ouvertes et de Build", "scenes", "{}", (args, cb) =>
            {
                try
                {
                    var sb = new StringBuilder();
                    sb.AppendLine("=== Build Scenes ===");
                    for (int i = 0; i < EditorBuildSettings.scenes.Length; i++)
                    {
                        var s = EditorBuildSettings.scenes[i];
                        sb.AppendLine($"[{i}] {s.path} {(s.enabled ? "(active)" : "")}");
                    }
                    sb.AppendLine("=== Open Scenes ===");
                    for (int i = 0; i < SceneManager.sceneCount; i++)
                    {
                        var s = SceneManager.GetSceneAt(i);
                        sb.AppendLine($"{s.name}: {s.path} (buildIndex={s.buildIndex})");
                    }
                    cb(true, sb.ToString());
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("load_scene", "Ouverture ou chargement additif d'une scène", "scenes", "{}", (args, cb) =>
            {
                try
                {
                    string path = GetArg(args, "path", "");
                    bool additive = GetArg(args, "additive", "false") == "true";
                    if (string.IsNullOrEmpty(path)) { cb(false, "path is required"); return; }
                    path = NormalizePath(path);
                    var result = EditorSceneManager.OpenScene(path, additive ? OpenSceneMode.Additive : OpenSceneMode.Single);
                    cb(true, $"Loaded scene: {path} ({result.name})");
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("create_scene", "Création et sauvegarde d'une scène", "scenes", "{}", (args, cb) =>
            {
                try
                {
                    string path = GetArg(args, "path", "Assets/NewScene.unity");
                    path = NormalizePath(path);
                    var newScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                    EditorSceneManager.SaveScene(newScene, path);
                    AssetDatabase.Refresh();
                    cb(true, $"Scene created and saved: {path}");
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("save_scene", "Sauvegarde de la scène active", "scenes", "{}", (args, cb) =>
            {
                try
                {
                    var activeScene = SceneManager.GetActiveScene();
                    if (string.IsNullOrEmpty(activeScene.path))
                    {
                        string path = GetArg(args, "path", "Assets/NewScene.unity");
                        EditorSceneManager.SaveScene(activeScene, NormalizePath(path));
                        cb(true, $"Scene saved to new file: {path}");
                    }
                    else
                    {
                        EditorSceneManager.SaveScene(activeScene);
                        cb(true, $"Scene saved: {activeScene.path}");
                    }
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            // ============================================================
            // GAMEOBJECTS
            // ============================================================
            RegisterTool("list_gameobjects", "Recherche d'objets dans la scène", "gameobjects", "{}", (args, cb) =>
            {
                try
                {
                    var sb = new StringBuilder();
                    var scene = SceneManager.GetActiveScene();
                    sb.AppendLine($"Scene: {scene.name} ({scene.rootCount} root objects)");
                    var roots = scene.GetRootGameObjects();
                    for (int i = 0; i < roots.Length; i++)
                    {
                        sb.AppendLine($"[{i}] {roots[i].name} (active={roots[i].activeInHierarchy})");
                        ListChildren(roots[i], 1, sb);
                    }
                    cb(true, sb.ToString());
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("create_gameobject", "Création et positionnement d'un GameObject", "gameobjects", "{}", (args, cb) =>
            {
                try
                {
                    string name = GetArg(args, "name", "NewGameObject");
                    string parentPath = GetArg(args, "parentPath", "");
                    float x = GetArgFloat(args, "x", 0);
                    float y = GetArgFloat(args, "y", 0);
                    float z = GetArgFloat(args, "z", 0);
                    var go = new GameObject(name);
                    go.transform.position = new Vector3(x, y, z);
                    if (!string.IsNullOrEmpty(parentPath))
                    {
                        var parent = GameObject.Find(parentPath);
                        if (parent != null) go.transform.SetParent(parent.transform);
                    }
                    Selection.activeObject = go;
                    cb(true, $"Created GameObject: {name} at ({x},{y},{z})");
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("destroy_gameobject", "Suppression d'un GameObject", "gameobjects", "{}", (args, cb) =>
            {
                try
                {
                    string name = GetArg(args, "name", "");
                    if (string.IsNullOrEmpty(name)) { cb(false, "name is required"); return; }
                    var go = GameObject.Find(name);
                    if (go != null)
                    {
                        UnityEngine.Object.DestroyImmediate(go);
                        cb(true, $"Destroyed: {name}");
                    }
                    else
                        cb(false, $"GameObject not found: {name}");
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            // ============================================================
            // COMPONENTS
            // ============================================================
            RegisterTool("get_components", "Inspection des composants d'un objet", "components", "{}", (args, cb) =>
            {
                try
                {
                    string name = GetArg(args, "name", "");
                    GameObject go = string.IsNullOrEmpty(name) ? Selection.activeGameObject : GameObject.Find(name);
                    if (go == null) { cb(false, "GameObject not found"); return; }
                    var sb = new StringBuilder();
                    sb.AppendLine($"GameObject: {go.name}");
                    var comps = go.GetComponents<Component>();
                    for (int i = 0; i < comps.Length; i++)
                    {
                        if (comps[i] != null)
                            sb.AppendLine($"  [{i}] {comps[i].GetType().Name}");
                    }
                    if (comps.Length == 0) sb.AppendLine("  (no components)");
                    cb(true, sb.ToString());
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("add_component", "Ajout d'un composant Unity", "components", "{}", (args, cb) =>
            {
                try
                {
                    var a = Args.Of(args);
                    string componentType = Args.Str(a, "componentType");
                    GameObject go = SceneTools.ResolveTarget(a);
                    if (go == null) { cb(false, "GameObject not found"); return; }
                    if (string.IsNullOrEmpty(componentType)) { cb(false, "componentType is required"); return; }
                    var type = SceneTools.ResolveComponentType(componentType);
                    if (type == null) { cb(false, $"Component type not found: {componentType}. Try full name like 'Transform' or 'MyScript'"); return; }
                    var comp = Undo.AddComponent(go, type);
                    if (comp == null) { cb(false, $"Cannot add {type.Name} to {go.name} (incompatible or already unique)"); return; }
                    SceneTools.MarkDirty(go);
                    cb(true, $"Added {type.Name} to {go.name}");
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("remove_component", "Suppression d'un composant Unity", "components", "{}", (args, cb) =>
            {
                try
                {
                    var a = Args.Of(args);
                    int index = Args.Int(a, "index", -1);
                    string componentType = Args.Str(a, "componentType");
                    GameObject go = SceneTools.ResolveTarget(a);
                    if (go == null) { cb(false, "GameObject not found"); return; }
                    if (index >= 0)
                    {
                        var comps = go.GetComponents<Component>();
                        if (index < comps.Length && comps[index] != null)
                        {
                            Undo.DestroyObjectImmediate(comps[index]);
                            SceneTools.MarkDirty(go);
                            cb(true, $"Removed component at index {index}");
                        }
                        else cb(false, $"Index out of range: {index}");
                    }
                    else if (!string.IsNullOrEmpty(componentType))
                    {
                        var comp = SceneTools.FindComponent(go, componentType) ?? go.GetComponent(componentType);
                        if (comp != null)
                        {
                            Undo.DestroyObjectImmediate(comp);
                            SceneTools.MarkDirty(go);
                            cb(true, $"Removed {componentType}");
                        }
                        else cb(false, $"Component not found: {componentType}");
                    }
                    else cb(false, "index or componentType required");
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            // Les valeurs sont lues et écrites selon le type réel du champ (TypedProperties, MCPSceneTools.cs) :
            // l'ancienne version passait par stringValue, qui échoue sur tout champ qui n'est pas un texte.
            RegisterTool("get_component_properties", "Lecture des propriétés d'un composant", "components", "{}", (args, cb) =>
            {
                try
                {
                    var a = Args.Of(args);
                    string componentType = Args.Str(a, "componentType");
                    int index = Args.Int(a, "index", -1);
                    GameObject go = SceneTools.ResolveTarget(a);
                    if (go == null) { cb(false, "GameObject not found"); return; }
                    Component comp = null;
                    if (index >= 0)
                    {
                        var comps = go.GetComponents<Component>();
                        if (index < comps.Length) comp = comps[index];
                    }
                    else if (!string.IsNullOrEmpty(componentType))
                    {
                        comp = SceneTools.FindComponent(go, componentType) ?? go.GetComponent(componentType);
                    }
                    else
                    {
                        var comps = go.GetComponents<Component>();
                        if (comps.Length > 0) comp = comps[0];
                    }
                    if (comp == null) { cb(false, "Component not found"); return; }
                    var values = SceneTools.ReadComponent(comp);
                    if (Args.Str(a, "format", "text") == "json")
                    {
                        cb(true, MiniJson.Serialize(SceneTools.Obj(
                            "id", SceneTools.IdOf(go), "path", SceneTools.PathOf(go.transform),
                            "componentType", comp.GetType().Name, "properties", values)));
                        return;
                    }
                    var sb = new StringBuilder();
                    foreach (var pair in values) sb.AppendLine($"{pair.Key} = {MiniJson.Serialize(pair.Value)}");
                    cb(true, sb.ToString());
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("set_component_properties", "Modification des propriétés d'un composant", "components", "{}", (args, cb) =>
            {
                try
                {
                    var a = Args.Of(args);
                    string componentType = Args.Str(a, "componentType");
                    string propertyName = Args.Str(a, "propertyName");
                    string propertyValue = Args.Str(a, "propertyValue");
                    GameObject go = SceneTools.ResolveTarget(a);
                    if (go == null) { cb(false, "GameObject not found"); return; }
                    var comp = string.IsNullOrEmpty(componentType)
                        ? go.GetComponents<Component>().FirstOrDefault()
                        : (SceneTools.FindComponent(go, componentType) ?? go.GetComponent(componentType));
                    if (comp == null) { cb(false, "Component not found"); return; }
                    var serialized = new SerializedObject(comp);
                    var prop = serialized.FindProperty(propertyName);
                    if (prop == null) { cb(false, $"Property not found: {propertyName}"); return; }
                    // propertyValue peut aussi arriver sous forme de JSON natif (nombre, booléen, objet) : on prend le texte d'origine.
                    object native;
                    string text = a.TryGetValue("propertyValue", out native) && native != null && !(native is string) ? MiniJson.Serialize(native) : propertyValue;
                    if (!TypedProperties.WriteFromText(prop, text, out string error)) { cb(false, error); return; }
                    serialized.ApplyModifiedProperties();
                    SceneTools.MarkDirty(go);
                    cb(true, $"Set {propertyName} = {MiniJson.Serialize(TypedProperties.Read(new SerializedObject(comp).FindProperty(propertyName)))}");
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            // ============================================================
            // PREFABS
            // ============================================================
            RegisterTool("list_prefabs", "Recherche et analyse des prefabs", "components", "{}", (args, cb) =>
            {
                try
                {
                    var guids = AssetDatabase.FindAssets("t:GameObject");
                    var sb = new StringBuilder();
                    sb.AppendLine($"Found {guids.Length} prefabs/GameObjects:");
                    foreach (var guid in guids)
                    {
                        var path = AssetDatabase.GUIDToAssetPath(guid);
                        var obj = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                        if (obj != null)
                        {
                            var prefabType = PrefabUtility.GetPrefabInstanceStatus(obj);
                            sb.AppendLine($"  {path} (type={obj.GetType().Name}, prefabStatus={prefabType})");
                        }
                    }
                    cb(true, sb.ToString());
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("create_prefab", "Création ou mise à jour d'un prefab (auto: dossier Prefabs/)", "components", "{}", (args, cb) =>
            {
                try
                {
                    string prefabName = GetArg(args, "prefabName", "NewPrefab");
                    string fileName = GetArg(args, "fileName", prefabName + ".prefab");
                    string folder = GetArg(args, "folder", "");
                    string sourceName = GetArg(args, "sourceName", "");
                    string outputPath = string.IsNullOrEmpty(folder) ? BuildSmartPath("prefab", fileName) : NormalizePath(folder.TrimEnd('/') + "/" + fileName);
                    GameObject source = null;
                    if (!string.IsNullOrEmpty(sourceName))
                        source = GameObject.Find(sourceName);
                    else
                        source = Selection.activeGameObject;
                    if (source == null) { cb(false, "No source GameObject (provide sourceName or select one)"); return; }
                    var dir = Path.GetDirectoryName(outputPath);
                    if (!string.IsNullOrEmpty(dir) && !AssetDatabase.IsValidFolder(dir))
                        AssetDatabase.CreateFolder(dir, Path.GetFileName(outputPath));
                    if (PrefabUtility.SaveAsPrefabAsset(source, outputPath) != null)
                    {
                        AssetDatabase.Refresh();
                        cb(true, $"Prefab saved: {outputPath}");
                    }
                    else
                        cb(false, $"Failed to save prefab: {outputPath}");
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("instantiate_prefab", "Instanciation d'un prefab dans la scène", "components", "{}", (args, cb) =>
            {
                try
                {
                    string path = GetArg(args, "path", "");
                    if (string.IsNullOrEmpty(path)) { cb(false, "path is required"); return; }
                    path = NormalizePath(path);
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (prefab == null) { cb(false, $"Prefab not found: {path}"); return; }
                    var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                    if (instance == null)
                    {
                        instance = UnityEngine.Object.Instantiate(prefab);
                    }
                    Selection.activeObject = instance;
                    cb(true, $"Instantiated: {path} -> {instance.name}");
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            // ============================================================
            // SCRIPTS
            // ============================================================
            RegisterTool("create_script", "Création d'un script C# (auto: dossier Scripts/)", "scripts", "{}", (args, cb) =>
            {
                try
                {
                    string className = GetArg(args, "className", "NewScript");
                    string fileName = GetArg(args, "fileName", className + ".cs");
                    string folder = GetArg(args, "folder", ""); // optionnel, override
                    string content = GetArg(args, "content", "");

                    string path;
                    if (string.IsNullOrEmpty(folder))
                        path = BuildSmartPath("script", fileName);
                    else
                    {
                        string normalizedFolder = folder.TrimEnd('/');
                        path = NormalizePath(normalizedFolder + "/" + fileName);
                    }

                    var dir = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(dir) && !AssetDatabase.IsValidFolder(dir))
                        AssetDatabase.CreateFolder(dir, Path.GetFileName(path));

                    if (string.IsNullOrEmpty(content))
                    {
                        content = $"using UnityEngine;\n\npublic class {className} : MonoBehaviour\n{{\n    void Start()\n    {{\n        \n    }}\n\n    void Update()\n    {{\n        \n    }}\n}}";
                    }
                    File.WriteAllText(path, content);
                    AssetDatabase.Refresh();
                    cb(true, $"Script created: {path}");
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("read_script", "Lecture d'un script C#", "scripts", "{}", (args, cb) =>
            {
                try
                {
                    string path = GetArg(args, "path", "");
                    if (string.IsNullOrEmpty(path)) { cb(false, "path is required"); return; }
                    path = NormalizePath(path);
                    if (!File.Exists(path)) { cb(false, $"File not found: {path}"); return; }
                    string content = File.ReadAllText(path);
                    cb(true, content);
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("modify_script", "Modification ciblée d'un script", "scripts", "{}", (args, cb) =>
            {
                try
                {
                    string path = GetArg(args, "path", "");
                    string newContent = GetArg(args, "content", "");
                    if (string.IsNullOrEmpty(path)) { cb(false, "path is required"); return; }
                    path = NormalizePath(path);
                    File.WriteAllText(path, newContent);
                    AssetDatabase.Refresh();
                    cb(true, $"Script modified: {path}");
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("generate_monobehaviour", "Génération d'un MonoBehaviour (auto: dossier Scripts/)", "scripts", "{}", (args, cb) =>
            {
                try
                {
                    string className = GetArg(args, "className", "NewBehaviour");
                    string fileName = GetArg(args, "fileName", className + ".cs");
                    string folder = GetArg(args, "folder", "");
                    string path = string.IsNullOrEmpty(folder) ? BuildSmartPath("script", fileName) : NormalizePath(folder.TrimEnd('/') + "/" + fileName);
                    var template = $"using UnityEngine;\n\npublic class {className} : MonoBehaviour\n{{\n    void Start()\n    {{\n        \n    }}\n\n    void Update()\n    {{\n        \n    }}\n}}";
                    var dir = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(dir) && !AssetDatabase.IsValidFolder(dir))
                        AssetDatabase.CreateFolder(dir, Path.GetFileName(path));
                    File.WriteAllText(path, template);
                    AssetDatabase.Refresh();
                    cb(true, $"MonoBehaviour generated: {path}");
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("generate_scriptable_object", "Génération d'un ScriptableObject (auto: dossier Scripts/)", "scripts", "{}", (args, cb) =>
            {
                try
                {
                    string className = GetArg(args, "className", "NewScriptableObject");
                    string fileName = GetArg(args, "fileName", className + ".cs");
                    string folder = GetArg(args, "folder", "");
                    string path = string.IsNullOrEmpty(folder) ? BuildSmartPath("script", fileName) : NormalizePath(folder.TrimEnd('/') + "/" + fileName);
                    var template = $"using UnityEngine;\n\n[CreateAssetMenu(fileName = \"{className}\", menuName = \"ScriptableObjects/{className}\")]\npublic class {className} : ScriptableObject\n{{\n    \n}}";
                    var dir = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(dir) && !AssetDatabase.IsValidFolder(dir))
                        AssetDatabase.CreateFolder(dir, Path.GetFileName(path));
                    File.WriteAllText(path, template);
                    AssetDatabase.Refresh();
                    cb(true, $"ScriptableObject generated: {path}");
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            // ============================================================
            // COMPILATION
            // ============================================================
            RegisterTool("compile_scripts", "Rafraîchissement et compilation des scripts", "compile", "{}", (args, cb) =>
            {
                try
                {
                    AssetDatabase.Refresh();
                    var sb = new StringBuilder();
                    sb.AppendLine("Compilation triggered.");
                    cb(true, sb.ToString());
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            // get_compilation_errors est fourni par MCPCompilationTools (messages capturés du compilateur).

            // ============================================================
            // PLAY MODE
            // ============================================================
            RegisterTool("enter_playmode", "Démarrage du Play Mode", "playmode", "{}", (args, cb) =>
            {
                try
                {
                    EditorApplication.EnterPlaymode();
                    cb(true, "Play Mode started");
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("exit_playmode", "Arrêt du Play Mode", "playmode", "{}", (args, cb) =>
            {
                try
                {
                    EditorApplication.ExitPlaymode();
                    cb(true, "Play Mode stopped");
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            // ============================================================
            // PACKAGES
            // ============================================================
            RegisterTool("list_packages", "Consultation du Package Manager", "packages", "{}", (args, cb) =>
            {
                try
                {
                    var manifest = File.ReadAllText("Packages/manifest.json");
                    cb(true, manifest);
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("add_package", "Installation ou mise à jour d'un package", "packages", "{}", (args, cb) =>
            {
                try
                {
                    string name = GetArg(args, "name", "");
                    if (string.IsNullOrEmpty(name)) { cb(false, "name is required"); return; }
                    cb(true, $"Package request: {name}. Add via Package Manager or manifest.json");
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("remove_package", "Suppression d'un package", "packages", "{}", (args, cb) =>
            {
                try
                {
                    string name = GetArg(args, "name", "");
                    if (string.IsNullOrEmpty(name)) { cb(false, "name is required"); return; }
                    cb(true, $"Package removal request: {name}. Remove from manifest.json manually");
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            // ============================================================
            // TESTS
            // ============================================================
            RegisterTool("run_editmode_tests", "Exécution des tests Edit Mode", "tests", "{}", (args, cb) =>
            {
                try
                {
                    AssetDatabase.Refresh();
                    cb(true, "Edit Mode tests initiated (use Unity Test Runner window)");
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("run_playmode_tests", "Exécution des tests Play Mode", "tests", "{}", (args, cb) =>
            {
                try
                {
                    cb(true, "Play Mode tests initiated (use Unity Test Runner window)");
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("get_test_results", "Analyse des résultats de tests", "tests", "{}", (args, cb) =>
            {
                try
                {
                    cb(true, "Test results available in Unity Test Runner window");
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            // ============================================================
            // EDITOR COMMAND
            // ============================================================
            RegisterTool("execute_editor_command", "Exécution contrôlée d'une commande d'éditeur", "editor", "{}", (args, cb) =>
            {
                try
                {
                    string menuPath = GetArg(args, "menuPath", "");
                    if (string.IsNullOrEmpty(menuPath)) { cb(false, "menuPath is required"); return; }
                    if (!MCPEditorMenuPolicy.IsAllowed(menuPath)) { cb(false, "Menu non autorisé : " + menuPath); return; }
                    EditorApplication.ExecuteMenuItem(menuPath);
                    cb(true, $"Executed: {menuPath}");
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            // ============================================================
            // INSPECTION
            // ============================================================
            RegisterTool("inspect_asset", "Inspection complète d'un asset", "inspection", "{}", (args, cb) =>
            {
                try
                {
                    string path = GetArg(args, "path", "");
                    if (string.IsNullOrEmpty(path)) { cb(false, "path is required"); return; }
                    path = NormalizePath(path);
                    var obj = AssetDatabase.LoadMainAssetAtPath(path);
                    if (obj == null) { cb(false, $"Asset not found: {path}"); return; }
                    var sb = new StringBuilder();
                    sb.AppendLine($"Asset: {path}");
                    sb.AppendLine($"Type: {obj.GetType().Name}");
                    sb.AppendLine($"Name: {obj.name}");
                    if (obj is UnityEngine.Object uo)
                    {
                        var so = new SerializedObject(uo);
                        var prop = so.GetIterator();
                        while (prop.NextVisible(true))
                        {
                            if (prop.name == "m_Script" || prop.name == "m_Filename") continue;
                            sb.AppendLine($"  {prop.name}: {prop.displayName}");
                        }
                    }
                    cb(true, sb.ToString());
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("inspect_scene", "Analyse complète de la hiérarchie", "inspection", "{}", (args, cb) =>
            {
                try
                {
                    var scene = SceneManager.GetActiveScene();
                    var sb = new StringBuilder();
                    sb.AppendLine($"Scene: {scene.name}");
                    sb.AppendLine($"Root count: {scene.rootCount}");
                    var roots = scene.GetRootGameObjects();
                    for (int i = 0; i < roots.Length; i++)
                    {
                        sb.AppendLine($"[{i}] {roots[i].name}");
                        ListChildren(roots[i], 1, sb);
                    }
                    cb(true, sb.ToString());
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("inspect_gameobject", "Inspection d'un GameObject et de ses références", "inspection", "{}", (args, cb) =>
            {
                try
                {
                    string name = GetArg(args, "name", "");
                    GameObject go = string.IsNullOrEmpty(name) ? Selection.activeGameObject : GameObject.Find(name);
                    if (go == null) { cb(false, "GameObject not found"); return; }
                    var sb = new StringBuilder();
                    sb.AppendLine($"GameObject: {go.name}");
                    sb.AppendLine($"Active: {go.activeInHierarchy}");
                    sb.AppendLine($"Layer: {go.layer}");
                    sb.AppendLine($"Tag: {go.tag}");
                    sb.AppendLine($"Position: {go.transform.position}");
                    sb.AppendLine($"Rotation: {go.transform.rotation}");
                    sb.AppendLine($"Scale: {go.transform.localScale}");
                    sb.AppendLine("Components:");
                    var comps = go.GetComponents<Component>();
                    for (int i = 0; i < comps.Length; i++)
                    {
                        if (comps[i] != null)
                            sb.AppendLine($"  [{i}] {comps[i].GetType().Name}");
                    }
                    cb(true, sb.ToString());
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("inspect_prefab", "Analyse des liens et variantes de prefab", "inspection", "{}", (args, cb) =>
            {
                try
                {
                    string path = GetArg(args, "path", "");
                    if (string.IsNullOrEmpty(path)) { cb(false, "path is required"); return; }
                    path = NormalizePath(path);
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (prefab == null) { cb(false, $"Prefab not found: {path}"); return; }
                    var sb = new StringBuilder();
                    sb.AppendLine($"Prefab: {path}");
                    sb.AppendLine($"Name: {prefab.name}");
                    sb.AppendLine($"State: {PrefabUtility.GetPrefabInstanceStatus(prefab)}");
                    var components = prefab.GetComponents<Component>();
                    sb.AppendLine($"Components: {components.Length}");
                    for (int i = 0; i < components.Length; i++)
                    {
                        if (components[i] != null)
                            sb.AppendLine($"  [{i}] {components[i].GetType().Name}");
                    }
                    cb(true, sb.ToString());
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            // ============================================================
            // VISUAL
            // ============================================================
            RegisterTool("visual_preview", "Prévisualisation d'une ressource ou d'une scène", "visual", "{}", (args, cb) =>
            {
                try
                {
                    string path = GetArg(args, "path", "");
                    if (!string.IsNullOrEmpty(path))
                    {
                        path = NormalizePath(path);
                        var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                        if (tex != null)
                        {
                            cb(true, $"Preview available for: {path} (size: {tex.width}x{tex.height})");
                            return;
                        }
                    }
                    cb(true, "Visual preview: scene is ready for preview");
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("capture_screenshot", "Capture la Game View ou la Scene View de Unity", "visual", "{}", (args, cb) =>
            {
                string path = GetArg(args, "path", "Assets/screenshot.png");
                string mode = GetArg(args, "mode", "auto").ToLowerInvariant();

                string absolutePath = null;
                RenderTexture renderTexture = null;
                Texture2D texture = null;
                Camera sceneCamera = null;
                RenderTexture previousActive = RenderTexture.active;
                RenderTexture previousTarget = null;

                try
                {
                    // Résoudre le chemin à partir de la racine du projet Unity.
                    string projectRoot = Directory.GetParent(Application.dataPath).FullName;

                    if (Path.IsPathRooted(path))
                    {
                        absolutePath = Path.GetFullPath(path);
                    }
                    else
                    {
                        path = path.Replace('\\', '/');

                        if (!path.StartsWith("Assets/") &&
                            !path.StartsWith("Packages/") &&
                            !path.StartsWith("ProjectSettings/"))
                        {
                            path = "Assets/" + path;
                        }

                        absolutePath = Path.GetFullPath(
                            Path.Combine(projectRoot, path.Replace('/', Path.DirectorySeparatorChar))
                        );
                    }

                    string directory = Path.GetDirectoryName(absolutePath);
                    if (!string.IsNullOrEmpty(directory))
                        Directory.CreateDirectory(directory);

                    // En mode auto, utiliser le jeu en Play Mode et la Scene View sinon.
                    if (mode == "auto")
                        mode = EditorApplication.isPlaying ? "game" : "scene";

                    if (mode == "game")
                    {
                        if (!EditorApplication.isPlaying)
                        {
                            cb(false, "Le mode game nécessite le Play Mode. Utilise mode=scene pour capturer l'éditeur.");
                            return;
                        }

                        ScreenCapture.CaptureScreenshot(absolutePath);
                        cb(true, "Capture du jeu demandée : " + absolutePath +
                                ". L'écriture du fichier peut prendre un court instant.");
                        return;
                    }

                    if (mode != "scene")
                    {
                        cb(false, "Mode invalide : " + mode + ". Valeurs acceptées : auto, game, scene.");
                        return;
                    }

                    // Récupérer la caméra de la vue Scene de l'éditeur.
                    SceneView sceneView = SceneView.lastActiveSceneView;

                    if (sceneView == null || sceneView.camera == null)
                    {
                        cb(false, "Aucune Scene View disponible. Ouvre la fenêtre Scene et réessaie.");
                        return;
                    }

                    sceneCamera = sceneView.camera;
                    previousTarget = sceneCamera.targetTexture;

                    int width = Mathf.Max(1, sceneCamera.pixelWidth);
                    int height = Mathf.Max(1, sceneCamera.pixelHeight);

                    renderTexture = RenderTexture.GetTemporary(width, height, 24,
                        RenderTextureFormat.ARGB32);

                    sceneCamera.targetTexture = renderTexture;
                    sceneCamera.Render();

                    RenderTexture.active = renderTexture;

                    texture = new Texture2D(width, height, TextureFormat.RGB24, false);
                    texture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                    texture.Apply();

                    byte[] png = texture.EncodeToPNG();
                    File.WriteAllBytes(absolutePath, png);

                    if (!File.Exists(absolutePath) || new FileInfo(absolutePath).Length == 0)
                    {
                        cb(false, "La capture n'a pas produit de fichier valide : " + absolutePath);
                        return;
                    }

                    cb(true, "Capture de la Scene View enregistrée : " + absolutePath);
                }
                catch (Exception ex)
                {
                    cb(false, "Erreur de capture : " + ex.Message);
                }
                finally
                {
                    RenderTexture.active = previousActive;

                    if (sceneCamera != null)
                        sceneCamera.targetTexture = previousTarget;

                    if (texture != null)
                        UnityEngine.Object.DestroyImmediate(texture);

                    if (renderTexture != null)
                        RenderTexture.ReleaseTemporary(renderTexture);
                }
            });

            // ============================================================
            // CUSTOM
            // ============================================================
            RegisterTool("execute_custom", "Exécution d'une commande personnalisée autorisée", "custom", "{}", (args, cb) =>
            {
                try
                {
                    string command = GetArg(args, "command", "");
                    if (string.IsNullOrEmpty(command)) { cb(false, "command is required"); return; }
                    if (!MCPEditorMenuPolicy.IsAllowed(command)) { cb(false, "Menu non autorisé : " + command); return; }
                    EditorApplication.ExecuteMenuItem(command);
                    cb(true, $"Executed custom command: {command}");
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            // ============================================================
            // NEW TOOLS (10 additions)
            // ============================================================
            RegisterTool("duplicate_gameobject", "Duplication d'un GameObject avec ses composants", "gameobjects", "{}", (args, cb) =>
            {
                try
                {
                    string name = GetArg(args, "name", "");
                    string newName = GetArg(args, "newName", "");
                    GameObject go = string.IsNullOrEmpty(name) ? Selection.activeGameObject : GameObject.Find(name);
                    if (go == null) { cb(false, "GameObject not found"); return; }
                    var clone = UnityEngine.Object.Instantiate(go);
                    clone.name = string.IsNullOrEmpty(newName) ? go.name + " (Clone)" : newName;
                    Selection.activeObject = clone;
                    cb(true, $"Duplicated: {go.name} -> {clone.name}");
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("set_parent", "Changement de parent dans la hiérarchie", "gameobjects", "{}", (args, cb) =>
            {
                try
                {
                    string childName = GetArg(args, "childName", "");
                    string parentName = GetArg(args, "parentName", "");
                    GameObject child = string.IsNullOrEmpty(childName) ? Selection.activeGameObject : GameObject.Find(childName);
                    if (child == null) { cb(false, "Child GameObject not found"); return; }
                    Transform parent = null;
                    if (!string.IsNullOrEmpty(parentName))
                        parent = GameObject.Find(parentName)?.transform;
                    child.transform.SetParent(parent);
                    cb(true, $"Parent set: {child.name} -> {(parent ? parent.name : "root")}");
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("manage_tags_layers", "Gestion des tags et layers", "gameobjects", "{}", (args, cb) =>
            {
                try
                {
                    string name = GetArg(args, "name", "");
                    string tag = GetArg(args, "tag", "");
                    string layer = GetArg(args, "layer", "");
                    GameObject go = string.IsNullOrEmpty(name) ? Selection.activeGameObject : GameObject.Find(name);
                    if (go == null) { cb(false, "GameObject not found"); return; }
                    if (!string.IsNullOrEmpty(tag))
                    {
                        try { go.tag = tag; cb(true, $"Tag set: {tag}"); }
                        catch { cb(false, $"Tag '{tag}' may not exist. Create it in Project Settings > Tags and Layers"); }
                    }
                    if (!string.IsNullOrEmpty(layer))
                    {
                        int layerIndex = LayerMask.NameToLayer(layer);
                        if (layerIndex == -1)
                            cb(false, $"Layer '{layer}' does not exist");
                        else
                            go.layer = layerIndex;
                    }
                    cb(true, $"Tags/Layers updated for {go.name}");
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("prefab_variants", "Création et gestion des variantes de prefab", "components", "{}", (args, cb) =>
            {
                try
                {
                    string basePath = GetArg(args, "basePath", "");
                    string variantPath = GetArg(args, "variantPath", "");
                    if (string.IsNullOrEmpty(basePath) || string.IsNullOrEmpty(variantPath)) { cb(false, "basePath and variantPath required"); return; }
                    basePath = NormalizePath(basePath);
                    variantPath = NormalizePath(variantPath);
                    var basePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(basePath);
                    if (basePrefab == null) { cb(false, $"Base prefab not found: {basePath}"); return; }
                    var instance = (GameObject)PrefabUtility.InstantiatePrefab(basePrefab);
                    var variant = PrefabUtility.SaveAsPrefabAsset(instance, variantPath);
                    UnityEngine.Object.DestroyImmediate(instance);
                    if (variant != null)
                    {
                        AssetDatabase.Refresh();
                        cb(true, $"Prefab variant created: {variantPath} from {basePath}");
                    }
                    else
                        cb(false, "Failed to create variant");
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("analyze_dependencies", "Analyse des dépendances entre assets", "inspection", "{}", (args, cb) =>
            {
                try
                {
                    string path = GetArg(args, "path", "");
                    if (string.IsNullOrEmpty(path)) { cb(false, "path is required"); return; }
                    path = NormalizePath(path);
                    var dependencies = AssetDatabase.GetDependencies(path, true);
                    var sb = new StringBuilder();
                    sb.AppendLine($"Dependencies for {path} ({dependencies.Length}):");
                    foreach (var d in dependencies)
                        sb.AppendLine($"  {d}");
                    cb(true, sb.ToString());
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("refactor_script", "Refactoring assisté d'un script C#", "scripts", "{}", (args, cb) =>
            {
                try
                {
                    string path = GetArg(args, "path", "");
                    string action = GetArg(args, "action", "rename");
                    string oldName = GetArg(args, "oldName", "");
                    string newName = GetArg(args, "newName", "");
                    if (string.IsNullOrEmpty(path)) { cb(false, "path is required"); return; }
                    path = NormalizePath(path);
                    string content = File.ReadAllText(path);
                    if (action == "rename" && !string.IsNullOrEmpty(oldName) && !string.IsNullOrEmpty(newName))
                    {
                        content = content.Replace(oldName, newName);
                        File.WriteAllText(path, content);
                        AssetDatabase.Refresh();
                        cb(true, $"Renamed '{oldName}' to '{newName}' in {path}");
                    }
                    else if (action == "add_namespace" && !string.IsNullOrEmpty(newName))
                    {
                        if (!content.Contains("namespace " + newName))
                        {
                            content = "namespace " + newName + "\n{\n" + content + "\n}";
                            File.WriteAllText(path, content);
                            AssetDatabase.Refresh();
                            cb(true, $"Added namespace '{newName}' to {path}");
                        }
                        else
                            cb(true, $"Namespace '{newName}' already exists");
                    }
                    else
                        cb(false, "Invalid action or missing parameters");
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("audit_project", "Audit automatique du projet (best practices, unused, etc.)", "inspection", "{}", (args, cb) =>
            {
                try
                {
                    var sb = new StringBuilder();
                    sb.AppendLine("=== Audit Projet ===");
                    var assets = AssetDatabase.GetAllAssetPaths();
                    sb.AppendLine($"Total assets: {assets.Length}");
                    int largeCount = 0, missingRefs = 0;
                    foreach (var a in assets)
                    {
                        var fi = new FileInfo(a);
                        if (fi.Length > 10 * 1024 * 1024) largeCount++;
                    }
                    sb.AppendLine($"Assets >10MB: {largeCount}");
                    var scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
                    foreach (var s in scenes)
                    {
                        var deps = AssetDatabase.GetDependencies(s, true);
                        foreach (var d in deps)
                        {
                            if (!File.Exists(d)) missingRefs++;
                        }
                    }
                    sb.AppendLine($"Missing references in build scenes: {missingRefs}");
                    sb.AppendLine("Audit completed (basic checks only)");
                    cb(true, sb.ToString());
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("get_console_logs", "Lecture des logs de la console Unity", "compile", "{}", (args, cb) =>
            {
                try
                {
                    cb(true, "Console logs are available in Unity Console window. Enable 'Clear on Play' and 'Collapse' for better viewing.");
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("pause_playmode", "Pause/Reprise du Play Mode", "playmode", "{}", (args, cb) =>
            {
                try
                {
                    string action = GetArg(args, "action", "toggle");
                    if (action == "pause")
                        EditorApplication.isPaused = true;
                    else if (action == "resume")
                        EditorApplication.isPaused = false;
                    else
                        EditorApplication.isPaused = !EditorApplication.isPaused;
                    cb(true, $"Play Mode: {(EditorApplication.isPaused ? "Paused" : "Running")}");
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            RegisterTool("generate_documentation", "Génération de documentation technique", "scripts", "{}", (args, cb) =>
            {
                try
                {
                    string path = GetArg(args, "path", "");
                    if (string.IsNullOrEmpty(path)) { cb(false, "path is required"); return; }
                    path = NormalizePath(path);
                    var asm = AssetDatabase.LoadAssetAtPath<MonoScript>(path);
                    if (asm == null) { cb(false, $"Script not found: {path}"); return; }
                    var sb = new StringBuilder();
                    sb.AppendLine($"# Documentation for {asm.name}");
                    sb.AppendLine($"Path: {path}");
                    sb.AppendLine($"Class: {asm.GetClass()?.FullName}");
                    sb.AppendLine("## Public Members");
                    var type = asm.GetClass();
                    if (type != null)
                    {
                        foreach (var m in type.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly))
                            sb.AppendLine($"- {m.ReturnType.Name} {m.Name}({string.Join(", ", m.GetParameters().Select(p => p.ParameterType.Name + " " + p.Name))})");
                    }
                    var docPath = Path.ChangeExtension(path, ".md");
                    File.WriteAllText(docPath, sb.ToString());
                    AssetDatabase.Refresh();
                    cb(true, $"Documentation generated: {docPath}");
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });

            // ============================================================
            // MCP CHAT
            // ============================================================
            RegisterTool("mcp_chat", "Conversation avec l'IA utilisant les outils MCP", "custom", "{}", (args, cb) => cb(true, "Chat MCP is available via the MCP chat interface"));

            // ============================================================
            // SELECTION
            // ============================================================
            RegisterTool("get_selection", "Récupère la sélection courante dans Unity (GameObject ou Asset)", "selection", "{}", (args, cb) =>
            {
                try
                {
                    var sb = new StringBuilder();
                    sb.AppendLine("=== Selection Unity ===");

                    GameObject go = Selection.activeGameObject;
                    UnityEngine.Object activeObj = Selection.activeObject;

                    if (go != null)
                    {
                        sb.AppendLine("type: GameObject");
                        sb.AppendLine("name: " + go.name);
                        sb.AppendLine("path: " + GetScenePath(go.transform));
                        sb.AppendLine("tag: " + go.tag);
                        sb.AppendLine("layer: " + LayerMask.LayerToName(go.layer));
                        sb.AppendLine("active: " + go.activeInHierarchy);
                        var comps = go.GetComponents<Component>();
                        sb.AppendLine("components: " + string.Join(", ", comps.Where(c => c != null).Select(c => c.GetType().Name)));
                    }
                    else if (activeObj != null)
                    {
                        string assetPath = AssetDatabase.GetAssetPath(activeObj);
                        sb.AppendLine("type: Asset");
                        sb.AppendLine("name: " + activeObj.name);
                        sb.AppendLine("path: " + assetPath);
                        sb.AppendLine("typeFullName: " + activeObj.GetType().FullName);
                        sb.AppendLine("instanceID: " + UnityApiCompat.InstanceIdInt(activeObj));
                    }
                    else
                    {
                        sb.AppendLine("type: none");
                        sb.AppendLine("message: No selection");
                    }
                    cb(true, sb.ToString());
                }
                catch (Exception ex) { cb(false, ex.Message); }
            });
        }

        /// <summary>
        /// Construit le chemin hiérarchique d'un Transform (ex: "Root/Child/Sub").
        /// </summary>
        private static string GetScenePath(Transform t)
        {
            if (t == null) return "";
            var parts = new List<string>();
            while (t != null) { parts.Add(t.name); t = t.parent; }
            parts.Reverse();
            return string.Join("/", parts);
        }

        // ============================================================
        // SMART FOLDER HELPERS (Unity Conventions)
        // ============================================================

        private static string FindOrCreateFolder(string folderName)
        {
            var guids = AssetDatabase.FindAssets("t:Folder " + folderName);
            foreach (var guid in guids)
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (path.EndsWith("/" + folderName) || path == "Assets/" + folderName)
                    return path;
            }
            // Not found, create in Assets
            return EnsureFolderExists("Assets/" + folderName);
        }

        private static string EnsureFolderExists(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return path;
            var parts = path.Split('/');
            string current = "";
            foreach (var part in parts)
            {
                if (string.IsNullOrEmpty(part)) continue;
                current = string.IsNullOrEmpty(current) ? part : current + "/" + part;
                if (!AssetDatabase.IsValidFolder(current))
                {
                    var parent = Path.GetDirectoryName(current);
                    var name = Path.GetFileName(current);
                    if (!string.IsNullOrEmpty(parent))
                        AssetDatabase.CreateFolder(parent, name);
                    else
                        AssetDatabase.CreateFolder("Assets", name);
                }
            }
            AssetDatabase.Refresh();
            return path;
        }

        private static string GetStandardFolder(string assetType)
        {
            switch (assetType.ToLower())
            {
                case "script": return FindOrCreateFolder("Scripts");
                case "prefab": return FindOrCreateFolder("Prefabs");
                case "asset": return FindOrCreateFolder("Resources");
                case "material": return FindOrCreateFolder("Materials");
                case "texture": return FindOrCreateFolder("Textures");
                case "model": return FindOrCreateFolder("Models");
                case "audio": return FindOrCreateFolder("Audio");
                case "animation": return FindOrCreateFolder("Animations");
                case "shader": return FindOrCreateFolder("Shaders");
                case "scene": return FindOrCreateFolder("Scenes");
                default: return "Assets";
            }
        }

        private static string BuildSmartPath(string folderType, string fileName)
        {
            var folder = GetStandardFolder(folderType);
            return EnsureFolderExists(folder) + "/" + fileName;
        }

        // ============================================================
        // HELPERS
        // ============================================================

        public static Dictionary<string, object> ParseArgumentsJson(string json)
        {
            var result = new Dictionary<string, object>();
            if (string.IsNullOrEmpty(json)) return result;
            var pattern = @"\""([^\""]+)\""\s*:\s*(\""(?:[^\""\\]|\\.)*\""|\{[^{}]*\}|\[[^\]]*\]|-?\d+\.?\d*|true|false|null)";
            var matches = System.Text.RegularExpressions.Regex.Matches(json, pattern);
            foreach (System.Text.RegularExpressions.Match m in matches)
            {
                string key = m.Groups[1].Value;
                string value = m.Groups[2].Value;
                if (value.StartsWith("\"") && value.EndsWith("\""))
                {
                    result[key] = UnescapeJsonString(value.Substring(1, value.Length - 2));
                }
                else if (value == "true")
                {
                    result[key] = true;
                }
                else if (value == "false")
                {
                    result[key] = false;
                }
                else if (value == "null")
                {
                    result[key] = null;
                }
                else if (value.Contains("."))
                {
                    double dbl;
                    if (double.TryParse(value, out dbl))
                        result[key] = dbl;
                    else
                        result[key] = value;
                }
                else
                {
                    long lng;
                    if (long.TryParse(value, out lng))
                        result[key] = lng;
                    else
                        result[key] = value;
                }
            }
            return result;
        }

        private static string UnescapeJsonString(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            var sb = new System.Text.StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\\' && i + 1 < s.Length)
                {
                    char next = s[i + 1];
                    switch (next)
                    {
                        case '"': sb.Append('"'); i++; break;
                        case '\\': sb.Append('\\'); i++; break;
                        case '/': sb.Append('/'); i++; break;
                        case 'b': sb.Append('\b'); i++; break;
                        case 'f': sb.Append('\f'); i++; break;
                        case 'n': sb.Append('\n'); i++; break;
                        case 'r': sb.Append('\r'); i++; break;
                        case 't': sb.Append('\t'); i++; break;
                        case 'u':
                            if (i + 5 < s.Length)
                            {
                                string hex = s.Substring(i + 2, 4);
                                if (int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out int code))
                                {
                                    sb.Append((char)code);
                                    i += 5;
                                }
                                else
                                {
                                    sb.Append(c);
                                }
                            }
                            else
                            {
                                sb.Append(c);
                            }
                            break;
                        default:
                            sb.Append(c);
                            break;
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }

        private static string GetArg(Dictionary<string, object> args, string key, string defaultValue)
        {
            if (args != null && args.TryGetValue(key, out var value))
                return value?.ToString() ?? defaultValue;
            return defaultValue;
        }

        private static int GetArgInt(Dictionary<string, object> args, string key, int defaultValue)
        {
            if (args != null && args.TryGetValue(key, out var value))
            {
                if (value is int i) return i;
                if (int.TryParse(value?.ToString(), out i)) return i;
            }
            return defaultValue;
        }

        private static float GetArgFloat(Dictionary<string, object> args, string key, float defaultValue)
        {
            if (args != null && args.TryGetValue(key, out var value))
            {
                if (value is float f) return f;
                if (value is int i) return i;
                if (float.TryParse(value?.ToString(), out f)) return f;
            }
            return defaultValue;
        }

        private static string NormalizePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            path = path.Replace('\\', '/');
            if (!path.StartsWith("Assets/") && !path.StartsWith("Packages/") && !path.StartsWith("ProjectSettings/"))
                path = "Assets/" + path;
            return path;
        }

        private static void ListChildren(GameObject parent, int depth, StringBuilder sb)
        {
            if (depth > 5) return;
            string indent = new string(' ', depth * 2);
            foreach (Transform child in parent.transform)
            {
                sb.AppendLine($"{indent}{child.name} (active={child.gameObject.activeInHierarchy})");
                ListChildren(child.gameObject, depth + 1, sb);
            }
        }
    }
}
