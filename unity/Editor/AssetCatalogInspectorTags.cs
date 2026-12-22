using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Prefably
{
    [InitializeOnLoad]
    public static class AssetCatalogInspectorTags
    {
        private static AssetCatalog catalog;
        private static AssetTagDatabase database;

        static AssetCatalogInspectorTags()
        {
            Editor.finishedDefaultHeaderGUI += DrawInspectorTags;
        }

        private static void DrawInspectorTags(Editor editor)
        {
            if (editor == null || editor.target == null)
            {
                return;
            }

            var assetPath = AssetDatabase.GetAssetPath(editor.target);
            if (string.IsNullOrEmpty(assetPath) || !assetPath.StartsWith("Assets/", StringComparison.Ordinal))
            {
                return;
            }

            var entry = FindEntry(assetPath);
            if (entry == null)
            {
                return;
            }

            EditorGUILayout.Space(4);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField("Prefably Tags", EditorStyles.boldLabel);

                if (GUILayout.Button("+ Add tag", EditorStyles.miniButton, GUILayout.Width(70)))
                {
                    ShowTagMenu(entry);
                }

                if (GUILayout.Button("Clear", EditorStyles.miniButton, GUILayout.Width(48)))
                {
                    Undo.RecordObject(entry, "Clear asset catalog tags");
                    entry.SetTags(Array.Empty<string>());
                    EditorUtility.SetDirty(entry);
                    AssetDatabase.SaveAssets();
                }
                EditorGUILayout.EndHorizontal();

                var tags = entry.Tags.OrderBy(tag => tag, StringComparer.OrdinalIgnoreCase).ToArray();
                if (tags.Length == 0)
                {
                    EditorGUILayout.LabelField("No custom tags", EditorStyles.miniLabel);
                }
                else
                {
                    EditorGUILayout.BeginHorizontal();
                    foreach (var tag in tags)
                    {
                        var color = AssetTagDatabase.GetTagColor(tag);
                        var previousColor = GUI.backgroundColor;
                        GUI.backgroundColor = color;

                        if (GUILayout.Button(tag + " x", EditorStyles.miniButton, GUILayout.MinWidth(42)))
                        {
                            RemoveTag(entry, tag);
                            GUI.backgroundColor = previousColor;
                            break;
                        }

                        GUI.backgroundColor = previousColor;
                    }
                    EditorGUILayout.EndHorizontal();
                }
            }
        }

        private static AssetCatalogEntry FindEntry(string assetPath)
        {
            catalog = catalog != null
                ? catalog
                : AssetDatabase.LoadAssetAtPath<AssetCatalog>(AssetCatalog.DefaultAssetPath);

            if (catalog == null || catalog.Entries == null)
            {
                return null;
            }

            var guid = AssetDatabase.AssetPathToGUID(assetPath);
            return catalog.Entries.FirstOrDefault(entry =>
                entry != null &&
                (entry.AssetGuid == guid || entry.AssetPath.Equals(assetPath, StringComparison.OrdinalIgnoreCase)));
        }

        private static void ShowTagMenu(AssetCatalogEntry entry)
        {
            database = database != null
                ? database
                : AssetDatabase.LoadAssetAtPath<AssetTagDatabase>(AssetTagDatabase.DefaultAssetPath);

            var menu = new GenericMenu();
            var existingTags = new HashSet<string>(entry.Tags, StringComparer.OrdinalIgnoreCase);
            var availableTags = database != null
                ? database.GetTagNames().OrderBy(tag => tag, StringComparer.OrdinalIgnoreCase).ToList()
                : new List<string>();

            foreach (var tag in availableTags)
            {
                var capturedTag = tag;
                menu.AddItem(new GUIContent(capturedTag), existingTags.Contains(capturedTag), () =>
                {
                    if (existingTags.Contains(capturedTag))
                    {
                        RemoveTag(entry, capturedTag);
                    }
                    else
                    {
                        AddTag(entry, capturedTag);
                    }
                });
            }

            if (availableTags.Count == 0)
            {
                menu.AddDisabledItem(new GUIContent("No tags available"));
            }

            menu.AddSeparator(string.Empty);
            menu.AddItem(new GUIContent("Manage tag database..."), false, () =>
            {
                Selection.activeObject = database;
            });
            menu.ShowAsContext();
        }

        private static void AddTag(AssetCatalogEntry entry, string tag)
        {
            var tags = new List<string>(entry.Tags);
            if (tags.Any(existing => existing.Equals(tag, StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            Undo.RecordObject(entry, "Add asset catalog tag");
            tags.Add(tag);
            entry.SetTags(tags);
            EditorUtility.SetDirty(entry);
            AssetDatabase.SaveAssets();
        }

        private static void RemoveTag(AssetCatalogEntry entry, string tag)
        {
            Undo.RecordObject(entry, "Remove asset catalog tag");
            entry.SetTags(entry.Tags.Where(existing => !existing.Equals(tag, StringComparison.OrdinalIgnoreCase)));
            EditorUtility.SetDirty(entry);
            AssetDatabase.SaveAssets();
        }
    }
}
