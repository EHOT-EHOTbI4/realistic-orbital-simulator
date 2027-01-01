using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Random = System.Random;

namespace OrbitalSimulator.Core
{
    /// <summary>
    /// Ближний план рельефа у стартового участка поверх базовой карты
    /// (Этап 4 визуальной переработки):
    /// 1) детальный оверлей центральной зоны 800×800 м (текстура
    ///    terrain_detail.png из generate_terrain.py — те же дороги и бетон,
    ///    но 0.39 м/тексель вместо ~2 м базовой карты);
    /// 2) камни — деформированные сферы, слитые в один меш;
    /// 3) пучки травы — скрещённые карточки с альфа-тестом, один меш.
    /// Всё ставится из той же TerrainModel, что и физика, и едет за
    /// Floating Origin, как TerrainView. Размещение детерминировано
    /// (seed) и исключает площадку, VAB и коридоры дорог.
    /// </summary>
    public sealed class TerrainScatter : MonoBehaviour
    {
        private const double DetailExtent = 800.0;
        private const double DetailLift = 0.12;
        private const int RockCount = 240;
        private const int GrassCount = 2600;
        private const int Seed = 90210;

        private OrbitalGame orbitalGame;
        private GameObject root;
        private DoubleVector3 polePhysics;
        private Random rng;

        // Дистанционное отключение ближнего плана (Ф10): с высоты детали
        // не видны, а слитые меши травы/камней всё равно тянутся в рендер.
        private Renderer detailRenderer;
        private Renderer rockRenderer;
        private Renderer grassRenderer;

        public void Initialize(FlightEnvironment environment, OrbitalGame game)
        {
            orbitalGame = game;
            TerrainModel.EnsureLoaded();
            polePhysics = new DoubleVector3(0.0, environment.Radius, 0.0);
            rng = new Random(Seed);

            root = new GameObject("TerrainScatter");
            root.transform.SetParent(transform, false);

            if (!TerrainModel.IsLoaded)
            {
                Debug.LogWarning("TerrainScatter: heightmap missing, scatter skipped.");
                return;
            }

            BuildDetailOverlay(root);
            BuildRocks(root);
            BuildGrass(root);
        }

        private void Update()
        {
            if (root == null || orbitalGame == null || orbitalGame.OriginController == null) return;
            root.transform.position = orbitalGame.OriginController.WorldToLocalFloat(polePhysics);

            Camera camera = orbitalGame.FollowCamera != null
                ? orbitalGame.FollowCamera : Camera.main;
            if (camera == null) return;
            float distanceToPad = Vector3.Distance(
                camera.transform.position, root.transform.position);
            bool nearDetail = distanceToPad < 2500f;
            if (detailRenderer != null) detailRenderer.enabled = nearDetail;
            if (grassRenderer != null) grassRenderer.enabled = nearDetail;
            if (rockRenderer != null) rockRenderer.enabled = distanceToPad < 6000f;
        }

        // ------------------------------------------------------------------
        // Детальный оверлей центра участка
        // ------------------------------------------------------------------

