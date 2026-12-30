using System;

namespace OrbitalSimulator.Core
{
    /// <summary>
    /// Delta-v components expressed in the local orbital frame at the node:
    /// prograde (+X), normal (+Y), radial (+Z). Used by ManeuverPlanner to
    /// compute the required impulse and predict the post-burn orbit.
    /// </summary>
    [Serializable]
    public readonly struct ManeuverNode
    {
        public readonly double TimeFromNow;
        public readonly double Prograde;
        public readonly double Normal;
        public readonly double Radial;

        public ManeuverNode(double timeFromNow, double prograde, double normal, double radial)
        {
            if (double.IsNaN(timeFromNow) || double.IsInfinity(timeFromNow) || timeFromNow < 0.0)
                throw new ArgumentOutOfRangeException(nameof(timeFromNow));
            if (!IsFiniteValue(prograde) || !IsFiniteValue(normal) || !IsFiniteValue(radial))
                throw new ArgumentException("Delta-v components must be finite.");
            TimeFromNow = timeFromNow;
            Prograde = prograde;
            Normal = normal;
            Radial = radial;
        }

        private static bool IsFiniteValue(double value)
            => !double.IsNaN(value) && !double.IsInfinity(value);

        public double DeltaVMagnitude => Math.Sqrt(
            Prograde * Prograde + Normal * Normal + Radial * Radial);

        public DoubleVector3 InertialDeltaV(DoubleVector3 position, DoubleVector3 velocity)
        {
            DoubleVector3 progradeDirection = velocity.Normalized;
            DoubleVector3 normalDirection = DoubleVector3.Cross(position, velocity).Normalized;
            if (normalDirection.LengthSquared <= 0.0)
                normalDirection = new DoubleVector3(0.0, 0.0, 1.0);
            DoubleVector3 radialDirection = position.Normalized;
            return progradeDirection * Prograde + normalDirection * Normal + radialDirection * Radial;
        }
    }
}
