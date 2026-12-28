using System;

namespace OrbitalSimulator.Core
{
    /// <summary>
    /// Deterministic point-mass flight model for the active vessel. Positions and
    /// velocities are absolute double-precision SI values; rendering code must
    /// rebase them through FloatingOrigin before assigning a Transform.
    /// </summary>
    public sealed class OrbitalFlightModel
    {
        private readonly double gravitationalParameter;
        private readonly double planetRadius;

        public OrbitalFlightModel(double gravitationalParameter, double planetRadius)
        {
            if (gravitationalParameter <= 0.0 || double.IsNaN(gravitationalParameter) ||
                double.IsInfinity(gravitationalParameter))
                throw new ArgumentOutOfRangeException(nameof(gravitationalParameter));
            if (planetRadius <= 0.0 || double.IsNaN(planetRadius) || double.IsInfinity(planetRadius))
                throw new ArgumentOutOfRangeException(nameof(planetRadius));

            this.gravitationalParameter = gravitationalParameter;
            this.planetRadius = planetRadius;
            SetCircularOrbit(0.0);
        }

        public OrbitalState VesselState { get; private set; }

        public double GravitationalParameter => gravitationalParameter;

        public double PlanetRadius => planetRadius;

        /// <summary>Places the vessel on a circular equatorial orbit.</summary>
        public void SetCircularOrbit(double altitude)
        {
            if (altitude < 0.0 || double.IsNaN(altitude) || double.IsInfinity(altitude))
                throw new ArgumentOutOfRangeException(nameof(altitude));

            double radius = planetRadius + altitude;
            double speed = Math.Sqrt(gravitationalParameter / radius);
            VesselState = new OrbitalState(
                new DoubleVector3(radius, 0.0, 0.0),
                new DoubleVector3(0.0, speed, 0.0));
        }

        public void SetState(OrbitalState state)
        {
            if (!IsFinite(state.Position.X) || !IsFinite(state.Position.Y) || !IsFinite(state.Position.Z) ||
                !IsFinite(state.Velocity.X) || !IsFinite(state.Velocity.Y) || !IsFinite(state.Velocity.Z))
                throw new ArgumentException("Vessel state must contain only finite values.", nameof(state));
            if (state.Position.Length <= 0.0)
                throw new ArgumentException("Vessel position must have a non-zero radius.", nameof(state));

            VesselState = state;
        }

        /// <summary>
        /// Advances the simulation by a non-negative duration. Drag-free coasting
        /// uses the exact two-body propagator; atmospheric flight uses bounded RK4
        /// substeps so time warp does not turn into one unstable Euler step.
        /// </summary>
        public void Advance(
            double duration,
            double maximumStep,
            double referenceDensity = 0.0,
            double scaleHeight = 8000.0,
            double ballisticCoefficient = 0.0)
        {
            if (duration < 0.0 || double.IsNaN(duration) || double.IsInfinity(duration))
                throw new ArgumentOutOfRangeException(nameof(duration));
            if (maximumStep <= 0.0 || double.IsNaN(maximumStep) || double.IsInfinity(maximumStep))
                throw new ArgumentOutOfRangeException(nameof(maximumStep));
            if (referenceDensity < 0.0 || double.IsNaN(referenceDensity) || double.IsInfinity(referenceDensity))
                throw new ArgumentOutOfRangeException(nameof(referenceDensity));
            if (scaleHeight <= 0.0 || double.IsNaN(scaleHeight) || double.IsInfinity(scaleHeight))
                throw new ArgumentOutOfRangeException(nameof(scaleHeight));
            if (ballisticCoefficient < 0.0 || double.IsNaN(ballisticCoefficient) ||
                double.IsInfinity(ballisticCoefficient))
                throw new ArgumentOutOfRangeException(nameof(ballisticCoefficient));
            if (duration == 0.0) return;

            double requestedSteps = Math.Ceiling(duration / maximumStep);
            if (requestedSteps > int.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(duration), "The requested substep count is too large.");

            int steps = Math.Max(1, (int)requestedSteps);
            double step = duration / steps;
            bool useDrag = referenceDensity > 0.0 && ballisticCoefficient > 0.0;

            for (int i = 0; i < steps; i++)
            {
                VesselState = useDrag
                    ? AtmosphericDrag.StepRungeKutta4(
                        VesselState,
                        gravitationalParameter,
                        DoubleVector3.Zero,
                        DoubleVector3.Zero,
                        planetRadius,
                        referenceDensity,
                        scaleHeight,
                        ballisticCoefficient,
                        step)
                    : TwoBodyPropagator.Propagate(
                        VesselState.Position,
                        VesselState.Velocity,
                        gravitationalParameter,
                        step);
            }
        }

        public OrbitalElements GetOrbitalElements()
            => OrbitalElements.FromState(VesselState.Position, VesselState.Velocity, gravitationalParameter);

        private static bool IsFinite(double value)
            => !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
