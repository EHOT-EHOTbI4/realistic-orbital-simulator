using System;
using NUnit.Framework;
using OrbitalSimulator.Core;

namespace OrbitalSimulator.Tests.EditMode
{
    public sealed class AttitudeAndAssemblyTests
    {
        private const double EarthMu = 3.986004418e14;
        private const double EarthRadius = 6_371_000.0;

        [Test]
        public void DoubleQuaternion_RotateAndUnrotate_AreInverses()
        {
            var q = DoubleQuaternion.FromAxisAngle(new DoubleVector3(0.0, 1.0, 0.0), 1.1) *
                    DoubleQuaternion.FromAxisAngle(new DoubleVector3(1.0, 0.0, 0.0), 0.4);
            var v = new DoubleVector3(3.0, -2.0, 5.0);

            DoubleVector3 rotated = q.Rotate(v);
            DoubleVector3 back = q.Unrotate(rotated);

            AssertVector(back, v, 1e-12);
            Assert.That(rotated.Length, Is.EqualTo(v.Length).Within(1e-12));
        }

        [Test]
        public void DoubleQuaternion_RotationVectorTo_ConvergesToTarget()
        {
            var from = DoubleQuaternion.Identity;
            var target = DoubleQuaternion.FromAxisAngle(
                new DoubleVector3(0.0, 0.0, 1.0), 0.7);

            DoubleVector3 error = from.RotationVectorTo(target);

            Assert.That(error.Length, Is.EqualTo(0.7).Within(1e-10));
            Assert.That(error.Z, Is.EqualTo(0.7).Within(1e-10));
            Assert.That(from.AngleTo(target), Is.EqualTo(0.7).Within(1e-10));
        }

        [Test]
        public void DoubleQuaternion_LookRotation_AlignsForwardAxis()
        {
            var forward = new DoubleVector3(1.0, 2.0, -1.0).Normalized;
            var up = new DoubleVector3(0.0, 0.0, 1.0);
            var q = DoubleQuaternion.LookRotation(forward, up);

            AssertVector(q.Rotate(new DoubleVector3(0.0, 1.0, 0.0)), forward, 1e-12);
            DoubleVector3 rotatedUp = q.Rotate(new DoubleVector3(0.0, 0.0, 1.0));
            Assert.That(DoubleVector3.Dot(rotatedUp, forward), Is.EqualTo(0.0).Within(1e-12));
        }

        [Test]
        public void Attitude_ConstantTorque_ProducesExpectedAngularAcceleration()
        {
            var inertia = new DoubleVector3(1000.0, 2000.0, 3000.0);
            var attitude = new RocketAttitudeState(DoubleQuaternion.Identity, DoubleVector3.Zero, inertia);
            var torque = new DoubleVector3(0.0, 0.0, 6000.0);

            attitude.Advance(1.0, (w, q) => torque, 0.01);

            Assert.That(attitude.AngularVelocity.Z, Is.EqualTo(2.0).Within(1e-9));
            Assert.That(attitude.AngularVelocity.X, Is.EqualTo(0.0).Within(1e-9));
            // For constant angular acceleration alpha = 2 rad/s^2, theta = 0.5 * alpha * t^2 = 1 rad.
            Assert.That(attitude.Orientation.AngleTo(DoubleQuaternion.Identity),
                Is.EqualTo(1.0).Within(0.02));
        }

        [Test]
        public void Attitude_TorqueFreeGyroscopicMotion_ConservesAngularMomentumMagnitude()
        {
            var inertia = new DoubleVector3(1000.0, 1500.0, 2000.0);
            var omega0 = new DoubleVector3(0.3, 0.7, 0.2);
            var attitude = new RocketAttitudeState(DoubleQuaternion.Identity, omega0, inertia);

            attitude.Advance(20.0, (w, q) => DoubleVector3.Zero, 0.02);

            DoubleVector3 h0 = new DoubleVector3(
                inertia.X * omega0.X, inertia.Y * omega0.Y, inertia.Z * omega0.Z);
            DoubleVector3 h1 = new DoubleVector3(
                inertia.X * attitude.AngularVelocity.X,
                inertia.Y * attitude.AngularVelocity.Y,
                inertia.Z * attitude.AngularVelocity.Z);
            Assert.That(h1.Length, Is.EqualTo(h0.Length).Within(0.02));
        }

        [Test]
        public void Attitude_ControllerPitchCommand_RotatesAroundBodyZ()
        {
            var assembly = RocketAssembly.CreateStarterVehicle();
            var controls = new AttitudeControls { Pitch = 1.0 };
            RocketAttitudeController controller = assembly.AttitudeController;
            controller.RcsTorqueNm = 20_000.0;
            controller.ReactionWheelTorqueNm = 0.0;
            controller.AngularDamping = 0.0;

            assembly.Attitude.Advance(1.0,
                (w, q) => controller.ComputeTorque(controls, assembly.Attitude, null, 0.0), 0.01);

            Assert.That(assembly.Attitude.AngularVelocity.Z, Is.GreaterThan(0.0));
            Assert.That(assembly.Attitude.AngularVelocity.X, Is.EqualTo(0.0).Within(1e-9));
        }

