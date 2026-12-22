using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Video;

namespace Prefably
{
    public class PrefabCatalogWindow : EditorWindow
    {
        private const int CardSize = 180;
        private const int CardGap = 0;
        private const float DragThreshold = 6f;
        private const float DetailsPanelWidth = 330f;

        private Vector2 scrollPosition;
        private string searchText = string.Empty;
        private AssetCatalogType selectedType = AssetCatalogType.Prefab;
        private AssetCatalogSort sort = AssetCatalogSort.NameAsc;
        private readonly List<string> includeTags = new List<string>();
        private readonly List<string> excludeTags = new List<string>();

        private AssetCatalog catalog;
        private AssetTagDatabase database;
        private List<AssetCatalogEntry> filteredEntries = new List<AssetCatalogEntry>();
        private bool typeFilterEnabled;
        private bool showFilters;
        private bool showIncludeTags;
        private bool showExcludeTags;
        private bool showDetailsPanel;
        private AssetCatalogEntry selectedEntry;
        private Vector2 detailsScrollPosition;
        private Vector2 pointerDownPosition;
        private AssetCatalogEntry pointerDownEntry;
        private bool pointerIsDragging;

        [MenuItem("Window/Prefably/Prefab Catalog")]
        public static void ShowWindow()
        {
            var window = GetWindow<PrefabCatalogWindow>();
            window.titleContent = new GUIContent("Prefab Catalog");
            window.minSize = new Vector2(950, 650);
            window.Show();
        }

        private void OnEnable()
        {
            RefreshCatalog();
        }

        private void OnGUI()
        {
            if (catalog == null || database == null)
            {
                RefreshCatalog();
            }

            DrawToolbar();

            if (showFilters)
            {
                DrawTagFilters();
            }

            EditorGUILayout.BeginHorizontal();
            {
                if (showDetailsPanel && selectedEntry != null)
                {
                    DrawDetailsPanel();
                }

                DrawGrid();
            }
            EditorGUILayout.EndHorizontal();
        }

        private void DrawToolbar()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            {
                GUILayout.Label("Search", GUILayout.Width(46));
                searchText = EditorGUILayout.TextField(searchText, GUILayout.MinWidth(220), GUILayout.ExpandWidth(true));

                if (GUILayout.Button(showFilters ? "Hide Filters" : "Filters", EditorStyles.toolbarButton, GUILayout.Width(90)))
                {
                    showFilters = !showFilters;
                }

                if (GUILayout.Button(showDetailsPanel ? "Hide Details" : "Details", EditorStyles.toolbarButton, GUILayout.Width(90)))
                {
                    showDetailsPanel = !showDetailsPanel;
                }

                if (GUILayout.Button("Sort: " + GetSortLabel(sort), EditorStyles.toolbarButton, GUILayout.Width(145)))
                {
                    ShowSortMenu();
                }

                if (GUILayout.Button("Refresh", EditorStyles.toolbarButton))
                {
                    RefreshCatalog();
                }

                if (GUILayout.Button("Scan Assets", EditorStyles.toolbarButton))
                {
                    AssetCatalogScanner.BuildCatalogFromProject();
                    RefreshCatalog();
                }

                if (GUILayout.Button("Clear Asset Tags", EditorStyles.toolbarButton))
                {
                    ClearAllAssetTags();
                }

                GUILayout.Label(filteredEntries.Count + " assets", EditorStyles.miniLabel, GUILayout.Width(70));
            }
            EditorGUILayout.EndHorizontal();
        }

        private void DrawTagFilters()
        {
            EditorGUILayout.BeginVertical("box");
            {
                EditorGUILayout.BeginHorizontal();
                {
                    EditorGUILayout.LabelField("Filters", EditorStyles.boldLabel);

                    if (GUILayout.Button("Clear", EditorStyles.miniButton, GUILayout.Width(55)))
                    {
                        typeFilterEnabled = false;
                        includeTags.Clear();
                        excludeTags.Clear();
                    }
                }
                EditorGUILayout.EndHorizontal();

                EditorGUILayout.BeginVertical("box");
                {
                    var typeLabel = typeFilterEnabled ? selectedType.ToString() : "All asset types";
                    if (GUILayout.Button("Type: " + typeLabel, EditorStyles.toolbarButton))
                    {
                        ShowTypeMenu();
                    }
                }
                EditorGUILayout.EndVertical();

                EditorGUILayout.BeginVertical("box");
                {
                    showIncludeTags = EditorGUILayout.Foldout(showIncludeTags, GetTagFilterLabel("Include", includeTags), true);
                    if (showIncludeTags)
                    {
                        DrawTagList(includeTags, "Include");
                    }
                }
                EditorGUILayout.EndVertical();

                EditorGUILayout.BeginVertical("box");
                {
                    showExcludeTags = EditorGUILayout.Foldout(showExcludeTags, GetTagFilterLabel("Exclude", excludeTags), true);
                    if (showExcludeTags)
                    {
                        DrawTagList(excludeTags, "Exclude");
                    }
                }
                EditorGUILayout.EndVertical();
            }
            EditorGUILayout.EndVertical();
        }

