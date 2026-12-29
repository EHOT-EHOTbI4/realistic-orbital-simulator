using System;

namespace OrbitalSimulator.Core
{
    /// <summary>
    /// Arcade rocket flight state with bounded semi-implicit Euler substeps.
    /// It is intentionally separate from the exact coasting propagator: launch,
    /// thrust, staging and EVA are a playable smoke system, not a full ascent solver.
    /// </summary>
    public sealed class RocketFlightState
    {
        public const double StandardGravity = 9.80665;

        public RocketFlightState(
            DoubleVector3 position,
            DoubleVector3 velocity,
            double dryMassKg,
            double fuelKg,
            double maxThrustN,
            double specificImpulseSeconds,
            int stagesRemaining = 2)
        {
            if (!IsFiniteVector(position) || !IsFiniteVector(velocity))
                throw new ArgumentException("Rocket kinematics must be finite.");
            if (!IsPositiveFinite(dryMassKg)) throw new ArgumentOutOfRangeException(nameof(dryMassKg));
            if (!IsNonNegativeFinite(fuelKg)) throw new ArgumentOutOfRangeException(nameof(fuelKg));
            if (!IsPositiveFinite(maxThrustN)) throw new ArgumentOutOfRangeException(nameof(maxThrustN));
            if (!IsPositiveFinite(specificImpulseSeconds))
                throw new ArgumentOutOfRangeException(nameof(specificImpulseSeconds));
            if (stagesRemaining < 1) throw new ArgumentOutOfRangeException(nameof(stagesRemaining));

            Position = position;
            Velocity = velocity;
            DryMassKg = dryMassKg;
            FuelKg = fuelKg;
            MaxThrustN = maxThrustN;
            SpecificImpulseSeconds = specificImpulseSeconds;
            StagesRemaining = stagesRemaining;
        }

        public DoubleVector3 Position { get; private set; }
        public DoubleVector3 Velocity { get; private set; }
        public double DryMassKg { get; private set; }
        public double FuelKg { get; private set; }
        public double MaxThrustN { get; private set; }
        public double SpecificImpulseSeconds { get; private set; }
        public int StagesRemaining { get; private set; }
        public double Throttle { get; private set; }
        public bool EngineOn { get; private set; }
        public double TotalMassKg => DryMassKg + FuelKg;

        public void SetThrottle(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
                throw new ArgumentOutOfRangeException(nameof(value));
            Throttle = Math.Max(0.0, Math.Min(1.0, value));
        }

        public void ToggleEngine()
        {
            EngineOn = !EngineOn;
            if (EngineOn && FuelKg <= 0.0) EngineOn = false;
        }

        public void Shutdown() => EngineOn = false;

        public void SetKinematics(DoubleVector3 position, DoubleVector3 velocity)
        {
            if (!IsFiniteVector(position) || !IsFiniteVector(velocity))
                throw new ArgumentException("Rocket kinematics must be finite.");
            Position = position;
            Velocity = velocity;
        }

        /// <summary>Jettisons the current smoke stage and safely shuts down the engine.</summary>
        public void Stage()
        {
            Shutdown();
            SetThrottle(0.0);
            if (StagesRemaining <= 1) return;

            StagesRemaining--;
            DryMassKg = Math.Max(1.0, DryMassKg * 0.65);
            FuelKg *= 0.5;
            MaxThrustN *= 0.85;
        }

        public void Advance(
            double duration,
            DoubleVector3 gravity,
            DoubleVector3 thrustDirection,
            double maximumStep = 0.05)
        {
            if (duration < 0.0 || double.IsNaN(duration) || double.IsInfinity(duration))
                throw new ArgumentOutOfRangeException(nameof(duration));
            if (!IsPositiveFinite(maximumStep)) throw new ArgumentOutOfRangeException(nameof(maximumStep));
            if (!IsFiniteVector(gravity) || !IsFiniteVector(thrustDirection))
                throw new ArgumentException("Acceleration vectors must be finite.");
            if (duration == 0.0) return;

            double requestedSteps = Math.Ceiling(duration / maximumStep);
            if (requestedSteps > int.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(duration), "The requested substep count is too large.");
            int steps = Math.Max(1, (int)requestedSteps);
            double step = duration / steps;
            double directionLength = thrustDirection.Length;

            for (int i = 0; i < steps; i++)
            {
                DoubleVector3 acceleration = gravity;
                double fuelUsed = 0.0;

                if (EngineOn && FuelKg > 0.0 && Throttle > 0.0 && directionLength > 0.0)
                {
                    double requestedThrust = MaxThrustN * Throttle;
                    double maxFuelFlow = requestedThrust /
                        (SpecificImpulseSeconds * StandardGravity);
                    double requestedFuel = maxFuelFlow * step;
                    fuelUsed = Math.Min(FuelKg, requestedFuel);

                    if (requestedFuel > 0.0 && fuelUsed > 0.0)
                    {
                        double actualThrust = requestedThrust * (fuelUsed / requestedFuel);
                        acceleration += (thrustDirection / directionLength) *
                            (actualThrust / TotalMassKg);
                    }
                }

                Velocity += acceleration * step;
                Position += Velocity * step;
                FuelKg = Math.Max(0.0, FuelKg - fuelUsed);
                if (FuelKg <= 0.0) EngineOn = false;
            }
        }

        private static bool IsPositiveFinite(double value)
            => value > 0.0 && !double.IsNaN(value) && !double.IsInfinity(value);

        private static bool IsNonNegativeFinite(double value)
            => value >= 0.0 && !double.IsNaN(value) && !double.IsInfinity(value);

        private static bool IsFiniteVector(DoubleVector3 value)
            => IsFinite(value.X) && IsFinite(value.Y) && IsFinite(value.Z);

        private static bool IsFinite(double value)
            => !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