        [Test]
        public void SAS_Prograde_AlignsForwardAxisWithVelocity()
        {
            var assembly = RocketAssembly.CreateStarterVehicle();
            assembly.Sas.SetMode(SASMode.Prograde);
            DoubleVector3 position = new DoubleVector3(EarthRadius + 400_000.0, 0.0, 0.0);
            DoubleVector3 velocity = new DoubleVector3(0.0, 7_600.0, 500.0);

            for (int i = 0; i < 400; i++)
            {
                DoubleVector3 torque = assembly.Sas.ComputeTorque(
                    assembly.Attitude, position, velocity, EarthMu);
                assembly.Attitude.Advance(0.05, (w, q) => torque, 0.05);
            }

            DoubleVector3 forward = assembly.Attitude.Forward;
            double alignment = DoubleVector3.Dot(forward, velocity.Normalized);
            Assert.That(alignment, Is.GreaterThan(0.995));
        }

        [Test]
        public void SAS_AllModes_ProduceFinitePhysicalTorque()
        {
            var assembly = RocketAssembly.CreateStarterVehicle();
            DoubleVector3 position = new DoubleVector3(EarthRadius + 400_000.0, 0.0, 0.0);
            DoubleVector3 velocity = new DoubleVector3(0.0, 7_600.0, 500.0);
            foreach (SASMode mode in Enum.GetValues(typeof(SASMode)))
            {
                assembly.Sas.SetMode(mode);
                DoubleVector3 torque = assembly.Sas.ComputeTorque(
                    assembly.Attitude, position, velocity, EarthMu);
                Assert.That(double.IsNaN(torque.X) || double.IsInfinity(torque.X), Is.False, mode.ToString());
                Assert.That(torque.Length, Is.LessThanOrEqualTo(assembly.Sas.MaximumTorqueNm + 1e-6), mode.ToString());
            }
        }

        [Test]
        public void Engine_GimbalDeflection_CreatesTorqueAboutCentreOfMass()
        {
            var engine = new EngineModel(
                "Gimbal Engine", EngineType.Liquid, 500_000.0, 300.0, 500.0, 0.0,
                10.0, new DoubleVector3(0.0, -10.0, 0.0));
            AssertVector(engine.LocalThrustDirection(), new DoubleVector3(0.0, 1.0, 0.0), 1e-12);

            engine.SetGimbal(0.1, 0.0);
            DoubleVector3 direction = engine.LocalThrustDirection();
            Assert.That(direction.X, Is.GreaterThan(0.0));
            // Physical torque on the vehicle about its centre of mass: tau = r x F.
            DoubleVector3 torque = DoubleVector3.Cross(
                engine.PositionLocal, direction * engine.MaxThrustN);
            Assert.That(torque.Z, Is.GreaterThan(0.0));
        }

        [Test]
        public void Assembly_MassCentreOfMassAndInertia_MatchAnalyticalValues()
        {
            var assembly = new RocketAssembly();
            assembly.AddPart(new RocketPart("Lower", RocketPartType.FuelTank, 1_000.0, 0.0,
                RocketAssembly.CoreNode, new DoubleVector3(0.0, -1.0, 0.0), sizeMeters: new DoubleVector3(2.0, 2.0, 2.0)));
            assembly.AddPart(new RocketPart("Upper", RocketPartType.Payload, 3_000.0, 0.0,
                RocketAssembly.CoreNode, new DoubleVector3(0.0, 3.0, 0.0), sizeMeters: new DoubleVector3(2.0, 2.0, 2.0)));

            Assert.That(assembly.TotalMassKg, Is.EqualTo(4_000.0).Within(1e-9));
            Assert.That(assembly.CentreOfMassLocal.Y, Is.EqualTo(2.0).Within(1e-9));

            // Each 2x2x2 m part about its own centre: m*(2^2+2^2)/12 = (2/3)m.
            // Parallel-axis about the assembly CoM adds m*d^2 (d along Y feeds Ixx).
            // Lower: (2/3)*1000 + 1000*(3^2) = 9666.67; Upper: (2/3)*3000 + 3000*(1^2) = 5000.
            double expectedIxx = 8_000.0 / 3.0 + 9_000.0 + 3_000.0;
            Assert.That(assembly.PrincipalInertia.X, Is.EqualTo(expectedIxx).Within(1e-6));
            Assert.That(assembly.ValidateConnections(), Is.True);
        }