        private void DrawTagList(List<string> tagList, string label)
        {
            EditorGUILayout.BeginVertical("box", GUILayout.Width(360));
            {
                var selectedLabel = tagList.Count == 0 ? "None" : string.Join(", ", tagList.OrderBy(t => t, StringComparer.OrdinalIgnoreCase));
                EditorGUILayout.LabelField(label + ": " + selectedLabel, EditorStyles.miniLabel);

                if (GUILayout.Button("Choose tags...", EditorStyles.miniButton))
                {
                    ShowTagMenu(tagList);
                }
            }
            EditorGUILayout.EndVertical();
        }

        private void DrawGrid()
        {
            if (catalog == null)
            {
                return;
            }

            var typeFilter = typeFilterEnabled ? new[] { selectedType } : Array.Empty<AssetCatalogType>();
            filteredEntries = catalog.Query(searchText, typeFilter, includeTags.ToArray(), excludeTags.ToArray(), sort);

            var availableWidth = showDetailsPanel ? position.width - DetailsPanelWidth : position.width;
            var columns = Mathf.Max(1, Mathf.FloorToInt(availableWidth / (CardSize + CardGap)));
            scrollPosition = EditorGUILayout.BeginScrollView(scrollPosition, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            {
                var index = 0;
                while (index < filteredEntries.Count)
                {
                    EditorGUILayout.BeginHorizontal();
                    {
                        for (int col = 0; col < columns && index < filteredEntries.Count; col++)
                        {
                            DrawCard(filteredEntries[index]);
                            index++;
                        }
                    }
                    EditorGUILayout.EndHorizontal();
                }

                if (filteredEntries.Count == 0)
                {
                    EditorGUILayout.HelpBox("No asset matches the current search and filters.", MessageType.Info);
                }
            }
            EditorGUILayout.EndScrollView();
        }

        private void DrawDetailsPanel()
        {
            EditorGUILayout.BeginVertical("box", GUILayout.Width(DetailsPanelWidth), GUILayout.ExpandHeight(true));
            {
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField("Asset Details", EditorStyles.boldLabel);
                if (GUILayout.Button("x", EditorStyles.miniButton, GUILayout.Width(24)))
                {
                    showDetailsPanel = false;
                }
                EditorGUILayout.EndHorizontal();

                detailsScrollPosition = EditorGUILayout.BeginScrollView(detailsScrollPosition, GUILayout.ExpandHeight(true));
                {
                    DrawSelectedAssetDetails(selectedEntry);
                }
                EditorGUILayout.EndScrollView();
            }
            EditorGUILayout.EndVertical();
        }

        private void DrawSelectedAssetDetails(AssetCatalogEntry entry)
        {
            if (entry == null)
            {
                return;
            }

            var preview = entry.EditorPreview;
            var previewRect = GUILayoutUtility.GetRect(190f, 190f, GUILayout.ExpandWidth(false));
            previewRect.x = (DetailsPanelWidth - 190f) * 0.5f;
            if (preview != null)
            {
                GUI.DrawTexture(previewRect, preview, ScaleMode.ScaleAndCrop, true, 1f);
            }
            else
            {
                EditorGUI.DrawRect(previewRect, new Color(0.16f, 0.16f, 0.16f));
                GUI.Label(previewRect, entry.GetAssetKindLabel(), EditorStyles.centeredGreyMiniLabel);
            }

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField(entry.DisplayName, EditorStyles.boldLabel);
            EditorGUILayout.LabelField(entry.GetAssetKindLabel(), EditorStyles.miniLabel);

            DrawDetailsSection("Universal", () =>
            {
                DrawInfo("Path", entry.AssetPath);
                DrawInfo("Extension", Path.GetExtension(entry.AssetPath));
                DrawInfo("Disk size", FormatBytes(GetFileSize(entry.AssetPath)));
                DrawInfo("Runtime memory", GetRuntimeMemoryLabel(entry));
                DrawInfo("Created", GetFileDate(entry.AssetPath, true));
                DrawInfo("Modified", GetFileDate(entry.AssetPath, false));
                DrawInfo("Unity GUID", entry.AssetGuid);
                DrawInfo("Tags", entry.Tags.Length == 0 ? "None" : string.Join(", ", entry.Tags.OrderBy(tag => tag, StringComparer.OrdinalIgnoreCase)));
                DrawInfo("Platform overrides", GetPlatformOverrideLabel(entry.AssetPath));
            });

            switch (entry.AssetType)
            {
                case AssetCatalogType.Model3D:
                    DrawModelDetails(entry);
                    break;
                case AssetCatalogType.Texture:
                    DrawTextureDetails(entry);
                    break;
                case AssetCatalogType.AudioClip:
                    DrawAudioDetails(entry);
                    break;
                case AssetCatalogType.Material:
                    DrawMaterialDetails(entry);
                    break;
                case AssetCatalogType.Animation:
                    DrawAnimationDetails(entry);
                    break;
                case AssetCatalogType.Prefab:
                    DrawPrefabDetails(entry);
                    break;
                case AssetCatalogType.Other:
                    DrawOtherDetails(entry);
                    break;
            }
        }

        private void DrawDetailsSection(string title, Action drawContent)
        {
            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
            using (new EditorGUILayout.VerticalScope("box"))
            {
                drawContent?.Invoke();
            }
        }

        private void DrawInfo(string label, string value)
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(label, EditorStyles.miniLabel, GUILayout.Width(112));
            EditorGUILayout.LabelField(string.IsNullOrEmpty(value) ? "-" : value, EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.EndHorizontal();
        }

        private void DrawModelDetails(AssetCatalogEntry entry)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(entry.AssetPath);
            var importer = AssetImporter.GetAtPath(entry.AssetPath) as ModelImporter;
            var meshes = model != null ? model.GetComponentsInChildren<MeshFilter>(true).Select(filter => filter.sharedMesh).Where(mesh => mesh != null).ToList() : new List<Mesh>();
            var skinnedMeshes = model != null ? model.GetComponentsInChildren<SkinnedMeshRenderer>(true) : Array.Empty<SkinnedMeshRenderer>();
            var vertices = meshes.Sum(mesh => mesh.vertexCount) + skinnedMeshes.Where(renderer => renderer.sharedMesh != null).Sum(renderer => renderer.sharedMesh.vertexCount);
            var triangles = meshes.Sum(mesh => GetTriangleCount(mesh)) + skinnedMeshes.Where(renderer => renderer.sharedMesh != null).Sum(renderer => GetTriangleCount(renderer.sharedMesh));
            var subMeshes = meshes.Sum(mesh => mesh.subMeshCount) + skinnedMeshes.Where(renderer => renderer.sharedMesh != null).Sum(renderer => renderer.sharedMesh.subMeshCount);
            var materials = model != null ? model.GetComponentsInChildren<Renderer>(true).Sum(renderer => renderer.sharedMaterials.Length) : 0;
            var bounds = model != null ? GetModelBounds(model) : new Bounds();

            DrawDetailsSection("Meshes / Model", () =>
            {
                DrawInfo("Vertices", vertices.ToString("N0"));
                DrawInfo("Triangles", triangles.ToString("N0"));
                DrawInfo("Edges", "Not exposed by Unity importer");
                DrawInfo("Sub-meshes", subMeshes.ToString("N0"));
                DrawInfo("Material slots", materials.ToString("N0"));
                DrawInfo("UV channels", GetUvChannelCount(meshes, skinnedMeshes).ToString());
                DrawInfo("Vertex colors", HasVertexColors(meshes, skinnedMeshes) ? "Present" : "Absent");
                DrawInfo("Normals / Tangents", GetNormalTangentLabel(importer));
                DrawInfo("Bounds", FormatVector(bounds.size));
                DrawInfo("Bones", skinnedMeshes.Sum(renderer => renderer.bones != null ? renderer.bones.Length : 0).ToString("N0"));
                DrawInfo("Blend shapes", skinnedMeshes.Sum(renderer => renderer.sharedMesh != null ? renderer.sharedMesh.blendShapeCount : 0).ToString("N0"));
                DrawInfo("Read / Write", importer != null && importer.isReadable ? "Enabled" : "Disabled");
                DrawInfo("Mesh compression", importer != null ? importer.meshCompression.ToString() : "-");
                DrawInfo("LOD levels", model != null ? model.GetComponentsInChildren<LODGroup>(true).Sum(group => group.lodCount).ToString("N0") : "0");
                DrawInfo("Rig type", importer != null ? importer.animationType.ToString() : "None");
                DrawInfo("Source format", Path.GetExtension(entry.AssetPath).TrimStart('.').ToUpperInvariant());
            });
        }

