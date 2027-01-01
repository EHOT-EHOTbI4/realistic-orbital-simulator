using System;
using NUnit.Framework;
using OrbitalSimulator.Core;

namespace OrbitalSimulator.Tests.EditMode
{
    /// <summary>
    /// Рельеф стартового района: единая карта высот для меша и физики.
    /// Тесты ставят синтетическую карту (холм в полюсе), после себя
    /// модель выгружается, чтобы остальные тесты шли по сфере планеты.
    /// </summary>
    [TestFixture]
    public sealed class TerrainModelTests
    {
        private const double EarthRadius = 6_371_000.0;

        [SetUp]
        public void SetUp()
        {
            TerrainModel.LoadFromBytes(BuildSyntheticHeightmap(), TerrainModel.GridSize);
        }

        [TearDown]
        public void TearDown()
        {
            TerrainModel.LoadFromBytes(null, TerrainModel.GridSize);
        }

        // Холм высотой ~30,4 м в полюсе + общий уклон на восток.
        private static byte[] BuildSyntheticHeightmap()
        {
            int n = TerrainModel.GridSize;
            float cell = (float)(TerrainModel.ExtentMeters / (n - 1));
            var heights = new float[n * n];
            for (int iz = 0; iz < n; iz++)
            {
                for (int ix = 0; ix < n; ix++)
                {
                    double x = -TerrainModel.HalfExtent + ix * cell;
                    double z = -TerrainModel.HalfExtent + iz * cell;
                    double hill = 30.0 * Math.Exp(-(x * x + z * z) / (2.0 * 300.0 * 300.0));
                    heights[iz * n + ix] = (float)(0.4 + hill + x * 0.002);
                }
            }
            return FloatsToBytes(heights);
        }

        private static byte[] FloatsToBytes(float[] values)
        {
            var bytes = new byte[values.Length * sizeof(float)];
            Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
            return bytes;
        }

        [Test]
        public void HeightAt_PoleIsHillTop()
        {
            Assert.That(TerrainModel.HeightAt(0.0, 0.0), Is.EqualTo(30.4).Within(0.05));
        }

        [Test]
        public void HeightAt_OutsideExtentIsZero()
        {
            Assert.That(TerrainModel.HeightAt(5000.0, 0.0), Is.EqualTo(0.0));
            Assert.That(TerrainModel.HeightAt(0.0, -5000.0), Is.EqualTo(0.0));
        }

        [Test]
        public void HeightAt_BilinearBetweenNodes()
        {
            double cell = TerrainModel.ExtentMeters / (TerrainModel.GridSize - 1);
            double atNode = TerrainModel.HeightAt(cell, 0.0);
            double halfway = TerrainModel.HeightAt(cell * 0.5, 0.0);
            Assert.That(halfway, Is.LessThan(atNode + 1.0));
            Assert.That(halfway, Is.GreaterThan(29.0));
        }

        [Test]
        public void NormalAt_FlatTopIsUp()
        {
            DoubleVector3 normal = TerrainModel.NormalAt(0.0, 0.0);
            Assert.That(normal.Y, Is.GreaterThan(0.99));
            Assert.That(normal.Length, Is.EqualTo(1.0).Within(1e-9));
        }

        [Test]
        public void SurfaceRadiusAt_NearPoleIncludesTerrain()
        {
            var position = new DoubleVector3(100.0, EarthRadius + 50.0, -100.0);
            double expected = TerrainModel.SurfaceRadiusAt(FlightEnvironment.Earth, position);
            double h = TerrainModel.HeightAt(100.0, -100.0);
            var surface = new DoubleVector3(100.0, EarthRadius + h, -100.0);
            Assert.That(expected, Is.EqualTo(surface.Length).Within(1e-6));
            Assert.That(expected, Is.GreaterThan(EarthRadius + 20.0));
        }

        [Test]
        public void SurfaceRadiusAt_FarFromPadFallsBackToSphere()
        {
            var position = new DoubleVector3(5000.0, EarthRadius + 100.0, 0.0);
            double radius = TerrainModel.SurfaceRadiusAt(FlightEnvironment.Earth, position);
            Assert.That(radius, Is.EqualTo(EarthRadius));
        }

        [Test]
        public void SurfaceRadiusAt_MoonIgnoresEarthTerrain()
        {
            var position = new DoubleVector3(0.0, FlightEnvironment.Moon.Radius + 100.0, 0.0);
            double radius = TerrainModel.SurfaceRadiusAt(FlightEnvironment.Moon, position);
            Assert.That(radius, Is.EqualTo(FlightEnvironment.Moon.Radius));
        }

        [Test]
        public void Rocket_RestsOnTerrainHillNotSphere()
        {
            // Стартовая сборка падает со 100 м на холм 30,4 м в полюсе:
            // опора ~18,25 м => покой на ~48,6 м над сферой планеты.
            var assembly = RocketAssembly.CreateStarterVehicle(
                DoubleQuaternion.LookRotation(
                    new DoubleVector3(0.0, 1.0, 0.0), new DoubleVector3(0.0, 0.0, 1.0)));
            var rocket = new RocketFlightState(
                new DoubleVector3(0.0, EarthRadius + 100.0, 0.0),
                DoubleVector3.Zero,
                assembly.DryMassKg, assembly.TotalPropellantKg,
                900_000.0, 300.0, 2, assembly.BallisticCoefficient)
            {
                Assembly = assembly
            };

            for (int i = 0; i < 600; i++) rocket.AdvanceCoupled(FlightEnvironment.Earth, 0.05);

            double altitude = rocket.Position.Length - EarthRadius;
            Assert.That(altitude, Is.GreaterThan(46.0));
            Assert.That(altitude, Is.LessThan(51.0));
            Assert.That(rocket.Velocity.Length, Is.LessThan(0.5));
        }
    }
}