        private void BuildDetailOverlay(GameObject parent)
        {
            Texture2D texture = Resources.Load<Texture2D>("Textures/terrain_detail");
            if (texture == null)
            {
                Debug.LogWarning("TerrainScatter: terrain_detail texture missing, overlay skipped.");
                return;
            }
            texture.wrapMode = TextureWrapMode.Clamp;

            var shader = Shader.Find("Standard");
            if (shader == null) return;
            var material = new Material(shader)
            {
                name = "ROS_TerrainDetail",
                mainTexture = texture,
            };
            material.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            material.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            material.SetInt("_ZWrite", 0);
            material.EnableKeyword("_ALPHABLEND_ON");
            material.renderQueue = 3000;
            if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", 0.0f);
            if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", 0.15f);

            const int vertsPerSide = 161;
            float half = (float)(DetailExtent * 0.5);
            float step = (float)(DetailExtent / (vertsPerSide - 1));
            var vertices = new Vector3[vertsPerSide * vertsPerSide];
            var normals = new Vector3[vertices.Length];
            var uvs = new Vector2[vertices.Length];
            for (int iz = 0; iz < vertsPerSide; iz++)
            {
                for (int ix = 0; ix < vertsPerSide; ix++)
                {
                    int index = iz * vertsPerSide + ix;
                    float x = -half + ix * step;
                    float z = -half + iz * step;
                    float y = (float)TerrainModel.HeightAt(x, z) + (float)DetailLift;
                    vertices[index] = new Vector3(x, y, z);
                    DoubleVector3 n = TerrainModel.NormalAt(x, z);
                    normals[index] = new Vector3((float)n.X, (float)n.Y, (float)n.Z);
                    // Та же конвенция UV, что у базовой карты TerrainView.
                    uvs[index] = new Vector2(
                        (x + half) / (2f * half),
                        (half - z) / (2f * half));
                }
            }

            var triangles = new List<int>((vertsPerSide - 1) * (vertsPerSide - 1) * 6);
            for (int iz = 0; iz < vertsPerSide - 1; iz++)
            {
                for (int ix = 0; ix < vertsPerSide - 1; ix++)
                {
                    int a = iz * vertsPerSide + ix;
                    int b = a + 1;
                    int c = a + vertsPerSide;
                    int d = c + 1;
                    triangles.Add(a); triangles.Add(c); triangles.Add(b);
                    triangles.Add(b); triangles.Add(c); triangles.Add(d);
                }
            }

            var holder = new GameObject("TerrainDetail");
            holder.transform.SetParent(parent.transform, false);
            var mesh = new Mesh
            {
                name = "TerrainDetailMesh",
                vertices = vertices,
                normals = normals,
                uv = uvs,
                triangles = triangles.ToArray(),
            };
            mesh.RecalculateBounds();
            holder.AddComponent<MeshFilter>().sharedMesh = mesh;
            detailRenderer = holder.AddComponent<MeshRenderer>();
            detailRenderer.sharedMaterial = material;
        }

        // ------------------------------------------------------------------
        // Камни
        // ------------------------------------------------------------------

        private void BuildRocks(GameObject parent)
        {
            Mesh baseRock = BuildBaseRock();
            Vector3[] baseVerts = baseRock.vertices;
            Vector2[] baseUvs = baseRock.uv;
            int[] baseTris = baseRock.triangles;

            var vertices = new List<Vector3>(baseVerts.Length * 16);
            var uvs = new List<Vector2>(baseVerts.Length * 16);
            var triangles = new List<int>(baseTris.Length * 16);

            int placed = 0;
            int tries = 0;
            while (placed < RockCount && tries < 6000)
            {
                tries++;
                double radius = 1500.0 * Math.Sqrt(rng.NextDouble());
                double angle = rng.NextDouble() * 2.0 * Math.PI;
                double x = radius * Math.Cos(angle);
                double z = radius * Math.Sin(angle);
                double accept = 0.15 + 0.85 * Math.Exp(-radius / 900.0);
                if (rng.NextDouble() > accept) continue;
                if (IsExcluded(x, z)) continue;
                DoubleVector3 normal = TerrainModel.NormalAt(x, z);
                if (normal.Y < 0.55) continue;

                float size = 0.5f + 2.0f * (float)(rng.NextDouble() * rng.NextDouble());
                var scale = new Vector3(
                    size,
                    size * (0.55f + 0.4f * (float)rng.NextDouble()),
                    size * (0.6f + 0.7f * (float)rng.NextDouble()));
                float rotY = (float)(rng.NextDouble() * 2.0 * Math.PI);
                float cos = Mathf.Cos(rotY);
                float sin = Mathf.Sin(rotY);
                double ground = TerrainModel.HeightAt(x, z);
                var origin = new Vector3((float)x, (float)(ground - scale.y * 0.32), (float)z);

                int vertBase = vertices.Count;
                for (int i = 0; i < baseVerts.Length; i++)
                {
                    Vector3 v = baseVerts[i];
                    float lx = v.x * scale.x;
                    float ly = v.y * scale.y;
                    float lz = v.z * scale.z;
                    vertices.Add(new Vector3(
                        origin.x + lx * cos + lz * sin,
                        origin.y + ly,
                        origin.z - lx * sin + lz * cos));
                    uvs.Add(baseUvs[i]);
                }
                for (int i = 0; i < baseTris.Length; i++)
                    triangles.Add(vertBase + baseTris[i]);
                placed++;
            }

            var holder = new GameObject("TerrainRocks");
            holder.transform.SetParent(parent.transform, false);
            var mesh = new Mesh
            {
                name = "TerrainRocksMesh",
                vertices = vertices.ToArray(),
                uv = uvs.ToArray(),
                triangles = triangles.ToArray(),
            };
            mesh.indexFormat = vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            holder.AddComponent<MeshFilter>().sharedMesh = mesh;
            rockRenderer = holder.AddComponent<MeshRenderer>();
            rockRenderer.sharedMaterial =
                MaterialLibrary.GetTinted(MaterialKind.RustMetal,
                    new Color(0.85f, 0.82f, 0.78f), 1f, "terrain_rock");
            Debug.Log($"[TerrainScatter] rocks placed: {placed}");
        }

