using System.Collections;
using NUnit.Framework;
using OrbitalSimulator.Core;
using UnityEngine;
using UnityEngine.TestTools;

namespace OrbitalSimulator.Tests.PlayMode
{
    public sealed class RocketGameplayTests
    {
        [UnityTest]
        public IEnumerator RocketGameplay_InitializesAndSupportsEvaDockingLoop()
        {
            var host = new GameObject("Rocket gameplay playmode test");
            OrbitalGame orbital = null;
            RocketGameplay gameplay = null;
            try
            {
                orbital = host.AddComponent<OrbitalGame>();
                gameplay = host.AddComponent<RocketGameplay>();
                yield return null;

                Assert.That(gameplay.IsInitialized, Is.True);
                Assert.That(gameplay.Session.Mode, Is.EqualTo(GameplayMode.RocketInterior));
                Assert.That(gameplay.Undock(), Is.True);
                Assert.That(gameplay.Session.Mode, Is.EqualTo(GameplayMode.Eva));
                Assert.That(gameplay.AstronautVisual.gameObject.activeSelf, Is.True);
                Assert.That(gameplay.Dock(), Is.True);
                Assert.That(gameplay.Session.Mode, Is.EqualTo(GameplayMode.RocketInterior));

                // A below-surface smoke state is clamped instead of falling
                // through the planet and eventually reaching a singularity.
                gameplay.Rocket.SetKinematics(
                    new DoubleVector3(OrbitalGame.EarthRadius - 1.0, 0.0, 0.0),
                    new DoubleVector3(-10.0, 0.0, 0.0));
                gameplay.AdvanceSimulation(0.1);
                Assert.That(
                    gameplay.Rocket.Position.Length,
                    Is.GreaterThanOrEqualTo(OrbitalGame.EarthRadius));
            }
            finally
            {
                Time.timeScale = 1.0f;
                if (gameplay != null && gameplay.AstronautVisual != null)
                    Object.DestroyImmediate(gameplay.AstronautVisual.gameObject);
                if (orbital != null && orbital.VesselVisual != null)
                    Object.DestroyImmediate(orbital.VesselVisual.gameObject);
                Object.DestroyImmediate(host);
            }

            yield return null;
        }

        [UnityTest]
        public IEnumerator RocketGameplay_WarpBudgetRunsPhysicsWithoutScalingUnityClock()
        {
            var host = new GameObject("Rocket gameplay warp test");
            RocketGameplay gameplay = null;
            try
            {
                gameplay = host.AddComponent<RocketGameplay>();
                yield return null;

                TimeController warp = gameplay.GetComponent<OrbitalGame>().WarpController;
                Assert.That(warp, Is.Not.Null);
                warp.SetWarp(50f);

                Assert.That(Time.timeScale, Is.EqualTo(1.0f).Within(1e-6));
                Assert.That(warp.FrameSimulationSeconds(0.016), Is.EqualTo(0.8).Within(1e-6));
                Assert.That(gameplay.Environment.GravitationalParameter,
                    Is.EqualTo(FlightEnvironment.Earth.GravitationalParameter));

                gameplay.Rocket.SetThrottle(1.0);
                gameplay.Rocket.ToggleEngine();
                double before = gameplay.Rocket.Position.Length;
                gameplay.AdvanceSimulation(10.0);
                Assert.That(gameplay.Rocket.Position.Length, Is.GreaterThan(before));
            }
            finally
            {
                Time.timeScale = 1.0f;
                if (gameplay != null && gameplay.AstronautVisual != null)
                    Object.DestroyImmediate(gameplay.AstronautVisual.gameObject);
                OrbitalGame orbital = host.GetComponent<OrbitalGame>();
                if (orbital != null && orbital.VesselVisual != null)
                    Object.DestroyImmediate(orbital.VesselVisual.gameObject);
                Object.DestroyImmediate(host);
            }

            yield return null;
        }

