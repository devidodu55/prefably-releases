using System;
using System.Collections.Generic;
using TerrainEngine;
using UnityEngine;

namespace ProceduralTerrainAAA
{
    /// <summary>
    /// Posé sur la racine d'un monde généré : garde la configuration complète (pour régénérer ou modifier le monde plus
    /// tard) et les informations utiles aux autres outils (dossier des cartes exportées, plage d'altitudes).
    /// </summary>
    public class GeneratedWorld : MonoBehaviour
    {
        public string Profile;
        public int Seed;
        [TextArea(2, 6)] public string Summary;
        public float Size;
        public float MinHeight;
        public float MaxHeight;
        public int Tiles = 1;
        public string AssetFolder;
        [HideInInspector] public string ConfigJson;
    }

    /// <summary>
    /// Transforme un <see cref="World"/> du moteur en objets Unity : tuiles de terrain raccordées, couches de matériaux
    /// avec leurs textures, splatmaps, et surfaces d'eau (mer, lacs, rivières). Ne dépend pas de l'éditeur : la
    /// sauvegarde en assets est faite à part (WorldAssetWriter).
    /// </summary>
    public static class WorldSceneBuilder
    {
        public sealed class Result
        {
            public GameObject Root;
            public readonly List<Terrain> Tiles = new List<Terrain>();
            public readonly List<TerrainData> Data = new List<TerrainData>();
            public readonly List<TerrainLayer> Layers = new List<TerrainLayer>();
            public readonly List<Texture2D> Textures = new List<Texture2D>();
            public readonly List<Mesh> Meshes = new List<Mesh>();
            public Material WaterMaterial;
            public float MinHeight, MaxHeight;
            public int TileResolution, TileCount;
        }

        /// <summary>Résolution de heightmap acceptée par Unity (2^n + 1, de 33 à 4097) la plus proche par excès.</summary>
        public static int SnapResolution(int wanted)
        {
            int r = 33;
            while (r < wanted && r < 4097) r = (r - 1) * 2 + 1;
            return r;
        }