        private static Mesh BuildBaseRock()
        {
            var profile = new List<Vector2>();
            for (int i = 0; i <= 8; i++)
            {
                double ang = -Math.PI * 0.5 + Math.PI * i / 8.0;
                profile.Add(new Vector2((float)(0.5 * Math.Cos(ang)), (float)(0.5 * Math.Sin(ang))));
            }
            Mesh rock = MeshBuilders.Lathe("RockBase", profile, 10, 1f);
            var local = new Random(4242);
            double p1 = local.NextDouble() * 6.28;
            double p2 = local.NextDouble() * 6.28;
            double p3 = local.NextDouble() * 6.28;
            Vector3[] verts = rock.vertices;
            for (int i = 0; i < verts.Length; i++)
            {
                Vector3 dir = verts[i].normalized;
                double s = 1.0
                    + 0.20 * Math.Sin(3.1 * dir.x + p1) * Math.Sin(2.9 * dir.y + p2)
                    + 0.16 * Math.Sin(5.3 * dir.z + p3)
                    + 0.10 * Math.Sin(7.7 * dir.x * dir.y + p1);
                verts[i] *= (float)s;
            }
            rock.vertices = verts;
            rock.RecalculateNormals();
            return rock;
        }

        // ------------------------------------------------------------------
        // Трава
        // ------------------------------------------------------------------