        [UnityTest]
        public IEnumerator RocketGameplay_PhysicalAssemblyAttitudeSasAndStaging()
        {
            var host = new GameObject("Rocket gameplay phase 2 test");
            RocketGameplay gameplay = null;
            TrajectoryRenderer renderer = null;
            try
            {
                renderer = host.AddComponent<TrajectoryRenderer>();
                gameplay = host.AddComponent<RocketGameplay>();
                yield return null;

                Assert.That(gameplay.Assembly, Is.Not.Null);
                Assert.That(gameplay.Assembly.ValidateConnections(), Is.True);
                Assert.That(gameplay.Assembly.Parts.Count, Is.GreaterThanOrEqualTo(8));
                Assert.That(gameplay.Rocket.TotalMassKg,
                    Is.EqualTo(gameplay.Assembly.TotalMassKg).Within(1e-6));
                Assert.That(gameplay.Rocket.ThrustToWeightRatio(gameplay.Environment),
                    Is.GreaterThan(1.0));

                gameplay.SetSasMode(SASMode.Prograde);
                Assert.That(gameplay.Assembly.Sas.Mode, Is.EqualTo(SASMode.Prograde));
                gameplay.Rocket.AttitudeControls = new AttitudeControls { Pitch = 0.5 };
                gameplay.Rocket.SetThrottle(1.0);
                gameplay.Rocket.ToggleEngine();
                double fuelBefore = gameplay.Assembly.TotalPropellantKg;
                gameplay.AdvanceSimulation(2.0);

                Assert.That(gameplay.Assembly.TotalPropellantKg, Is.LessThan(fuelBefore));
                Assert.That(gameplay.Rocket.Velocity.Length, Is.GreaterThan(0.0));
                Assert.That(gameplay.Assembly.Attitude.AngularVelocity.Length, Is.GreaterThan(0.0));

                // Визуализация ракеты строится по деталям сборки: по одному
                // дочернему примитиву на каждую физическую деталь.
                Transform vesselVisual = gameplay.GetComponent<OrbitalGame>().VesselVisual;
                Assert.That(vesselVisual.childCount, Is.EqualTo(gameplay.Assembly.Parts.Count));

                DoubleVector3 forwardBeforeSeparation = gameplay.Assembly.Attitude.Forward;
                int partsBefore = gameplay.Assembly.Parts.Count;
                Assert.That(gameplay.SeparateStage(), Is.True);
                Assert.That(gameplay.SeparationController.SeparatedStages.Count, Is.EqualTo(1));
                Assert.That(gameplay.Assembly.Parts.Count, Is.LessThan(partsBefore));

                // Отброшенная ступень уходит назад вдоль оси корпуса,
                // а не в сторону остающейся ракеты.
                SeparatedStage separated = gameplay.SeparationController.SeparatedStages[0];
                DoubleVector3 relativeVelocity = separated.Velocity - gameplay.Rocket.Velocity;
                Assert.That(
                    DoubleVector3.Dot(relativeVelocity, forwardBeforeSeparation),
                    Is.LessThan(0.0));
                Assert.That(gameplay.SeparatedStageVisualCount, Is.EqualTo(1));

                // Старые дочерние примитивы уничтожаются отложенно (Destroy):
                // после кадра визуализация соответствует уменьшенной сборке.
                yield return null;
                Assert.That(vesselVisual.childCount, Is.EqualTo(gameplay.Assembly.Parts.Count));
            }
            finally
            {
                Time.timeScale = 1.0f;
                if (gameplay != null && gameplay.AstronautVisual != null)
                    Object.DestroyImmediate(gameplay.AstronautVisual.gameObject);
                OrbitalGame orbital = host.GetComponent<OrbitalGame>();
                if (orbital != null && orbital.VesselVisual != null)
                    Object.DestroyImmediate(orbital.VesselVisual.gameObject);
                Object.DestroyImmediate(host);
            }

            yield return null;
        }