        public static Result Build(TerrainEngine.World w, string name)
        {
            var result = new Result();
            var sampler = new TerrainSampler(w);
            result.MinHeight = sampler.MinHeight;
            result.MaxHeight = sampler.MaxHeight;
            int tiles = Mathf.Clamp(w.Config.Output.Tiles, 1, 8);
            int res = SnapResolution(w.Config.Output.TileResolution > 0 ? w.Config.Output.TileResolution : w.N);
            result.TileResolution = res;
            result.TileCount = tiles;
            float tileSize = w.Size / tiles;
            float range = sampler.MaxHeight - sampler.MinHeight;

            var root = new GameObject(string.IsNullOrEmpty(name) ? "Monde" : name);
            result.Root = root;

            // --- Couches de matériaux (une par matériau présent).
            var layerIndex = new List<int>();
            for (int m = 0; m < w.MaterialTable.Count; m++)
            {
                if (w.MaterialWeights[m] == null) continue;
                MaterialDef def = w.MaterialTable[m];
                Texture2D tex = TerrainTextureFactory.Create(def, w.Config.Seed);
                var layer = new TerrainLayer
                {
                    name = "Layer_" + def.Id,
                    diffuseTexture = tex,
                    tileSize = new Vector2(Mathf.Max(0.5f, def.TileSize), Mathf.Max(0.5f, def.TileSize)),
                    // Terrain mat : aucune brillance ni reflet spéculaire, quel que soit le pipeline.
                    smoothness = 0f,
                    metallic = 0f,
                    specular = Color.black
                };
                result.Textures.Add(tex);
                result.Layers.Add(layer);
                layerIndex.Add(m);
            }
            TerrainLayer[] layers = result.Layers.ToArray();
            int alphaRes = Mathf.Clamp(Mathf.ClosestPowerOfTwo(res - 1), 16, 1024);

            // --- Tuiles.
            var grid = new Terrain[tiles, tiles];
            for (int ty = 0; ty < tiles; ty++)
            for (int tx = 0; tx < tiles; tx++)
            {
                var data = new TerrainData();
                data.name = name + "_" + tx + "_" + ty;
                data.heightmapResolution = res;
                data.size = new Vector3(tileSize, range, tileSize);
                data.SetHeights(0, 0, sampler.TileHeights(tx, ty, tiles, res));
                // Ordre imposé par Unity : changer la résolution des alphamaps ou de la carte de base réinitialise les
                // splatmaps (tout sur la première couche). Les poids sont donc écrits en dernier.
                data.alphamapResolution = alphaRes;
                data.baseMapResolution = Mathf.Clamp(Mathf.ClosestPowerOfTwo(res - 1), 256, 2048);
                data.terrainLayers = layers;
                if (layerIndex.Count > 0) data.SetAlphamaps(0, 0, sampler.TileSplat(tx, ty, tiles, alphaRes, layerIndex));

                GameObject go = Terrain.CreateTerrainGameObject(data);
                go.name = tiles == 1 ? "Terrain" : "Terrain_" + tx + "_" + ty;
                go.transform.SetParent(root.transform, false);
                go.transform.localPosition = new Vector3(tx * tileSize, sampler.MinHeight, ty * tileSize);
                Terrain terrain = go.GetComponent<Terrain>();
                terrain.allowAutoConnect = true;
                // Avec URP ou HDRP, le terrain doit porter le matériau de terrain du pipeline actif : sans lui, les
                // couches ne sont pas rendues (terrain uni ou rose).
                var pipeline = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline;
                if (pipeline != null && pipeline.defaultTerrainMaterial != null) terrain.materialTemplate = pipeline.defaultTerrainMaterial;
                // Les couleurs se lisent de loin : la carte de base (terrain éloigné) est assez fine pour ne pas les délaver.
                terrain.basemapDistance = Mathf.Max(terrain.basemapDistance, 1200f);
                grid[tx, ty] = terrain;
                result.Tiles.Add(terrain);
                result.Data.Add(data);
            }
            // Raccord des tuiles : Unity aligne les niveaux de détail le long des bords communs.
            for (int ty = 0; ty < tiles; ty++)
            for (int tx = 0; tx < tiles; tx++)
                grid[tx, ty].SetNeighbors(tx > 0 ? grid[tx - 1, ty] : null, ty + 1 < tiles ? grid[tx, ty + 1] : null,
                    tx + 1 < tiles ? grid[tx + 1, ty] : null, ty > 0 ? grid[tx, ty - 1] : null);

            BuildWater(w, result);

            var info = root.AddComponent<GeneratedWorld>();
            info.Profile = w.Config.Profile;
            info.Seed = w.Config.Seed;
            info.Summary = Exporter.Summary(w);
            info.Size = w.Size;
            info.MinHeight = sampler.MinHeight;
            info.MaxHeight = sampler.MaxHeight;
            info.Tiles = tiles;
            info.ConfigJson = Json.Write(JsonMapper.ToJson(w.Config));
            return result;
        }

        // ------------------------------------------------------------------------------------------ Eau

        private static void BuildWater(TerrainEngine.World w, Result result)
        {
            bool anySea = false;
            for (int i = 0; i < w.Sea.Length && !anySea; i++) anySea = w.Sea[i];
            if (!anySea && w.Lakes.Count == 0 && w.Rivers.Count == 0) return;

            Material material = WaterMaterial();
            result.WaterMaterial = material;
            var waterRoot = new GameObject("Eau");
            waterRoot.transform.SetParent(result.Root.transform, false);

            if (anySea)
            {
                float margin = w.Size * 0.25f;
                var mesh = new Mesh { name = "Mer" };
                mesh.vertices = new[]
                {
                    new Vector3(-margin, 0f, -margin), new Vector3(-margin, 0f, w.Size + margin),
                    new Vector3(w.Size + margin, 0f, w.Size + margin), new Vector3(w.Size + margin, 0f, -margin)
                };
                mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
                mesh.normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
                mesh.RecalculateBounds();
                AddMesh(result, waterRoot, "Mer", mesh, material);
            }
            if (w.Lakes.Count > 0) AddMesh(result, waterRoot, "Lacs", LakeMesh(w), material);
            if (w.Rivers.Count > 0) AddMesh(result, waterRoot, "Rivieres", RiverMesh(w), material);
        }

