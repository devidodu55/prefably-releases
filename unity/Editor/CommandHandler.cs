using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;
using System;
using System.IO;
using System.Collections;
using System.Collections.Generic;

namespace Prefably
{
    /// <summary>
    /// Handles execution of various Unity commands received from the backend
    /// </summary>
    public static class CommandHandler
    {
        private static PrefablyWindow _window => EditorWindow.GetWindow<PrefablyWindow>();
        
        // Action type for command completion callback
        public delegate void CommandCompleteCallback(UnityCommand command, bool success, string message);
        
        // Audit C2 : défense en profondeur. Le serveur valide déjà les chemins (backend/unity-command-guard.js), mais c'est ce plugin qui
        // écrit sur le disque : tout chemin reçu reste sous Assets/ (pas de « .. », pas de chemin absolu, canonicalisé puis confiné à
        // Assets/), même règle que les outils « fichiers du projet » (ProjectFilePaths). Une commande de livraison d'assets n'écrit
        // jamais de script ni de binaire exécutable : un .cs déposé dans Assets/ serait compilé et exécuté par l'éditeur.
        private static readonly string[] CodeExtensions =
        {
            ".cs", ".asmdef", ".asmref", ".dll", ".so", ".dylib", ".jslib", ".jspre", ".rsp", ".exe", ".bat", ".cmd", ".sh", ".ps1", ".lnk"
        };