        private void DrawTextureDetails(AssetCatalogEntry entry)
        {
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(entry.AssetPath);
            var importer = AssetImporter.GetAtPath(entry.AssetPath) as TextureImporter;
            var runtimeBytes = texture != null ? EstimateTextureMemory(texture, importer) : 0L;

            DrawDetailsSection("Texture / Image", () =>
            {
                DrawInfo("Resolution", texture != null ? texture.width + " x " + texture.height : "-");
                DrawInfo("Source format", Path.GetExtension(entry.AssetPath).TrimStart('.').ToUpperInvariant());
                DrawInfo("Runtime memory", FormatBytes(runtimeBytes));
                DrawInfo("Compression", importer != null ? importer.textureCompression.ToString() : "-");
                DrawInfo("Mip maps", importer != null ? importer.mipmapEnabled + " (" + GetMipCount(texture) + " levels)" : "-");
                DrawInfo("HDR", texture != null && texture.format.ToString().Contains("HDR") ? "Yes" : "No");
                DrawInfo("Channels / alpha", texture != null ? texture.format.ToString() : "-");
                DrawInfo("sRGB", importer != null ? importer.sRGBTexture.ToString() : "-");
                DrawInfo("Texture type", importer != null ? importer.textureType.ToString() : "-");
                DrawInfo("Wrap / filter", texture != null ? texture.wrapMode + " / " + texture.filterMode : "-");
                DrawInfo("Max size", importer != null ? importer.maxTextureSize.ToString() : "-");
            });
        }

