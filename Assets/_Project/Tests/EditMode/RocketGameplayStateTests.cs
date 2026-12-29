using NUnit.Framework;
using OrbitalSimulator.Core;

namespace OrbitalSimulator.Tests.EditMode
{
    public sealed class RocketGameplayStateTests
    {
        [Test]
        public void Rocket_ThrustConsumesFuelAndAccelerates()
        {
            var rocket = new RocketFlightState(
                new DoubleVector3(1_000.0, 0.0, 0.0),
                DoubleVector3.Zero,
                1_000.0, 100.0, 10_000.0, 300.0);
            rocket.SetThrottle(2.0);
            Assert.That(rocket.Throttle, Is.EqualTo(1.0));
            rocket.ToggleEngine();

            rocket.Advance(1.0, DoubleVector3.Zero, new DoubleVector3(1.0, 0.0, 0.0), 0.1);

            Assert.That(rocket.Velocity.X, Is.GreaterThan(0.0));
            Assert.That(rocket.Position.X, Is.GreaterThan(1_000.0));
            Assert.That(rocket.FuelKg, Is.LessThan(100.0));
        }

        [Test]
        public void Rocket_StagingShutsDownAndChangesStage()
        {
            var rocket = new RocketFlightState(
                new DoubleVector3(1_000.0, 0.0, 0.0),
                DoubleVector3.Zero,
                1_000.0, 100.0, 10_000.0, 300.0);
            rocket.SetThrottle(0.8);
            rocket.ToggleEngine();
            double initialFuel = rocket.FuelKg;
            double initialDryMass = rocket.DryMassKg;

            rocket.Stage();

            Assert.That(rocket.StagesRemaining, Is.EqualTo(1));
            Assert.That(rocket.EngineOn, Is.False);
            Assert.That(rocket.Throttle, Is.EqualTo(0.0));
            Assert.That(rocket.FuelKg, Is.LessThan(initialFuel));
            Assert.That(rocket.DryMassKg, Is.LessThan(initialDryMass));
        }

        [Test]
        public void Rocket_EmptyTankDoesNotIgnite()
        {
            var rocket = new RocketFlightState(
                new DoubleVector3(1_000.0, 0.0, 0.0),
                DoubleVector3.Zero,
                1_000.0, 0.0, 10_000.0, 300.0);

            rocket.ToggleEngine();
            rocket.Advance(1.0, DoubleVector3.Zero, new DoubleVector3(1.0, 0.0, 0.0));

            Assert.That(rocket.EngineOn, Is.False);
            Assert.That(rocket.Velocity.Length, Is.EqualTo(0.0));
        }

        [Test]
        public void Session_CockpitExteriorAndEvaTransitionsAreValid()
        {
            var session = new GameplaySession();
            Assert.That(session.Mode, Is.EqualTo(GameplayMode.RocketInterior));
            session.ToggleInteriorExterior();
            Assert.That(session.Mode, Is.EqualTo(GameplayMode.RocketExterior));
            session.ToggleInteriorExterior();
            Assert.That(session.Mode, Is.EqualTo(GameplayMode.RocketInterior));

            Assert.That(session.Undock(false), Is.False);
            Assert.That(session.Undock(true), Is.True);
            Assert.That(session.Mode, Is.EqualTo(GameplayMode.Eva));
            Assert.That(session.CanDock, Is.True);
            Assert.That(session.Dock(), Is.True);
            Assert.That(session.Mode, Is.EqualTo(GameplayMode.RocketInterior));
        }

        [Test]
        public void Session_DistantAstronautCannotDock()
        {
            var session = new GameplaySession();
            Assert.That(session.Undock(true), Is.True);

            session.MoveEva(new DoubleVector3(100.0, 0.0, 0.0), 1.0);

            Assert.That(session.EvaOffset.Length, Is.GreaterThan(GameplaySession.DockingRadius));
            Assert.That(session.Dock(), Is.False);
            Assert.That(session.Mode, Is.EqualTo(GameplayMode.Eva));
            Assert.That(session.EvaVelocity.Length, Is.LessThanOrEqualTo(GameplaySession.MaximumEvaSpeed));
        }
    }
}