        [Test]
        public void Assembly_ThrustConsumesPropellantAndMatchesRocketEquation()
        {
            var assembly = RocketAssembly.CreateStarterVehicle();
            double dry = assembly.DryMassKg;
            double fuel = assembly.TotalPropellantKg;
            double expectedDeltaV = assembly.DeltaVRemaining;

            assembly.SetEngineCommands(true, 1.0);
            for (int i = 0; i < 20; i++)
            {
                assembly.UpdateEngineResponse(0.05);
                assembly.AdvancePropellant(0.05);
            }

            Assert.That(assembly.TotalPropellantKg, Is.LessThan(fuel));
            Assert.That(assembly.DeltaVRemaining, Is.LessThan(expectedDeltaV));
            Assert.That(assembly.CurrentAvailableThrustN, Is.GreaterThan(0.0));
            Assert.That(assembly.DryMassKg, Is.EqualTo(dry).Within(1e-9));
            Assert.That(assembly.TotalMassKg, Is.LessThan(dry + fuel));
        }

        [Test]
        public void CoupledFlight_ThrustAlongAttitude_ChangesVelocityInThatDirection()
        {
            var assembly = RocketAssembly.CreateStarterVehicle(
                DoubleQuaternion.LookRotation(
                    new DoubleVector3(1.0, 0.0, 0.0), new DoubleVector3(0.0, 0.0, 1.0)));
            // Start above the atmosphere (cutoff 140 km) so co-rotating-air
            // drag cannot add a lateral velocity component to this
            // pure-direction check.
            var rocket = new RocketFlightState(
                new DoubleVector3(EarthRadius + 400_000.0, 0.0, 0.0),
                DoubleVector3.Zero,
                assembly.DryMassKg, assembly.TotalPropellantKg,
                900_000.0, 300.0, 2, assembly.BallisticCoefficient)
            {
                Assembly = assembly
            };
            rocket.SetThrottle(1.0);
            rocket.ToggleEngine();

            for (int i = 0; i < 40; i++) rocket.AdvanceCoupled(FlightEnvironment.Earth, 0.05);

            Assert.That(rocket.Velocity.Length, Is.GreaterThan(10.0));
            Assert.That(rocket.Velocity.X, Is.GreaterThan(0.0));
            Assert.That(rocket.Velocity.Y, Is.EqualTo(0.0).Within(1e-6));
            Assert.That(rocket.Velocity.Z, Is.EqualTo(0.0).Within(1e-6));
            Assert.That(rocket.FuelKg, Is.LessThan(assembly.DryMassKg + 12_000.0));
        }

        [Test]
        public void RocketWithoutThrust_RestsOnSurfaceByAssemblyExtents()
        {
            // Стартовая сборка вертикально: ось +Y по радиусу наружу.
            // Нижняя точка — сопло бустера на -18,25 м от начала сборки,
            // поэтому центр масс в покое ~18,25 м над поверхностью, а
            // радиальная скорость погашена контактом. Спавн — у полюса:
            // атмосфера со-вращается с Землёй, и на экваторе её drag
            // разгонял бы покоящуюся ракету на восток вместо покоя.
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

            // 30 секунд свободного падения с высоты 100 м без тяги.
            for (int i = 0; i < 600; i++) rocket.AdvanceCoupled(FlightEnvironment.Earth, 0.05);

            double altitude = rocket.Position.Length - EarthRadius;
            Assert.That(altitude, Is.GreaterThan(17.0));
            Assert.That(altitude, Is.LessThan(19.5));
            DoubleVector3 radial = rocket.Position / rocket.Position.Length;
            double radialSpeed = DoubleVector3.Dot(rocket.Velocity, radial);
            Assert.That(radialSpeed, Is.EqualTo(0.0).Within(0.5));
            Assert.That(rocket.Velocity.Length, Is.LessThan(0.5));
        }

        [Test]
        public void Separation_PreservesPositionAndConservesLinearMomentum()
        {
            var assembly = RocketAssembly.CreateStarterVehicle(
                DoubleQuaternion.LookRotation(
                    new DoubleVector3(1.0, 0.0, 0.0), new DoubleVector3(0.0, 0.0, 1.0)));
            var rocket = new RocketFlightState(
                new DoubleVector3(EarthRadius + 100_000.0, 0.0, 0.0),
                new DoubleVector3(0.0, 2_000.0, 0.0),
                assembly.DryMassKg, assembly.TotalPropellantKg,
                900_000.0, 300.0, 2, assembly.BallisticCoefficient)
            {
                Assembly = assembly
            };
            double totalMassBefore = rocket.TotalMassKg;
            DoubleVector3 momentumBefore = rocket.Velocity * totalMassBefore;

            var controller = new StageSeparationController();
            SeparatedStage stage = controller.Separate(rocket, new DoubleVector3(20_000.0, 0.0, 0.0), 0.5);

            Assert.That(stage, Is.Not.Null);
            AssertVector(stage.Position, rocket.Position, 0.0);
            Assert.That(rocket.TotalMassKg + stage.Assembly.TotalMassKg,
                Is.EqualTo(totalMassBefore).Within(1e-6));
            DoubleVector3 momentumAfter = rocket.Velocity * rocket.TotalMassKg +
                                         stage.Velocity * stage.Assembly.TotalMassKg;
            AssertVector(momentumAfter, momentumBefore, 1e-4);
            Assert.That(rocket.Assembly.HasDetachableStage, Is.True);
            Assert.That(stage.Assembly.HasDetachableStage, Is.False);
        }

