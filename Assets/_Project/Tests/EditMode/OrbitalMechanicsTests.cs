using System;
using NUnit.Framework;
using OrbitalSimulator.Core;

namespace OrbitalSimulator.Tests.EditMode
{
    public sealed class OrbitalMechanicsTests
    {
        private const double EarthMu = 3.986004418e14;
        private const double EarthRadius = 6_371_000.0;

        [Test]
        public void TwoBody_CircularOrbit_PreservesRadiusEnergyAndPeriod()
        {
            double radius = EarthRadius + 400_000.0;
            double speed = Math.Sqrt(EarthMu / radius);
            var initial = new OrbitalState(
                new DoubleVector3(radius, 0.0, 0.0),
                new DoubleVector3(0.0, speed, 0.0));
            double period = 2.0 * Math.PI * Math.Sqrt(radius * radius * radius / EarthMu);

            OrbitalState quarter = TwoBodyPropagator.Propagate(
                initial.Position, initial.Velocity, EarthMu, period * 0.25);
            OrbitalState full = TwoBodyPropagator.Propagate(
                initial.Position, initial.Velocity, EarthMu, period);

            Assert.That(quarter.Position.X, Is.EqualTo(0.0).Within(0.01));
            Assert.That(quarter.Position.Y, Is.EqualTo(radius).Within(0.01));
            Assert.That(quarter.Position.Z, Is.EqualTo(0.0).Within(0.01));
            Assert.That(quarter.Velocity.X, Is.EqualTo(-speed).Within(1e-6));
            Assert.That(full.Position.X, Is.EqualTo(radius).Within(0.01));
            Assert.That(full.Position.Y, Is.EqualTo(0.0).Within(0.01));
            Assert.That(full.SpecificEnergy(EarthMu), Is.EqualTo(initial.SpecificEnergy(EarthMu)).Within(1e-5));
        }

        [Test]
        public void TwoBody_EllipticalForwardBackward_ReturnsToInitialState()
        {
            var initial = new OrbitalState(
                new DoubleVector3(7_000_000.0, 0.0, 0.0),
                new DoubleVector3(0.0, 7_500.0, 1_000.0));

            OrbitalState forward = TwoBodyPropagator.Propagate(
                initial.Position, initial.Velocity, EarthMu, 5_000.0);
            OrbitalState backward = TwoBodyPropagator.Propagate(
                forward.Position, forward.Velocity, EarthMu, -5_000.0);

            AssertVector(backward.Position, initial.Position, 0.001);
            AssertVector(backward.Velocity, initial.Velocity, 1e-6);
        }

        [Test]
        public void TwoBody_HyperbolicState_RemainsFiniteAndReversible()
        {
            var initial = new OrbitalState(
                new DoubleVector3(7_000_000.0, 0.0, 0.0),
                new DoubleVector3(0.0, 12_000.0, 1_000.0));

            OrbitalState forward = TwoBodyPropagator.Propagate(
                initial.Position, initial.Velocity, EarthMu, 1_000.0);
            OrbitalState backward = TwoBodyPropagator.Propagate(
                forward.Position, forward.Velocity, EarthMu, -1_000.0);

            Assert.That(double.IsNaN(forward.Position.X), Is.False);
            Assert.That(double.IsInfinity(forward.Position.X), Is.False);
            AssertVector(backward.Position, initial.Position, 0.001);
            AssertVector(backward.Velocity, initial.Velocity, 1e-6);
        }

        [Test]
        public void TwoBody_Substep_EndMatchesSinglePropagation()
        {
            var initial = new OrbitalState(
                new DoubleVector3(7_000_000.0, 0.0, 0.0),
                new DoubleVector3(0.0, 7_500.0, 1_000.0));

            OrbitalState[] states = TwoBodyPropagator.Substep(
                initial.Position, initial.Velocity, EarthMu, 1_000.0, 100.0);
            OrbitalState single = TwoBodyPropagator.Propagate(
                initial.Position, initial.Velocity, EarthMu, 1_000.0);

            Assert.That(states.Length, Is.EqualTo(11));
            AssertVector(states[states.Length - 1].Position, single.Position, 0.001);
            AssertVector(states[states.Length - 1].Velocity, single.Velocity, 1e-6);
        }

        [Test]
        public void OrbitalElements_RoundTripInclinedEllipticalState()
        {
            var elements = new OrbitalElements(
                8_000_000.0, 0.2, 0.7, 1.1, -0.4, 0.9);
            DoubleVector3 position = elements.PositionAtTrueAnomaly(0.9);
            DoubleVector3 velocity = elements.VelocityAtTrueAnomaly(0.9, EarthMu);

            OrbitalElements recovered = OrbitalElements.FromState(position, velocity, EarthMu);
            DoubleVector3 recoveredPosition = recovered.PositionAtTrueAnomaly(0.9);
            DoubleVector3 recoveredVelocity = recovered.VelocityAtTrueAnomaly(0.9, EarthMu);

            Assert.That(recovered.Eccentricity, Is.EqualTo(0.2).Within(1e-9));
            Assert.That(recovered.Inclination, Is.EqualTo(0.7).Within(1e-9));
            Assert.That(recovered.RightAscension, Is.EqualTo(1.1).Within(1e-9));
            AssertVector(recoveredPosition, position, 0.001);
            AssertVector(recoveredVelocity, velocity, 1e-6);
        }

