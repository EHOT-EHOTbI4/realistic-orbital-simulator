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
    }
}