        [Test]
        public void Assembly_OnlyLowestStageEnginesBurn_UntilSeparation()
        {
            var assembly = RocketAssembly.CreateStarterVehicle(
                DoubleQuaternion.LookRotation(
                    new DoubleVector3(1.0, 0.0, 0.0), new DoubleVector3(0.0, 0.0, 1.0)));

            EngineModel boosterEngine = null;
            EngineModel upperEngine = null;
            RocketPart boosterTank = null;
            RocketPart upperTank = null;
            foreach (RocketPart part in assembly.Parts)
            {
                if (part.Name == "Booster Engine") boosterEngine = part.Engine;
                if (part.Name == "Vacuum Engine") upperEngine = part.Engine;
                if (part.Name == "Booster Tank") boosterTank = part;
                if (part.Name == "Upper Tank") upperTank = part;
            }
            Assert.That(boosterEngine, Is.Not.Null);
            Assert.That(upperEngine, Is.Not.Null);

            // До отделения горит только бустер: верхняя ступень закрыта нижней,
            // а предполётная тяга не учитывает двигатели верхних ступеней.
            Assert.That(assembly.ActiveStageNode, Is.EqualTo(0));
            assembly.SetEngineCommands(true, 1.0);
            Assert.That(boosterEngine.IsIgnited, Is.True);
            Assert.That(upperEngine.IsIgnited, Is.False);
            Assert.That(assembly.MaxThrustCapabilityN, Is.EqualTo(900_000.0).Within(1e-6));
            Assert.That(assembly.GimballedEngine, Is.SameAs(boosterEngine));

            assembly.UpdateEngineResponse(0.05);
            assembly.AdvancePropellant(0.05);
            Assert.That(boosterTank.PropellantKg, Is.LessThan(9_000.0));
            Assert.That(upperTank.PropellantKg, Is.EqualTo(3_000.0).Within(1e-9));

            // После отделения активной становится верхняя ступень, а её карданный
            // двигатель переизбирается вместо отброшенного бустерного.
            RocketAssembly jettisoned = assembly.SeparateStage(DoubleVector3.Zero);
            Assert.That(jettisoned, Is.Not.Null);
            Assert.That(assembly.ActiveStageNode, Is.EqualTo(1));
            assembly.SetEngineCommands(true, 1.0);
            Assert.That(upperEngine.IsIgnited, Is.True);
            Assert.That(assembly.MaxThrustCapabilityN, Is.EqualTo(220_000.0).Within(1e-6));
            Assert.That(assembly.GimballedEngine, Is.SameAs(upperEngine));
        }

        [Test]
        public void ManeuverPlanner_ProgradeBurn_RaisesApoapsisAndMatchesPropagatedState()
        {
            double radius = EarthRadius + 400_000.0;
            double circularSpeed = Math.Sqrt(EarthMu / radius);
            var initial = new OrbitalState(
                new DoubleVector3(radius, 0.0, 0.0),
                new DoubleVector3(0.0, circularSpeed, 0.0));
            var planner = new ManeuverPlanner();
            planner.AddNode(new ManeuverNode(0.0, 100.0, 0.0, 0.0));

            OrbitalElements before = OrbitalElements.FromState(
                initial.Position, initial.Velocity, EarthMu);
            OrbitalElements predicted = planner.PredictedElements(initial, EarthMu);
            OrbitalState after = planner.StateAfterAllNodes(initial, EarthMu);
            OrbitalState propagated = TwoBodyPropagator.Propagate(
                after.Position, after.Velocity, EarthMu, 300.0);
            OrbitalState expected = TwoBodyPropagator.Propagate(
                initial.Position, new DoubleVector3(0.0, circularSpeed + 100.0, 0.0), EarthMu, 300.0);

            AssertVector(after.Velocity, new DoubleVector3(0.0, circularSpeed + 100.0, 0.0), 1e-6);
            Assert.That(predicted.ApoapsisRadius, Is.GreaterThan(before.ApoapsisRadius));
            AssertVector(propagated.Position, expected.Position, 0.01);
        }

        [Test]
        public void ManeuverPlanner_MultipleNodes_ComposeSequentially()
        {
            double radius = EarthRadius + 400_000.0;
            double circularSpeed = Math.Sqrt(EarthMu / radius);
            var initial = new OrbitalState(
                new DoubleVector3(radius, 0.0, 0.0),
                new DoubleVector3(0.0, circularSpeed, 0.0));
            var planner = new ManeuverPlanner();
            planner.AddNode(new ManeuverNode(600.0, 50.0, 0.0, 0.0));
            planner.AddNode(new ManeuverNode(1200.0, 0.0, 30.0, 0.0));

            Assert.That(planner.Nodes.Count, Is.EqualTo(2));
            Assert.That(planner.TotalDeltaVMagnitude, Is.EqualTo(80.0).Within(1e-9));
            OrbitalState after = planner.StateAfterAllNodes(initial, EarthMu);
            Assert.That(double.IsNaN(after.Position.X), Is.False);
            Assert.That(DoubleVector3.Dot(after.SpecificAngularMomentum(),
                new DoubleVector3(0.0, 0.0, 1.0)), Is.GreaterThan(0.0));
        }

