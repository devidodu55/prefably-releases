using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Prefably
{
    public static class AssetCatalogScanner
    {
        public static AssetCatalog BuildCatalogFromProject()
        {
#if UNITY_EDITOR
            var catalog = AssetCatalog.GetOrCreate();
            var previousTagsByGuid = new Dictionary<string, string[]>(StringComparer.Ordinal);

            if (catalog.Entries != null)
            {
                foreach (var previousEntry in catalog.Entries)
                {
                    if (previousEntry == null || string.IsNullOrWhiteSpace(previousEntry.AssetGuid))
                    {
                        continue;
                    }

                    previousTagsByGuid[previousEntry.AssetGuid] = previousEntry.Tags.ToArray();
                }
            }

            var entries = new List<AssetCatalogEntry>();
            var assetPaths = AssetDatabase.GetAllAssetPaths();

            foreach (var path in assetPaths)
            {
                if (string.IsNullOrWhiteSpace(path) || !path.StartsWith("Assets/", StringComparison.Ordinal))
                {
                    continue;
                }

                if (path.Contains("/Editor/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var type = DetectAssetType(path);
                if (type == AssetCatalogType.Other && !ShouldIncludeOtherAsset(path))
                {
                    continue;
                }

                var entry = ScriptableObject.CreateInstance<AssetCatalogEntry>();
                var assetGuid = AssetDatabase.AssetPathToGUID(path);
                string[] userTags;
                previousTagsByGuid.TryGetValue(assetGuid, out userTags);
                entry.Initialize(path, type, userTags);
                entries.Add(entry);
            }

            var existingEntries = catalog.Entries;
            if (existingEntries != null)
            {
                foreach (var oldEntry in existingEntries)
                {
                    if (oldEntry != null)
                    {
                        UnityEngine.Object.DestroyImmediate(oldEntry, true);
                    }
                }
            }

            catalog.SetEntries(entries);
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
            return catalog;
#else
            return AssetCatalog.GetOrCreate();
#endif
        }

        public static AssetCatalogType DetectAssetType(string assetPath)
        {
            if (string.IsNullOrWhiteSpace(assetPath))
            {
                return AssetCatalogType.Other;
            }

            var lower = assetPath.ToLowerInvariant();

            if (lower.EndsWith(".prefab"))
            {
                return AssetCatalogType.Prefab;
            }

            if (lower.EndsWith(".mat"))
            {
                return AssetCatalogType.Material;
            }

            if (lower.EndsWith(".png") || lower.EndsWith(".jpg") || lower.EndsWith(".jpeg") || lower.EndsWith(".tga") || lower.EndsWith(".psd") || lower.EndsWith(".exr") || lower.EndsWith(".bmp"))
            {
                return AssetCatalogType.Texture;
            }

            if (lower.EndsWith(".fbx") || lower.EndsWith(".obj") || lower.EndsWith(".glb") || lower.EndsWith(".gltf") || lower.EndsWith(".blend"))
            {
                return AssetCatalogType.Model3D;
            }

            if (lower.EndsWith(".wav") || lower.EndsWith(".mp3") || lower.EndsWith(".ogg"))
            {
                return AssetCatalogType.AudioClip;
            }

            if (lower.EndsWith(".anim"))
            {
                return AssetCatalogType.Animation;
            }

            if (lower.EndsWith(".shader"))
            {
                return AssetCatalogType.Shader;
            }

            if (lower.EndsWith(".ttf") || lower.EndsWith(".otf"))
            {
                return AssetCatalogType.Font;
            }

            if (lower.EndsWith(".asset"))
            {
                return AssetCatalogType.ScriptableObject;
            }

            return AssetCatalogType.Other;
        }

        private static bool ShouldIncludeOtherAsset(string path)
        {
            var lower = path.ToLowerInvariant();
            return lower.EndsWith(".unity") ||
                   lower.EndsWith(".cs") ||
                   lower.EndsWith(".txt") ||
                   lower.EndsWith(".meta") ||
                   lower.EndsWith(".json") ||
                   lower.EndsWith(".dll") ||
                   lower.EndsWith(".asmdef");
        }

    }
}