        private void DrawAudioDetails(AssetCatalogEntry entry)
        {
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(entry.AssetPath);
            var importer = AssetImporter.GetAtPath(entry.AssetPath) as AudioImporter;
            var settings = importer != null ? importer.defaultSampleSettings : default(AudioImporterSampleSettings);

            DrawDetailsSection("Audio", () =>
            {
                DrawInfo("Duration", clip != null ? clip.length.ToString("0.00") + " s" : "-");
                DrawInfo("Sample rate", clip != null ? clip.frequency + " Hz" : "-");
                DrawInfo("Channels", clip != null ? clip.channels == 1 ? "Mono" : clip.channels == 2 ? "Stereo" : clip.channels.ToString() : "-");
                DrawInfo("Format", settings.compressionFormat.ToString());
                DrawInfo("Load type", settings.loadType.ToString());
                DrawInfo("Quality", (settings.quality * 100f).ToString("0") + "%");
                DrawInfo("Disk size", FormatBytes(GetFileSize(entry.AssetPath)));
                DrawInfo("Runtime memory", clip != null ? FormatBytes((long)clip.samples * Mathf.Max(1, clip.channels) * 2L) : "-");
            });
        }

        private void DrawMaterialDetails(AssetCatalogEntry entry)
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(entry.AssetPath);
            var shader = material != null ? material.shader : null;