        [Test]
        public void ManeuverExecution_CompletesPlannedDeltaVWithRealThrustAndFuel()
        {
            RocketAssembly assembly = CreateManeuverTestVehicle(1_000.0, out RocketFlightState rocket);
            var planner = new ManeuverPlanner();
            planner.AddNode(new ManeuverNode(0.0, 30.0, 0.0, 0.0));
            var executor = new ManeuverExecutor(planner);
            executor.Reset(new OrbitalState(rocket.Position, rocket.Velocity), EarthMu);

            double dryMass = assembly.DryMassKg;
            double initialMass = assembly.TotalMassKg;

            for (int i = 0; i < 4000 && executor.CompletedNodeCount == 0; i++)
                StepManeuverOnce(executor, rocket, 0.05);
            // Let the post-completion shutdown propagate through one step.
            StepManeuverOnce(executor, rocket, 0.05);

            Assert.That(executor.CompletedNodeCount, Is.EqualTo(1));
            Assert.That(executor.FailedNodeCount, Is.EqualTo(0));
            Assert.That(executor.Status, Is.EqualTo(ManeuverExecutionStatus.Completed));
            Assert.That(executor.RemainingDeltaV, Is.LessThan(0.5));
            // Only thrust delta-v counts: gravity during the burn must not leak
            // into the applied total (prograde burn at this geometry is +Y).
            Assert.That(executor.TotalAppliedDeltaV.Y, Is.EqualTo(30.0).Within(1.0));
            Assert.That(Math.Abs(executor.TotalAppliedDeltaV.X), Is.LessThan(1.0));
            Assert.That(Math.Abs(executor.TotalAppliedDeltaV.Z), Is.LessThan(1.0));
            // Fuel consumption must match the rocket equation for 30 m/s.
            double expectedFuel = initialMass * Math.Exp(-30.0 / (300.0 * RocketFlightState.StandardGravity)) - dryMass;
            Assert.That(assembly.TotalPropellantKg, Is.EqualTo(expectedFuel).Within(5.0));
            Assert.That(assembly.AnyEngineIgnited, Is.False);
        }

        [Test]
        public void ManeuverExecution_FuelShortageMidBurn_FailsWithUndeliveredDeltaV()
        {
            RocketAssembly assembly = CreateManeuverTestVehicle(1_000.0, out RocketFlightState rocket);
            var planner = new ManeuverPlanner();
            planner.AddNode(new ManeuverNode(0.0, 30.0, 0.0, 0.0));
            var executor = new ManeuverExecutor(planner);
            executor.Reset(new OrbitalState(rocket.Position, rocket.Velocity), EarthMu);

            // Start the burn, then drain the tanks externally (as a leak or a
            // long manual burn would) before the node can complete.
            for (int i = 0; i < 5; i++)
                StepManeuverOnce(executor, rocket, 0.05);
            Assert.That(executor.Status, Is.EqualTo(ManeuverExecutionStatus.Burning));
            Assert.That(executor.TotalAppliedDeltaV.Length, Is.GreaterThan(0.0));
            Assert.That(executor.TotalAppliedDeltaV.Length, Is.LessThan(10.0));

            assembly.SetEngineCommands(true, 1.0);
            assembly.UpdateEngineResponse(1.0);
            int guard = 0;
            while (assembly.TotalPropellantKg > 0.0 && guard++ < 1000)
                assembly.AdvancePropellant(10.0);
            Assert.That(assembly.TotalPropellantKg, Is.EqualTo(0.0).Within(1e-6));

            executor.Update(
                new OrbitalState(rocket.Position, rocket.Velocity),
                rocket, FlightEnvironment.Earth, 0.05,
                out bool ignited, out _);

            Assert.That(ignited, Is.False);
            Assert.That(executor.Status, Is.EqualTo(ManeuverExecutionStatus.Failed));
            Assert.That(executor.LastFailureReason, Is.EqualTo(ManeuverFailureReason.InsufficientPropellant));
            Assert.That(executor.FailedNodeCount, Is.EqualTo(1));
            Assert.That(executor.CompletedNodeCount, Is.EqualTo(0));
            Assert.That(executor.RemainingDeltaV, Is.GreaterThan(10.0));
        }