        [UnityTest]
        public IEnumerator RocketGameplay_ManeuverNodeExecutesWithRealThrust()
        {
            var host = new GameObject("Rocket gameplay maneuver test");
            RocketGameplay gameplay = null;
            try
            {
                gameplay = host.AddComponent<RocketGameplay>();
                yield return null;

                // Place the vessel in a circular orbit, nose already prograde,
                // then plan an immediate 30 m/s prograde node.
                double radius = OrbitalGame.EarthRadius + 400_000.0;
                double circularSpeed = System.Math.Sqrt(
                    gameplay.Environment.GravitationalParameter / radius);
                gameplay.Rocket.SetKinematics(
                    new DoubleVector3(radius, 0.0, 0.0),
                    new DoubleVector3(0.0, circularSpeed, 0.0));
                gameplay.Assembly.Attitude.SetState(
                    DoubleQuaternion.LookRotation(
                        new DoubleVector3(0.0, 1.0, 0.0), new DoubleVector3(1.0, 0.0, 0.0)),
                    DoubleVector3.Zero);
                gameplay.AddManeuverNode(0.0, 30.0, 0.0, 0.0);

                double fuelBefore = gameplay.Assembly.TotalPropellantKg;
                gameplay.AdvanceSimulation(10.0);

                Assert.That(gameplay.ManeuverExecutor.CompletedNodeCount, Is.EqualTo(1));
                Assert.That(gameplay.ManeuverExecutor.FailedNodeCount, Is.EqualTo(0));
                Assert.That(gameplay.ManeuverExecutor.Status,
                    Is.EqualTo(ManeuverExecutionStatus.Completed));
                Assert.That(gameplay.ManeuverExecutor.RemainingDeltaV, Is.LessThan(0.5));
                Assert.That(gameplay.ManeuverExecutor.TotalAppliedDeltaV.Y,
                    Is.EqualTo(30.0).Within(2.0));
                Assert.That(System.Math.Abs(gameplay.ManeuverExecutor.TotalAppliedDeltaV.X),
                    Is.LessThan(2.0));
                Assert.That(System.Math.Abs(gameplay.ManeuverExecutor.TotalAppliedDeltaV.Z),
                    Is.LessThan(2.0));
                Assert.That(gameplay.Assembly.TotalPropellantKg, Is.LessThan(fuelBefore));
                Assert.That(gameplay.Assembly.AnyEngineIgnited, Is.False);
            }
            finally
            {
                Time.timeScale = 1.0f;
                if (gameplay != null && gameplay.AstronautVisual != null)
                    Object.DestroyImmediate(gameplay.AstronautVisual.gameObject);
                OrbitalGame orbital = host.GetComponent<OrbitalGame>();
                if (orbital != null && orbital.VesselVisual != null)
                    Object.DestroyImmediate(orbital.VesselVisual.gameObject);
                Object.DestroyImmediate(host);
            }

            yield return null;
        }

        [UnityTest]
        public IEnumerator RocketGameplay_ManeuverQueueRebasesPendingNodesWhenAddingNewNode()
        {
            var host = new GameObject("Rocket gameplay maneuver queue test");
            RocketGameplay gameplay = null;
            try
            {
                gameplay = host.AddComponent<RocketGameplay>();
                yield return null;

                double radius = OrbitalGame.EarthRadius + 400_000.0;
                double circularSpeed = System.Math.Sqrt(
                    gameplay.Environment.GravitationalParameter / radius);
                gameplay.Rocket.SetKinematics(
                    new DoubleVector3(radius, 0.0, 0.0),
                    new DoubleVector3(0.0, circularSpeed, 0.0));
                gameplay.Assembly.Attitude.SetState(
                    DoubleQuaternion.LookRotation(
                        new DoubleVector3(0.0, 1.0, 0.0), new DoubleVector3(1.0, 0.0, 0.0)),
                    DoubleVector3.Zero);

                // Node A executes and completes.
                gameplay.AddManeuverNode(5.0, 20.0, 0.0, 0.0);
                gameplay.AdvanceSimulation(12.0);
                Assert.That(gameplay.ManeuverExecutor.CompletedNodeCount, Is.EqualTo(1));
                Assert.That(gameplay.ManeuverExecutor.FailedNodeCount, Is.EqualTo(0));

                // Node B is planned 30 s out; 10 s pass with B still pending.
                gameplay.AddManeuverNode(30.0, 20.0, 0.0, 0.0);
                gameplay.AdvanceSimulation(10.0);
                Assert.That(gameplay.ManeuverExecutor.CompletedNodeCount, Is.EqualTo(0));
                Assert.That(gameplay.ManeuverExecutor.IsExecuting, Is.False);

                // Node C is added 5 s from now. B must be rebased from 30 s
                // (old epoch) to 20 s from now, not delayed to 30 s again.
                gameplay.AddManeuverNode(5.0, 20.0, 0.0, 0.0);
                gameplay.AdvanceSimulation(45.0);

                string nodeTimes = string.Empty;
                foreach (ManeuverNode node in gameplay.ManeuverPlanner.Nodes)
                    nodeTimes += node.TimeFromNow.ToString("F1") + ";";
                Assert.That(gameplay.ManeuverExecutor.CompletedNodeCount, Is.EqualTo(2),
                    "status=" + gameplay.ManeuverExecutor.Status +
                    " failure=" + gameplay.ManeuverExecutor.LastFailureReason +
                    " remaining=" + gameplay.ManeuverExecutor.RemainingDeltaV.ToString("F2") +
                    " elapsed=" + gameplay.ManeuverExecutor.ElapsedTime.ToString("F1") +
                    " executing=" + gameplay.ManeuverExecutor.IsExecuting +
                    " nodeTimes=" + nodeTimes);
                Assert.That(gameplay.ManeuverExecutor.FailedNodeCount, Is.EqualTo(0));
                Assert.That(gameplay.ManeuverExecutor.RemainingDeltaV, Is.LessThan(0.5));
                Assert.That(gameplay.ManeuverExecutor.TotalAppliedDeltaV.Y,
                    Is.EqualTo(40.0).Within(3.0));
            }
            finally
            {
                Time.timeScale = 1.0f;
                if (gameplay != null && gameplay.AstronautVisual != null)
                    Object.DestroyImmediate(gameplay.AstronautVisual.gameObject);
                OrbitalGame orbital = host.GetComponent<OrbitalGame>();
                if (orbital != null && orbital.VesselVisual != null)
                    Object.DestroyImmediate(orbital.VesselVisual.gameObject);
                Object.DestroyImmediate(host);
            }

            yield return null;
        }

