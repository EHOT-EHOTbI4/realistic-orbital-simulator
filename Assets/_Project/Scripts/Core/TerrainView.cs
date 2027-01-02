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
        // Вершина на каждый узел сетки 513: рельеф читается до горизонта
        // (при Step=2 дальние горы были огранёнными «складками»).
        private const int Step = 1;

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

            // Юбка по периметру: опускает край на 30 м под поверхность
            // планеты, чтобы квадратная граница участка не висела в воздухе
            // и не давала рваных осколков на фоне сферы с высоты.
            // Направления цепочек подобраны под правило Unity (front = CW
            // снаружи, RH-cross внутрь): (Ti, Bi, Ti+1) / (Ti+1, Bi, Bi+1).
            var skirtTriangles = new System.Collections.Generic.List<int>();
            var skirtVertices = new System.Collections.Generic.List<Vector3>(vertices);
            var skirtNormals = new System.Collections.Generic.List<Vector3>(normals);
            var skirtUvs = new System.Collections.Generic.List<Vector2>(uvs);

            void AddSkirtChain(int[] chainTop, Vector3 outward)
            {
                int firstBottom = skirtVertices.Count;
                for (int i = 0; i < chainTop.Length; i++)
                {
                    Vector3 top = vertices[chainTop[i]];
                    // Откос наружу на 400 м и вниз на 20 м: пересекает сферу
                    // планеты и прячет квадратную границу участка.
                    Vector3 bottom = top + outward * 400f + new Vector3(0f, -20f, 0f);
                    skirtVertices.Add(bottom);
                    // Нормаль вверх, как у земли: с горизонтальной нормалью
                    // откос на теневой стороне давал чистую чёрную полосу.
                    skirtNormals.Add(Vector3.up);
                    skirtUvs.Add(uvs[chainTop[i]]);
                }
                for (int i = 0; i < chainTop.Length - 1; i++)
                {
                    int t0 = chainTop[i];
                    int t1 = chainTop[i + 1];
                    int b0 = firstBottom + i;
                    int b1 = firstBottom + i + 1;
                    // Обе намотки: откос виден снаружи при любой конвенции,
                    // обратная отсекается отсечением (cull) сама.
                    skirtTriangles.Add(t0); skirtTriangles.Add(b0); skirtTriangles.Add(t1);
                    skirtTriangles.Add(t1); skirtTriangles.Add(b0); skirtTriangles.Add(b1);
                    skirtTriangles.Add(t0); skirtTriangles.Add(t1); skirtTriangles.Add(b0);
                    skirtTriangles.Add(t1); skirtTriangles.Add(b1); skirtTriangles.Add(b0);
                }
            }

            int last = vertsPerSide - 1;
            var north = new int[vertsPerSide];
            var south = new int[vertsPerSide];
            var west = new int[vertsPerSide];
            var east = new int[vertsPerSide];
            for (int i = 0; i < vertsPerSide; i++)
            {
                north[i] = i;                          // z=-2000, ix по возрастанию
                south[i] = last * vertsPerSide + (last - i); // z=+2000, ix по убыванию
                west[i] = i * vertsPerSide;            // x=-2000, iz по возрастанию
                east[i] = (last - i) * vertsPerSide + last;  // x=+2000, iz по убыванию
            }
            AddSkirtChain(north, new Vector3(0f, 0f, -1f));
            AddSkirtChain(south, new Vector3(0f, 0f, 1f));
            AddSkirtChain(west, new Vector3(-1f, 0f, 0f));
            AddSkirtChain(east, new Vector3(1f, 0f, 0f));

            var allTriangles = new int[triangles.Length + skirtTriangles.Count];
            triangles.CopyTo(allTriangles, 0);
            skirtTriangles.CopyTo(allTriangles, triangles.Length);

            vertices = skirtVertices.ToArray();
            normals = skirtNormals.ToArray();
            uvs = skirtUvs.ToArray();
            triangles = allTriangles;

            // Вершин 66k+ > 65535: без явного UInt32 индексы переполняются
            // и дальние треугольники тянутся через всю сетку (осколки на кадрах).
            var mesh = new Mesh
            {
                name = "LocalTerrain",
                indexFormat = UnityEngine.Rendering.IndexFormat.UInt32,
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
