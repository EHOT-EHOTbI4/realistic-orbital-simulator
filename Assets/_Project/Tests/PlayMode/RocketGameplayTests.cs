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
    }
}