        private static void AddMesh(Result result, GameObject parent, string name, Mesh mesh, Material material)
        {
            if (mesh == null || mesh.vertexCount == 0) return;
            var go = new GameObject(name);
            go.transform.SetParent(parent.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            result.Meshes.Add(mesh);
        }

        /// <summary>Surface des lacs : un carré par cellule de lac (et par cellule riveraine, pour que l'eau rejoigne la berge).</summary>
        private static Mesh LakeMesh(TerrainEngine.World w)
        {
            int n = w.N;
            float half = w.Cell * 0.5f;
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                int i = y * n + x;
                int lake = w.LakeId[i];
                if (lake < 0)
                {
                    // Cellule riveraine : prend le niveau du lac voisin.
                    for (int k = 0; k < 8 && lake < 0; k++)
                    {
                        int nx = x + Algo.Dx8[k], ny = y + Algo.Dy8[k];
                        if (nx < 0 || ny < 0 || nx >= n || ny >= n) continue;
                        lake = w.LakeId[ny * n + nx];
                    }
                    if (lake < 0) continue;
                }
                float level = w.Lakes[lake].Level;
                float px = x * w.Cell, pz = y * w.Cell;
                int v = vertices.Count;
                vertices.Add(new Vector3(px - half, level, pz - half));
                vertices.Add(new Vector3(px - half, level, pz + half));
                vertices.Add(new Vector3(px + half, level, pz + half));
                vertices.Add(new Vector3(px + half, level, pz - half));
                triangles.Add(v); triangles.Add(v + 1); triangles.Add(v + 2);
                triangles.Add(v); triangles.Add(v + 2); triangles.Add(v + 3);
            }
            return ToMesh("Lacs", vertices, triangles);
        }

        /// <summary>Rubans d'eau le long des rivières, à la largeur et à l'altitude calculées par l'hydrologie.</summary>
        private static Mesh RiverMesh(TerrainEngine.World w)
        {
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            foreach (River r in w.Rivers)
            {
                int count = r.Points.Length / 2;
                if (count < 2) continue;
                int start = vertices.Count;
                for (int p = 0; p < count; p++)
                {
                    int a = Math.Max(0, p - 1), b = Math.Min(count - 1, p + 1);
                    float tx = r.Points[b * 2] - r.Points[a * 2], tz = r.Points[b * 2 + 1] - r.Points[a * 2 + 1];
                    float len = Mathf.Sqrt(tx * tx + tz * tz);
                    if (len < 1e-4f) { tx = 1f; tz = 0f; len = 1f; }
                    float nx = -tz / len, nz = tx / len;
                    float halfWidth = Mathf.Max(r.Width[p], 1.2f) * 0.5f;
                    float px = r.Points[p * 2], pz = r.Points[p * 2 + 1];
                    float y = r.Surface[p] + 0.05f;
                    vertices.Add(new Vector3(px + nx * halfWidth, y, pz + nz * halfWidth));
                    vertices.Add(new Vector3(px - nx * halfWidth, y, pz - nz * halfWidth));
                }
                for (int p = 0; p < count - 1; p++)
                {
                    int v = start + p * 2;
                    triangles.Add(v); triangles.Add(v + 2); triangles.Add(v + 1);
                    triangles.Add(v + 1); triangles.Add(v + 2); triangles.Add(v + 3);
                }
            }
            return ToMesh("Rivieres", vertices, triangles);
        }

        private static Mesh ToMesh(string name, List<Vector3> vertices, List<int> triangles)
        {
            if (vertices.Count == 0) return null;
            var mesh = new Mesh { name = name };
            if (vertices.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>Matériau d'eau translucide, compatible avec le pipeline de rendu actif (intégré, URP ou HDRP).</summary>
        public static Material WaterMaterial()
        {
            Shader shader = null;
            var pipeline = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline;
            if (pipeline != null) shader = pipeline.defaultShader;
            if (shader == null) shader = Shader.Find("Standard");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            var m = new Material(shader) { name = "Eau" };
            var color = new Color(0.10f, 0.33f, 0.48f, 0.78f);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Color")) m.SetColor("_Color", color);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.92f);
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.92f);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
            // Transparence : réglages du shader Lit d'URP, puis du shader Standard.
            if (m.HasProperty("_Surface")) { m.SetFloat("_Surface", 1f); m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); }
            if (m.HasProperty("_SurfaceType")) m.SetFloat("_SurfaceType", 1f);
            if (m.HasProperty("_Mode")) { m.SetFloat("_Mode", 2f); m.EnableKeyword("_ALPHABLEND_ON"); }
            if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            return m;
        }
    }

