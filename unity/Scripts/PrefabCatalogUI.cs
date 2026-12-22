// Composant d'interface runtime : nécessite le paquet com.unity.ugui.
// ASH_UGUI est défini par Prefably.Catalog.asmdef (versionDefines) seulement si le paquet
// est installé, pour que le plugin compile aussi dans un projet qui ne l'a pas.
#if ASH_UGUI
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace Prefably
{
    public class PrefabCatalogUI : MonoBehaviour
    {
        [Header("Catalog")]
        public AssetCatalog catalog;
        public AssetTagDatabase tagDatabase;

        [Header("UI References")]
        public RectTransform contentRoot;
        public GameObject itemPrefab;
        public InputField searchInput;
        public Dropdown typeDropdown;
        public string[] typeOptions = Enum.GetNames(typeof(AssetCatalogType));

        private readonly List<PrefabCatalogItem> currentItems = new List<PrefabCatalogItem>();

        private void Awake()
        {
            if (catalog == null)
            {
                catalog = AssetCatalogRuntimeBridge.LoadCatalog();
            }

            if (tagDatabase == null)
            {
                tagDatabase = AssetTagDatabase.GetOrCreate();
            }

            if (searchInput != null)
            {
                searchInput.onValueChanged.AddListener(_ => Refresh());
            }

            if (typeDropdown != null)
            {
                var options = new List<Dropdown.OptionData>();
                options.Add(new Dropdown.OptionData("All"));
                foreach (var option in typeOptions)
                {
                    options.Add(new Dropdown.OptionData(option));
                }

                typeDropdown.ClearOptions();
                typeDropdown.AddOptions(options);
                typeDropdown.onValueChanged.AddListener(_ => Refresh());
            }

            Refresh();
        }

        public void Refresh()
        {
            if (catalog == null || contentRoot == null || itemPrefab == null)
            {
                return;
            }

            foreach (Transform child in contentRoot)
            {
                Destroy(child.gameObject);
            }

            currentItems.Clear();

            AssetCatalogType[] typeFilter = Array.Empty<AssetCatalogType>();
            if (typeDropdown != null && typeDropdown.value > 0)
            {
                var selectedName = typeOptions[typeDropdown.value - 1];
                if (Enum.TryParse(selectedName, out AssetCatalogType parsed))
                {
                    typeFilter = new[] { parsed };
                }
            }

            var entries = catalog.Query(
                searchInput != null ? searchInput.text : string.Empty,
                typeFilter,
                Array.Empty<string>(),
                Array.Empty<string>(),
                AssetCatalogSort.NameAsc);

            foreach (var entry in entries)
            {
                var itemGo = Instantiate(itemPrefab, contentRoot);
                var catalogItem = itemGo.GetComponent<PrefabCatalogItem>();
                if (catalogItem == null)
                {
                    catalogItem = itemGo.AddComponent<PrefabCatalogItem>();
                }

                catalogItem.Bind(entry);
                currentItems.Add(catalogItem);
            }
        }
    }

    public class PrefabCatalogItem : MonoBehaviour
    {
        [SerializeField] private Image thumbnail;
        [SerializeField] private Text titleText;
        [SerializeField] private Text typeText;
        [SerializeField] private Transform tagParent;
        [SerializeField] private GameObject tagBadgePrefab;

        private AssetCatalogEntry entry;

        public void Bind(AssetCatalogEntry assetEntry)
        {
            entry = assetEntry;

            if (titleText != null)
            {
                titleText.text = assetEntry.DisplayName;
            }

            if (typeText != null)
            {
                typeText.text = assetEntry.GetAssetKindLabel();
            }

            if (thumbnail != null)
            {
                var texture = assetEntry.Thumbnail;
                if (texture != null)
                {
                    var sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f));
                    thumbnail.sprite = sprite;
                }
            }

            if (tagParent != null)
            {
                for (int i = tagParent.childCount - 1; i >= 0; i--)
                {
                    Destroy(tagParent.GetChild(i).gameObject);
                }

                foreach (var tag in assetEntry.Tags.Take(4))
                {
                    if (tagBadgePrefab == null)
                    {
                        continue;
                    }

                    var badge = Instantiate(tagBadgePrefab, tagParent);
                    var text = badge.GetComponentInChildren<Text>();
                    if (text != null)
                    {
                        text.text = tag;
                    }
                }
            }
        }
    }
}
#endif