        [Test]
        public void ManeuverExecution_UnreachableDeltaV_FailsPreflightWithoutBurningFuel()
        {
            RocketAssembly assembly = CreateManeuverTestVehicle(1_000.0, out RocketFlightState rocket);
            Assert.That(assembly.DeltaVRemaining, Is.LessThan(20_000.0));

            var planner = new ManeuverPlanner();
            planner.AddNode(new ManeuverNode(0.0, 20_000.0, 0.0, 0.0));
            var executor = new ManeuverExecutor(planner);
            executor.Reset(new OrbitalState(rocket.Position, rocket.Velocity), EarthMu);

            executor.Update(
                new OrbitalState(rocket.Position, rocket.Velocity),
                rocket, FlightEnvironment.Earth, 0.05,
                out bool ignited, out _);

            Assert.That(ignited, Is.False);
            Assert.That(executor.IsExecuting, Is.False);
            Assert.That(executor.Status, Is.EqualTo(ManeuverExecutionStatus.Failed));
            Assert.That(executor.LastFailureReason, Is.EqualTo(ManeuverFailureReason.UnreachableDeltaV));
            Assert.That(executor.FailedNodeCount, Is.EqualTo(1));
            Assert.That(executor.CompletedNodeCount, Is.EqualTo(0));
            Assert.That(executor.RemainingDeltaV, Is.EqualTo(20_000.0).Within(1e-6));
            Assert.That(executor.TotalAppliedDeltaV.Length, Is.EqualTo(0.0).Within(1e-9));
            Assert.That(assembly.TotalPropellantKg, Is.EqualTo(1_000.0).Within(1e-6));
        }

        private static RocketAssembly CreateManeuverTestVehicle(double propellantKg, out RocketFlightState rocket)
        {
            // Circular orbit at 400 km, nose (local +Y) already prograde.
            DoubleQuaternion orientation = DoubleQuaternion.LookRotation(
                new DoubleVector3(0.0, 1.0, 0.0), new DoubleVector3(1.0, 0.0, 0.0));
            var assembly = new RocketAssembly(orientation);
            assembly.AddPart(new RocketPart("Command", RocketPartType.CommandModule, 100.0, 0.0,
                RocketAssembly.CoreNode, new DoubleVector3(0.0, 2.0, 0.0),
                sizeMeters: new DoubleVector3(1.0, 1.0, 1.0)));
            assembly.AddPart(new RocketPart("Tank", RocketPartType.FuelTank, 50.0, propellantKg,
                RocketAssembly.CoreNode, new DoubleVector3(0.0, 0.0, 0.0),
                sizeMeters: new DoubleVector3(1.0, 2.0, 1.0)));
            var engine = new EngineModel("Test Engine", EngineType.Liquid,
                20_000.0, 300.0, 50.0, propellantKg, 0.0, new DoubleVector3(0.0, -1.0, 0.0), 0.0, 10.0);
            assembly.AddPart(new RocketPart("Engine", RocketPartType.LiquidEngine, 50.0, 0.0,
                RocketAssembly.CoreNode, new DoubleVector3(0.0, -1.0, 0.0),
                engine: engine, sizeMeters: new DoubleVector3(1.0, 1.0, 1.0)));

            double radius = EarthRadius + 400_000.0;
            double circularSpeed = Math.Sqrt(EarthMu / radius);
            rocket = new RocketFlightState(
                new DoubleVector3(radius, 0.0, 0.0),
                new DoubleVector3(0.0, circularSpeed, 0.0),
                assembly.DryMassKg, assembly.TotalPropellantKg,
                20_000.0, 300.0, 1, 0.0)
            {
                Assembly = assembly
            };
            rocket.Sas = assembly.Sas;
            return assembly;
        }

        // Mirrors the RocketGameplay.AdvanceRocket maneuver loop for one
        // substep: ask the executor, apply its engine command, integrate the
        // coupled physics, then record only the thrust delta-v.
        private static void StepManeuverOnce(ManeuverExecutor executor, RocketFlightState rocket, double step)
        {
            executor.Update(
                new OrbitalState(rocket.Position, rocket.Velocity),
                rocket, FlightEnvironment.Earth, step,
                out bool ignited, out double throttle);
            rocket.SetThrottle(throttle);
            if (ignited)
            {
                if (!rocket.EngineOn) rocket.ToggleEngine();
                else rocket.Assembly.SetEngineCommands(true, throttle);
            }
            else if (rocket.EngineOn)
            {
                rocket.Shutdown();
            }
            rocket.AdvanceCoupled(FlightEnvironment.Earth, step);
            executor.RecordAppliedDeltaV(rocket.LastThrustDeltaV);
            executor.AdvanceClock(step);
        }

        [Test]
        public void Assembly_TwoEnginesOneTank_TotalConsumptionMatchesCombinedMassFlow()
        {
            RocketAssembly assembly = CreateTwoEngineOneTankVehicle(out EngineModel engine1, out EngineModel engine2);
            double initialPropellant = assembly.TotalPropellantKg;
            Assert.That(initialPropellant, Is.EqualTo(1_000.0).Within(1e-9));

            assembly.SetEngineCommands(true, 1.0);
            for (int i = 0; i < 20; i++)
            {
                assembly.UpdateEngineResponse(0.05);
                assembly.AdvancePropellant(0.05);
            }

            // Engine response (10/s, 0.05 s steps): effective throttle is 0.5
            // on the first step, then 1.0 — 0.975 s of full combined flow.
            double fullFlowSeconds = 0.975;
            double expectedConsumed =
                (engine1.MaxMassFlowKgPerSecond + engine2.MaxMassFlowKgPerSecond) * fullFlowSeconds;
            Assert.That(assembly.TotalPropellantKg,
                Is.EqualTo(initialPropellant - expectedConsumed).Within(0.25));
            Assert.That(assembly.TotalPropellantKg, Is.GreaterThan(0.0));
            Assert.That(assembly.DryMassKg, Is.EqualTo(250.0).Within(1e-9));
        }