        internal static string SafeAssetPath(string raw, bool allowCode, bool allowRoot = false)
        {
            string normalized = ProjectFilePaths.Normalize(raw, allowRoot);
            ProjectFilePaths.ToFullPath(normalized, Directory.GetCurrentDirectory());
            if (!allowCode)
            {
                string extension = Path.GetExtension(normalized);
                foreach (string forbidden in CodeExtensions)
                {
                    if (string.Equals(extension, forbidden, StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException("Écriture refusée : les fichiers " + extension + " ne sont pas livrés par cette commande");
                }
            }
            return normalized;
        }

        private static bool HasText(string value)
        {
            return !string.IsNullOrWhiteSpace(value);
        }

        /// <summary>
        /// Handle import_file command
        /// </summary>
        public static void HandleImportFile(UnityCommand command, CommandCompleteCallback callback)
        {
            try
            {
                // Parse payload
                var payload = JsonUtility.FromJson<ImportFilePayload>(command.payloadJson);
                if (payload != null && HasText(payload.targetPath)) payload.targetPath = SafeAssetPath(payload.targetPath, false);
                
                if (string.IsNullOrWhiteSpace(payload.fileUrl))
                {
                    callback?.Invoke(command, false, "fileUrl is required");
                    return;
                }
                
                if (string.IsNullOrWhiteSpace(payload.targetPath))
                {
                    callback?.Invoke(command, false, "targetPath is required");
                    return;
                }
                
                // Ensure the target directory exists
                string targetDirectory = Path.GetDirectoryName(payload.targetPath);
                if (!string.IsNullOrEmpty(targetDirectory) && !AssetDatabase.IsValidFolder(targetDirectory))
                {
                    // Create the directory structure
                    string[] pathParts = targetDirectory.Split('/');
                    string currentPath = "Assets";
                    
                    foreach (var part in pathParts)
                    {
                        if (!string.IsNullOrWhiteSpace(part))
                        {
                            currentPath = Path.Combine(currentPath, part);
                            if (!AssetDatabase.IsValidFolder(currentPath))
                            {
                                AssetDatabase.CreateFolder(Path.GetDirectoryName(currentPath), Path.GetFileName(currentPath));
                            }
                        }
                    }
                    
                    AssetDatabase.Refresh();
                }
                
                // A relative address (/generated/…) is served by the backend this plugin talks to.
                string fileUrl = payload.fileUrl.Trim();
                if (fileUrl.StartsWith("/"))
                {
                    fileUrl = InstallationTokenProvider.GetBackendUrl().TrimEnd('/') + fileUrl;
                }

                // Cache: a file that already holds exactly this content is not downloaded again.
                if (IsUpToDate(payload.targetPath, payload.sha256))
                {
                    callback?.Invoke(command, true, $"File already up to date at {payload.targetPath} (no download)");
                    return;
                }

                // Download the file
                StartCoroutine(DownloadFile(fileUrl, payload.targetPath, (success, error) =>
                {
                    if (success)
                    {
                        // Import the asset
                        AssetDatabase.ImportAsset(payload.targetPath, ImportAssetOptions.ForceUpdate);
                        string audioNote = ApplyAudioImportDefaults(payload.targetPath, payload.audioKind);
                        callback?.Invoke(command, true, $"File imported to {payload.targetPath}{audioNote}");
                    }
                    else
                    {
                        callback?.Invoke(command, false, $"Failed to download file: {error}");
                    }
                }));
                
            }
            catch (Exception ex)
            {
                callback?.Invoke(command, false, $"Error handling import_file: {ex.Message}");
            }
        }
        
        /// <summary>
        /// Handle create_folder command
        /// </summary>
        public static void HandleCreateFolder(UnityCommand command, CommandCompleteCallback callback)
        {
            try
            {
                // Parse payload
                var payload = JsonUtility.FromJson<CreateFolderPayload>(command.payloadJson);
                if (payload != null && HasText(payload.path)) payload.path = SafeAssetPath(payload.path, true, true);
                
                if (string.IsNullOrWhiteSpace(payload.path))
                {
                    callback?.Invoke(command, false, "path is required");
                    return;
                }
                
                // Normalize path
                string normalizedPath = payload.path.Replace('\\', '/');
                if (!normalizedPath.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
                {
                    normalizedPath = "Assets/" + normalizedPath;
                }
                
                // Check if folder already exists
                if (AssetDatabase.IsValidFolder(normalizedPath))
                {
                    callback?.Invoke(command, true, $"Folder already exists: {normalizedPath}");
                    return;
                }
                
                // Create the folder
                string[] pathParts = normalizedPath.Split('/');
                string currentPath = "Assets";
                
                foreach (var part in pathParts)
                {
                    if (!string.IsNullOrWhiteSpace(part) && part != "Assets")
                    {
                        currentPath = Path.Combine(currentPath, part);
                        if (!AssetDatabase.IsValidFolder(currentPath))
                        {
                            AssetDatabase.CreateFolder(Path.GetDirectoryName(currentPath), Path.GetFileName(currentPath));
                        }
                    }
                }
                
                AssetDatabase.Refresh();
                callback?.Invoke(command, true, $"Folder created: {normalizedPath}");
                
            }
            catch (Exception ex)
            {
                callback?.Invoke(command, false, $"Error handling create_folder: {ex.Message}");
            }
        }
        
        /// <summary>
        /// Handle create_file command
        /// </summary>
        public static void HandleCreateFile(UnityCommand command, CommandCompleteCallback callback)
        {
            try
            {
                // Parse payload
                var payload = JsonUtility.FromJson<CreateFilePayload>(command.payloadJson);
                if (payload != null && HasText(payload.path)) payload.path = SafeAssetPath(payload.path, false);
                
                if (string.IsNullOrWhiteSpace(payload.path))
                {
                    callback?.Invoke(command, false, "path is required");
                    return;
                }
                
                if (payload.content == null && payload.bytes == null)
                {
                    callback?.Invoke(command, false, "content or bytes is required");
                    return;
                }
                
                // Normalize path
                string normalizedPath = payload.path.Replace('\\', '/');
                if (!normalizedPath.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
                {
                    normalizedPath = "Assets/" + normalizedPath;
                }
                
                // Ensure directory exists
                string directory = Path.GetDirectoryName(normalizedPath);
                if (!string.IsNullOrEmpty(directory) && !AssetDatabase.IsValidFolder(directory))
                {
                    string[] pathParts = directory.Split('/');
                    string currentPath = "Assets";
                    
                    foreach (var part in pathParts)
                    {
                        if (!string.IsNullOrWhiteSpace(part) && part != "Assets")
                        {
                            currentPath = Path.Combine(currentPath, part);
                            if (!AssetDatabase.IsValidFolder(currentPath))
                            {
                                AssetDatabase.CreateFolder(Path.GetDirectoryName(currentPath), Path.GetFileName(currentPath));
                            }
                        }
                    }
                    
                    AssetDatabase.Refresh();
                }
                
                // Write file content
                string fullPath = Path.Combine(Directory.GetCurrentDirectory(), normalizedPath);
                
                if (payload.bytes != null && payload.bytes.Length > 0)
                {
                    // Write binary content
                    File.WriteAllBytes(fullPath, payload.bytes);
                }
                else if (!string.IsNullOrEmpty(payload.content))
                {
                    // Write text content
                    File.WriteAllText(fullPath, payload.content);
                }
                
                AssetDatabase.Refresh();
                callback?.Invoke(command, true, $"File created: {normalizedPath}");
                
            }
            catch (Exception ex)
            {
                callback?.Invoke(command, false, $"Error handling create_file: {ex.Message}");
            }
        }
        
        /// <summary>
        /// Handle create_prefab command
        /// </summary>
        public static void HandleCreatePrefab(UnityCommand command, CommandCompleteCallback callback)
        {
            try
            {
                // Parse payload
                var payload = JsonUtility.FromJson<CreatePrefabPayload>(command.payloadJson);
                if (payload != null && HasText(payload.outputPath)) payload.outputPath = SafeAssetPath(payload.outputPath, false);
                if (payload != null && HasText(payload.texturePath)) payload.texturePath = SafeAssetPath(payload.texturePath, true);
                
                if (string.IsNullOrWhiteSpace(payload.outputPath))
                {
                    callback?.Invoke(command, false, "outputPath is required");
                    return;
                }
                
                // Normalize path
                string outputPath = payload.outputPath.Replace('\\', '/');
                if (!outputPath.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
                {
                    outputPath = "Assets/" + outputPath;
                }
                
                // Check if texture exists
                Texture2D texture = null;
                if (!string.IsNullOrWhiteSpace(payload.texturePath))
                {
                    string texturePath = payload.texturePath.Replace('\\', '/');
                    if (!texturePath.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
                    {
                        texturePath = "Assets/" + texturePath;
                    }
                    
                    texture = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
                    
                    if (texture == null)
                    {
                        // Texture might not be imported yet, try to load it
                        AssetDatabase.Refresh();
                        texture = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
                        
                        if (texture == null)
                        {
                            callback?.Invoke(command, false, $"Texture not found: {texturePath}");
                            return;
                        }
                    }
                }
                
                // Create a simple GameObject (quad or cube)
                GameObject gameObject = new GameObject("TexturePrefab");
                
                // Add mesh filter and renderer
                MeshFilter meshFilter = gameObject.AddComponent<MeshFilter>();
                MeshRenderer meshRenderer = gameObject.AddComponent<MeshRenderer>();
                
                // Create a simple quad mesh
                Mesh quadMesh = CreateQuadMesh();
                meshFilter.mesh = quadMesh;
                
                // Create material with texture
                Material material;
                if (texture != null)
                {
                    material = new Material(Shader.Find("Standard") ?? Shader.Find("Diffuse"));
                    material.mainTexture = texture;
                    material.name = "TextureMaterial";
                }
                else
                {
                    // Default material if no texture
                    material = new Material(Shader.Find("Standard"));
                    material.color = Color.white;
                }
                
                meshRenderer.material = material;
                
                // Ensure output directory exists
                string outputDirectory = Path.GetDirectoryName(outputPath);
                if (!string.IsNullOrEmpty(outputDirectory) && !AssetDatabase.IsValidFolder(outputDirectory))
                {
                    string[] pathParts = outputDirectory.Split('/');
                    string currentPath = "Assets";
                    
                    foreach (var part in pathParts)
                    {
                        if (!string.IsNullOrWhiteSpace(part) && part != "Assets")
                        {
                            currentPath = Path.Combine(currentPath, part);
                            if (!AssetDatabase.IsValidFolder(currentPath))
                            {
                                AssetDatabase.CreateFolder(Path.GetDirectoryName(currentPath), Path.GetFileName(currentPath));
                            }
                        }
                    }
                }
                
                // Save as prefab
                // Note: PrefabUtility.SaveAsPrefabAsset requires the object to be in the scene
                // We'll add it to an inactive scene temporarily
                
                // For MVP, we'll use the simpler approach: create in scene, save, then destroy
                string fullPath = Path.Combine(Directory.GetCurrentDirectory(), outputPath);
                
                // Save prefab
                var prefab = PrefabUtility.SaveAsPrefabAsset(gameObject, outputPath);
                
                if (prefab == null)
                {
                    GameObject.DestroyImmediate(gameObject);
                    callback?.Invoke(command, false, "Failed to create prefab");
                    return;
                }
                
                // Clean up
                GameObject.DestroyImmediate(gameObject);
                
                AssetDatabase.Refresh();
                callback?.Invoke(command, true, $"Prefab created: {outputPath}");
                
            }
            catch (Exception ex)
            {
                callback?.Invoke(command, false, $"Error handling create_prefab: {ex.Message}");
            }
        }
        
        /// <summary>
        /// Create a simple quad mesh
        /// </summary>
        private static Mesh CreateQuadMesh()
        {
            Mesh mesh = new Mesh();
            
            // Vertices
            Vector3[] vertices = new Vector3[4]
            {
                new Vector3(-0.5f, -0.5f, 0),
                new Vector3(0.5f, -0.5f, 0),
                new Vector3(0.5f, 0.5f, 0),
                new Vector3(-0.5f, 0.5f, 0)
            };
            
            // Triangles (two triangles making a quad)
            int[] triangles = new int[6] { 0, 1, 2, 0, 2, 3 };
            
            // UVs
            Vector2[] uv = new Vector2[4]
            {
                new Vector2(0, 0),
                new Vector2(1, 0),
                new Vector2(1, 1),
                new Vector2(0, 1)
            };
            
            mesh.vertices = vertices;
            mesh.triangles = triangles;
            mesh.uv = uv;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            
            mesh.name = "QuadMesh";
            
            return mesh;
        }
        
        /// <summary>
        /// Handle import_3d_model command
        /// Imports a 3D model file (GLB/OBJ/FBX) into Unity
        /// </summary>
        public static void HandleImport3DModel(UnityCommand command, CommandCompleteCallback callback)
        {
            try
            {
                var payload = JsonUtility.FromJson<Import3DModelPayload>(command.payloadJson);
                if (payload != null && HasText(payload.targetPath)) payload.targetPath = SafeAssetPath(payload.targetPath, false);
                
                if (string.IsNullOrWhiteSpace(payload.fileUrl))
                {
                    callback?.Invoke(command, false, "fileUrl is required");
                    return;
                }
                
                if (string.IsNullOrWhiteSpace(payload.targetPath))
                {
                    callback?.Invoke(command, false, "targetPath is required");
                    return;
                }
                
                // Normalize target path
                string targetPath = payload.targetPath.Replace('\\', '/');
                if (!targetPath.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
                {
                    targetPath = "Assets/" + targetPath;
                }
                
                // Ensure the target directory exists
                string targetDirectory = Path.GetDirectoryName(targetPath);
                if (!string.IsNullOrEmpty(targetDirectory) && !AssetDatabase.IsValidFolder(targetDirectory))
                {
                    string[] pathParts = targetDirectory.Split('/');
                    string currentPath = "Assets";
                    
                    foreach (var part in pathParts)
                    {
                        if (!string.IsNullOrWhiteSpace(part) && part != "Assets")
                        {
                            currentPath = Path.Combine(currentPath, part);
                            if (!AssetDatabase.IsValidFolder(currentPath))
                            {
                                AssetDatabase.CreateFolder(Path.GetDirectoryName(currentPath), Path.GetFileName(currentPath));
                            }
                        }
                    }
                    
                    AssetDatabase.Refresh();
                }
                
                // Cache: a model that already holds exactly this content is not downloaded again.
                if (IsUpToDate(targetPath, payload.sha256))
                {
                    callback?.Invoke(command, true, "3D Model already up to date at " + targetPath + " (no download)");
                    return;
                }

                // Download the 3D model file
                StartCoroutine(DownloadFile(payload.fileUrl, targetPath, (success, error) =>
                {
                    if (success)
                    {
                        // Import the asset
                        AssetDatabase.ImportAsset(targetPath, ImportAssetOptions.ForceUpdate);
                        
                        // Log additional info
                        string formatInfo = !string.IsNullOrWhiteSpace(payload.originalFormat) && !string.IsNullOrWhiteSpace(payload.targetFormat) ?
                            $" (Format: {payload.originalFormat} -> {payload.targetFormat})" : "";
                        
                        callback?.Invoke(command, true, "3D Model imported to " + targetPath + formatInfo);
                    }
                    else
                    {
                        callback?.Invoke(command, false, "Failed to download 3D model: " + error);
                    }
                }));
                
            }
            catch (Exception ex)
            {
                callback?.Invoke(command, false, "Error handling import_3d_model: " + ex.Message);
            }
        }
        
        /// <summary>
        /// Handle create_3d_prefab command
        /// Creates a prefab from an existing 3D model asset
        /// </summary>
        public static void HandleCreate3DPrefab(UnityCommand command, CommandCompleteCallback callback)
        {
            try
            {
                var payload = JsonUtility.FromJson<Create3DPrefabPayload>(command.payloadJson);
                if (payload != null && HasText(payload.assetPath)) payload.assetPath = SafeAssetPath(payload.assetPath, true);
                if (payload != null && HasText(payload.prefabPath)) payload.prefabPath = SafeAssetPath(payload.prefabPath, false);
                if (payload != null && payload.lodAssetPaths != null)
                {
                    for (int i = 0; i < payload.lodAssetPaths.Length; i++) payload.lodAssetPaths[i] = SafeAssetPath(payload.lodAssetPaths[i], true);
                }
                
                if (string.IsNullOrWhiteSpace(payload.assetPath))
                {
                    callback?.Invoke(command, false, "assetPath is required");
                    return;
                }
                
                if (string.IsNullOrWhiteSpace(payload.prefabPath))
                {
                    callback?.Invoke(command, false, "prefabPath is required");
                    return;
                }
                
                // Normalize paths
                string assetPath = payload.assetPath.Replace('\\', '/');
                if (!assetPath.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
                {
                    assetPath = "Assets/" + assetPath;
                }
                
                string prefabPath = payload.prefabPath.Replace('\\', '/');
                if (!prefabPath.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
                {
                    prefabPath = "Assets/" + prefabPath;
                }
                
                // Load the 3D model asset
                GameObject modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
                
                if (modelAsset == null)
                {
                    // Asset might not be imported yet, try to refresh and reload
                    AssetDatabase.Refresh();
                    modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
                    
                    if (modelAsset == null)
                    {
                        callback?.Invoke(command, false, "3D Model asset not found: " + assetPath);
                        return;
                    }
                }
                
                // Ensure prefab directory exists
                string prefabDirectory = Path.GetDirectoryName(prefabPath);
                if (!string.IsNullOrEmpty(prefabDirectory) && !AssetDatabase.IsValidFolder(prefabDirectory))
                {
                    string[] pathParts = prefabDirectory.Split('/');
                    string currentPath = "Assets";
                    
                    foreach (var part in pathParts)
                    {
                        if (!string.IsNullOrWhiteSpace(part) && part != "Assets")
                        {
                            currentPath = Path.Combine(currentPath, part);
                            if (!AssetDatabase.IsValidFolder(currentPath))
                            {
                                AssetDatabase.CreateFolder(Path.GetDirectoryName(currentPath), Path.GetFileName(currentPath));
                            }
                        }
                    }
                }
                
                // Levels of detail delivered as separate files (Name_LOD0.obj, Name_LOD1.obj, ...): one root, one child per
                // level, then the LODGroup. Same result as an FBX with Name_LODn nodes.
                if (payload.lodAssetPaths != null && payload.lodAssetPaths.Length >= 2)
                {
                    string rootName = Path.GetFileNameWithoutExtension(prefabPath);
                    GameObject lodRoot = new GameObject(rootName);
                    try
                    {
                        for (int i = 0; i < payload.lodAssetPaths.Length; i++)
                        {
                            string lodPath = payload.lodAssetPaths[i].Replace('\\', '/');
                            GameObject lodAsset = AssetDatabase.LoadAssetAtPath<GameObject>(lodPath);
                            if (lodAsset == null)
                            {
                                callback?.Invoke(command, false, "3D Model asset not found: " + lodPath);
                                return;
                            }
                            GameObject level = UnityEngine.Object.Instantiate(lodAsset, lodRoot.transform);
                            string fileName = Path.GetFileNameWithoutExtension(lodPath);
                            level.name = LodGroupBuilder.TryParseLodName(fileName, out _, out int fileLevel) ? rootName + "_LOD" + fileLevel : rootName + "_LOD" + i;
                        }
                        int lodGroups = LodGroupBuilder.Apply(lodRoot);
                        GameObject lodPrefab = PrefabUtility.SaveAsPrefabAsset(lodRoot, prefabPath);
                        AssetDatabase.Refresh();
                        if (lodPrefab == null) callback?.Invoke(command, false, "Failed to create 3D prefab");
                        else callback?.Invoke(command, true, "3D Prefab created: " + prefabPath + " (LODGroup: " + lodGroups + ")");
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(lodRoot);
                    }
                    return;
                }

                // Create the prefab. An optimized model with levels of detail (nodes Name_LOD0, Name_LOD1, ...) gets its
                // LODGroup here: an imported GLB does not create one by itself. The import method is unchanged.
                GameObject prefab;
                if (LodGroupBuilder.HasLodChildren(modelAsset))
                {
                    GameObject copy = UnityEngine.Object.Instantiate(modelAsset);
                    copy.name = modelAsset.name;
                    try
                    {
                        int groups = LodGroupBuilder.Apply(copy);
                        prefab = PrefabUtility.SaveAsPrefabAsset(copy, prefabPath);
                        if (prefab != null) callback?.Invoke(command, true, "3D Prefab created: " + prefabPath + " (LODGroup: " + groups + ")");
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(copy);
                    }
                    AssetDatabase.Refresh();
                    if (prefab == null) callback?.Invoke(command, false, "Failed to create 3D prefab");
                    return;
                }
                prefab = PrefabUtility.SaveAsPrefabAsset(modelAsset, prefabPath);

                if (prefab == null)
                {
                    callback?.Invoke(command, false, "Failed to create 3D prefab");
                    return;
                }
                
                AssetDatabase.Refresh();
                callback?.Invoke(command, true, "3D Prefab created: " + prefabPath);
                
            }
            catch (Exception ex)
            {
                callback?.Invoke(command, false, "Error handling create_3d_prefab: " + ex.Message);
            }
        }

        /// <summary>
        /// Adds colliders to the currently selected mesh objects.
        /// </summary>
        public static void HandleAutoCollider(UnityCommand command, CommandCompleteCallback callback)
        {
            try
            {
                var payload = JsonUtility.FromJson<AutoColliderPayload>(command.payloadJson);
                string mode = (payload.mode ?? "custom").ToLowerInvariant();
                string quality = (payload.quality ?? "mid").ToLowerInvariant();

                if (mode != "custom" && mode != "classic")
                {
                    callback?.Invoke(command, false, "mode must be custom or classic");
                    return;
                }

                if (quality != "low" && quality != "mid" && quality != "high")
                {
                    callback?.Invoke(command, false, "quality must be low, mid or high");
                    return;
                }

                var selectedObjects = Selection.gameObjects;
                if (selectedObjects == null || selectedObjects.Length == 0)
                {
                    callback?.Invoke(command, false, "Select at least one GameObject in Unity");
                    return;
                }

                int createdCount = 0;
                foreach (var selectedObject in selectedObjects)
                {
                    var meshFilters = selectedObject.GetComponentsInChildren<MeshFilter>();
                    foreach (var meshFilter in meshFilters)
                    {
                        if (meshFilter.sharedMesh == null)
                        {
                            continue;
                        }

                        var existingCollider = meshFilter.gameObject.GetComponent<Collider>();
                        if (existingCollider != null)
                        {
                            Undo.DestroyObjectImmediate(existingCollider);
                        }

                        if (mode == "custom")
                        {
                            var meshCollider = Undo.AddComponent<MeshCollider>(meshFilter.gameObject);
                            meshCollider.sharedMesh = meshFilter.sharedMesh;
                            meshCollider.convex = quality == "low";
                            meshCollider.cookingOptions = MeshColliderCookingOptions.CookForFasterSimulation;
                        }
                        else
                        {
                            AddClassicCollider(meshFilter.gameObject, meshFilter.sharedMesh, quality);
                        }

                        createdCount++;
                    }
                }

                if (createdCount == 0)
                {
                    callback?.Invoke(command, false, "No MeshFilter with a mesh found in the selected objects");
                    return;
                }

                EditorUtility.SetDirty(Selection.activeGameObject);
                AssetDatabase.SaveAssets();
                callback?.Invoke(command, true, $"{createdCount} collider(s) created ({mode}, {quality})");
            }
            catch (Exception ex)
            {
                callback?.Invoke(command, false, $"Error handling auto_collider: {ex.Message}");
            }
        }

        private static void AddClassicCollider(GameObject target, Mesh mesh, string quality)
        {
            Bounds bounds = mesh.bounds;
            Vector3 size = bounds.size;
            float largest = Mathf.Max(size.x, Mathf.Max(size.y, size.z));
            float smallest = Mathf.Min(size.x, Mathf.Min(size.y, size.z));
            float middle = size.x + size.y + size.z - largest - smallest;

            if (largest <= 0f)
            {
                Undo.AddComponent<BoxCollider>(target);
                return;
            }

            bool sphereLike = largest / Mathf.Max(smallest, 0.0001f) < 1.25f;
            bool capsuleLike = !sphereLike && middle / Mathf.Max(smallest, 0.0001f) < 1.35f;

            if (sphereLike)
            {
                var sphere = Undo.AddComponent<SphereCollider>(target);
                sphere.center = bounds.center;
                sphere.radius = largest * 0.5f;
            }
            else if (capsuleLike)
            {
                var capsule = Undo.AddComponent<CapsuleCollider>(target);
                capsule.center = bounds.center;
                capsule.radius = smallest * 0.5f;
                capsule.height = largest;
                capsule.direction = size.x == largest ? 0 : (size.y == largest ? 1 : 2);
            }
            else
            {
                var box = Undo.AddComponent<BoxCollider>(target);
                box.center = bounds.center;
                box.size = size;
            }
        }
        
        /// <summary>
        /// Start a coroutine (helper for non-MonoBehaviour classes)
        /// </summary>
        private static EditorCoroutineUtility.EditorCoroutine StartCoroutine(IEnumerator routine)
        {
            return EditorCoroutineUtility.StartCoroutine(routine);
        }
        
        /// <summary>
        /// True when the file at savePath exists and its SHA-256 equals expectedSha256 (hex): nothing to download.
        /// Without a hash from the backend, or on any read error, the file is downloaded as before.
        /// </summary>
        private static bool IsUpToDate(string savePath, string expectedSha256)
        {
            if (string.IsNullOrWhiteSpace(savePath) || string.IsNullOrWhiteSpace(expectedSha256)) return false;
            try
            {
                string fullPath = Path.Combine(Directory.GetCurrentDirectory(), savePath);
                if (!File.Exists(fullPath)) return false;
                using (var sha = System.Security.Cryptography.SHA256.Create())
                using (var stream = File.OpenRead(fullPath))
                {
                    string actual = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                    return string.Equals(actual, expectedSha256.Trim().ToLowerInvariant(), StringComparison.Ordinal);
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Download a file from URL
        /// </summary>
        private static IEnumerator DownloadFile(string url, string savePath, Action<bool, string> callback)
        {
            using (var request = UnityWebRequest.Get(url))
            {
                yield return request.SendWebRequest();
                
                if (request.result == UnityWebRequest.Result.ConnectionError ||
                    request.result == UnityWebRequest.Result.ProtocolError ||
                    request.result == UnityWebRequest.Result.DataProcessingError)
                {
                    // Keep the server's own explanation (e.g. an expired signed storage URL).
                    string detail = null;
                    if (request.result == UnityWebRequest.Result.ProtocolError && request.downloadHandler != null)
                    {
                        try { detail = request.downloadHandler.text; } catch (Exception) { detail = null; }
                        if (!string.IsNullOrEmpty(detail) && detail.Length > 300) detail = detail.Substring(0, 300);
                    }
                    callback?.Invoke(false, string.IsNullOrEmpty(detail) ? request.error : request.error + " — " + detail);
                    yield break;
                }

                if (request.responseCode >= 200 && request.responseCode < 300)
                {
                    try
                    {
                        // Write the file
                        string fullPath = Path.Combine(Directory.GetCurrentDirectory(), savePath);
                        string directory = Path.GetDirectoryName(fullPath);
                        
                        // Ensure directory exists
                        if (!Directory.Exists(directory))
                        {
                            Directory.CreateDirectory(directory);
                        }
                        
                        File.WriteAllBytes(fullPath, request.downloadHandler.data);
                        
                        AssetDatabase.Refresh();
                        callback?.Invoke(true, null);
                    }
                    catch (Exception ex)
                    {
                        callback?.Invoke(false, ex.Message);
                    }
                }
                else
                {
                    callback?.Invoke(false, "HTTP " + request.responseCode + ": " + request.error);
                }
            }
        }
        
        /// <summary>
        /// Handle scan_prefab_catalog command
        /// Scans the Unity project and uploads the catalog data to the backend.
        /// </summary>
        public static void HandleScanPrefabCatalog(UnityCommand command, CommandCompleteCallback callback)
        {
            try
            {
                // Build the catalog from the project
                AssetCatalogScanner.BuildCatalogFromProject();
                var catalog = AssetCatalog.GetOrCreate();

                if (catalog == null || catalog.Entries == null || catalog.Entries.Count == 0)
                {
                    callback?.Invoke(command, false, "No assets found in catalog");
                    return;
                }

                var backendUrl = InstallationTokenProvider.GetBackendUrl();

                // Build catalog data entries
                var entries = new List<PrefabCatalogEntryData>();
                foreach (var entry in catalog.Entries)
                {
                    if (entry == null) continue;

                    var entryData = new PrefabCatalogEntryData
                    {
                        assetPath = entry.AssetPath,
                        displayName = entry.DisplayName,
                        assetType = entry.AssetType.ToString(),
                        typeName = entry.TypeName,
                        tags = entry.Tags ?? new string[0],
                        fileSizeBytes = entry.FileSizeBytes,
                        importedAt = entry.ImportedAt.ToString("o"),
                        isRuntimeReady = entry.IsRuntimeReady
                    };

                    // Encode thumbnail as base64 if available
                    if (entry.EditorPreview != null)
                    {
                        try
                        {
                            Texture2D tex = entry.EditorPreview;
                            if (tex.format == TextureFormat.RGB24 || tex.format == TextureFormat.RGBA32)
                            {
                                // Resize to max 200x200 for reasonable payload size
                                Texture2D thumbTex = ResizeTexture(tex, 200, 200);
                                byte[] pngData = thumbTex.EncodeToPNG();
                                entryData.thumbnailBase64 = "data:image/png;base64," + System.Convert.ToBase64String(pngData);
                                if (thumbTex != tex) UnityEngine.Object.DestroyImmediate(thumbTex);
                            }
                        }
                        catch
                        {
                            // Thumbnail encoding failed, skip
                        }
                    }

                    entries.Add(entryData);
                }

                var catalogData = new PrefabCatalogData { entries = entries.ToArray() };
                string catalogJson = JsonUtility.ToJson(catalogData);

                // Upload catalog to backend via coroutine
                EditorCoroutineUtility.StartCoroutine(UploadCatalogAndComplete(backendUrl, catalogJson, command, callback));
            }
            catch (Exception ex)
            {
                callback?.Invoke(command, false, $"Error handling scan_prefab_catalog: {ex.Message}");
            }
        }

        private static IEnumerator UploadCatalogAndComplete(string backendUrl, string catalogJson, UnityCommand command, CommandCompleteCallback callback)
        {
            string uploadUrl = $"{backendUrl}/api/prefab-catalog/upload";
            var payload = new PrefabCatalogUploadPayload { catalogJson = catalogJson };
            string json = JsonUtility.ToJson(payload);

            var request = new UnityWebRequest(uploadUrl, "POST");
            byte[] bodyRaw = System.Text.Encoding.UTF8.GetBytes(json);
            request.uploadHandler = new UploadHandlerRaw(bodyRaw);
            request.downloadHandler = new DownloadHandlerBuffer();
            request.SetRequestHeader("Content-Type", "application/json");
            // The upload routes require the installation token, like every plugin call.
            string installationToken = InstallationTokenProvider.GetToken();
            if (!string.IsNullOrEmpty(installationToken)) request.SetRequestHeader("Authorization", "Bearer " + installationToken);

            yield return request.SendWebRequest();

            if (request.result == UnityWebRequest.Result.ConnectionError ||
                request.result == UnityWebRequest.Result.ProtocolError ||
                request.result == UnityWebRequest.Result.DataProcessingError)
            {
                callback?.Invoke(command, false, $"Failed to upload catalog: {request.error}");
                yield break;
            }

            try
            {
                var response = JsonUtility.FromJson<CatalogUploadResponse>(request.downloadHandler.text);
                string message = $"Catalog uploaded: {response.url} ({response.entryCount} entries)";
                callback?.Invoke(command, true, message);
            }
            catch (Exception e)
            {
                callback?.Invoke(command, false, $"Failed to parse catalog upload response: {e.Message}");
            }
        }

        // Analysis thresholds (bytes)
        private const long TEXTURE_FLAG_BYTES = 2L * 1024 * 1024;
        private const long TEXTURE_HEAVY_BYTES = 5L * 1024 * 1024;
        private const long MODEL_FLAG_BYTES = 5L * 1024 * 1024;
        private const long MODEL_HEAVY_BYTES = 20L * 1024 * 1024;
        private const long AUDIO_FLAG_BYTES = 1L * 1024 * 1024;
        private const long AUDIO_HEAVY_BYTES = 5L * 1024 * 1024;
        private const long GENERAL_FLAG_BYTES = 10L * 1024 * 1024;
        private const int TEXTURE_FLAG_RES = 2048;
        private const int TEXTURE_HEAVY_RES = 4096;

        private static readonly HashSet<string> EditorOnlyFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "/Editor/", "/Tests/", "/Documentation/", "/Plugins/"
        };

        /// <summary>
        /// Builds a HashSet of all asset paths that are referenced by any scene or prefab in the project.
        /// An asset NOT in this set is considered unused.
        /// </summary>
        private static HashSet<string> BuildReferencedAssetSet()
        {
            var referenced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

#if UNITY_EDITOR
            var allPaths = AssetDatabase.GetAllAssetPaths();

            // Collect all scene (.unity) and prefab (.prefab) paths as root dependencies
            var roots = new List<string>();
            foreach (var p in allPaths)
            {
                var lower = p.ToLowerInvariant();
                if (lower.EndsWith(".prefab"))
                {
                    roots.Add(p);
                }
                else if (lower.EndsWith(".unity"))
                {
                    roots.Add(p);
                }
            }

            // Also include scenes in the build
            foreach (var scene in EditorBuildSettings.scenes)
            {
                if (!string.IsNullOrEmpty(scene.path) && !referenced.Contains(scene.path))
                {
                    roots.Add(scene.path);
                }
            }

            var currentDir = Directory.GetCurrentDirectory();
            foreach (var root in roots)
            {
                try
                {
                    var fullPath = Path.Combine(currentDir, root);
                    if (!File.Exists(fullPath)) continue;
                    var deps = AssetDatabase.GetDependencies(root, true);
                    foreach (var d in deps) referenced.Add(d);
                }
                catch
                {
                    // Skip roots that can't be resolved
                }
            }
#endif

            return referenced;
        }

        /// <summary>
        /// Handle analyze_project command.
        /// Scans the Unity project and produces a structured report of:
        /// - Unused assets (not referenced by any scene/prefab)
        /// - Heavy assets (exceed file size or texture resolution thresholds)
        /// - Missing references (broken asset references)
        /// - Script issues (orphaned MonoScript files)
        /// The report is uploaded to the backend via POST /api/project-analysis/upload.
        /// </summary>
        public static void HandleAnalyzeProject(UnityCommand command, CommandCompleteCallback callback)
        {
            try
            {
                AssetCatalogScanner.BuildCatalogFromProject();
                var catalog = AssetCatalog.GetOrCreate();

                if (catalog == null || catalog.Entries == null || catalog.Entries.Count == 0)
                {
                    callback?.Invoke(command, false, "No assets found to analyze");
                    return;
                }

                var findings = new List<AnalysisFindingData>();
                var referencedPaths = BuildReferencedAssetSet();

                // Summary counters
                int unusedCount = 0, heavyCount = 0, missingCount = 0, scriptCount = 0;

                foreach (var entry in catalog.Entries)
                {
                    if (entry == null) continue;

                    string assetPath = entry.AssetPath;
                    string assetType = entry.GetAssetKindLabel();
                    string displayName = entry.DisplayName;
                    long fileSize = entry.FileSizeBytes;
                    bool isEditorOnly = IsEditorOnlyAsset(assetPath);

                    // --- Unused asset check ---
                    bool isReferenced = referencedPaths.Contains(assetPath);
                    if (!isReferenced && !isEditorOnly && entry.AssetType != AssetCatalogType.Other)
                    {
                        unusedCount++;
                        findings.Add(new AnalysisFindingData
                        {
                            id = Guid.NewGuid().ToString("N"),
                            type = "unused_asset",
                            severity = "low",
                            assetPath = assetPath,
                            assetType = assetType,
                            displayName = displayName,
                            description = Loc.T("cmdHandler.assetIsntReferencedAny"),
                            recommendation = Loc.T("cmdHandler.archiveKeepWithoutEnabling"),
                            suggestedAction = fileSize > MODEL_FLAG_BYTES ? "archive" : "archive",
                            fileSizeBytes = fileSize
                        });
                    }

                    // --- Heavy asset check ---
                    string lowerExt = Path.GetExtension(assetPath).ToLowerInvariant();
                    long flagThreshold = GENERAL_FLAG_BYTES;
                    long heavyThreshold = GENERAL_FLAG_BYTES;

                    if (entry.AssetType == AssetCatalogType.Texture)
                    {
                        flagThreshold = TEXTURE_FLAG_BYTES;
                        heavyThreshold = TEXTURE_HEAVY_BYTES;
                    }
                    else if (entry.AssetType == AssetCatalogType.Model3D)
                    {
                        flagThreshold = MODEL_FLAG_BYTES;
                        heavyThreshold = MODEL_HEAVY_BYTES;
                    }
                    else if (entry.AssetType == AssetCatalogType.AudioClip)
                    {
                        flagThreshold = AUDIO_FLAG_BYTES;
                        heavyThreshold = AUDIO_HEAVY_BYTES;
                    }

                    if (fileSize > heavyThreshold && !isEditorOnly)
                    {
                        heavyCount++;
                        string desc = Loc.T("cmdHandler.sizeDisk", FormatBytes(fileSize));
                        string action = "archive";
                        string rec = "";

                        if (entry.AssetType == AssetCatalogType.Texture)
                        {
                            var tex = entry.MainAsset as Texture2D;
                            int maxDim = tex != null ? Mathf.Max(tex.width, tex.height) : 0;
                            desc += tex != null
    ? Loc.T("cmdHandler.resolutionX", tex.width, tex.height)
    : Loc.T("cmdHandler.resolutionUnknown");
                            action = maxDim > TEXTURE_HEAVY_RES ? "compress" : "archive";
                            rec = action == "compress"
                                ? Loc.T("cmdHandler.reduceResolutionEnableCompression")
                                : Loc.T("cmdHandler.archiveHeavyAssetOptimize");
                        }
                        else if (entry.AssetType == AssetCatalogType.Model3D)
                        {
                            rec = Loc.T("cmdHandler.simplifyMeshReduceVertices");
                            action = "archive";
                        }
                        else if (entry.AssetType == AssetCatalogType.AudioClip)
                        {
                            rec = Loc.T("cmdHandler.reduceSampleRateDuration");
                            action = "compress";
                        }
                        else
                        {
                            rec = Loc.T("cmdHandler.considerArchivingOptimizingHeavy");
                        }

                        findings.Add(new AnalysisFindingData
                        {
                            id = Guid.NewGuid().ToString("N"),
                            type = "heavy_asset",
                            severity = "high",
                            assetPath = assetPath,
                            assetType = assetType,
                            displayName = displayName,
                            description = desc,
                            recommendation = rec,
                            suggestedAction = action,
                            fileSizeBytes = fileSize
                        });
                    }
                    else if (fileSize > flagThreshold && !isEditorOnly)
                    {
                        heavyCount++;
                        findings.Add(new AnalysisFindingData
                        {
                            id = Guid.NewGuid().ToString("N"),
                            type = "heavy_asset",
                            severity = "medium",
                            assetPath = assetPath,
                            assetType = assetType,
                            displayName = displayName,
                            description = Loc.T("cmdHandler.sizeDiskAssetBigger", FormatBytes(fileSize)),
                            recommendation = Loc.T("cmdHandler.considerArchivingOptimizingContent"),
                            suggestedAction = "archive",
                            fileSizeBytes = fileSize
                        });
                    }

                    // --- Missing reference check ---
#if UNITY_EDITOR
                    var mainAsset = entry.MainAsset;
                    if (mainAsset == null && !isEditorOnly)
                    {
                        missingCount++;
                        findings.Add(new AnalysisFindingData
                        {
                            id = Guid.NewGuid().ToString("N"),
                            type = "missing_reference",
                            severity = "critical",
                            assetPath = assetPath,
                            assetType = assetType,
                            displayName = displayName,
                            description = Loc.T("cmdHandler.assetCantLoadedBroken"),
                            recommendation = Loc.T("cmdHandler.checkFileStillExists"),
                            suggestedAction = "review",
                            fileSizeBytes = fileSize
                        });
                    }
#endif

                    // --- Script issue check ---
                    if (!isEditorOnly && entry.AssetType == AssetCatalogType.Other && lowerExt == ".cs")
                    {
                        if (!isReferenced)
                        {
                            scriptCount++;
                            findings.Add(new AnalysisFindingData
                            {
                                id = Guid.NewGuid().ToString("N"),
                                type = "script_issue",
                                severity = "medium",
                                assetPath = assetPath,
                                assetType = "Script",
                                displayName = displayName,
                                description = Loc.T("cmdHandler.scriptIsntReferencedAny"),
                                recommendation = Loc.T("cmdHandler.deleteScriptIfNo"),
                                suggestedAction = "archive",
                                fileSizeBytes = fileSize
                            });
                        }
                    }

                    // --- Orphaned .meta check ---
                    if (lowerExt == ".meta")
                    {
                        string withoutMeta = assetPath.Substring(0, assetPath.Length - 5);
                        if (!File.Exists(Path.Combine(Directory.GetCurrentDirectory(), withoutMeta)))
                        {
                            missingCount++;
                            findings.Add(new AnalysisFindingData
                            {
                                id = Guid.NewGuid().ToString("N"),
                                type = "missing_reference",
                                severity = "medium",
                                assetPath = assetPath,
                                assetType = "Meta file",
                                displayName = Path.GetFileName(assetPath),
                                description = Loc.T("cmdHandler.metaFileHasNo"),
                                recommendation = Loc.T("cmdHandler.deleteOrphanMetaFile"),
                                suggestedAction = "archive",
                                fileSizeBytes = fileSize
                            });
                        }
                    }
                }

                var summary = new AnalysisSummaryData
                {
                    totalAssets = catalog.Entries.Count,
                    unusedAssets = unusedCount,
                    heavyAssets = heavyCount,
                    missingReferences = missingCount,
                    scriptIssues = scriptCount,
                    totalIssues = findings.Count
                };

                var report = new AnalysisReportData
                {
                    projectName = Application.productName,
                    timestamp = DateTime.UtcNow.ToString("o"),
                    summary = summary,
                    findings = findings.ToArray()
                };

                string reportJson = JsonUtility.ToJson(report);
                string backendUrl = InstallationTokenProvider.GetBackendUrl();
                EditorCoroutineUtility.StartCoroutine(UploadAnalysisAndComplete(backendUrl, reportJson, command, callback));
            }
            catch (Exception ex)
            {
                callback?.Invoke(command, false, $"Error handling analyze_project: {ex.Message}");
            }
        }

        private static bool IsEditorOnlyAsset(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath)) return false;
            var lower = assetPath.ToLowerInvariant();
            foreach (var folder in EditorOnlyFolders)
            {
                if (lower.Contains(folder)) return true;
            }
            return false;
        }

        /// <summary>
        /// Handle delete_asset command — safely moves an asset to Assets/Archive/.
        /// </summary>
        public static void HandleDeleteAsset(UnityCommand command, CommandCompleteCallback callback)
        {
            try
            {
                var payload = JsonUtility.FromJson<DeleteAssetPayload>(command.payloadJson);
                if (payload != null && HasText(payload.assetPath)) payload.assetPath = SafeAssetPath(payload.assetPath, true);
                if (string.IsNullOrWhiteSpace(payload.assetPath))
                {
                    callback?.Invoke(command, false, "assetPath is required");
                    return;
                }

                string assetPath = NormalizeAssetPath(payload.assetPath);
                if (!AssetDatabase.IsValidFolder(assetPath))
                {
                    string fullPath = Path.Combine(Directory.GetCurrentDirectory(), assetPath);
                    if (!File.Exists(fullPath))
                    {
                        callback?.Invoke(command, false, $"Asset not found: {assetPath}");
                        return;
                    }
                }

                string archiveRoot = "Assets/Archive";
                if (!AssetDatabase.IsValidFolder(archiveRoot))
                {
                    AssetDatabase.CreateFolder("Assets", "Archive");
                }

                string fileName = Path.GetFileName(assetPath);
                string destPath = $"{archiveRoot}/{fileName}";
                int suffix = 0;
                while (File.Exists(Path.Combine(Directory.GetCurrentDirectory(), destPath)))
                {
                    suffix++;
                    destPath = $"{archiveRoot}/{Path.GetFileNameWithoutExtension(fileName)}_{suffix}{Path.GetExtension(fileName)}";
                }

                string result = AssetDatabase.MoveAsset(assetPath, destPath);
                if (string.IsNullOrEmpty(result))
                {
                    AssetDatabase.Refresh();
                    callback?.Invoke(command, true, $"Asset moved to archive: {destPath}");
                }
                else
                {
                    callback?.Invoke(command, false, $"MoveAsset failed: {result}");
                }
            }
            catch (Exception ex)
            {
                callback?.Invoke(command, false, $"Error handling delete_asset: {ex.Message}");
            }
        }

        /// <summary>
        /// Handle archive_asset command — moves an asset to Assets/Archive/ (or a specified subfolder).
        /// </summary>
        public static void HandleArchiveAsset(UnityCommand command, CommandCompleteCallback callback)
        {
            try
            {
                var payload = JsonUtility.FromJson<ArchiveAssetPayload>(command.payloadJson);
                if (payload != null && HasText(payload.assetPath)) payload.assetPath = SafeAssetPath(payload.assetPath, true);
                if (payload != null && HasText(payload.archivePath)) payload.archivePath = SafeAssetPath(payload.archivePath, true, true);
                if (string.IsNullOrWhiteSpace(payload.assetPath))
                {
                    callback?.Invoke(command, false, "assetPath is required");
                    return;
                }

                string assetPath = NormalizeAssetPath(payload.assetPath);
                string folderPath = Path.GetDirectoryName(assetPath);
                if (!File.Exists(Path.Combine(Directory.GetCurrentDirectory(), assetPath)))
                {
                    callback?.Invoke(command, false, $"Asset not found: {assetPath}");
                    return;
                }

                string archiveRoot = "Assets/Archive";
                if (!AssetDatabase.IsValidFolder(archiveRoot))
                {
                    AssetDatabase.CreateFolder("Assets", "Archive");
                }

                string archivePath = string.IsNullOrEmpty(payload.archivePath)
                    ? archiveRoot
                    : NormalizeAssetPath(payload.archivePath);

                if (!AssetDatabase.IsValidFolder(archivePath))
                {
                    // Create nested archive subfolders
                    CreateFolderRecursive(archivePath);
                }

                string fileName = Path.GetFileName(assetPath);
                string destPath = $"{archivePath}/{fileName}";
                int suffix = 0;
                while (File.Exists(Path.Combine(Directory.GetCurrentDirectory(), destPath)))
                {
                    suffix++;
                    destPath = $"{archivePath}/{Path.GetFileNameWithoutExtension(fileName)}_{suffix}{Path.GetExtension(fileName)}";
                }

                string result = AssetDatabase.MoveAsset(assetPath, destPath);
                if (string.IsNullOrEmpty(result))
                {
                    AssetDatabase.Refresh();
                    callback?.Invoke(command, true, $"Asset archived: {destPath}");
                }
                else
                {
                    callback?.Invoke(command, false, $"Archive move failed: {result}");
                }
            }
            catch (Exception ex)
            {
                callback?.Invoke(command, false, $"Error handling archive_asset: {ex.Message}");
            }
        }

        private static string NormalizeAssetPath(string p)
        {
            p = p.Replace('\\', '/');
            if (!p.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
            {
                p = "Assets/" + p;
            }
            return p;
        }

        private static void CreateFolderRecursive(string normalizedPath)
        {
            var parts = normalizedPath.Split('/');
            var current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                current = $"{current}/{parts[i]}";
                if (!AssetDatabase.IsValidFolder(current))
                {
                    AssetDatabase.CreateFolder(current.Replace($"/{parts[i]}", ""), parts[i]);
                }
            }
        }

        private static IEnumerator UploadAnalysisAndComplete(string backendUrl, string reportJson, UnityCommand command, CommandCompleteCallback callback)
        {
            string uploadUrl = $"{backendUrl}/api/project-analysis/upload";
            var payload = new AnalysisUploadPayload { reportJson = reportJson };
            string json = JsonUtility.ToJson(payload);

            var request = new UnityWebRequest(uploadUrl, "POST");
            byte[] bodyRaw = System.Text.Encoding.UTF8.GetBytes(json);
            request.uploadHandler = new UploadHandlerRaw(bodyRaw);
            request.downloadHandler = new DownloadHandlerBuffer();
            request.SetRequestHeader("Content-Type", "application/json");
            // The upload routes require the installation token, like every plugin call.
            string installationToken = InstallationTokenProvider.GetToken();
            if (!string.IsNullOrEmpty(installationToken)) request.SetRequestHeader("Authorization", "Bearer " + installationToken);

            yield return request.SendWebRequest();

            if (request.result == UnityWebRequest.Result.ConnectionError ||
                request.result == UnityWebRequest.Result.ProtocolError ||
                request.result == UnityWebRequest.Result.DataProcessingError)
            {
                callback?.Invoke(command, false, $"Failed to upload analysis: {request.error}");
                yield break;
            }

            try
            {
                var response = JsonUtility.FromJson<AnalysisUploadResponse>(request.downloadHandler.text);
                string message = $"Analysis uploaded: {response.url} ({response.findingCount} findings)";
                callback?.Invoke(command, true, message);
            }
            catch (Exception e)
            {
                callback?.Invoke(command, false, $"Failed to parse analysis upload response: {e.Message}");
            }
        }

        private static string FormatBytes(long bytes)
        {
            if (bytes < 1024L) return bytes + " B";
            if (bytes < 1024L * 1024L) return (bytes / 1024f).ToString("0.##") + " KB";
            if (bytes < 1024L * 1024L * 1024L) return (bytes / (1024f * 1024f)).ToString("0.##") + " MB";
            return (bytes / (1024f * 1024f * 1024f)).ToString("0.##") + " GB";
        }

        // Payload classes for command handling
        [Serializable]
        private class ImportFilePayload
        {
            public string fileUrl;
            public string targetPath;
            public string sha256;
            public string audioKind; // music | sound | voice (a sound delivered by Prefably), empty otherwise
        }

        /// <summary>
        /// Import settings of a sound delivered by Prefably, chosen for its use in a game:
        /// music is streamed (Vorbis, loaded in the background), a voice is kept compressed in memory and in mono,
        /// a sound effect is decompressed on load (ADPCM: no delay when it plays). Without a kind, the folder or the
        /// name decides (…/Music/, …/Voices/…). Anything that is not an AudioClip is left alone.
        /// </summary>
        internal static string ApplyAudioImportDefaults(string assetPath, string audioKind)
        {
            var importer = AssetImporter.GetAtPath(assetPath) as AudioImporter;
            if (importer == null) return "";
            string lower = assetPath.ToLowerInvariant();
            string kind = audioKind;
            if (string.IsNullOrEmpty(kind))
            {
                if (lower.Contains("/music") || lower.Contains("music_")) kind = "music";
                else if (lower.Contains("/voice") || lower.Contains("voice_") || lower.Contains("/vo/")) kind = "voice";
                else kind = "sound";
            }
            var settings = importer.defaultSampleSettings;
            if (kind == "music")
            {
                settings.loadType = AudioClipLoadType.Streaming;
                settings.compressionFormat = AudioCompressionFormat.Vorbis;
                settings.quality = 0.7f;
                importer.loadInBackground = true;
            }
            else if (kind == "voice")
            {
                settings.loadType = AudioClipLoadType.CompressedInMemory;
                settings.compressionFormat = AudioCompressionFormat.Vorbis;
                settings.quality = 0.6f;
                importer.forceToMono = true;
            }
            else
            {
                settings.loadType = AudioClipLoadType.DecompressOnLoad;
                settings.compressionFormat = AudioCompressionFormat.ADPCM;
            }
            importer.defaultSampleSettings = settings;
            importer.SaveAndReimport();
            return " (audio: " + kind + ")";
        }

        [Serializable]
        private class CreateFolderPayload
        {
            public string path;
        }

        [Serializable]
        private class CreateFilePayload
        {
            public string path;
            public string content;
            public byte[] bytes;
        }

        [Serializable]
        private class CreatePrefabPayload
        {
            public string texturePath;
            public string outputPath;
        }

        [Serializable]
        private class Import3DModelPayload
        {
            public string fileUrl;
            public string targetPath;
            public string sha256;
            public string originalFormat;
            public string targetFormat;
        }

        [Serializable]
        private class Create3DPrefabPayload
        {
            public string assetPath;
            public string prefabPath;
            public string[] lodAssetPaths;
        }

        [Serializable]
        private class AutoColliderPayload
        {
            public string mode;
            public string quality;
        }

        [Serializable]
        private class ScanPrefabCatalogPayload
        {
        }

        [Serializable]
        private class CatalogUploadResponse
        {
            public string url;
            public string filename;
            public int entryCount;
        }

        [Serializable]
        private class PrefabCatalogUploadPayload
        {
            public string catalogJson;
        }

        [Serializable]
        private class PrefabCatalogData
        {
            public PrefabCatalogEntryData[] entries;
        }

        [Serializable]
        private class PrefabCatalogEntryData
        {
            public string assetPath;
            public string displayName;
            public string assetType;
            public string typeName;
            public string[] tags;
            public long fileSizeBytes;
            public string importedAt;
            public bool isRuntimeReady;
            public string thumbnailBase64;
        }

        // --- Project Analyzer payload & data classes ---

        [Serializable]
        private class AnalyzeProjectPayload
        {
        }

        [Serializable]
        private class AnalysisFindingData
        {
            public string id;
            public string type;          // "unused_asset", "heavy_asset", "missing_reference", "script_issue"
            public string severity;      // "low", "medium", "high", "critical"
            public string assetPath;
            public string assetType;
            public string displayName;
            public string description;
            public string recommendation;
            public string suggestedAction; // "delete", "archive", "compress", "optimize", "review"
            public long fileSizeBytes;
        }

        [Serializable]
        private class AnalysisSummaryData
        {
            public int totalAssets;
            public int unusedAssets;
            public int heavyAssets;
            public int missingReferences;
            public int scriptIssues;
            public int totalIssues;
        }

        [Serializable]
        private class AnalysisReportData
        {
            public string projectName;
            public string timestamp;
            public AnalysisSummaryData summary;
            public AnalysisFindingData[] findings;
        }

        [Serializable]
        private class DeleteAssetPayload
        {
            public string assetPath;
        }

        [Serializable]
        private class ArchiveAssetPayload
        {
            public string assetPath;
            public string archivePath;
        }

        [Serializable]
        private class AnalysisUploadPayload
        {
            public string reportJson;
        }

        [Serializable]
        private class AnalysisUploadResponse
        {
            public string url;
            public string filename;
            public int findingCount;
        }

        /// <summary>
        /// Resizes a texture to fit within maxW x maxH while preserving aspect ratio.
        /// </summary>
        private static Texture2D ResizeTexture(Texture2D source, int maxW, int maxH)
        {
            float ratio = Mathf.Min((float)maxW / source.width, (float)maxH / source.height);
            int newW = Mathf.RoundToInt(source.width * ratio);
            int newH = Mathf.RoundToInt(source.height * ratio);
            Texture2D resized = new Texture2D(newW, newH, source.format, false);
            RenderTexture rt = RenderTexture.GetTemporary(newW, newH);
            Graphics.Blit(source, rt);
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = rt;
            resized.ReadPixels(new Rect(0, 0, newW, newH), 0, 0);
            resized.Apply();
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(rt);
            return resized;
        }

        /// <summary>
        /// Handle mcp_test command
        /// </summary>
        public static void HandleMCPTest(UnityCommand command, CommandCompleteCallback callback)
        {
            callback?.Invoke(command, true, Loc.T("cmdHandler.mcpUnityProfessionalConnected"));
        }

        /// <summary>
        /// Handle mcp_list_tools command
        /// </summary>
        public static void HandleMCPListTools(UnityCommand command, CommandCompleteCallback callback)
        {
            try
            {
                var tools = MCPRegistry.GetAvailableTools();
                var list = string.Join("\n", Array.ConvertAll(tools, t => "- " + t.name + " (" + t.category + "): " + t.description));
                callback?.Invoke(command, true, list);
            }
            catch (Exception ex)
            {
                callback?.Invoke(command, false, ex.Message);
            }
        }

        /// <summary>
        /// Handle mcp_call_tool command
        /// </summary>
        public static void HandleMCPCallTool(UnityCommand command, CommandCompleteCallback callback)
        {
            try
            {
                var payload = JsonUtility.FromJson<MCPCallToolPayload>(command.payloadJson);
                if (string.IsNullOrWhiteSpace(payload.tool))
                {
                    callback?.Invoke(command, false, "tool is required");
                    return;
                }

                var args = new Dictionary<string, object>();
                if (!string.IsNullOrWhiteSpace(payload.argumentsJson))
                {
                    try
                    {
                        var dict = MCPRegistry.ParseArgumentsJson(payload.argumentsJson);
                        if (dict != null && dict.Count > 0) args = dict;
                    }
                    catch
                    {
                        // If JSON parsing fails, proceed with empty args
                    }
                    // Le JSON complet pour les outils qui lisent des tableaux et des objets imbriqués (MCPSceneTools).
                    args["__json"] = payload.argumentsJson;
                }

                MCPRegistry.ExecuteTool(payload.tool, args, (success, message) =>
                {
                    callback?.Invoke(command, success, message);
                });
            }
            catch (Exception ex)
            {
                callback?.Invoke(command, false, ex.Message);
            }
        }

        [Serializable]
        private class MCPCallToolPayload
        {
            public string tool;
            public string argumentsJson;
        }
    }
}