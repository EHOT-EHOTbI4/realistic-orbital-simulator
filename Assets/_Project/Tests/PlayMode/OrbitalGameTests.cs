using System.Collections;
using NUnit.Framework;
using OrbitalSimulator.Core;
using UnityEngine;
using UnityEngine.TestTools;

namespace OrbitalSimulator.Tests.PlayMode
{
    public sealed class OrbitalGameTests
    {
        [UnityTest]
        public IEnumerator OrbitalGame_InitializesAdvancesAndRebasesVessel()
        {
            var host = new GameObject("OrbitalGame playmode test");
            OrbitalGame game = null;
            try
            {
                game = host.AddComponent<OrbitalGame>();
                yield return null;

                Assert.That(game.IsInitialized, Is.True);
                Assert.That(game.VesselVisual, Is.Not.Null);
                DoubleVector3 initialPosition = game.VesselState.Position;

                game.AdvanceSimulation(10.0);

                Assert.That(game.VesselState.Position.Length, Is.GreaterThan(0.0));
                Assert.That(
                    (game.VesselState.Position - initialPosition).Length,
                    Is.GreaterThan(0.0));
                Assert.That(game.VesselVisual.position.magnitude, Is.LessThan(2000.0f));
            }
            finally
            {
                Time.timeScale = 1.0f;
                if (game != null && game.VesselVisual != null)
                    Object.DestroyImmediate(game.VesselVisual.gameObject);
                Object.DestroyImmediate(host);
            }

            yield return null;
        }
    }
}