    /// <summary>
    /// Textures de terrain générées par le moteur : chaque matériau reçoit une texture répétable (sans couture) fabriquée
    /// à partir de ses deux teintes et de son motif. Le terrain est ainsi texturé sans aucun asset externe ; on peut
    /// ensuite remplacer la texture d'une couche par la sienne dans l'inspecteur du terrain.
    /// </summary>
    public static class TerrainTextureFactory
    {
        private const int Size = 256;

        /// <summary>Bruit de valeur périodique (se raccorde sur les bords de la texture).</summary>
        private static float Tile(float x, float y, int period, int seed)
        {
            int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y);
            float fx = x - x0, fy = y - y0;
            fx = fx * fx * (3f - 2f * fx);
            fy = fy * fy * (3f - 2f * fy);
            int xa = ((x0 % period) + period) % period, xb = (xa + 1) % period;
            int ya = ((y0 % period) + period) % period, yb = (ya + 1) % period;
            float a = Hash.Cell01(xa, ya, seed), b = Hash.Cell01(xb, ya, seed), c = Hash.Cell01(xa, yb, seed), d = Hash.Cell01(xb, yb, seed);
            return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
        }

        private static float Fbm(float u, float v, int basePeriod, int octaves, int seed)
        {
            float sum = 0f, amp = 1f, norm = 0f;
            int period = basePeriod;
            for (int o = 0; o < octaves; o++)
            {
                sum += Tile(u * period, v * period, period, seed + o * 31) * amp;
                norm += amp;
                amp *= 0.55f;
                period *= 2;
            }
            return sum / norm;
        }

        /// <summary>Distance au point caractéristique le plus proche, périodique : cailloux, fissures, écailles.</summary>
        private static float Cells(float u, float v, int period, int seed, out float second)
        {
            float x = u * period, y = v * period;
            int cx = Mathf.FloorToInt(x), cy = Mathf.FloorToInt(y);
            float f1 = 9f, f2 = 9f;
            for (int oy = -1; oy <= 1; oy++)
            for (int ox = -1; ox <= 1; ox++)
            {
                int ix = cx + ox, iy = cy + oy;
                int wx = ((ix % period) + period) % period, wy = ((iy % period) + period) % period;
                float px = ix + Hash.Cell01(wx, wy, seed), py = iy + Hash.Cell01(wx, wy, seed + 17);
                float d = (px - x) * (px - x) + (py - y) * (py - y);
                if (d < f1) { f2 = f1; f1 = d; } else if (d < f2) f2 = d;
            }
            second = Mathf.Sqrt(f2);
            return Mathf.Sqrt(f1);
        }

