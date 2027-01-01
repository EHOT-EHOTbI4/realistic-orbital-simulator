using NUnit.Framework;
using OrbitalSimulator.Core;
using UnityEngine;

namespace OrbitalSimulator.Tests.EditMode
{
    // Визуальная геометрия планет: сфера без шва по долготе, адаптивные
    // плоскости камеры и переход неба день->космос по высоте.
    public sealed class PlanetVisualsTests
    {
        [Test]
        public void SphereMesh_HasSeamDuplicatedColumn_AndUnitNormals()
        {
            Mesh mesh = PlanetVisuals.CreateSphereMesh(segments: 8, rings: 4);

            // (rings+1) рядов по (segments+1) колонок: последняя колонка
            // дублирует первую (u=1 против u=0), чтобы текстура не тянулась.
            Assert.That(mesh.vertexCount, Is.EqualTo(9 * 5));

            Vector2[] uvs = mesh.uv;
            Assert.That(uvs[0].x, Is.EqualTo(0.0f));
            Assert.That(uvs[8].x, Is.EqualTo(1.0f));
            // Северный полюс — верх текстуры (v=1), как полярные шапки.
            Assert.That(uvs[0].y, Is.EqualTo(1.0f));
            Assert.That(uvs[mesh.vertexCount - 1].y, Is.EqualTo(0.0f));

            foreach (Vector3 normal in mesh.normals)
                Assert.That(normal.magnitude, Is.EqualTo(1.0f).Within(1e-4f));

            Assert.That(mesh.triangles.Length, Is.EqualTo(8 * 4 * 6));
        }

        [Test]
        public void SphereMesh_TrianglesFaceOutward()
        {
            // Намотка подобрана под рендер Unity: из кадров Linux-билда
            // известно, что (a,c,b)/(b,c,d) показывает внешнюю поверхность
            // планеты снаружи (RH-cross смотрит к центру — левая система).
            Mesh mesh = PlanetVisuals.CreateSphereMesh(segments: 16, rings: 12);
            Vector3[] vertices = mesh.vertices;
            int[] triangles = mesh.triangles;

            for (int i = 0; i < triangles.Length; i += 3)
            {
                Vector3 a = vertices[triangles[i]];
                Vector3 b = vertices[triangles[i + 1]];
                Vector3 c = vertices[triangles[i + 2]];
                Vector3 geometricNormal = Vector3.Cross(b - a, c - a);
                if (geometricNormal.sqrMagnitude < 1e-12f) continue; // полюсные вырожденные

                Vector3 centroid = (a + b + c) / 3.0f;
                Assert.That(Vector3.Dot(geometricNormal.normalized, centroid.normalized),
                    Is.LessThan(-0.9f),
                    $"треугольник {i / 3}: dot={Vector3.Dot(geometricNormal.normalized, centroid.normalized)}");
            }
        }

        [Test]
        public void SphereMesh_RejectsDegenerateSegmentCounts()
        {
            Assert.Throws<System.ArgumentOutOfRangeException>(
                () => PlanetVisuals.CreateSphereMesh(segments: 2, rings: 4));
            Assert.Throws<System.ArgumentOutOfRangeException>(
                () => PlanetVisuals.CreateSphereMesh(segments: 8, rings: 1));
        }

        [Test]
        public void NearPlane_ClampsBetweenSurfaceAndOrbit()
        {
            // У поверхности камера почти вплотную к ракете. Пол 0.25 м:
            // разрешение глубины на дистанции террейна зависит от near.
            Assert.That(PlanetVisuals.ComputeNearPlane(0.0), Is.EqualTo(0.25));
            Assert.That(PlanetVisuals.ComputeNearPlane(100.0), Is.EqualTo(0.25));
            Assert.That(PlanetVisuals.ComputeNearPlane(500.0), Is.EqualTo(1.0));
            Assert.That(PlanetVisuals.ComputeNearPlane(5_000.0), Is.EqualTo(2.0));

            // На орбите ближняя плоскость упирается в потолок 2 м: interior-
            // камера смотрит на детали с ~7 м, и больший near срезал бы ракету.
            Assert.That(PlanetVisuals.ComputeNearPlane(400_000.0), Is.EqualTo(2.0));
            Assert.That(PlanetVisuals.ComputeNearPlane(1e9), Is.EqualTo(2.0));
        }

        [Test]
        public void SpaceMix_LowAltitudeDaySky_HighAltitudeStars()
        {
            Assert.That(PlanetVisuals.SpaceMixForAltitude(0.0), Is.EqualTo(0.0));
            Assert.That(PlanetVisuals.SpaceMixForAltitude(8_000.0), Is.EqualTo(0.0));
            Assert.That(PlanetVisuals.SpaceMixForAltitude(120_000.0), Is.EqualTo(1.0));
            Assert.That(PlanetVisuals.SpaceMixForAltitude(1_000_000.0), Is.EqualTo(1.0));

            double middle = PlanetVisuals.SpaceMixForAltitude(64_000.0);
            Assert.That(middle, Is.GreaterThan(0.4).And.LessThan(0.6));
        }

        [Test]
        public void AtmosphereShellAltitude_MatchesPhysicsCutoff()
        {
            // Оболочка рисуется ровно до cutoff атмосферы из FlightEnvironment:
            // визуальная граница и физика drag не расходятся.
            FlightEnvironment earth = FlightEnvironment.Earth;
            Assert.That(earth.AtmosphereCutoffAltitude, Is.EqualTo(140_000.0));
            double shellRadius = earth.Radius + earth.AtmosphereCutoffAltitude;
            Assert.That(shellRadius / earth.Radius,
                Is.GreaterThan(1.0).And.LessThan(1.03));
        }
    }
}
