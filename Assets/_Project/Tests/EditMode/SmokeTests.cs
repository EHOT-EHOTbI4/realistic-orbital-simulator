using NUnit.Framework;
using OrbitalSimulator.Core;
using UnityEngine;

namespace OrbitalSimulator.Tests.EditMode
{
    // Stage 1 smoke tests: they prove the CI test runner can compile the
    // project, load test assemblies and execute code - they are expanded
    // considerably in Stage 2 (orbital mechanics) and Stage 4 (VAB math).
    public sealed class SmokeTests
    {
        [Test]
        public void DoubleVector3_Addition_And_Length()
        {
            var a = new DoubleVector3(1.0, 2.0, 2.0);
            var b = new DoubleVector3(2.0, 1.0, 0.0);

            DoubleVector3 c = a + b;

            Assert.That(c.X, Is.EqualTo(3.0).Within(1e-9));
            Assert.That(c.Y, Is.EqualTo(3.0).Within(1e-9));
            Assert.That(c.Z, Is.EqualTo(2.0).Within(1e-9));
            Assert.That(new DoubleVector3(3.0, 4.0, 12.0).Length, Is.EqualTo(13.0).Within(1e-9));
        }

        [Test]
        public void DoubleVector3_RelativeCast_PreservesLocalOffsets()
        {
            // Absolute position 1e8 m out would jitter badly as a raw float;
            // relative to a nearby origin it must stay exact.
            var origin = new DoubleVector3(100_000_000.0, 0.0, 0.0);
            var world = new DoubleVector3(100_000_000.0 + 123.5, 10.0, -5.0);

            Vector3 local = world.ToVector3RelativeTo(origin);

            Assert.That(local.x, Is.EqualTo(123.5f).Within(1e-4));
            Assert.That(local.y, Is.EqualTo(10f).Within(1e-4));
            Assert.That(local.z, Is.EqualTo(-5f).Within(1e-4));
        }

        [Test]
        public void TimeController_WarpLadder_IsStrictlyIncreasingFromOne()
        {
            Assert.That(TimeController.WarpLadder[0], Is.EqualTo(1f));
            for (int i = 1; i < TimeController.WarpLadder.Length; i++)
                Assert.That(TimeController.WarpLadder[i], Is.GreaterThan(TimeController.WarpLadder[i - 1]));
        }
    }
}
