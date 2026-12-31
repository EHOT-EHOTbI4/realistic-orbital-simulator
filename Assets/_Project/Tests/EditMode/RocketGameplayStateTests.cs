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

        [Test]
        public void Session_InertialEva_UndockFromMovingRocket_KeepsZeroRelativeVelocity()
        {
            var session = new GameplaySession();
            DoubleVector3 rocketPosition = new DoubleVector3(OrbitalGame.EarthRadius + 400_000.0, 0.0, 0.0);
            DoubleVector3 rocketVelocity = new DoubleVector3(0.0, 7_660.0, 0.0);

            Assert.That(
                session.Undock(true, rocketPosition, rocketVelocity, DoubleQuaternion.Identity),
                Is.True);

            // Инерциальные скорость и позиция астронавта совпадают с ракетой:
            // относительная скорость в момент выхода равна нулю, а смещение
            // вдоль локальной оси +X корпуса равно стартовым 4 м.
            Assert.That(session.AstronautVelocity.X, Is.EqualTo(rocketVelocity.X).Within(1e-9));
            Assert.That(session.AstronautVelocity.Y, Is.EqualTo(rocketVelocity.Y).Within(1e-9));
            Assert.That(session.AstronautVelocity.Z, Is.EqualTo(rocketVelocity.Z).Within(1e-9));
            Assert.That(session.EvaVelocity.Length, Is.EqualTo(0.0).Within(1e-9));
            Assert.That(session.EvaOffset.Length, Is.EqualTo(4.0).Within(1e-9));
            Assert.That(session.CanDock, Is.True);
        }

        [Test]
        public void Session_DockingRequiresLowRelativeSpeed()
        {
            var session = new GameplaySession();
            Assert.That(session.Undock(true), Is.True);

            // Разгоняемся ранцем, оставаясь внутри радиуса стыковки:
            // относительная скорость превышает гейт, стыковка запрещена.
            session.MoveEva(new DoubleVector3(10.0, 0.0, 0.0), 0.1);
            Assert.That(session.EvaOffset.Length,
                Is.LessThan(GameplaySession.DockingRadius));
            Assert.That(session.EvaVelocity.Length,
                Is.GreaterThan(GameplaySession.MaximumDockingRelativeSpeed));
            Assert.That(session.CanDock, Is.False);
            Assert.That(session.Dock(), Is.False);
            Assert.That(session.Mode, Is.EqualTo(GameplayMode.Eva));

            // Ранец демпфирует относительную скорость; после затухания
            // стыковка снова разрешена, пока мы внутри радиуса.
            session.MoveEva(DoubleVector3.Zero, 2.0);
            Assert.That(session.EvaVelocity.Length,
                Is.LessThanOrEqualTo(GameplaySession.MaximumDockingRelativeSpeed));
            Assert.That(session.CanDock, Is.True);
            Assert.That(session.Dock(), Is.True);
        }

        [Test]
        public void Session_InertialEva_AstronautCoastsWithRocketUnderGravity()
        {
            double radius = OrbitalGame.EarthRadius + 400_000.0;
            double circularSpeed = System.Math.Sqrt(FlightEnvironment.Earth.GravitationalParameter / radius);
            DoubleVector3 rocketPosition = new DoubleVector3(radius, 0.0, 0.0);
            DoubleVector3 rocketVelocity = new DoubleVector3(0.0, circularSpeed, 0.0);

            var session = new GameplaySession();
            Assert.That(session.Undock(true, rocketPosition, rocketVelocity, DoubleQuaternion.Identity),
                Is.True);
            DoubleVector3 startPosition = session.AstronautPosition;

            // Астронавт интегрируется собственной гравитацией 10 секунд без ранца,
            // ракета за то же время распространяется точным двухтельным агентом
            // пошагово — так же, как игровой цикл передаёт её состояние в EVA.
            OrbitalState rocketState = new OrbitalState(rocketPosition, rocketVelocity);
            for (int i = 0; i < 200; i++)
            {
                rocketState = TwoBodyPropagator.Propagate(
                    rocketState.Position, rocketState.Velocity,
                    FlightEnvironment.Earth.GravitationalParameter, 0.05);
                session.AdvanceEva(
                    FlightEnvironment.Earth, rocketState, DoubleVector3.Zero, 0.05);
            }

            // Оба тела прошли десятки километров по орбите вместе; смещение
            // осталось малым (приливная разница на 4 м за 10 с ничтожна).
            // При старой локальной модели ракета «замораживалась» бы на месте,
            // и смещение выросло бы примерно на скорость орбиты * время.
            Assert.That(
                DoubleVector3.Distance(session.AstronautPosition, startPosition),
                Is.GreaterThan(10_000.0));
            Assert.That(session.EvaOffset.Length, Is.LessThan(10.0));
            Assert.That(session.EvaVelocity.Length, Is.LessThan(0.5));
        }

        [Test]
        public void Session_JetpackAcceleration_IsAppliedInInertialFrame()
        {
            double radius = FlightEnvironment.Moon.Radius + 100_000.0;
            var session = new GameplaySession();
            Assert.That(session.Undock(
                true,
                new DoubleVector3(radius, 0.0, 0.0),
                DoubleVector3.Zero,
                DoubleQuaternion.Identity), Is.True);

            // Инерциальное ускорение ранца вдоль +Y за 1 с: скорость вдоль +Y растёт,
            // гравитация Луны тянет астронавта к центру (-X).
            var stationaryRocket = new OrbitalState(new DoubleVector3(radius, 0.0, 0.0), DoubleVector3.Zero);
            for (int i = 0; i < 20; i++)
                session.AdvanceEva(
                    FlightEnvironment.Moon, stationaryRocket, new DoubleVector3(0.0, 3.0, 0.0), 0.05);

            Assert.That(session.AstronautVelocity.Y, Is.GreaterThan(1.0));
            Assert.That(session.AstronautVelocity.Y, Is.LessThan(3.5));
            Assert.That(session.AstronautPosition.Y, Is.GreaterThan(0.5));
            Assert.That(session.AstronautVelocity.X, Is.LessThan(0.0));
        }
    }
}
