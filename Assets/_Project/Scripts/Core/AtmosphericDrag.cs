using System;
using UnityEngine;

namespace OrbitalSimulator.Core
{
    /// <summary>Exponential-atmosphere density and drag acceleration in SI units.</summary>
    public static class AtmosphericDrag
    {
        public static double Density(double altitude, double referenceDensity, double scaleHeight)
        {
            if (altitude < 0.0) throw new ArgumentOutOfRangeException(nameof(altitude));
            if (referenceDensity < 0.0 || double.IsNaN(referenceDensity) || double.IsInfinity(referenceDensity))
                throw new ArgumentOutOfRangeException(nameof(referenceDensity));
            if (scaleHeight <= 0.0 || double.IsNaN(scaleHeight) || double.IsInfinity(scaleHeight))
                throw new ArgumentOutOfRangeException(nameof(scaleHeight));
            return referenceDensity * Math.Exp(-altitude / scaleHeight);
        }

        public static DoubleVector3 Acceleration(
            DoubleVector3 velocity,
            DoubleVector3 atmosphereVelocity,
            double density,
            double ballisticCoefficient)
        {
            if (density < 0.0 || double.IsNaN(density) || double.IsInfinity(density))
                throw new ArgumentOutOfRangeException(nameof(density));
            if (ballisticCoefficient < 0.0 || double.IsNaN(ballisticCoefficient) ||
                double.IsInfinity(ballisticCoefficient))
                throw new ArgumentOutOfRangeException(nameof(ballisticCoefficient));

            DoubleVector3 relativeVelocity = velocity - atmosphereVelocity;
            double speed = relativeVelocity.Length;
            // A zero coefficient is an explicit no-drag mode, useful for comparing
            // gravity-only integration with an atmospheric trajectory.
            return density == 0.0 || speed == 0.0 || ballisticCoefficient == 0.0
                ? DoubleVector3.Zero
                : -0.5 * density * speed * ballisticCoefficient * relativeVelocity;
        }

        /// <summary>
        /// Integrates point-mass drag plus central gravity with RK4. The caller controls
        /// the step; high warp requires smaller steps, not merely a larger Time.timeScale.
        /// </summary>
        public static OrbitalState StepRungeKutta4(
            OrbitalState state,
            double centralMassParameter,
            DoubleVector3 centralBodyPosition,
            DoubleVector3 centralBodyVelocity,
            double planetRadius,
            double referenceDensity,
            double scaleHeight,
            double ballisticCoefficient,
            double stepSeconds)
        {
            if (ballisticCoefficient < 0.0 || double.IsNaN(ballisticCoefficient) ||
                double.IsInfinity(ballisticCoefficient))
                throw new ArgumentOutOfRangeException(nameof(ballisticCoefficient));
            if (stepSeconds <= 0.0 || double.IsNaN(stepSeconds) || double.IsInfinity(stepSeconds))
                throw new ArgumentOutOfRangeException(nameof(stepSeconds));

            Func<OrbitalState, OrbitalState> derivative = current =>
            {
                DoubleVector3 relativePosition = current.Position - centralBodyPosition;
                double radius = relativePosition.Length;
                if (radius <= 0.0)
                    throw new InvalidOperationException("Central-body collision state has zero radius.");

                DoubleVector3 gravity = -centralMassParameter * relativePosition /
                    (radius * radius * radius);
                DoubleVector3 drag = DoubleVector3.Zero;
                double altitude = radius - planetRadius;
                if (altitude >= 0.0)
                {
                    double density = Density(altitude, referenceDensity, scaleHeight);
                    drag = Acceleration(current.Velocity, centralBodyVelocity, density, ballisticCoefficient);
                }

                return new OrbitalState(current.Velocity, gravity + drag);
            };

            OrbitalState k1 = derivative(state);
            OrbitalState k2 = derivative(Advance(state, k1, stepSeconds * 0.5));
            OrbitalState k3 = derivative(Advance(state, k2, stepSeconds * 0.5));
            OrbitalState k4 = derivative(Advance(state, k3, stepSeconds));

            DoubleVector3 nextPosition = state.Position + (stepSeconds / 6.0) *
                (k1.Position + 2.0 * k2.Position + 2.0 * k3.Position + k4.Position);
            DoubleVector3 nextVelocity = state.Velocity + (stepSeconds / 6.0) *
                (k1.Velocity + 2.0 * k2.Velocity + 2.0 * k3.Velocity + k4.Velocity);
            return new OrbitalState(nextPosition, nextVelocity);
        }

        private static OrbitalState Advance(OrbitalState state, OrbitalState derivative, double step)
            => new OrbitalState(
                state.Position + derivative.Position * step,
                state.Velocity + derivative.Velocity * step);
    }
}
