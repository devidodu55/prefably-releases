using System;
using UnityEditor;
using UnityEngine;

namespace Prefably
{
    /// <summary>
    /// Pont de compatibilité entre Unity 2022.3 → 6.4 (identifiants entiers, FindObjectsSortMode)
    /// et Unity 6.5+ (EntityId : GetInstanceID devient une erreur de compilation ; surcharges sans tri à partir de 6.6).
    /// le reste du plugin n'a aucun #if.
    /// </summary>
    internal static class UnityApiCompat
    {
        /// <summary>Identifiant d'instance sérialisable (long) d'un objet Unity.</summary>
        public static long InstanceId(UnityEngine.Object obj)
        {
            if (obj == null) return 0;
#if UNITY_6000_5_OR_NEWER
            return unchecked((long)EntityId.ToULong(obj.GetEntityId()));
#else
            return obj.GetInstanceID();
#endif
        }

        /// <summary>Version entière (champ JSON historique « instanceID »).</summary>
        public static int InstanceIdInt(UnityEngine.Object obj)
        {
            return unchecked((int)InstanceId(obj));
        }

        /// <summary>Retrouve l'objet à partir d'un identifiant produit par InstanceId.</summary>
        public static UnityEngine.Object ObjectFromInstanceId(long id)
        {
#if UNITY_6000_5_OR_NEWER
            return EditorUtility.EntityIdToObject(EntityId.FromULong(unchecked((ulong)id)));
#else
#pragma warning disable CS0618 // déprécié à partir d'une version récente d'Unity ; l'alternative n'existe pas partout
            return EditorUtility.InstanceIDToObject(unchecked((int)id));
#pragma warning restore CS0618
#endif
        }

        public static T[] FindAll<T>() where T : UnityEngine.Object
        {
#if UNITY_6000_6_OR_NEWER
            return UnityEngine.Object.FindObjectsByType<T>();
#else
            return UnityEngine.Object.FindObjectsByType<T>(FindObjectsSortMode.None);
#endif
        }

        /// <summary>
        /// Cherche un type par son nom complet dans les assemblies chargés. Les types MonoBehaviour passent par
        /// TypeCache (API Unity) ; le balayage des assemblies sert uniquement aux types internes de l'éditeur.
        /// </summary>
        public static Type FindType(string fullName, bool monoBehaviourOnly)
        {
            if (string.IsNullOrEmpty(fullName)) return null;
            if (monoBehaviourOnly)
            {
                foreach (var t in UnityEditor.TypeCache.GetTypesDerivedFrom<MonoBehaviour>())
                    if (t.FullName == fullName) return t;
                return null;
            }
#pragma warning disable UAC0005
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type t = null;
                try { t = assembly.GetType(fullName, false); } catch (Exception) { t = null; }
                if (t != null) return t;
            }
#pragma warning restore UAC0005
            return null;
        }
    }
}
