using System;
using NUnit.Framework;
using OrbitalSimulator.Core;

namespace OrbitalSimulator.Tests.EditMode
{
    public sealed class PhysicsFoundationTests
    {
        [Test]
        public void FlightEnvironment_EarthSurfaceGravityAndReferenceDensity()
        {
            FlightEnvironment earth = FlightEnvironment.Earth;

            Assert.That(earth.SurfaceGravity, Is.EqualTo(9.8203).Within(0.01));
            Assert.That(earth.DensityAt(new DoubleVector3(earth.Radius, 0.0, 0.0)),
                Is.EqualTo(1.225).Within(1e-9));
            Assert.That(earth.DensityAt(new DoubleVector3(earth.Radius * 2.0, 0.0, 0.0)),
                Is.EqualTo(0.0));
        }

        [Test]
        public void FlightEnvironment_DensityDecaysExponentiallyWithScaleHeight()
        {
            FlightEnvironment earth = FlightEnvironment.Earth;
            double atSeaLevel = earth.DensityAt(new DoubleVector3(earth.Radius, 0.0, 0.0));
            double atOneScaleHeight = earth.DensityAt(
                new DoubleVector3(earth.Radius + earth.ScaleHeight, 0.0, 0.0));

            Assert.That(atOneScaleHeight, Is.EqualTo(atSeaLevel / Math.E).Within(1e-9));
        }

        [Test]
        public void FlightEnvironment_GravityFollowsInverseSquareLaw()
        {
            FlightEnvironment earth = FlightEnvironment.Earth;
            double surface = earth.GravityAcceleration(
                new DoubleVector3(earth.Radius, 0.0, 0.0)).Length;
            double doubleRadius = earth.GravityAcceleration(
                new DoubleVector3(earth.Radius * 2.0, 0.0, 0.0)).Length;

            Assert.That(doubleRadius, Is.EqualTo(surface * 0.25).Within(1e-9));
        }

        [Test]
        public void FlightEnvironment_AtmosphereCoRotatesWithBody()
        {
            FlightEnvironment earth = FlightEnvironment.Earth;
            // Ось вращения — +Y: на экваторе (+X) атмосфера идёт в -Z,
            // а на полюсе спавна (+Y) неподвижна.
            DoubleVector3 equatorVelocity = earth.AtmosphereVelocity(
                new DoubleVector3(earth.Radius, 0.0, 0.0));

            Assert.That(equatorVelocity.X, Is.EqualTo(0.0).Within(1e-9));
            Assert.That(equatorVelocity.Y, Is.EqualTo(0.0).Within(1e-9));
            Assert.That(equatorVelocity.Z,
                Is.EqualTo(-earth.RotationRate * earth.Radius).Within(1e-6));

            DoubleVector3 poleVelocity = earth.AtmosphereVelocity(
                new DoubleVector3(0.0, earth.Radius, 0.0));

            Assert.That(poleVelocity.Length, Is.EqualTo(0.0).Within(1e-9));
        }

        [Test]
        public void Rocket_Rk4EnvironmentAdvance_ConsumesFuelAndMatchesDeltaV()
        {
            FlightEnvironment moon = FlightEnvironment.Moon;
            var rocket = new RocketFlightState(
                new DoubleVector3(moon.Radius + 100.0, 0.0, 0.0),
                DoubleVector3.Zero,
                1_000.0, 500.0, 10_000.0, 300.0);
            double initialDeltaV = rocket.DeltaVRemaining;
            rocket.SetThrottle(1.0);
            rocket.ToggleEngine();

            // Thrust tangentially (+Y) so central gravity (-X) does not affect
            // the measured delta-v component.
            rocket.Advance(1.0, moon, new DoubleVector3(0.0, 1.0, 0.0), 0.0, 0.05);

            double expectedBurnDeltaV = 300.0 * RocketFlightState.StandardGravity *
                Math.Log(1_500.0 / rocket.TotalMassKg);
            Assert.That(rocket.FuelKg, Is.LessThan(500.0));
            Assert.That(rocket.DeltaVRemaining, Is.LessThan(initialDeltaV));
            Assert.That(rocket.Velocity.Y, Is.EqualTo(expectedBurnDeltaV).Within(0.02));
        }