        [Test]
        public void Assembly_TwoEnginesOneTank_DepletesExactlyWithoutCreatingFuel()
        {
            RocketAssembly assembly = CreateTwoEngineOneTankVehicle(out EngineModel engine1, out EngineModel engine2);

            assembly.SetEngineCommands(true, 1.0);
            assembly.UpdateEngineResponse(1.0);
            // One huge step requesting far more than the single shared tank
            // holds: combined consumption must clamp at the tank stock.
            assembly.AdvancePropellant(90.0);
            Assert.That(assembly.TotalPropellantKg, Is.EqualTo(0.0).Within(1e-6));
            Assert.That(engine1.PropellantKg + engine2.PropellantKg, Is.LessThanOrEqualTo(1_000.0));

            // A further sync step zeroes the dry engines' snapshots; no
            // phantom fuel or thrust capability may survive empty tanks.
            assembly.AdvancePropellant(0.05);
            Assert.That(engine1.PropellantKg, Is.EqualTo(0.0).Within(1e-9));
            Assert.That(engine2.PropellantKg, Is.EqualTo(0.0).Within(1e-9));
            Assert.That(assembly.MaxThrustCapabilityN, Is.EqualTo(0.0).Within(1e-9));

            for (int i = 0; i < 10; i++)
            {
                assembly.UpdateEngineResponse(0.05);
                assembly.AdvancePropellant(1.0);
                Assert.That(assembly.TotalPropellantKg, Is.EqualTo(0.0).Within(1e-9));
                Assert.That(engine1.PropellantKg + engine2.PropellantKg, Is.EqualTo(0.0).Within(1e-9));
            }
            Assert.That(assembly.DryMassKg, Is.EqualTo(250.0).Within(1e-9));
            Assert.That(assembly.TotalMassKg, Is.EqualTo(250.0).Within(1e-6));
        }

        [Test]
        public void ManeuverExecution_SequentialNodes_BothCompleteWithCombinedDeltaV()
        {
            RocketAssembly assembly = CreateManeuverTestVehicle(1_000.0, out RocketFlightState rocket);
            var planner = new ManeuverPlanner();
            planner.AddNode(new ManeuverNode(0.0, 15.0, 0.0, 0.0));
            planner.AddNode(new ManeuverNode(3.0, 15.0, 0.0, 0.0));
            var executor = new ManeuverExecutor(planner);
            executor.Reset(new OrbitalState(rocket.Position, rocket.Velocity), EarthMu);

            for (int i = 0; i < 4000 && executor.CompletedNodeCount < 2; i++)
                StepManeuverOnce(executor, rocket, 0.05);

            Assert.That(executor.CompletedNodeCount, Is.EqualTo(2));
            Assert.That(executor.FailedNodeCount, Is.EqualTo(0));
            Assert.That(executor.RemainingDeltaV, Is.LessThan(0.5));
            Assert.That(executor.TotalAppliedDeltaV.Y, Is.EqualTo(30.0).Within(1.5));
            Assert.That(assembly.TotalPropellantKg, Is.LessThan(1_000.0));
        }