        [UnityTest]
        public IEnumerator RocketGameplay_EvaRocketKeepsFlyingAndAstronautCoastsWithIt()
        {
            var host = new GameObject("Rocket gameplay inertial EVA test");
            RocketGameplay gameplay = null;
            try
            {
                gameplay = host.AddComponent<RocketGameplay>();
                yield return null;

                // Круговая орбита 400 км, нос уже направлен по скорости.
                double radius = OrbitalGame.EarthRadius + 400_000.0;
                double circularSpeed = System.Math.Sqrt(
                    gameplay.Environment.GravitationalParameter / radius);
                gameplay.Rocket.SetKinematics(
                    new DoubleVector3(radius, 0.0, 0.0),
                    new DoubleVector3(0.0, circularSpeed, 0.0));
                gameplay.Assembly.Attitude.SetState(
                    DoubleQuaternion.LookRotation(
                        new DoubleVector3(0.0, 1.0, 0.0), new DoubleVector3(1.0, 0.0, 0.0)),
                    DoubleVector3.Zero);

                Assert.That(gameplay.Undock(), Is.True);
                Assert.That(gameplay.Session.Mode, Is.EqualTo(GameplayMode.Eva));
                Assert.That(gameplay.Session.EvaVelocity.Length, Is.EqualTo(0.0).Within(1e-9));

                DoubleVector3 rocketBefore = gameplay.Rocket.Position;
                DoubleVector3 astronautBefore = gameplay.Session.AstronautPosition;

                // В EVA ракета продолжает лететь тем же интегратором:
                // AdvanceSimulation больше не пропускает шаг ракеты.
                gameplay.AdvanceSimulation(5.0);

                Assert.That(
                    DoubleVector3.Distance(gameplay.Rocket.Position, rocketBefore),
                    Is.GreaterThan(10_000.0),
                    "rocket must keep flying during EVA");
                Assert.That(
                    DoubleVector3.Distance(gameplay.Session.AstronautPosition, astronautBefore),
                    Is.GreaterThan(10_000.0),
                    "astronaut must coast inertially with the rocket");
                // Рядом и почти без относительной скорости: стыковка разрешена.
                Assert.That(gameplay.Session.EvaOffset.Length, Is.LessThan(10.0));
                Assert.That(gameplay.Session.EvaVelocity.Length, Is.LessThan(0.5));
                Assert.That(gameplay.Session.CanDock, Is.True);
                Assert.That(gameplay.Dock(), Is.True);
                Assert.That(gameplay.Session.Mode, Is.EqualTo(GameplayMode.RocketInterior));
            }
            finally
            {
                Time.timeScale = 1.0f;
                if (gameplay != null && gameplay.AstronautVisual != null)
                    Object.DestroyImmediate(gameplay.AstronautVisual.gameObject);
                OrbitalGame orbital = host.GetComponent<OrbitalGame>();
                if (orbital != null && orbital.VesselVisual != null)
                    Object.DestroyImmediate(orbital.VesselVisual.gameObject);
                Object.DestroyImmediate(host);
            }

            yield return null;
        }
    }
}