            DrawDetailsSection("Material", () =>
            {
                DrawInfo("Shader", shader != null ? shader.name : "-");
                DrawInfo("Textures assigned", material != null && shader != null ? GetAssignedTextureCount(material, shader).ToString("N0") : "-");
                DrawInfo("Render queue", material != null ? material.renderQueue.ToString() : "-");
                DrawInfo("Keywords", material != null ? string.Join(", ", material.shaderKeywords) : "-");
                DrawInfo("Shader passes", shader != null ? shader.passCount.ToString("N0") : "-");
            });
        }

        private void DrawAnimationDetails(AssetCatalogEntry entry)
        {
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(entry.AssetPath);
            var curves = clip != null ? AnimationUtility.GetCurveBindings(clip).Length + AnimationUtility.GetObjectReferenceCurveBindings(clip).Length : 0;
            var events = clip != null && clip.events != null ? clip.events.Length : 0;

            DrawDetailsSection("Animation", () =>
            {
                DrawInfo("Duration", clip != null ? clip.length.ToString("0.00") + " s" : "-");
                DrawInfo("Frame rate", clip != null ? clip.frameRate.ToString("0.##") + " fps" : "-");
                DrawInfo("Animated curves", curves.ToString("N0"));
                DrawInfo("Type", clip != null && clip.legacy ? "Legacy" : "Mecanim");
                DrawInfo("Compression", "Importer setting");
                DrawInfo("Events", events.ToString("N0"));
                DrawInfo("Loop", clip != null && clip.isLooping ? "Enabled" : "Disabled");
            });
        }

        private void DrawPrefabDetails(AssetCatalogEntry entry)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(entry.AssetPath);
            if (prefab == null)
            {
                return;
            }

            var transforms = prefab.GetComponentsInChildren<Transform>(true);
            var components = prefab.GetComponentsInChildren<Component>(true).Where(component => component != null).ToList();
            var scripts = components.OfType<MonoBehaviour>().Select(component => component.GetType().Name).Distinct().ToList();
            var dependencies = AssetDatabase.GetDependencies(entry.AssetPath, true);
            var prefabType = PrefabUtility.GetPrefabAssetType(prefab);

            DrawDetailsSection("Prefab", () =>
            {
                DrawInfo("Children", Mathf.Max(0, transforms.Length - 1).ToString("N0"));
                DrawInfo("Components", components.Count.ToString("N0"));
                DrawInfo("Scripts", scripts.Count == 0 ? "None" : string.Join(", ", scripts));
                DrawInfo("Dependencies", dependencies.Length.ToString("N0"));
                DrawInfo("Total dependency size", FormatBytes(dependencies.Sum(GetFileSize)));
                DrawInfo("Prefab type", prefabType.ToString());
            });
        }

        private void DrawOtherDetails(AssetCatalogEntry entry)
        {
            var asset = entry.MainAsset;
            if (asset is SceneAsset)
            {
                DrawDetailsSection("Scene", () =>
                {
                    DrawInfo("Build index", GetBuildIndex(entry.AssetPath));
                    DrawInfo("Scene data", "Open scene for GameObject, lights and cameras");
                    DrawInfo("Lightmap / occlusion", "Scene-dependent data");
                });
            }
            else if (asset is MonoScript script)
            {
                var text = script.text ?? string.Empty;
                DrawDetailsSection("Script", () =>
                {
                    DrawInfo("Lines", text.Split(new[] { '\n' }, StringSplitOptions.None).Length.ToString("N0"));
                    DrawInfo("Classes / methods", "Source analysis not available");
                    DrawInfo("Dependencies", GetUsingCount(text).ToString("N0") + " using directives");
                    DrawInfo("Compilation", "See Unity Console");
                });
            }
            else if (asset is Font font)
            {
                DrawDetailsSection("Font", () =>
                {
                    DrawInfo("Format", Path.GetExtension(entry.AssetPath).TrimStart('.').ToUpperInvariant());
                    DrawInfo("Character count", font.characterInfo != null ? font.characterInfo.Length.ToString("N0") : "-");
                    DrawInfo("Atlas size", font.material != null && font.material.mainTexture != null ? font.material.mainTexture.width + " x " + font.material.mainTexture.height : "-");
                });
            }
            else if (asset is Shader shader)
            {
                DrawDetailsSection("Shader", () =>
                {
                    DrawInfo("Passes", shader.passCount.ToString("N0"));
                    DrawInfo("Properties", shader.GetPropertyCount().ToString("N0"));
                    DrawInfo("Variants", "Import/build dependent");
                    DrawInfo("Platform", "Current Unity target");
                });
            }
            else if (asset is VideoClip video)
            {
                DrawDetailsSection("Video", () =>
                {
                    DrawInfo("Duration", video.length.ToString("0.00") + " s");
                    DrawInfo("Resolution", video.width + " x " + video.height);
                    DrawInfo("Frame rate", video.frameRate.ToString("0.##") + " fps");
                    DrawInfo("Audio tracks", video.audioTrackCount.ToString("N0"));
                    DrawInfo("Codec / bitrate", "Video importer dependent");
                });
            }
        }

        private string GetTagFilterLabel(string label, List<string> tags)
        {
            return tags == null || tags.Count == 0 ? label + " tags" : label + " tags (" + tags.Count + ")";
        }

        private string GetSortLabel(AssetCatalogSort value)
        {
            switch (value)
            {
                case AssetCatalogSort.NameDesc:
                    return "Z-A";
                case AssetCatalogSort.Type:
                    return "Type";
                case AssetCatalogSort.DateNewest:
                    return "Newest";
                case AssetCatalogSort.DateOldest:
                    return "Oldest";
                default:
                    return "A-Z";
            }
        }

        private void ShowTypeMenu()
        {
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("All asset types"), !typeFilterEnabled, () =>
            {
                typeFilterEnabled = false;
                Repaint();
            });

            var values = Enum.GetValues(typeof(AssetCatalogType)).Cast<AssetCatalogType>().OrderBy(value => value.ToString(), StringComparer.OrdinalIgnoreCase);
            foreach (var value in values)
            {
                var capturedValue = value;
                menu.AddItem(new GUIContent(capturedValue.ToString()), typeFilterEnabled && selectedType == capturedValue, () =>
                {
                    selectedType = capturedValue;
                    typeFilterEnabled = true;
                    Repaint();
                });
            }

            menu.ShowAsContext();
        }

        private void ShowSortMenu()
        {
            var menu = new GenericMenu();
            AddSortMenuItem(menu, "A-Z", AssetCatalogSort.NameAsc);
            AddSortMenuItem(menu, "Z-A", AssetCatalogSort.NameDesc);
            AddSortMenuItem(menu, "Type", AssetCatalogSort.Type);
            AddSortMenuItem(menu, "Date imported: newest", AssetCatalogSort.DateNewest);
            AddSortMenuItem(menu, "Date imported: oldest", AssetCatalogSort.DateOldest);
            menu.ShowAsContext();
        }

        private void AddSortMenuItem(GenericMenu menu, string label, AssetCatalogSort value)
        {
            menu.AddItem(new GUIContent(label), sort == value, () =>
            {
                sort = value;
                Repaint();
            });
        }

        private void ShowTagMenu(List<string> targetTags)
        {
            var menu = new GenericMenu();
            var allTags = database != null
                ? database.GetTagNames().OrderBy(tag => tag, StringComparer.OrdinalIgnoreCase).ToList()
                : new List<string>();

            foreach (var tag in allTags)
            {
                var capturedTag = tag;
                menu.AddItem(new GUIContent(capturedTag), targetTags.Contains(capturedTag), () =>
                {
                    if (targetTags.Contains(capturedTag))
                    {
                        targetTags.Remove(capturedTag);
                    }
                    else
                    {
                        targetTags.Add(capturedTag);
                    }

                    Repaint();
                });
            }

            if (allTags.Count == 0)
            {
                menu.AddDisabledItem(new GUIContent("No tags available"));
            }

            menu.ShowAsContext();
        }

        private void DrawCard(AssetCatalogEntry entry)
        {
            var box = GUILayoutUtility.GetRect(CardSize, CardSize, GUILayout.Width(CardSize), GUILayout.Height(CardSize));
            var rect = new Rect(box.x, box.y, CardSize, CardSize);

            var bg = new GUIStyle(GUI.skin.box);
            bg.padding = new RectOffset(0, 0, 0, 0);
            GUI.Box(rect, GUIContent.none, bg);

            var previewRect = rect;
            var tex = entry.EditorPreview;
            if (tex != null)
            {
                GUI.DrawTexture(previewRect, tex, ScaleMode.ScaleAndCrop, true, 1f);
            }
            else
            {
                EditorGUI.DrawRect(previewRect, new Color(0.18f, 0.18f, 0.18f));
                GUI.Label(previewRect, entry.GetAssetKindLabel(), EditorStyles.centeredGreyMiniLabel);
            }

            DrawCardOverlay(rect, entry);
            HandleCardPointer(rect, entry);
        }

        private void DrawCardOverlay(Rect rect, AssetCatalogEntry entry)
        {
            var overlayHeight = 58f;
            var overlayRect = new Rect(rect.x, rect.yMax - overlayHeight, rect.width, overlayHeight);
            EditorGUI.DrawRect(overlayRect, new Color(0f, 0f, 0f, 0.78f));

            var nameStyle = new GUIStyle(EditorStyles.whiteMiniLabel)
            {
                fontStyle = FontStyle.Bold,
                clipping = TextClipping.Clip,
                alignment = TextAnchor.MiddleLeft
            };
            GUI.Label(new Rect(overlayRect.x + 8, overlayRect.y + 4, overlayRect.width - 16, 18), entry.DisplayName, nameStyle);

            var typeStyle = new GUIStyle(EditorStyles.miniLabel)
            {
                normal = { textColor = new Color(1f, 1f, 1f, 0.7f) }
            };
            GUI.Label(new Rect(overlayRect.x + 8, overlayRect.y + 22, overlayRect.width - 16, 14), entry.GetAssetKindLabel(), typeStyle);

            DrawTagBadges(new Rect(overlayRect.x + 7, overlayRect.y + 39, overlayRect.width - 14, 17), entry.Tags);
        }

        private void DrawTagBadges(Rect area, string[] tags)
        {
            var orderedTags = (tags ?? Array.Empty<string>())
                .Where(tag => !string.IsNullOrWhiteSpace(tag))
                .OrderBy(tag => tag, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var x = area.x;
            var shown = 0;
            for (int i = 0; i < orderedTags.Count; i++)
            {
                var tag = orderedTags[i];
                var label = tag;
                var width = Mathf.Clamp(EditorStyles.miniButton.CalcSize(new GUIContent(label)).x + 8f, 28f, 72f);
                var remaining = orderedTags.Count - i - 1;
                var needsOverflowBadge = remaining > 0;
                var overflowWidth = needsOverflowBadge ? 24f : 0f;

                if (x + width + overflowWidth > area.xMax)
                {
                    break;
                }

                var tagRect = new Rect(x, area.y, width, area.height);
                var previousColor = GUI.backgroundColor;
                GUI.backgroundColor = AssetTagDatabase.GetTagColor(tag);
                GUI.Box(tagRect, label, EditorStyles.miniButton);
                GUI.backgroundColor = previousColor;
                x += width + 3f;
                shown++;
            }

            if (shown < orderedTags.Count)
            {
                var overflowRect = new Rect(Mathf.Min(x, area.xMax - 22f), area.y, 22f, area.height);
                var previousColor = GUI.backgroundColor;
                GUI.backgroundColor = new Color(0.25f, 0.25f, 0.25f, 0.95f);
                GUI.Box(overflowRect, "...", EditorStyles.miniButton);
                GUI.backgroundColor = previousColor;
            }
        }

        private void HandleCardPointer(Rect cardRect, AssetCatalogEntry entry)
        {
            var evt = Event.current;
            if (!cardRect.Contains(evt.mousePosition) && evt.type != EventType.MouseUp)
            {
                return;
            }

            if (evt.type == EventType.MouseDown && evt.button == 0)
            {
                pointerDownPosition = evt.mousePosition;
                pointerDownEntry = entry;
                pointerIsDragging = false;
                evt.Use();
                return;
            }

            if (evt.type == EventType.MouseDrag && evt.button == 0 && pointerDownEntry == entry)
            {
                if (Vector2.Distance(pointerDownPosition, evt.mousePosition) >= DragThreshold && entry.MainAsset != null)
                {
                    pointerIsDragging = true;
                    DragAndDrop.PrepareStartDrag();
                    DragAndDrop.objectReferences = new UnityEngine.Object[] { entry.MainAsset };
                    DragAndDrop.StartDrag(entry.DisplayName);
                    evt.Use();
                }
                return;
            }

            if (evt.type == EventType.MouseUp && evt.button == 0 && pointerDownEntry == entry)
            {
                if (!pointerIsDragging && entry.MainAsset != null)
                {
                    selectedEntry = entry;
                    showDetailsPanel = true;
                    detailsScrollPosition = Vector2.zero;
                    Selection.activeObject = entry.MainAsset;
                    EditorGUIUtility.PingObject(entry.MainAsset);
                    Repaint();
                }

                pointerDownEntry = null;
                pointerIsDragging = false;
                evt.Use();
            }
        }

        internal static long GetFileSize(string assetPath)
        {
            if (string.IsNullOrWhiteSpace(assetPath))
            {
                return 0L;
            }

            var fullPath = Path.Combine(Directory.GetCurrentDirectory(), assetPath.Replace('/', Path.DirectorySeparatorChar));
            return File.Exists(fullPath) ? new FileInfo(fullPath).Length : 0L;
        }

        internal static string FormatBytes(long bytes)
        {
            if (bytes < 1024L)
            {
                return bytes + " B";
            }

            if (bytes < 1024L * 1024L)
            {
                return (bytes / 1024f).ToString("0.##") + " KB";
            }

            if (bytes < 1024L * 1024L * 1024L)
            {
                return (bytes / (1024f * 1024f)).ToString("0.##") + " MB";
            }

            return (bytes / (1024f * 1024f * 1024f)).ToString("0.##") + " GB";
        }

        private static string GetFileDate(string assetPath, bool creationDate)
        {
            var fullPath = Path.Combine(Directory.GetCurrentDirectory(), assetPath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(fullPath))
            {
                return "-";
            }

            var date = creationDate ? File.GetCreationTime(fullPath) : File.GetLastWriteTime(fullPath);
            return date.ToString("yyyy-MM-dd HH:mm");
        }

        internal static string GetRuntimeMemoryLabel(AssetCatalogEntry entry)
        {
            var asset = entry.MainAsset;
            if (asset is Texture2D texture)
            {
                var importer = AssetImporter.GetAtPath(entry.AssetPath) as TextureImporter;
                return FormatBytes(EstimateTextureMemory(texture, importer));
            }

            if (asset is AudioClip clip)
            {
                return FormatBytes((long)clip.samples * Mathf.Max(1, clip.channels) * 2L);
            }

            if (asset is Mesh mesh)
            {
                return FormatBytes(mesh.vertexCount * 32L + mesh.triangles.Length * sizeof(int));
            }

            return "Importer/runtime dependent";
        }

        private static string GetPlatformOverrideLabel(string assetPath)
        {
            var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer == null)
            {
                return "None";
            }

            var platformNames = new[] { "Standalone", "Android", "iPhone", "WebGL", "Windows Store Apps" };
            var overrides = platformNames.Where(platform => importer.GetPlatformTextureSettings(platform).overridden).ToArray();
            return overrides.Length == 0 ? "None" : string.Join(", ", overrides);
        }

        private static int GetAssignedTextureCount(Material material, Shader shader)
        {
            var count = 0;
            for (int i = 0; i < shader.GetPropertyCount(); i++)
            {
                if (shader.GetPropertyType(i) == ShaderPropertyType.Texture && material.GetTexture(shader.GetPropertyName(i)) != null)
                {
                    count++;
                }
            }

            return count;
        }

        private static int GetTriangleCount(Mesh mesh)
        {
            return mesh != null ? mesh.triangles.Length / 3 : 0;
        }

        private static Bounds GetModelBounds(GameObject model)
        {
            var renderers = model.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
            {
                return new Bounds(model.transform.position, Vector3.zero);
            }

            var bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
            {
                bounds.Encapsulate(renderers[i].bounds);
            }

            return bounds;
        }

        private static int GetUvChannelCount(List<Mesh> meshes, SkinnedMeshRenderer[] skinnedMeshes)
        {
            var maxChannels = 0;
            foreach (var mesh in meshes)
            {
                maxChannels = Mathf.Max(maxChannels, CountUvChannels(mesh));
            }

            foreach (var renderer in skinnedMeshes)
            {
                maxChannels = Mathf.Max(maxChannels, CountUvChannels(renderer.sharedMesh));
            }

            return maxChannels;
        }

        private static int CountUvChannels(Mesh mesh)
        {
            if (mesh == null)
            {
                return 0;
            }

            var count = 0;
            for (int channel = 0; channel < 8; channel++)
            {
                var values = new List<Vector4>();
                mesh.GetUVs(channel, values);
                if (values.Count > 0)
                {
                    count++;
                }
            }

            return count;
        }

        private static bool HasVertexColors(List<Mesh> meshes, SkinnedMeshRenderer[] skinnedMeshes)
        {
            return meshes.Any(mesh => mesh != null && mesh.colors != null && mesh.colors.Length > 0) ||
                   skinnedMeshes.Any(renderer => renderer.sharedMesh != null && renderer.sharedMesh.colors != null && renderer.sharedMesh.colors.Length > 0);
        }

        private static string GetNormalTangentLabel(ModelImporter importer)
        {
            if (importer == null)
            {
                return "-";
            }

            return importer.importNormals + " normals / " + importer.importTangents + " tangents";
        }

        private static string FormatVector(Vector3 value)
        {
            return value.x.ToString("0.##") + " x " + value.y.ToString("0.##") + " x " + value.z.ToString("0.##") + " units";
        }

        internal static long EstimateTextureMemory(Texture2D texture, TextureImporter importer)
        {
            if (texture == null)
            {
                return 0L;
            }

            var bytesPerPixel = texture.format.ToString().Contains("RGBA") ? 4L : 2L;
            var total = (long)texture.width * texture.height * bytesPerPixel;
            if (importer != null && importer.mipmapEnabled)
            {
                total = total * 4L / 3L;
            }

            return total;
        }

        private static int GetMipCount(Texture2D texture)
        {
            if (texture == null)
            {
                return 0;
            }

            return Mathf.FloorToInt(Mathf.Log(Mathf.Max(texture.width, texture.height), 2f)) + 1;
        }

        private static string GetBuildIndex(string assetPath)
        {
            var scenes = EditorBuildSettings.scenes;
            for (int i = 0; i < scenes.Length; i++)
            {
                if (scenes[i].path.Equals(assetPath, StringComparison.OrdinalIgnoreCase))
                {
                    return scenes[i].enabled ? i.ToString() : "Excluded (index " + i + ")";
                }
            }

            return "Not included";
        }

        private static int GetUsingCount(string source)
        {
            return source.Split(new[] { '\n' }, StringSplitOptions.None)
                .Count(line => line.TrimStart().StartsWith("using ", StringComparison.Ordinal));
        }

        private void OpenTagEditor(AssetCatalogEntry entry)
        {
            var allTags = database.GetTagNames();
            var tagWindow = ScriptableObject.CreateInstance<AssetTagEditWindow>();
            tagWindow.Initialize(entry, allTags, (updatedTags) =>
            {
                entry.SetTags(updatedTags);
                EditorUtility.SetDirty(entry);
                AssetDatabase.SaveAssets();
            });
            tagWindow.ShowUtility();
        }

        private void ClearAllAssetTags()
        {
            if (catalog == null || catalog.Entries == null)
            {
                return;
            }

            if (!EditorUtility.DisplayDialog(
                "Clear asset tags",
                "Remove all custom tags from every asset in this catalog? This cannot be undone.",
                "Clear tags",
                "Cancel"))
            {
                return;
            }

            Undo.RecordObject(catalog, "Clear all catalog asset tags");
            foreach (var entry in catalog.Entries)
            {
                if (entry == null)
                {
                    continue;
                }

                Undo.RecordObject(entry, "Clear catalog asset tags");
                entry.SetTags(Array.Empty<string>());
                EditorUtility.SetDirty(entry);
            }

            AssetDatabase.SaveAssets();
            Repaint();
        }

        private void RefreshCatalog()
        {
            database = AssetTagDatabase.GetOrCreate();
            catalog = AssetCatalog.GetOrCreate();

            if (catalog.Entries == null || catalog.Entries.Count == 0)
            {
                AssetCatalogScanner.BuildCatalogFromProject();
            }

            catalog = AssetCatalog.GetOrCreate();
        }
    }

    public class AssetTagEditWindow : EditorWindow
    {
        private AssetCatalogEntry entry;
        private Action<List<string>> onApply;
        private List<string> allTags = new List<string>();
        private List<string> selectedTags = new List<string>();

        public void Initialize(AssetCatalogEntry target, List<string> tags, Action<List<string>> callback)
        {
            entry = target;
            allTags = tags ?? new List<string>();
            selectedTags = (target != null ? new List<string>(target.Tags) : new List<string>());
            onApply = callback;
        }

        private void OnGUI()
        {
            titleContent = new GUIContent("Edit Tags");

            if (entry == null)
            {
                Close();
                return;
            }

            EditorGUILayout.LabelField("Asset: " + entry.DisplayName, EditorStyles.boldLabel);
            EditorGUILayout.Space();

            foreach (var tag in allTags)
            {
                var active = selectedTags.Contains(tag);
                if (GUILayout.Button(active ? "✓ " + tag : tag))
                {
                    if (active)
                    {
                        selectedTags.Remove(tag);
                    }
                    else
                    {
                        selectedTags.Add(tag);
                    }
                }
            }

            EditorGUILayout.Space();
            if (GUILayout.Button("Apply"))
            {
                onApply?.Invoke(selectedTags);
                Close();
            }
        }
    }
}