        [Test]
        public void Separation_WhileEnginesBurning_ConservesMassMomentumAndStageFuel()
        {
            double radius = EarthRadius + 400_000.0;
            double circularSpeed = Math.Sqrt(EarthMu / radius);
            DoubleQuaternion orientation = DoubleQuaternion.LookRotation(
                new DoubleVector3(0.0, 1.0, 0.0), new DoubleVector3(1.0, 0.0, 0.0));
            var assembly = RocketAssembly.CreateStarterVehicle(orientation);
            var rocket = new RocketFlightState(
                new DoubleVector3(radius, 0.0, 0.0),
                new DoubleVector3(0.0, circularSpeed, 0.0),
                assembly.DryMassKg, assembly.TotalPropellantKg,
                900_000.0, 300.0, 2, assembly.BallisticCoefficient)
            {
                Assembly = assembly
            };
            rocket.Sas = assembly.Sas;

            RocketPart boosterTank = null;
            foreach (RocketPart part in assembly.Parts)
                if (part.Name == "Booster Tank") boosterTank = part;
            Assert.That(boosterTank, Is.Not.Null);

            rocket.SetThrottle(1.0);
            rocket.ToggleEngine();
            for (int i = 0; i < 10; i++)
                rocket.AdvanceCoupled(FlightEnvironment.Earth, 0.05);
            Assert.That(assembly.AnyEngineIgnited, Is.True);

            double boosterPropellantBefore = boosterTank.PropellantKg;
            Assert.That(boosterPropellantBefore, Is.GreaterThan(8_000.0));
            Assert.That(boosterPropellantBefore, Is.LessThan(9_000.0));
            double totalMassBefore = rocket.TotalMassKg;
            DoubleVector3 momentumBefore = rocket.Velocity * totalMassBefore;

            var controller = new StageSeparationController();
            SeparatedStage stage = controller.Separate(rocket, new DoubleVector3(0.0, 20_000.0, 0.0), 0.5);

            Assert.That(stage, Is.Not.Null);
            Assert.That(rocket.TotalMassKg + stage.Assembly.TotalMassKg,
                Is.EqualTo(totalMassBefore).Within(1e-6));
            DoubleVector3 momentumAfter = rocket.Velocity * rocket.TotalMassKg +
                                          stage.Velocity * stage.Assembly.TotalMassKg;
            AssertVector(momentumAfter, momentumBefore, 1e-3);
            // The jettisoned stage keeps its burned propellant state — no refill.
            Assert.That(boosterTank.PropellantKg, Is.EqualTo(boosterPropellantBefore).Within(1e-9));
            Assert.That(ContainsPart(stage.Assembly.Parts, boosterTank), Is.True);
            Assert.That(ContainsPart(rocket.Assembly.Parts, boosterTank), Is.False);
            Assert.That(rocket.Assembly.MaxThrustCapabilityN, Is.EqualTo(220_000.0).Within(1e-6));
            Assert.That(stage.Assembly.MaxThrustCapabilityN, Is.EqualTo(900_000.0).Within(1e-6));
            Assert.That(rocket.Assembly.AnyEngineIgnited, Is.False);

            // Restarting the upper stage burns only its own tanks; the
            // separated booster stays isolated.
            double stagePropellantBefore = stage.Assembly.TotalPropellantKg;
            double fuelBeforeRestart = rocket.FuelKg;
            rocket.SetThrottle(1.0);
            rocket.ToggleEngine();
            for (int i = 0; i < 10; i++)
                rocket.AdvanceCoupled(FlightEnvironment.Earth, 0.05);
            Assert.That(rocket.FuelKg, Is.LessThan(fuelBeforeRestart));
            Assert.That(stage.Assembly.TotalPropellantKg,
                Is.EqualTo(stagePropellantBefore).Within(1e-9));
        }

        private static RocketAssembly CreateTwoEngineOneTankVehicle(
            out EngineModel engine1, out EngineModel engine2)
        {
            var assembly = new RocketAssembly();
            assembly.AddPart(new RocketPart("Command", RocketPartType.CommandModule, 100.0, 0.0,
                RocketAssembly.CoreNode, new DoubleVector3(0.0, 3.0, 0.0),
                sizeMeters: new DoubleVector3(1.0, 1.0, 1.0)));
            assembly.AddPart(new RocketPart("Shared Tank", RocketPartType.FuelTank, 50.0, 1_000.0,
                RocketAssembly.CoreNode, new DoubleVector3(0.0, 0.0, 0.0),
                sizeMeters: new DoubleVector3(1.0, 2.0, 1.0)));
            engine1 = new EngineModel("Engine One", EngineType.Liquid,
                20_000.0, 300.0, 50.0, 1_000.0, 0.0, new DoubleVector3(0.0, -1.0, 0.0), 0.0, 10.0);
            engine2 = new EngineModel("Engine Two", EngineType.Liquid,
                30_000.0, 300.0, 50.0, 1_000.0, 0.0, new DoubleVector3(0.0, -2.0, 0.0), 0.0, 10.0);
            assembly.AddPart(new RocketPart("Engine One Part", RocketPartType.LiquidEngine, 50.0, 0.0,
                RocketAssembly.CoreNode, new DoubleVector3(0.0, -1.0, 0.0),
                engine: engine1, sizeMeters: new DoubleVector3(1.0, 1.0, 1.0)));
            assembly.AddPart(new RocketPart("Engine Two Part", RocketPartType.LiquidEngine, 50.0, 0.0,
                RocketAssembly.CoreNode, new DoubleVector3(0.0, -2.0, 0.0),
                engine: engine2, sizeMeters: new DoubleVector3(1.0, 1.0, 1.0)));
            return assembly;
        }

        private static bool ContainsPart(System.Collections.Generic.IReadOnlyList<RocketPart> parts, RocketPart target)
        {
            foreach (RocketPart part in parts)
                if (object.ReferenceEquals(part, target)) return true;
            return false;
        }

        private static void AssertVector(DoubleVector3 actual, DoubleVector3 expected, double tolerance)
        {
            Assert.That(actual.X, Is.EqualTo(expected.X).Within(tolerance), "X");
            Assert.That(actual.Y, Is.EqualTo(expected.Y).Within(tolerance), "Y");
            Assert.That(actual.Z, Is.EqualTo(expected.Z).Within(tolerance), "Z");
        }
    }
}
