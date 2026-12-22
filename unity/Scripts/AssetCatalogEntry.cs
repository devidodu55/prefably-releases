using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Prefably
{
    public enum AssetCatalogType
    {
        Prefab,
        Material,
        Texture,
        Model3D,
        AudioClip,
        ScriptableObject,
        Animation,
        Shader,
        Font,
        Other
    }

    [Serializable]
    public class AssetCatalogEntry : ScriptableObject
    {
        [SerializeField] private string assetGuid;
        [SerializeField] private string assetPath;
        [SerializeField] private string displayName;
        [SerializeField] private AssetCatalogType assetType;
        [SerializeField] private string typeName;
        [SerializeField] private string[] tags;
        [SerializeField] private long importedAtTicks;
        [SerializeField] private long fileSizeBytes;
        [SerializeField] private bool isRuntimeReady;

        public string AssetGuid => assetGuid;
        public string AssetPath => assetPath;
        public string DisplayName => displayName;
        public AssetCatalogType AssetType => assetType;
        public string TypeName => typeName;
        public string[] Tags => tags ?? Array.Empty<string>();
        public long ImportedAtTicks => importedAtTicks;
        public long FileSizeBytes => fileSizeBytes;
        public bool IsRuntimeReady => isRuntimeReady;

        public DateTime ImportedAt => new DateTime(importedAtTicks, DateTimeKind.Local);

        public UnityEngine.Object MainAsset
        {
            get
            {
#if UNITY_EDITOR
                return AssetDatabase.LoadMainAssetAtPath(assetPath);
#else
                return null;
#endif
            }
        }

        public Texture2D Thumbnail
        {
            get
            {
#if UNITY_EDITOR
                var asset = MainAsset;
                if (asset == null)
                {
                    return null;
                }

                if (asset is Texture2D texture)
                {
                    return texture;
                }

                if (asset is Material material)
                {
                    if (material.mainTexture is Texture2D materialTex)
                    {
                        return materialTex;
                    }
                }

                if (asset is GameObject gameObject)
                {
                    var renderer = gameObject.GetComponentInChildren<Renderer>();
                    if (renderer != null)
                    {
                        if (renderer.sharedMaterial != null && renderer.sharedMaterial.mainTexture is Texture2D renderTex)
                        {
                            return renderTex;
                        }
                    }
                }

                return null;
#else
                return null;
#endif
            }
        }

        public Texture2D EditorPreview
        {
            get
            {
#if UNITY_EDITOR
                var asset = MainAsset;
                if (asset == null)
                {
                    return null;
                }

                if (asset is Texture2D texture)
                {
                    return texture;
                }

                var preview = AssetPreview.GetAssetPreview(asset);
                if (preview != null)
                {
                    return preview;
                }

                return AssetDatabase.GetCachedIcon(assetPath) as Texture2D;
#else
                return null;
#endif
            }
        }

        public void Initialize(string path, AssetCatalogType type, IEnumerable<string> tagList = null)
        {
            assetPath = path;
            assetType = type;
            typeName = type.ToString();
            displayName = System.IO.Path.GetFileNameWithoutExtension(path);

#if UNITY_EDITOR
            var asset = AssetDatabase.LoadMainAssetAtPath(path);
            if (asset != null)
            {
                assetGuid = AssetDatabase.AssetPathToGUID(path);
                displayName = asset.name;

                var fileInfo = new System.IO.FileInfo(System.IO.Path.Combine(UnityEngine.Application.dataPath, path.Replace("Assets", string.Empty).TrimStart('/').Replace('/', System.IO.Path.DirectorySeparatorChar)));
                if (fileInfo.Exists)
                {
                    fileSizeBytes = fileInfo.Length;
                }
            }
#endif

            importedAtTicks = DateTime.Now.Ticks;

            var normalizedTags = new List<string>();
            if (tagList != null)
            {
                foreach (var tag in tagList)
                {
                    if (!string.IsNullOrWhiteSpace(tag))
                    {
                        normalizedTags.Add(tag.Trim());
                    }
                }
            }

            tags = normalizedTags.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            isRuntimeReady = true;
        }

        public string[] GetSearchTokens()
        {
            var set = new List<string>
            {
                displayName,
                typeName,
                assetPath
            };

            if (tags != null)
            {
                set.AddRange(tags);
            }

            return set.Where(s => !string.IsNullOrWhiteSpace(s)).ToArray();
        }

        public void SetTags(IEnumerable<string> newTags)
        {
            if (newTags == null)
            {
                tags = Array.Empty<string>();
                return;
            }

            tags = newTags
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .Select(t => t.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        public bool HasTag(string tag)
        {
            if (string.IsNullOrWhiteSpace(tag))
            {
                return false;
            }

            return (tags ?? Array.Empty<string>()).Any(t => t.Equals(tag.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        public bool MatchesSearch(string query)
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                return true;
            }

            var q = query.Trim();
            var tokenText = string.Join(" ", GetSearchTokens()).ToLowerInvariant();
            return tokenText.Contains(q.ToLowerInvariant());
        }

        public string GetAssetKindLabel()
        {
            return assetType switch
            {
                AssetCatalogType.Prefab => "Prefab",
                AssetCatalogType.Material => "Material",
                AssetCatalogType.Texture => "Texture",
                AssetCatalogType.Model3D => "Model",
                AssetCatalogType.AudioClip => "Audio",
                AssetCatalogType.ScriptableObject => "ScriptableObject",
                AssetCatalogType.Animation => "Animation",
                AssetCatalogType.Shader => "Shader",
                AssetCatalogType.Font => "Font",
                _ => "Other"
            };
        }
    }
}