        [Test]
        public void Rocket_AtmosphericDrag_SlowsHighAltitudeCoast()
        {
            FlightEnvironment earth = FlightEnvironment.Earth;
            var position = new DoubleVector3(earth.Radius + 10_000.0, 0.0, 0.0);
            var velocity = new DoubleVector3(0.0, 2_000.0, 0.0);
            var dragRocket = new RocketFlightState(position, velocity, 10_000.0, 0.0, 1.0, 300.0, 1, 0.0005);
            var vacuumRocket = new RocketFlightState(position, velocity, 10_000.0, 0.0, 1.0, 300.0, 1, 0.0);

            dragRocket.Advance(5.0, earth, DoubleVector3.Zero, dragRocket.BallisticCoefficient, 0.05);
            vacuumRocket.Advance(5.0, earth, DoubleVector3.Zero, 0.0, 0.05);

            Assert.That(dragRocket.Velocity.Length, Is.LessThan(vacuumRocket.Velocity.Length));
        }

        [Test]
        public void Rocket_RotatingAtmosphere_DragsStationaryVesselPrograde()
        {
            FlightEnvironment earth = FlightEnvironment.Earth;
            var rocket = new RocketFlightState(
                new DoubleVector3(earth.Radius + 500.0, 0.0, 0.0),
                DoubleVector3.Zero,
                10_000.0, 0.0, 1.0, 300.0, 1, 0.00025);

            rocket.Advance(1.0, earth, DoubleVector3.Zero, rocket.BallisticCoefficient, 0.05);

            // Ось вращения +Y: в точке экватора (+X) атмосфера несётся в -Z.
            Assert.That(rocket.Velocity.Z, Is.LessThan(0.0));
        }

        [Test]
        public void OrbitalElements_ApogeePerigeeAndHyperbolicPeriod()
        {
            var elliptical = new OrbitalElements(8_000_000.0, 0.25, 0.0, 0.0, 0.0, 0.0);
            Assert.That(elliptical.ApoapsisRadius, Is.EqualTo(10_000_000.0).Within(1e-6));
            Assert.That(elliptical.PeriapsisRadius, Is.EqualTo(6_000_000.0).Within(1e-6));
            Assert.That(elliptical.ApoapsisAltitude(6_371_000.0),
                Is.EqualTo(3_629_000.0).Within(1e-6));

            var hyperbolic = new OrbitalElements(-8_000_000.0, 1.5, 0.0, 0.0, 0.0, 0.0);
            Assert.That(double.IsPositiveInfinity(hyperbolic.OrbitalPeriod(FlightEnvironment.Earth.GravitationalParameter)),
                Is.True);
            Assert.That(double.IsPositiveInfinity(hyperbolic.ApoapsisRadius), Is.True);
        }

        [Test]
        public void TrajectoryPrediction_SamplesMatchExactTwoBodyPropagation()
        {
            const double mu = 3.986004418e14;
            var initial = new OrbitalState(
                new DoubleVector3(7_000_000.0, 0.0, 0.0),
                new DoubleVector3(0.0, 7_500.0, 1_000.0));

            TrajectorySample[] samples = TrajectoryPrediction.Sample(initial, mu, 600.0, 7);
            OrbitalState expected = TwoBodyPropagator.Propagate(
                initial.Position, initial.Velocity, mu, 600.0);

            Assert.That(samples.Length, Is.EqualTo(7));
            Assert.That(samples[0].Time, Is.EqualTo(0.0));
            AssertVector(samples[0].Position, initial.Position, 0.0);
            AssertVector(samples[6].Position, expected.Position, 0.001);
            AssertVector(samples[6].Velocity, expected.Velocity, 1e-6);
        }

        [Test]
        public void TimeController_SubstepBudget_IsBoundedForHighWarp()
        {
            int steps = TimeController.SubstepsFor(10_000.0, 0.05);

            Assert.That(steps, Is.EqualTo(TimeController.MaximumSubstepsPerFrame));
            Assert.That(TimeController.SubstepsFor(0.01, 0.05), Is.EqualTo(1));
        }

        private static void AssertVector(DoubleVector3 actual, DoubleVector3 expected, double tolerance)
        {
            Assert.That(actual.X, Is.EqualTo(expected.X).Within(tolerance), "X");
            Assert.That(actual.Y, Is.EqualTo(expected.Y).Within(tolerance), "Y");
            Assert.That(actual.Z, Is.EqualTo(expected.Z).Within(tolerance), "Z");
        }
    }
}
