using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Prefably
{
    public enum AssetCatalogSort
    {
        NameAsc,
        NameDesc,
        Type,
        DateNewest,
        DateOldest
    }

    [CreateAssetMenu(menuName = "Prefably/Asset Catalog")]
    public class AssetCatalog : ScriptableObject
    {
        public const string DefaultAssetPath = "Assets/Prefably/Data/AssetCatalog.asset";

        [SerializeField]
        private List<AssetCatalogEntry> entries = new List<AssetCatalogEntry>();

        public List<AssetCatalogEntry> Entries => entries;

        public static AssetCatalog GetOrCreate()
        {
#if UNITY_EDITOR
            var existing = AssetDatabase.LoadAssetAtPath<AssetCatalog>(DefaultAssetPath);
            if (existing != null)
            {
                return existing;
            }

            var directory = System.IO.Path.GetDirectoryName(DefaultAssetPath);
            if (!string.IsNullOrEmpty(directory) && !System.IO.Directory.Exists(directory))
            {
                System.IO.Directory.CreateDirectory(directory);
            }

            var catalog = CreateInstance<AssetCatalog>();
            AssetDatabase.CreateAsset(catalog, DefaultAssetPath);
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
            return catalog;
#else
            var asset = Resources.Load<AssetCatalog>("AssetCatalog");
            return asset;
#endif
        }

        public void SetEntries(List<AssetCatalogEntry> newEntries)
        {
            entries = newEntries ?? new List<AssetCatalogEntry>();
        }

        public List<AssetCatalogEntry> Query(string searchText, AssetCatalogType[] typeFilter, string[] includeTags, string[] excludeTags, AssetCatalogSort sort = AssetCatalogSort.NameAsc)
        {
            var filtered = new List<AssetCatalogEntry>();

            foreach (var entry in entries)
            {
                if (entry == null)
                {
                    continue;
                }

                if (typeFilter != null && typeFilter.Length > 0 && !typeFilter.Contains(entry.AssetType))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(searchText))
                {
                    if (!entry.MatchesSearch(searchText.Trim()))
                    {
                        continue;
                    }
                }

                var allTags = new HashSet<string>(entry.Tags, StringComparer.OrdinalIgnoreCase);

                if (includeTags != null && includeTags.Length > 0)
                {
                    var required = includeTags
                        .Where(t => !string.IsNullOrWhiteSpace(t))
                        .Select(t => t.Trim())
                        .ToArray();

                    if (!required.All(tag => allTags.Contains(tag)))
                    {
                        continue;
                    }
                }

                if (excludeTags != null && excludeTags.Length > 0)
                {
                    var excluded = excludeTags
                        .Where(t => !string.IsNullOrWhiteSpace(t))
                        .Select(t => t.Trim())
                        .ToArray();

                    if (excluded.Any(tag => allTags.Contains(tag)))
                    {
                        continue;
                    }
                }

                filtered.Add(entry);
            }

            switch (sort)
            {
                case AssetCatalogSort.NameDesc:
                    filtered = filtered.OrderByDescending(e => e.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
                    break;
                case AssetCatalogSort.Type:
                    filtered = filtered.OrderBy(e => e.AssetType).ThenBy(e => e.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
                    break;
                case AssetCatalogSort.DateNewest:
                    filtered = filtered.OrderByDescending(e => e.ImportedAtTicks).ToList();
                    break;
                case AssetCatalogSort.DateOldest:
                    filtered = filtered.OrderBy(e => e.ImportedAtTicks).ToList();
                    break;
                default:
                    filtered = filtered.OrderBy(e => e.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
                    break;
            }

            return filtered;
        }
    }
}
