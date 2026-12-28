using System.Collections;
using NUnit.Framework;
using OrbitalSimulator.Core;
using UnityEngine;
using UnityEngine.TestTools;

namespace OrbitalSimulator.Tests.PlayMode
{
    public sealed class PlayModeSmokeTests
    {
        [Test]
        public void PlayModeAssembly_ExecutesNUnitTest()
        {
            Assert.That(1 + 1, Is.EqualTo(2));
        }

        [UnityTest]
        public IEnumerator FloatingOrigin_ShiftsRegisteredBodyAndPreservesRelativePosition()
        {
            var host = new GameObject("PlayMode floating origin test host");
            var body = new GameObject("PlayMode floating origin test body");
            try
            {
                FloatingOrigin origin = host.AddComponent<FloatingOrigin>();
                origin.RebaseDistance = 10.0;
                origin.Register(body.transform);
                body.transform.position = new Vector3(5.0f, 2.0f, -3.0f);

                origin.ShiftOrigin(new DoubleVector3(100.0, 0.0, 0.0));

                Assert.That(origin.Origin.X, Is.EqualTo(100.0).Within(1e-9));
                Assert.That(body.transform.position.x, Is.EqualTo(-95.0f).Within(1e-4));
                Assert.That(body.transform.position.y, Is.EqualTo(2.0f).Within(1e-4));
                Assert.That(body.transform.position.z, Is.EqualTo(-3.0f).Within(1e-4));
                Vector3 relative = origin.WorldToLocalFloat(new DoubleVector3(105.0, 2.0, -3.0));
                Assert.That(relative.x, Is.EqualTo(5.0f).Within(1e-4));
                Assert.That(relative.y, Is.EqualTo(2.0f).Within(1e-4));
                Assert.That(relative.z, Is.EqualTo(-3.0f).Within(1e-4));

                yield return null;
            }
            finally
            {
                Object.DestroyImmediate(body);
                Object.DestroyImmediate(host);
            }
        }
    }
}