        private void BuildGrass(GameObject parent)
        {
            Texture2D texture = Resources.Load<Texture2D>("Textures/grass_blades");
            var shader = Shader.Find("Standard");
            if (shader == null) return;
            var material = new Material(shader) { name = "ROS_Grass" };
            if (texture != null)
            {
                texture.wrapMode = TextureWrapMode.Clamp;
                material.mainTexture = texture;
                material.SetInt("_Cull", (int)CullMode.Off);
                material.EnableKeyword("_ALPHATEST_ON");
                material.SetFloat("_Cutoff", 0.45f);
            }
            else
            {
                material.color = new Color(0.16f, 0.32f, 0.12f);
            }
            if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", 0.0f);
            if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", 0.1f);

            var vertices = new List<Vector3>(GrassCount * 8);
            var normals = new List<Vector3>(GrassCount * 8);
            var uvs = new List<Vector2>(GrassCount * 8);
            var triangles = new List<int>(GrassCount * 12);

            int placed = 0;
            int tries = 0;
            while (placed < GrassCount && tries < 40000)
            {
                tries++;
                double radius = 1300.0 * Math.Sqrt(rng.NextDouble());
                double angle = rng.NextDouble() * 2.0 * Math.PI;
                double x = radius * Math.Cos(angle);
                double z = radius * Math.Sin(angle);
                double accept = 0.03 + 0.95 * Math.Exp(-radius / 380.0);
                if (rng.NextDouble() > accept) continue;
                if (IsExcluded(x, z)) continue;
                if (TerrainModel.HeightAt(x, z) > 70.0) continue;
                if (TerrainModel.NormalAt(x, z).Y < 0.84) continue;

                float width = 0.42f + 0.35f * (float)rng.NextDouble();
                float height = 0.32f + 0.30f * (float)rng.NextDouble();
                float rotY = (float)(rng.NextDouble() * Math.PI);
                double ground = TerrainModel.HeightAt(x, z) - 0.02;
                var origin = new Vector3((float)x, (float)ground, (float)z);

                int vertBase = vertices.Count;
                for (int card = 0; card < 2; card++)
                {
                    float a = rotY + card * (Mathf.PI * 0.5f + (float)(rng.NextDouble() - 0.5) * 0.5f);
                    float cos = Mathf.Cos(a);
                    float sin = Mathf.Sin(a);
                    float hw = width * 0.5f;
                    var corners = new[]
                    {
                        new Vector3(-hw, 0f, 0f),
                        new Vector3(hw, 0f, 0f),
                        new Vector3(hw, height, 0f),
                        new Vector3(-hw, height, 0f),
                    };
                    var cardUvs = new[]
                    {
                        new Vector2(0f, 0f),
                        new Vector2(1f, 0f),
                        new Vector2(1f, 1f),
                        new Vector2(0f, 1f),
                    };
                    for (int i = 0; i < corners.Length; i++)
                    {
                        Vector3 c = corners[i];
                        vertices.Add(new Vector3(
                            origin.x + c.x * cos,
                            origin.y + c.y,
                            origin.z - c.x * sin));
                        normals.Add(Vector3.up);
                        uvs.Add(cardUvs[i]);
                    }
                }
                triangles.Add(vertBase + 0); triangles.Add(vertBase + 1); triangles.Add(vertBase + 2);
                triangles.Add(vertBase + 0); triangles.Add(vertBase + 2); triangles.Add(vertBase + 3);
                triangles.Add(vertBase + 4); triangles.Add(vertBase + 5); triangles.Add(vertBase + 6);
                triangles.Add(vertBase + 4); triangles.Add(vertBase + 6); triangles.Add(vertBase + 7);
                placed++;
            }

            var holder = new GameObject("TerrainGrass");
            holder.transform.SetParent(parent.transform, false);
            var mesh = new Mesh
            {
                name = "TerrainGrassMesh",
                vertices = vertices.ToArray(),
                normals = normals.ToArray(),
                uv = uvs.ToArray(),
                triangles = triangles.ToArray(),
            };
            mesh.indexFormat = vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.RecalculateBounds();
            holder.AddComponent<MeshFilter>().sharedMesh = mesh;
            grassRenderer = holder.AddComponent<MeshRenderer>();
            grassRenderer.sharedMaterial = material;
            Debug.Log($"[TerrainScatter] grass tufts placed: {placed}");
        }

        // ------------------------------------------------------------------
        // Исключения размещения: площадка, VAB, коридоры дорог
        // (раскладка — Tools/generate_terrain.py).
        // ------------------------------------------------------------------

        private static bool IsExcluded(double x, double z)
        {
            if (x * x + z * z < 38.0 * 38.0) return true;
            if (Math.Abs(x + 150.0) < 58.0 && Math.Abs(z - 120.0) < 44.0) return true;
            if (SegmentDistance(x, z, 0.0, 0.0, -150.0, 120.0) < 8.0) return true;
            if (SegmentDistance(x, z, 0.0, 0.0, 70.0, 1900.0) < 7.5) return true;
            if (SegmentDistance(x, z, -150.0, 120.0, -420.0, 210.0) < 6.5) return true;
            return false;
        }

        private static double SegmentDistance(double px, double pz, double ax, double az, double bx, double bz)
        {
            double vx = bx - ax;
            double vz = bz - az;
            double wx = px - ax;
            double wz = pz - az;
            double length2 = vx * vx + vz * vz;
            double t = length2 > 1e-9 ? (wx * vx + wz * vz) / length2 : 0.0;
            t = Math.Max(0.0, Math.Min(1.0, t));
            double dx = wx - t * vx;
            double dz = wz - t * vz;
            return Math.Sqrt(dx * dx + dz * dz);
        }
    }
}
