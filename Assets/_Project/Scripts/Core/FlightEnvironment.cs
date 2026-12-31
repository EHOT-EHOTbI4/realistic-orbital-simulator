using System;

namespace OrbitalSimulator.Core
{
    /// <summary>
    /// Physical environment of a spherical rotating central body with an
    /// exponential atmosphere. All values are SI (metres, seconds, radians,
    /// kilograms). This separates the physical model from Unity scene objects
    /// and from any visual representation.
    /// </summary>
    public readonly struct FlightEnvironment
    {
        public readonly double GravitationalParameter;
        public readonly double Radius;
        public readonly double RotationRate;
        public readonly double ReferenceDensity;
        public readonly double ScaleHeight;
        public readonly double AtmosphereCutoffAltitude;

        public FlightEnvironment(
            double gravitationalParameter,
            double radius,
            double rotationRate = 0.0,
            double referenceDensity = 0.0,
            double scaleHeight = 8000.0,
            double atmosphereCutoffAltitude = 140000.0)
        {
            if (!IsPositiveFinite(gravitationalParameter))
                throw new ArgumentOutOfRangeException(nameof(gravitationalParameter));
            if (!IsPositiveFinite(radius)) throw new ArgumentOutOfRangeException(nameof(radius));
            if (double.IsNaN(rotationRate) || double.IsInfinity(rotationRate))
                throw new ArgumentOutOfRangeException(nameof(rotationRate));
            if (!IsNonNegativeFinite(referenceDensity))
                throw new ArgumentOutOfRangeException(nameof(referenceDensity));
            if (!IsPositiveFinite(scaleHeight)) throw new ArgumentOutOfRangeException(nameof(scaleHeight));
            if (!IsNonNegativeFinite(atmosphereCutoffAltitude))
                throw new ArgumentOutOfRangeException(nameof(atmosphereCutoffAltitude));

            GravitationalParameter = gravitationalParameter;
            Radius = radius;
            RotationRate = rotationRate;
            ReferenceDensity = referenceDensity;
            ScaleHeight = scaleHeight;
            AtmosphereCutoffAltitude = atmosphereCutoffAltitude;
        }

        /// <summary>Reference Earth parameters (IAU-2000-like mean values).</summary>
        public static FlightEnvironment Earth => new FlightEnvironment(
            3.986004418e14,
            6_371_000.0,
            7.2921150e-5,
            1.225,
            8_500.0,
            140_000.0);

        public static FlightEnvironment Moon => new FlightEnvironment(
            4.902800066e12,
            1_737_400.0,
            2.6616994e-6,
            0.0,
            8_000.0,
            0.0);

        public static FlightEnvironment Mars => new FlightEnvironment(
            4.282837e13,
            3_389_500.0,
            7.0882181e-5,
            0.020,
            11_100.0,
            125_000.0);

        public double SurfaceGravity => GravitationalParameter / (Radius * Radius);

        public double Altitude(DoubleVector3 position) => position.Length - Radius;

        public DoubleVector3 GravityAcceleration(DoubleVector3 position)
        {
            double radiusSquared = position.LengthSquared;
            if (radiusSquared <= 0.0)
                throw new InvalidOperationException("Gravity is undefined at the centre of the body.");
            return position * (-GravitationalParameter / (radiusSquared * Math.Sqrt(radiusSquared)));
        }

        /// <summary>
        /// Velocity of the co-rotating atmosphere at <paramref name="position"/>.
        /// The rotation axis is +Y in the body's inertial frame — the same
        /// axis the vehicle spawns on (physics +Y maps to Unity +Y), so a
        /// resting rocket at the pole feels no atmosphere drag. (It was +Z
        /// before the pole spawn moved to +Y, which made drag accelerate a
        /// resting rocket sideways toward ~465 m/s.)
        /// </summary>
        public DoubleVector3 AtmosphereVelocity(DoubleVector3 position)
            => new DoubleVector3(RotationRate * position.Z, 0.0, -RotationRate * position.X);

        public double DensityAt(DoubleVector3 position)
        {
            double altitude = Altitude(position);
            if (altitude < 0.0 || altitude >= AtmosphereCutoffAltitude || ReferenceDensity <= 0.0)
                return 0.0;
            return AtmosphericDrag.Density(altitude, ReferenceDensity, ScaleHeight);
        }

        /// <summary>
        /// Aerodynamic deceleration. <paramref name="ballisticCoefficient"/> is
        /// Cd * frontalArea / mass in m^2/kg, matching AtmosphericDrag.Acceleration.
        /// </summary>
        public DoubleVector3 DragAcceleration(
            DoubleVector3 position,
            DoubleVector3 velocity,
            double ballisticCoefficient)
        {
            double density = DensityAt(position);
            if (density == 0.0 || ballisticCoefficient <= 0.0)
                return DoubleVector3.Zero;
            return AtmosphericDrag.Acceleration(
                velocity,
                AtmosphereVelocity(position),
                density,
                ballisticCoefficient);
        }

        private static bool IsPositiveFinite(double value)
            => value > 0.0 && !double.IsNaN(value) && !double.IsInfinity(value);

        private static bool IsNonNegativeFinite(double value)
            => value >= 0.0 && !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
