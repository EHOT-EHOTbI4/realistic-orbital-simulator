using UnityEngine;

namespace OrbitalSimulator.Core
{
    /// <summary>
    /// Визуал локального рельефа у полюса: меш строится из той же карты
    /// высот, что и физика (<see cref="TerrainModel"/>), и ставится
    /// в полюсную точку через Floating Origin каждый кадр — картинка
    /// и контакт не могут разойтись. Материал — Standard с albedo/normal
    /// из <c>Tools/generate_terrain.py</c>.
    /// </summary>
    public sealed class TerrainView : MonoBehaviour
    {
        private const int Step = 2; // вершина каждые 2 узла сетки 513 -> 257x257

        private OrbitalGame orbitalGame;
        private GameObject root;
        private DoubleVector3 polePhysics;

        public void Initialize(FlightEnvironment environment, OrbitalGame game)
        {
            orbitalGame = game;
            TerrainModel.EnsureLoaded();
            polePhysics = new DoubleVector3(0.0, environment.Radius, 0.0);

            root = new GameObject("Terrain");
            root.transform.SetParent(transform, false);

            if (!TerrainModel.IsLoaded)
            {
                Debug.LogWarning("TerrainView: heightmap missing, terrain mesh skipped.");
                return;
            }

            var filter = root.AddComponent<MeshFilter>();
            filter.sharedMesh = BuildMesh();
            root.AddComponent<MeshRenderer>().sharedMaterial = BuildMaterial();
        }

        private void Update()
        {
            if (root == null || orbitalGame == null || orbitalGame.OriginController == null) return;
            root.transform.position = orbitalGame.OriginController.WorldToLocalFloat(polePhysics);
        }

        private static Mesh BuildMesh()
        {
            float[] heights = TerrainModel.Heights;
            int n = TerrainModel.GridSize;
            int vertsPerSide = (n - 1) / Step + 1;
            float cell = (float)(TerrainModel.ExtentMeters / (n - 1)) * Step;

            var vertices = new Vector3[vertsPerSide * vertsPerSide];
            var normals = new Vector3[vertices.Length];
            var uvs = new Vector2[vertices.Length];

            for (int iz = 0; iz < vertsPerSide; iz++)
            {
                for (int ix = 0; ix < vertsPerSide; ix++)
                {
                    int index = iz * vertsPerSide + ix;
                    float x = -2000f + ix * cell;
                    float z = -2000f + iz * cell;
                    float h = heights[(iz * Step) * n + ix * Step];
                    vertices[index] = new Vector3(x, h, z);

                    DoubleVector3 normal = TerrainModel.NormalAt(x, z);
                    normals[index] = new Vector3(
                        (float)normal.X, (float)normal.Y, (float)normal.Z);

                    // Строка 0 текстуры (z=-2000) — верх изображения: v инвертирован.
                    uvs[index] = new Vector2(
                        (x + 2000f) / 4000f,
                        (2000f - z) / 4000f);
                }
            }

            var triangles = new int[(vertsPerSide - 1) * (vertsPerSide - 1) * 6];
            int t = 0;
            for (int iz = 0; iz < vertsPerSide - 1; iz++)
            {
                for (int ix = 0; ix < vertsPerSide - 1; ix++)
                {
                    int a = iz * vertsPerSide + ix;
                    int b = a + 1;
                    int c = a + vertsPerSide;
                    int d = c + 1;
                    triangles[t++] = a; triangles[t++] = c; triangles[t++] = b;
                    triangles[t++] = b; triangles[t++] = c; triangles[t++] = d;
                }
            }

            var mesh = new Mesh
            {
                name = "LocalTerrain",
                vertices = vertices,
                normals = normals,
                uv = uvs,
                triangles = triangles,
            };
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Material BuildMaterial()
        {
            Shader shader = Shader.Find("Standard");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            var material = shader != null
                ? new Material(shader)
                : new Material(Shader.Find("Hidden/InternalErrorShader"));
            material.name = "ROS_Terrain";

            Texture2D albedo = Resources.Load<Texture2D>("Textures/terrain_albedo");
            Texture2D normal = Resources.Load<Texture2D>("Textures/terrain_normal");
            if (albedo != null)
            {
                albedo.wrapMode = TextureWrapMode.Clamp;
                material.mainTexture = albedo;
            }
            if (normal != null && material.HasProperty("_BumpMap"))
            {
                normal.wrapMode = TextureWrapMode.Clamp;
                material.SetTexture("_BumpMap", normal);
                material.SetFloat("_BumpScale", 1.0f);
                material.EnableKeyword("_NORMALMAP");
            }
            if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", 0.0f);
            if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", 0.12f);
            return material;
        }
    }
}
