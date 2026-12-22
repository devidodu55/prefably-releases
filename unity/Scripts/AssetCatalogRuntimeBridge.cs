using UnityEngine;

namespace Prefably
{
    public static class AssetCatalogRuntimeBridge
    {
        public const string CatalogAssetPath = "Assets/Prefably/Data/AssetCatalog.asset";
        public const string TagDatabaseAssetPath = "Assets/Prefably/Data/AssetTagDatabase.asset";

        public static AssetCatalog LoadCatalog()
        {
#if UNITY_EDITOR
            var catalog = UnityEditor.AssetDatabase.LoadAssetAtPath<AssetCatalog>(CatalogAssetPath);
            return catalog ?? AssetCatalog.GetOrCreate();
#else
            return Resources.Load<AssetCatalog>("AssetCatalog");
#endif
        }

        public static AssetTagDatabase LoadTagDatabase()
        {
#if UNITY_EDITOR
            var database = UnityEditor.AssetDatabase.LoadAssetAtPath<AssetTagDatabase>(TagDatabaseAssetPath);
            return database ?? AssetTagDatabase.GetOrCreate();
#else
            return Resources.Load<AssetTagDatabase>("AssetTagDatabase");
#endif
        }
    }
}
