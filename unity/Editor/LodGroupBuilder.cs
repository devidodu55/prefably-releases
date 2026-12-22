using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Prefably
{
    /// <summary>
    /// Crée un LODGroup pour un modèle optimisé qui porte des niveaux de détail.
    /// L'application écrit les niveaux comme des nœuds enfants nommés Nom_LOD0, Nom_LOD1, Nom_LOD2 (la convention d'Unity pour
    /// les FBX) sous un nœud groupe Nom. Un GLB importé (glTFast ou autre) ne crée pas de LODGroup tout seul : ce code le fait,
    /// à la création du prefab. La méthode d'import du modèle ne change pas.
    /// </summary>
    public static class LodGroupBuilder
    {
        private static readonly Regex LodName = new Regex(@"^(?<base>.+)_LOD(?<level>\d+)$", RegexOptions.CultureInvariant);

        /// <summary>« Tank_LOD1 » → base « Tank », niveau 1.</summary>
        public static bool TryParseLodName(string name, out string baseName, out int level)
        {
            baseName = null;
            level = -1;
            if (string.IsNullOrEmpty(name)) return false;
            Match match = LodName.Match(name);
            if (!match.Success) return false;
            baseName = match.Groups["base"].Value;
            return int.TryParse(match.Groups["level"].Value, out level) && level >= 0 && level < 8;
        }

        /// <summary>
        /// Seuils de transition (hauteur relative à l'écran) : le niveau i est affiché tant que l'objet occupe plus que
        /// heights[i] de la hauteur de l'écran ; sous le dernier seuil, l'objet n'est plus dessiné. Trois niveaux : 50 % · 20 % · 5 %.
        /// </summary>
        public static float[] TransitionHeights(int levelCount)
        {
            switch (levelCount)
            {
                case 0:
                case 1: return new float[0];
                case 2: return new[] { 0.4f, 0.05f };
                case 3: return new[] { 0.5f, 0.2f, 0.05f };
                default:
                    var heights = new float[levelCount];
                    float value = 0.5f;
                    for (int i = 0; i < levelCount; i++) { heights[i] = Mathf.Max(0.02f, value); value *= 0.4f; }
                    return heights;
            }
        }

        /// <summary>Vrai si le modèle contient au moins deux nœuds Nom_LODn frères.</summary>
        public static bool HasLodChildren(GameObject root)
        {
            if (root == null) return false;
            foreach (Transform transform in root.GetComponentsInChildren<Transform>(true))
            {
                if (CollectLevels(transform, out _, out _)) return true;
            }
            return false;
        }

        /// <summary>
        /// Ajoute un LODGroup à chaque nœud dont tous les enfants LOD portent le même nom de base. Retourne le nombre de
        /// LODGroup créés (0 : le modèle n'a pas de niveaux, rien n'est modifié).
        /// </summary>
        public static int Apply(GameObject root)
        {
            if (root == null) return 0;
            int created = 0;
            foreach (Transform parent in root.GetComponentsInChildren<Transform>(true))
            {
                if (!CollectLevels(parent, out var levels, out _)) continue;
                if (parent.GetComponent<LODGroup>() != null) continue;

                var ordered = new List<int>(levels.Keys);
                ordered.Sort();
                float[] heights = TransitionHeights(ordered.Count);
                var lods = new LOD[ordered.Count];
                for (int i = 0; i < ordered.Count; i++)
                {
                    Renderer[] renderers = levels[ordered[i]].GetComponentsInChildren<Renderer>(true);
                    lods[i] = new LOD(heights[i], renderers);
                }
                LODGroup group = parent.gameObject.AddComponent<LODGroup>();
                group.SetLODs(lods);
                group.fadeMode = LODFadeMode.None;
                group.RecalculateBounds();
                created++;
            }
            return created;
        }

        // Les enfants directs de « parent » nommés Nom_LODn (même Nom), par niveau. Au moins deux niveaux.
        private static bool CollectLevels(Transform parent, out Dictionary<int, Transform> levels, out string baseName)
        {
            levels = new Dictionary<int, Transform>();
            baseName = null;
            foreach (Transform child in parent)
            {
                if (!TryParseLodName(child.name, out string childBase, out int level)) continue;
                if (baseName == null) baseName = childBase;
                else if (!string.Equals(baseName, childBase, StringComparison.Ordinal)) return false; // plusieurs modèles sous un même nœud : on ne devine pas
                levels[level] = child;
            }
            return levels.Count >= 2;
        }
    }
}
