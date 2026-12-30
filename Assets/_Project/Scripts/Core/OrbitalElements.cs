using System;

namespace OrbitalSimulator.Core
{
    /// <summary>Classical Keplerian elements in the central body's inertial frame.</summary>
    [Serializable]
    public readonly struct OrbitalElements
    {
        public readonly double SemiMajorAxis;
        public readonly double Eccentricity;
        public readonly double Inclination;
        public readonly double RightAscension;
        public readonly double ArgumentOfPeriapsis;
        public readonly double TrueAnomaly;

        public OrbitalElements(
            double semiMajorAxis,
            double eccentricity,
            double inclination,
            double rightAscension,
            double argumentOfPeriapsis,
            double trueAnomaly)
        {
            if (double.IsNaN(semiMajorAxis) || double.IsInfinity(semiMajorAxis) || semiMajorAxis == 0.0)
                throw new ArgumentException("Semi-major axis must be finite and non-zero.", nameof(semiMajorAxis));
            if (double.IsNaN(eccentricity) || double.IsInfinity(eccentricity) || eccentricity < 0.0)
                throw new ArgumentException("Eccentricity must be finite and non-negative.", nameof(eccentricity));

            SemiMajorAxis = semiMajorAxis;
            Eccentricity = eccentricity;
            Inclination = inclination;
            RightAscension = rightAscension;
            ArgumentOfPeriapsis = argumentOfPeriapsis;
            TrueAnomaly = trueAnomaly;
        }

        public double SemiLatusRectum => SemiMajorAxis * (1.0 - Eccentricity * Eccentricity);

        public double SpecificAngularMomentum(double mu)
            => Math.Sqrt(mu * SemiLatusRectum);

        public double OrbitalPeriod(double mu)
        {
            if (mu <= 0.0) throw new ArgumentOutOfRangeException(nameof(mu));
            if (Eccentricity >= 1.0 || SemiMajorAxis <= 0.0) return double.PositiveInfinity;
            return 2.0 * Math.PI * Math.Sqrt(SemiMajorAxis * SemiMajorAxis * SemiMajorAxis / mu);
        }

        public double ApoapsisRadius
            => Eccentricity >= 1.0 ? double.PositiveInfinity : SemiMajorAxis * (1.0 + Eccentricity);

        public double PeriapsisRadius => SemiMajorAxis * (1.0 - Eccentricity);

        public double ApoapsisAltitude(double centralBodyRadius)
            => ApoapsisRadius - centralBodyRadius;

        public double PeriapsisAltitude(double centralBodyRadius)
            => PeriapsisRadius - centralBodyRadius;

        public DoubleVector3 PositionAtTrueAnomaly(double anomaly)
        {
            double radius = SemiLatusRectum / (1.0 + Eccentricity * Math.Cos(anomaly));
            return perifocal(radius * Math.Cos(anomaly), radius * Math.Sin(anomaly), 0.0);
        }

        public DoubleVector3 VelocityAtTrueAnomaly(double anomaly, double mu)
        {
            if (mu <= 0.0) throw new ArgumentOutOfRangeException(nameof(mu));
            double h = SpecificAngularMomentum(mu);
            DoubleVector3 position = PositionAtTrueAnomaly(anomaly);
            double radius = position.Length;
            if (radius <= 0.0) throw new ArgumentException("Velocity is undefined at zero radius.");

            double radialVelocity = mu / h * Eccentricity * Math.Sin(anomaly);
            double tangentialVelocity = h / radius;
            return perifocal(
                radialVelocity * Math.Cos(anomaly) - tangentialVelocity * Math.Sin(anomaly),
                radialVelocity * Math.Sin(anomaly) + tangentialVelocity * Math.Cos(anomaly),
                0.0);
        }

        public static OrbitalElements FromState(
            DoubleVector3 position,
            DoubleVector3 velocity,
            double mu)
        {
            if (mu <= 0.0 || double.IsNaN(mu) || double.IsInfinity(mu))
                throw new ArgumentOutOfRangeException(nameof(mu));
            double radius = position.Length;
            double speedSquared = DoubleVector3.Dot(velocity, velocity);
            if (radius <= 0.0 || speedSquared <= 0.0)
                throw new ArgumentException("Position and velocity must define a non-degenerate orbit.");

            DoubleVector3 angularMomentum = DoubleVector3.Cross(position, velocity);
            double h = angularMomentum.Length;
            if (h <= 1e-12)
                throw new ArgumentException("A radial orbit has undefined classical elements.");

            DoubleVector3 eccentricityVector = (
                (speedSquared - mu / radius) * position - DoubleVector3.Dot(position, velocity) * velocity
            ) / mu;
            double eccentricity = eccentricityVector.Length;
            double energy = speedSquared * 0.5 - mu / radius;
            double semiMajorAxis = -mu / (2.0 * energy);

            DoubleVector3 node = DoubleVector3.Cross(new DoubleVector3(0.0, 0.0, 1.0), angularMomentum);
            double nodeLength = node.Length;
            double inclination = Math.Acos(Clamp(DoubleVector3.Dot(
                new DoubleVector3(0.0, 0.0, 1.0), angularMomentum) / h, -1.0, 1.0));

            double rightAscension = nodeLength <= 1e-12 * h
                ? 0.0
                : SignedAngle(
                    new DoubleVector3(1.0, 0.0, 0.0),
                    node,
                    new DoubleVector3(0.0, 0.0, 1.0));

            double argumentOfPeriapsis;
            if (eccentricity <= 1e-10)
            {
                // Circular orbit: there is no periapsis. Use the orbital-plane
                // ascending reference direction as the argument reference.
                argumentOfPeriapsis = nodeLength <= 1e-12 * h
                    ? SignedAngle(
                        new DoubleVector3(1.0, 0.0, 0.0),
                        position.Normalized,
                        angularMomentum.Normalized)
                    : SignedAngle(node, position, angularMomentum.Normalized);
            }
            else if (nodeLength <= 1e-12 * h)
            {
                argumentOfPeriapsis = SignedAngle(
                    new DoubleVector3(1.0, 0.0, 0.0),
                    eccentricityVector,
                    angularMomentum.Normalized);
            }
            else
            {
                argumentOfPeriapsis = SignedAngle(node, eccentricityVector, angularMomentum.Normalized);
            }

            double trueAnomaly = SignedAngle(
                eccentricity > 1e-10 ? eccentricityVector : position,
                position,
                angularMomentum.Normalized);

            return new OrbitalElements(
                semiMajorAxis,
                eccentricity,
                inclination,
                NormalizeAngle(rightAscension),
                NormalizeAngle(argumentOfPeriapsis),
                NormalizeSignedAngle(trueAnomaly));
        }

        private DoubleVector3 perifocal(double x, double y, double z)
        {
            // R3(RAAN) * R1(inclination) * R3(argument of periapsis).
            double cosO = Math.Cos(RightAscension);
            double sinO = Math.Sin(RightAscension);
            double cosI = Math.Cos(Inclination);
            double sinI = Math.Sin(Inclination);
            double cosW = Math.Cos(ArgumentOfPeriapsis);
            double sinW = Math.Sin(ArgumentOfPeriapsis);

            double r11 = cosO * cosW - sinO * sinW * cosI;
            double r12 = -cosO * sinW - sinO * cosW * cosI;
            double r13 = sinO * sinI;
            double r21 = sinO * cosW + cosO * sinW * cosI;
            double r22 = -sinO * sinW + cosO * cosW * cosI;
            double r23 = -cosO * sinI;
            double r31 = sinW * sinI;
            double r32 = cosW * sinI;
            double r33 = cosI;

            return new DoubleVector3(
                r11 * x + r12 * y + r13 * z,
                r21 * x + r22 * y + r23 * z,
                r31 * x + r32 * y + r33 * z);
        }

        private static double SignedAngle(DoubleVector3 from, DoubleVector3 to, DoubleVector3 normal)
            => Math.Atan2(
                DoubleVector3.Dot(normal, DoubleVector3.Cross(from, to)),
                DoubleVector3.Dot(from, to));

        private static double NormalizeAngle(double angle)
        {
            double result = angle % (2.0 * Math.PI);
            return result < 0.0 ? result + 2.0 * Math.PI : result;
        }

        private static double NormalizeSignedAngle(double angle)
            => NormalizeAngle(angle + Math.PI) - Math.PI;

        private static double Clamp(double value, double min, double max)
            => value < min ? min : value > max ? max : value;
    }
}