        public static Texture2D Create(MaterialDef def, int seed)
        {
            float r1, g1, b1, r2, g2, b2;
            Views.Rgb(def.Color, out r1, out g1, out b1);
            Views.Rgb(def.Color2, out r2, out g2, out b2);
            int s = Hash.Seed(seed, "texture:" + def.Id);
            string pattern = (def.Pattern ?? "soil").ToLowerInvariant();
            var rgb = new float[Size * Size * 3];
            double sr = 0, sg = 0, sb = 0;
            for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                float u = x / (float)Size, v = y / (float)Size;
                float mix = Fbm(u, v, 4, 5, s);
                float light = 1f;
                float f2;
                switch (pattern)
                {
                    case "grass":
                    {
                        // Brins : bruit étiré dans un sens, plus des touffes.
                        float blades = Fbm(u * 0.35f, v, 48, 2, s + 5);
                        float tufts = Fbm(u, v, 10, 3, s + 9);
                        mix = Mathf.Clamp01(mix * 0.5f + tufts * 0.5f);
                        light = 0.78f + 0.42f * blades;
                        break;
                    }
                    case "sand":
                    {
                        float ripples = Mathf.Sin((v * 22f + Fbm(u, v, 3, 3, s + 5) * 2.4f) * 6.2832f) * 0.5f + 0.5f;
                        float grain = Tile(u * 128f, v * 128f, 128, s + 7);
                        light = 0.9f + 0.1f * ripples + 0.07f * (grain - 0.5f);
                        break;
                    }
                    case "rock":
                    {
                        float f1 = Cells(u, v, 6, s + 3, out f2);
                        float cracks = Mathf.SmoothStep(0f, 0.09f, f2 - f1);
                        float strata = Fbm(u * 0.3f, v, 14, 3, s + 5);
                        light = (0.62f + 0.38f * cracks) * (0.82f + 0.36f * strata);
                        mix = Mathf.Clamp01(mix * 0.6f + strata * 0.4f);
                        break;
                    }
                    case "gravel":
                    {
                        float f1 = Cells(u, v, 22, s + 3, out f2);
                        float pebble = Mathf.SmoothStep(0.5f, 0.1f, f1);
                        mix = Mathf.Clamp01(Tile(Mathf.Floor(u * 22f), Mathf.Floor(v * 22f), 22, s + 5) * 0.7f + mix * 0.3f);
                        light = 0.68f + 0.42f * pebble;
                        break;
                    }
                    case "canopy":
                    {
                        // Houppiers vus du ciel : bouquets ronds, cœur clair, bords dans l'ombre.
                        float f1 = Cells(u, v, 7, s + 3, out f2);
                        float crown = Mathf.SmoothStep(0.62f, 0.05f, f1);
                        float leaves = Fbm(u, v, 24, 3, s + 5);
                        mix = Mathf.Clamp01(crown * 0.7f + leaves * 0.3f);
                        light = 0.62f + 0.5f * crown + 0.16f * (leaves - 0.5f);
                        break;
                    }
                    case "snow":
                        light = 0.95f + 0.07f * Fbm(u, v, 6, 4, s + 5) + 0.03f * (Tile(u * 128f, v * 128f, 128, s + 7) - 0.5f);
                        break;
                    case "ice":
                    {
                        float f1 = Cells(u, v, 4, s + 3, out f2);
                        light = 0.86f + 0.2f * Mathf.SmoothStep(0f, 0.06f, f2 - f1) - 0.08f * Fbm(u, v, 8, 3, s + 5);
                        break;
                    }
                    case "mud":
                    {
                        float f1 = Cells(u, v, 9, s + 3, out f2);
                        light = 0.8f + 0.22f * Mathf.SmoothStep(0f, 0.07f, f2 - f1) + 0.1f * (mix - 0.5f);
                        break;
                    }
                    default:
                    {
                        float clods = Fbm(u, v, 16, 4, s + 5);
                        float speck = Tile(u * 128f, v * 128f, 128, s + 7);
                        light = 0.8f + 0.3f * clods + 0.08f * (speck - 0.5f);
                        break;
                    }
                }
                float r = Mathf.Lerp(r1, r2, mix) * light, g = Mathf.Lerp(g1, g2, mix) * light, b = Mathf.Lerp(b1, b2, mix) * light;
                int p = (y * Size + x) * 3;
                rgb[p] = r; rgb[p + 1] = g; rgb[p + 2] = b;
                sr += r; sg += g; sb += b;
            }
            // Le motif (fissures, ombre entre les houppiers, mottes…) assombrit la texture. Sa couleur moyenne est
            // ramenée à celle de la vue « terrain final » (moyenne des deux teintes du matériau) : vu de loin, le
            // terrain a exactement les couleurs de la vue.
            int count = Size * Size;
            float kr = (r1 + r2) * 0.5f / Mathf.Max(1e-4f, (float)(sr / count));
            float kg = (g1 + g2) * 0.5f / Mathf.Max(1e-4f, (float)(sg / count));
            float kb = (b1 + b2) * 0.5f / Mathf.Max(1e-4f, (float)(sb / count));
            // Alpha nul : les shaders de terrain (intégré, URP) y lisent la brillance. Le terrain reste mat.
            var pixels = new Color32[count];
            for (int i = 0; i < count; i++)
                pixels[i] = new Color32(Byte(rgb[i * 3] * kr), Byte(rgb[i * 3 + 1] * kg), Byte(rgb[i * 3 + 2] * kb), 0);
            var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, true) { name = "Tex_" + def.Id, wrapMode = TextureWrapMode.Repeat, anisoLevel = 4 };
            tex.SetPixels32(pixels);
            tex.Apply(true, false);
            return tex;
        }

        /// <summary>Composante sRGB en octet.</summary>
        private static byte Byte(float v)
        {
            return (byte)(Mathf.Clamp01(v) * 255f + 0.5f);
        }
    }
}
