using System;
using NUnit.Framework;
using OrbitalSimulator.Core;

namespace OrbitalSimulator.Tests.EditMode
{
    public sealed class OrbitalFlightModelTests
    {
        private const double EarthMu = 3.986004418e14;
        private const double EarthRadius = 6_371_000.0;

        [Test]
        public void CircularOrbit_HasExpectedRadiusAndSpeed()
        {
            var model = new OrbitalFlightModel(EarthMu, EarthRadius);
            model.SetCircularOrbit(400_000.0);

            double expectedRadius = EarthRadius + 400_000.0;
            Assert.That(model.VesselState.Position.Length, Is.EqualTo(expectedRadius).Within(1e-6));
            Assert.That(model.VesselState.Velocity.Length,
                Is.EqualTo(Math.Sqrt(EarthMu / expectedRadius)).Within(1e-6));
        }

        [Test]
        public void DragFreeAdvance_MatchesExactTwoBodyPropagation()
        {
            var model = new OrbitalFlightModel(EarthMu, EarthRadius);
            model.SetCircularOrbit(400_000.0);
            OrbitalState initial = model.VesselState;
            OrbitalState expected = TwoBodyPropagator.Propagate(
                initial.Position, initial.Velocity, EarthMu, 60.0);

            model.Advance(60.0, 1.0);

            AssertVector(model.VesselState.Position, expected.Position, 0.001);
            AssertVector(model.VesselState.Velocity, expected.Velocity, 1e-6);
        }

        [Test]
        public void ZeroDuration_DoesNotChangeState()
        {
            var model = new OrbitalFlightModel(EarthMu, EarthRadius);
            model.SetCircularOrbit(400_000.0);
            OrbitalState initial = model.VesselState;

            model.Advance(0.0, 1.0);

            AssertVector(model.VesselState.Position, initial.Position, 0.0);
            AssertVector(model.VesselState.Velocity, initial.Velocity, 0.0);
        }

        [Test]
        public void AtmosphericAdvance_ProducesFiniteState()
        {
            var model = new OrbitalFlightModel(EarthMu, EarthRadius);
            model.SetCircularOrbit(100_000.0);

            model.Advance(1.0, 0.1, 1e-6, 8_000.0, 100.0);

            Assert.That(double.IsNaN(model.VesselState.Position.X), Is.False);
            Assert.That(double.IsInfinity(model.VesselState.Position.X), Is.False);
            Assert.That(double.IsNaN(model.VesselState.Velocity.X), Is.False);
            Assert.That(double.IsInfinity(model.VesselState.Velocity.X), Is.False);
        }

        private static void AssertVector(DoubleVector3 actual, DoubleVector3 expected, double tolerance)
        {
            Assert.That(actual.X, Is.EqualTo(expected.X).Within(tolerance), "X");
            Assert.That(actual.Y, Is.EqualTo(expected.Y).Within(tolerance), "Y");
            Assert.That(actual.Z, Is.EqualTo(expected.Z).Within(tolerance), "Z");
        }
    }
}
