using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace OrbitalSimulator.Core
{
    /// <summary>
    /// Процедурные построители геометрических примитивов «по профилям» —
    /// фундамент визуальной переработки (Ф1/Ф2). В отличие от Unity
    /// `CreatePrimitive`, каждая поверхность тела вращения строится по
    /// заданному меридиональному профилю с аналитическими нормалями и
    /// UV с постоянной плотностью (метры на тайл), а коробки —
    /// скруглёнными сечениями с фасками по торцам. Намотка треугольников
    /// согласована с правилом Unity (front = CCW снаружи): для lathe
    /// `(a,c,b) / (b,c,d)` при θ: x=r·cosθ, z=r·sinθ и кольцах снизу вверх;
    /// для замкнутых тел намотка дополнительно проверяется по объёму.
    /// </summary>
    public static class MeshBuilders
    {
        // ---------- Lathe (тела вращения) ----------

        /// <summary>
        /// Поверхность вращения профиля (radius, y) снизу вверх.
        /// Точки с radius=0 дают полюса. UV: u — оборот, v — длина
        /// профиля в метрах / <paramref name="uvMeters"/>.
        /// </summary>
        public static Mesh Lathe(string name, IList<Vector2> profile, int segments, float uvMeters = 2f)
        {
            if (profile == null || profile.Count < 2)
                throw new ArgumentException("Lathe profile needs at least 2 points.", nameof(profile));
            if (segments < 3)
                throw new ArgumentOutOfRangeException(nameof(segments), "Lathe needs at least 3 segments.");

            int rings = profile.Count;
            int cols = segments + 1;
            var vertices = new Vector3[rings * cols];
            var normals = new Vector3[rings * cols];
            var uvs = new Vector2[rings * cols];

            // Меридиональные нормали профиля, сглаженные по соседям.
            var meridional = new Vector2[rings];
            float totalLength = 0f;
            var cumulative = new float[rings];
            for (int i = 1; i < rings; i++)
                totalLength += Vector2.Distance(profile[i], profile[i - 1]);
            for (int i = 1; i < rings; i++)
                cumulative[i] = cumulative[i - 1] + Vector2.Distance(profile[i], profile[i - 1]);
            if (totalLength <= 0f) throw new ArgumentException("Lathe profile has zero length.", nameof(profile));

            for (int i = 0; i < rings; i++)
            {
                Vector2 prev = profile[Math.Max(0, i - 1)];
                Vector2 next = profile[Math.Min(rings - 1, i + 1)];
                Vector2 tangent = next - prev;
                if (tangent.sqrMagnitude < 1e-10f) tangent = new Vector2(0f, 1f);
                tangent.Normalize();
                // Нормаль к меридиану: поворот касательной на -90° даёт
                // наружу при обходе профиля снизу вверх.
                var n2 = new Vector2(tangent.y, -tangent.x);
                if (profile[i].x < 1e-6f)
                {
                    n2.x = 0f;
                    n2.y = n2.y < 0f ? -1f : 1f;
                }
                meridional[i] = n2;
            }

            // Повторов по окружности — целое число от длины максимальной
            // окружности: шов развёртки при Mirror-wrap сходится точно.
            float rMax = 0f;
            for (int i = 0; i < rings; i++) rMax = Math.Max(rMax, profile[i].x);
            float uRepeats = Math.Max(1f, Mathf.Round((float)(2.0 * Math.PI * rMax) / uvMeters));

            for (int i = 0; i < rings; i++)
            {
                float r = Math.Max(0f, profile[i].x);
                float y = profile[i].y;
                Vector2 n2 = meridional[i];
                float v = cumulative[i] / uvMeters;
                for (int j = 0; j < cols; j++)
                {
                    float theta = (float)(2.0 * Math.PI * j / segments);
                    float cos = Mathf.Cos(theta);
                    float sin = Mathf.Sin(theta);
                    int index = i * cols + j;
                    vertices[index] = new Vector3(r * cos, y, r * sin);
                    normals[index] = new Vector3(n2.x * cos, n2.y, n2.x * sin);
                    uvs[index] = new Vector2((float)j / segments * uRepeats, v);
                }
            }

            var triangles = new List<int>((rings - 1) * segments * 6);
            for (int i = 0; i < rings - 1; i++)
            {
                for (int j = 0; j < segments; j++)
                {
                    int a = i * cols + j;
                    int b = a + 1;
                    int c = a + cols;
                    int d = c + 1;
                    triangles.Add(a); triangles.Add(c); triangles.Add(b);
                    triangles.Add(b); triangles.Add(c); triangles.Add(d);
                }
            }

            return BuildMesh(name, vertices, normals, uvs, triangles);
        }

        /// <summary>Профиль бака: эллиптические крышки + цилиндрическая обечайка.</summary>
        public static List<Vector2> TankProfile(float radius, float length, float capHeight, int capSamples = 6)
        {
            var points = new List<Vector2>();
            float half = length * 0.5f;
            capHeight = Mathf.Clamp(capHeight, 0f, half);
            for (int i = 0; i <= capSamples; i++)
            {
                float ang = (float)(Math.PI * 0.5 * i / capSamples);
                points.Add(new Vector2(radius * Mathf.Sin(ang), -half + capHeight * (1f - Mathf.Cos(ang))));
            }
            points.Add(new Vector2(radius, half - capHeight));
            for (int i = 1; i <= capSamples; i++)
            {
                float ang = (float)(Math.PI * 0.5 * i / capSamples);
                points.Add(new Vector2(radius * Mathf.Cos(ang), half - capHeight + capHeight * Mathf.Sin(ang)));
            }
            return points;
        }

        /// <summary>Профиль капсулы: цилиндрический участок + полусферы.</summary>
        public static List<Vector2> CapsuleProfile(float radius, float length, int capSamples = 6)
        {
            float half = length * 0.5f;
            float straight = Math.Max(0f, half - radius);
            var points = new List<Vector2>();
            for (int i = 0; i <= capSamples; i++)
            {
                float ang = (float)(-Math.PI * 0.5 + 0.5 * Math.PI * i / capSamples);
                points.Add(new Vector2(radius * Mathf.Cos(ang), -straight + radius * Mathf.Sin(ang)));
            }
            if (straight > 0f) points.Add(new Vector2(radius, straight));
            for (int i = 1; i <= capSamples; i++)
            {
                float ang = (float)(0.5 * Math.PI * i / capSamples);
                points.Add(new Vector2(radius * Mathf.Cos(ang), straight + radius * Mathf.Sin(ang)));
            }
            return points;
        }

        /// <summary>Профиль цилиндра с плоскими торцами (точки на оси).</summary>
        public static List<Vector2> CylinderProfile(float radius, float length)
        {
            float half = length * 0.5f;
            return new List<Vector2>
            {
                new Vector2(0f, -half),
                new Vector2(radius, -half),
                new Vector2(radius, half),
                new Vector2(0f, half),
            };
        }

        // ---------- Beveled box (скруглённое сечение + фаски торцов) ----------

        /// <summary>
        /// Коробка со скруглёнными вертикальными рёбрами и фасками на
        /// верхнем/нижнем торцах. Нормали — аккумулированные по граням,
        /// шов развёртки на заднем углу сечения.
        /// </summary>
        public static Mesh BeveledBox(string name, Vector3 size, float bevel, int cornerSegments = 3, float uvMeters = 2f)
        {
            float halfW = size.x * 0.5f;
            float halfD = size.z * 0.5f;
            float halfH = size.y * 0.5f;
            float cornerR = Math.Min(bevel, Math.Min(halfW, halfD) * 0.98f);
            cornerR = Math.Max(cornerR, 0.001f);
            float bevelLen = Math.Min(bevel, halfH * 0.98f);

            List<Vector2> section = RoundedRectSection(halfW, halfD, cornerR, cornerSegments);
            int pts = section.Count;

            var ringLevels = new[]
            {
                new Vector2(-halfH, bevelLen),
                new Vector2(-halfH + bevelLen, 0f),
                new Vector2(halfH - bevelLen, 0f),
                new Vector2(halfH, bevelLen),
            };

            var vertices = new List<Vector3>();
            var uvs = new List<Vector2>();
            var triangles = new List<int>();

            // Повторов текстуры по периметру — по его длине (как у Lathe),
            // иначе большие коробки (здания) тянут зерно на десятки метров.
            float sectionPerimeter = 0f;
            for (int j = 0; j < pts; j++)
                sectionPerimeter += Vector2.Distance(section[j], section[(j + 1) % pts]);
            float uRepeats = Math.Max(1f, Mathf.Round(sectionPerimeter / uvMeters));

            for (int r = 0; r < ringLevels.Length; r++)
            {
                float y = ringLevels[r].x;
                float inset = ringLevels[r].y;
                float shrinkW = Math.Min(inset, halfW * 0.98f);
                float shrinkD = Math.Min(inset, halfD * 0.98f);
                for (int j = 0; j <= pts; j++)
                {
                    Vector2 s = section[j % pts];
                    float x = s.x == 0f ? 0f : Math.Sign(s.x) * Math.Max(0f, Math.Abs(s.x) - shrinkW);
                    float z = s.y == 0f ? 0f : Math.Sign(s.y) * Math.Max(0f, Math.Abs(s.y) - shrinkD);
                    vertices.Add(new Vector3(x, y, z));
                    uvs.Add(new Vector2((float)j / pts * uRepeats, (y + halfH) / uvMeters));
                }
            }

            int cols = pts + 1;
            for (int r = 0; r < ringLevels.Length - 1; r++)
            {
                for (int j = 0; j < pts; j++)
                {
                    int a = r * cols + j;
                    int b = a + 1;
                    int c = a + cols;
                    int d = c + 1;
                    triangles.Add(a); triangles.Add(b); triangles.Add(c);
                    triangles.Add(b); triangles.Add(d); triangles.Add(c);
                }
            }

            int bottomCenter = vertices.Count;
            vertices.Add(new Vector3(0f, -halfH, 0f));
            uvs.Add(new Vector2(0.5f, 0f));
            int topCenter = vertices.Count;
            vertices.Add(new Vector3(0f, halfH, 0f));
            uvs.Add(new Vector2(0.5f, (2f * halfH) / uvMeters));

            for (int j = 0; j < pts; j++)
            {
                triangles.Add(bottomCenter);
                triangles.Add(j + 1);
                triangles.Add(j);
                triangles.Add(topCenter);
                triangles.Add((ringLevels.Length - 1) * cols + j);
                triangles.Add((ringLevels.Length - 1) * cols + j + 1);
            }

            Mesh mesh = BuildMesh(name, vertices.ToArray(), null, uvs.ToArray(), triangles);
            EnsureOutward(mesh);
            mesh.RecalculateNormals();
            return mesh;
        }

        private static List<Vector2> RoundedRectSection(float halfW, float halfD, float cornerR, int cornerSegments)
        {
            var points = new List<Vector2>();
            var corners = new[]
            {
                new Vector2(halfW - cornerR, halfD - cornerR),
                new Vector2(-(halfW - cornerR), halfD - cornerR),
                new Vector2(-(halfW - cornerR), -(halfD - cornerR)),
                new Vector2(halfW - cornerR, -(halfD - cornerR)),
            };
            var starts = new[] { 0f, 90f, 180f, 270f };
            for (int c = 0; c < 4; c++)
            {
                for (int i = 0; i <= cornerSegments; i++)
                {
                    float ang = (starts[c] + 90f * i / cornerSegments) * Mathf.Deg2Rad;
                    points.Add(new Vector2(
                        corners[c].x + cornerR * Mathf.Cos(ang),
                        corners[c].y + cornerR * Mathf.Sin(ang)));
                }
            }
            return points;
        }

        // ---------- Tube (трубы по ломаной) ----------

        /// <summary>Труба постоянного радиуса вдоль ломаной с торцевыми крышками.</summary>
        public static Mesh Tube(string name, IList<Vector3> path, float radius, int segments, float uvMeters = 1f)
        {
            if (path == null || path.Count < 2)
                throw new ArgumentException("Tube path needs at least 2 points.", nameof(path));
            if (segments < 3)
                throw new ArgumentOutOfRangeException(nameof(segments));

            int cols = segments + 1;
            var vertices = new List<Vector3>();
            var uvs = new List<Vector2>();
            var triangles = new List<int>();

            float lengthSoFar = 0f;
            for (int i = 0; i < path.Count; i++)
            {
                if (i > 0) lengthSoFar += Vector3.Distance(path[i], path[i - 1]);
                Vector3 dir = (path[Math.Min(path.Count - 1, i + 1)] - path[Math.Max(0, i - 1)]).normalized;
                Vector3 upRef = Math.Abs(dir.y) > 0.9f ? Vector3.right : Vector3.up;
                Vector3 side = Vector3.Cross(upRef, dir).normalized;
                Vector3 up2 = Vector3.Cross(dir, side).normalized;
                for (int j = 0; j < cols; j++)
                {
                    float theta = (float)(2.0 * Math.PI * j / segments);
                    Vector3 offset = (side * Mathf.Cos(theta) + up2 * Mathf.Sin(theta)) * radius;
                    vertices.Add(path[i] + offset);
                    uvs.Add(new Vector2((float)j / segments, lengthSoFar / uvMeters));
                }
            }

            for (int i = 0; i < path.Count - 1; i++)
            {
                for (int j = 0; j < segments; j++)
                {
                    int a = i * cols + j;
                    int b = a + 1;
                    int c = a + cols;
                    int d = c + 1;
                    triangles.Add(a); triangles.Add(b); triangles.Add(c);
                    triangles.Add(b); triangles.Add(d); triangles.Add(c);
                }
            }

            int colsTotal = cols;
            int startCenter = vertices.Count;
            vertices.Add(path[0]);
            uvs.Add(new Vector2(0.5f, 0f));
            int endCenter = vertices.Count;
            vertices.Add(path[path.Count - 1]);
            uvs.Add(new Vector2(0.5f, lengthSoFar / uvMeters));
            int lastRing = (path.Count - 1) * colsTotal;
            for (int j = 0; j < segments; j++)
            {
                triangles.Add(startCenter);
                triangles.Add(j + 1);
                triangles.Add(j);
                triangles.Add(endCenter);
                triangles.Add(lastRing + j);
                triangles.Add(lastRing + j + 1);
            }

            Mesh mesh = BuildMesh(name, vertices.ToArray(), null, uvs.ToArray(), triangles);
            EnsureOutward(mesh);
            mesh.RecalculateNormals();
            return mesh;
        }

        // ---------- Общие помощники ----------

        private static Mesh BuildMesh(string name, Vector3[] vertices, Vector3[] normals, Vector2[] uvs, List<int> triangles)
        {
            var mesh = new Mesh
            {
                name = name,
                vertices = vertices,
                uv = uvs,
                triangles = triangles.ToArray(),
            };
            if (normals != null) mesh.normals = normals;
            mesh.indexFormat = vertices.Length > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// Проверка знака объёма: front-грани Unity — CCW снаружи
        /// (проверено по скриншоту: обратная намотка отдаёт near-стенки
        /// под culling), поэтому у корректного меша объём положителен.
        /// </summary>
        private static void EnsureOutward(Mesh mesh)
        {
            Vector3[] verts = mesh.vertices;
            int[] tris = mesh.triangles;
            double volume6 = 0.0;
            for (int i = 0; i < tris.Length; i += 3)
            {
                Vector3 a = verts[tris[i]];
                Vector3 b = verts[tris[i + 1]];
                Vector3 c = verts[tris[i + 2]];
                volume6 += Vector3.Dot(a, Vector3.Cross(b, c));
            }
            if (volume6 >= 0.0) return;
            for (int i = 0; i < tris.Length; i += 3)
            {
                int tmp = tris[i + 1];
                tris[i + 1] = tris[i + 2];
                tris[i + 2] = tmp;
            }
            mesh.triangles = tris;
        }
    }
}