        [Test]
        public void OrbitalElements_CircularEquatorialStateHasFiniteElements()
        {
            double radius = 7_000_000.0;
            double speed = Math.Sqrt(EarthMu / radius);
            var state = new OrbitalState(
                new DoubleVector3(radius, 0.0, 0.0),
                new DoubleVector3(0.0, speed, 0.0));

            OrbitalElements elements = OrbitalElements.FromState(
                state.Position, state.Velocity, EarthMu);

            Assert.That(elements.Eccentricity, Is.LessThan(1e-9));
            Assert.That(elements.Inclination, Is.EqualTo(0.0).Within(1e-9));
            Assert.That(elements.SemiMajorAxis, Is.EqualTo(radius).Within(0.001));
        }

        [Test]
        public void Drag_ZeroDensity_DoesNotChangeVelocity()
        {
            var velocity = new DoubleVector3(1_000.0, -2_000.0, 3_000.0);
            DoubleVector3 acceleration = AtmosphericDrag.Acceleration(
                velocity, DoubleVector3.Zero, 0.0, 100.0);

            AssertVector(acceleration, DoubleVector3.Zero, 0.0);
        }

        [Test]
        public void Drag_OpposesRelativeVelocityAndScalesWithDensity()
        {
            var velocity = new DoubleVector3(7_000.0, 0.0, 0.0);
            DoubleVector3 lowDensity = AtmosphericDrag.Acceleration(
                velocity, DoubleVector3.Zero, 1.0, 100.0);
            DoubleVector3 highDensity = AtmosphericDrag.Acceleration(
                velocity, DoubleVector3.Zero, 2.0, 100.0);

            Assert.That(lowDensity.X, Is.LessThan(0.0));
            Assert.That(lowDensity.Y, Is.EqualTo(0.0).Within(1e-12));
            Assert.That(highDensity.X, Is.EqualTo(2.0 * lowDensity.X).Within(1e-9));
        }

        [Test]
        public void Drag_RK4ZeroDensityAndZeroCoefficient_MatchGravityOnlyStep()
        {
            var state = new OrbitalState(
                new DoubleVector3(EarthRadius + 400_000.0, 0.0, 0.0),
                new DoubleVector3(0.0, 7_600.0, 0.0));

            OrbitalState zeroDensity = AtmosphericDrag.StepRungeKutta4(
                state, EarthMu, DoubleVector3.Zero, DoubleVector3.Zero,
                EarthRadius, 0.0, 8_000.0, 100.0, 1.0);
            OrbitalState zeroCoefficient = AtmosphericDrag.StepRungeKutta4(
                state, EarthMu, DoubleVector3.Zero, DoubleVector3.Zero,
                EarthRadius, 1.0, 8_000.0, 0.0, 1.0);

            AssertVector(zeroDensity.Position, zeroCoefficient.Position, 1e-9);
            AssertVector(zeroDensity.Velocity, zeroCoefficient.Velocity, 1e-9);
        }

        [Test]
        public void NBody_DifferentMasses_ConserveTotalMomentum()
        {
            const double firstMass = 1.0e24;
            const double secondMass = 2.0e24;
            var integrator = new NBodyIntegrator();
            integrator.AddBody(new DoubleVector3(-1_000_000.0, 0.0, 0.0),
                new DoubleVector3(0.0, 2_000.0, 0.0), firstMass);
            integrator.AddBody(new DoubleVector3(1_000_000.0, 0.0, 0.0),
                new DoubleVector3(0.0, -1_000.0, 0.0), secondMass);

            integrator.Step(1.0);
            OrbitalState first = integrator.GetState(0);
            OrbitalState second = integrator.GetState(1);
            DoubleVector3 momentum = first.Velocity * firstMass + second.Velocity * secondMass;

            // Initial total momentum is zero. Normalize by total mass to express
            // the residual as an equivalent velocity error in metres/second.
            Assert.That(momentum.Length / (firstMass + secondMass), Is.LessThan(1e-6));
        }

        private static void AssertVector(DoubleVector3 actual, DoubleVector3 expected, double tolerance)
        {
            Assert.That(actual.X, Is.EqualTo(expected.X).Within(tolerance), "X");
            Assert.That(actual.Y, Is.EqualTo(expected.Y).Within(tolerance), "Y");
            Assert.That(actual.Z, Is.EqualTo(expected.Z).Within(tolerance), "Z");
        }
    }
}
