using System;

namespace OrbitalSimulator.Core
{
    /// <summary>
    /// Powered vessel state with double-precision SI kinematics, rocket-equation
    /// propellant flow and bounded RK4 substeps. Gravity and aerodynamic drag
    /// come from <see cref="FlightEnvironment"/>; thrust follows the physical
    /// attitude vector supplied by the caller.
    /// </summary>
    public sealed class RocketFlightState
    {
        public const double StandardGravity = 9.80665;
        private const int MaximumSubstepsPerCall = 16384;

        public RocketFlightState(
            DoubleVector3 position,
            DoubleVector3 velocity,
            double dryMassKg,
            double fuelKg,
            double maxThrustN,
            double specificImpulseSeconds,
            int stagesRemaining = 2,
            double ballisticCoefficient = 0.0)
        {
            if (!IsFiniteVector(position) || !IsFiniteVector(velocity))
                throw new ArgumentException("Rocket kinematics must be finite.");
            if (!IsPositiveFinite(dryMassKg)) throw new ArgumentOutOfRangeException(nameof(dryMassKg));
            if (!IsNonNegativeFinite(fuelKg)) throw new ArgumentOutOfRangeException(nameof(fuelKg));
            if (!IsPositiveFinite(maxThrustN)) throw new ArgumentOutOfRangeException(nameof(maxThrustN));
            if (!IsPositiveFinite(specificImpulseSeconds))
                throw new ArgumentOutOfRangeException(nameof(specificImpulseSeconds));
            if (stagesRemaining < 1) throw new ArgumentOutOfRangeException(nameof(stagesRemaining));
            if (!IsNonNegativeFinite(ballisticCoefficient))
                throw new ArgumentOutOfRangeException(nameof(ballisticCoefficient));

            Position = position;
            Velocity = velocity;
            DryMassKg = dryMassKg;
            FuelKg = fuelKg;
            MaxThrustN = maxThrustN;
            SpecificImpulseSeconds = specificImpulseSeconds;
            StagesRemaining = stagesRemaining;
            BallisticCoefficient = ballisticCoefficient;
        }

        public DoubleVector3 Position { get; private set; }
        public DoubleVector3 Velocity { get; private set; }
        public double DryMassKg { get; private set; }
        public double FuelKg { get; private set; }
        public double MaxThrustN { get; private set; }
        public double SpecificImpulseSeconds { get; private set; }
        public int StagesRemaining { get; private set; }
        public double BallisticCoefficient { get; private set; }
        public double Throttle { get; private set; }
        public bool EngineOn { get; private set; }
        public double TotalMassKg => DryMassKg + FuelKg;

        /// <summary>Current propellant mass flow in kg/s while the engine fires.</summary>
        public double MassFlowRate => EngineOn && FuelKg > 0.0
            ? (MaxThrustN * Throttle) / (SpecificImpulseSeconds * StandardGravity)
            : 0.0;

        /// <summary>Ideal rocket-equation delta-v remaining (m/s).</summary>
        public double DeltaVRemaining => FuelKg <= 0.0
            ? 0.0
            : SpecificImpulseSeconds * StandardGravity * Math.Log(TotalMassKg / DryMassKg);

        public double ThrustToWeightRatio(FlightEnvironment environment)
            => MaxThrustN / (TotalMassKg * environment.SurfaceGravity);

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

        /// <summary>
        /// Integrates the vessel under a central body's gravity, co-rotating
        /// atmosphere drag and thrust using RK4 substeps.
        /// </summary>
        public void Advance(
            double duration,
            FlightEnvironment environment,
            DoubleVector3 thrustDirection,
            double ballisticCoefficient = 0.0,
            double maximumStep = 0.05)
        {
            if (duration < 0.0 || double.IsNaN(duration) || double.IsInfinity(duration))
                throw new ArgumentOutOfRangeException(nameof(duration));
            if (!IsFiniteVector(thrustDirection))
                throw new ArgumentException("Thrust direction must be finite.", nameof(thrustDirection));
            if (!IsNonNegativeFinite(ballisticCoefficient))
                throw new ArgumentOutOfRangeException(nameof(ballisticCoefficient));
            if (!IsPositiveFinite(maximumStep)) throw new ArgumentOutOfRangeException(nameof(maximumStep));
            if (duration == 0.0) return;

            int steps = SubstepCount(duration, maximumStep);
            double step = duration / steps;
            double directionLength = thrustDirection.Length;

            for (int i = 0; i < steps; i++)
            {
                double requestedThrust = ActiveThrust();
                double massFlow = requestedThrust / (SpecificImpulseSeconds * StandardGravity);
                double requestedFuel = massFlow * step;
                double fuelUsed = Math.Min(FuelKg, requestedFuel);
                double effectiveThrust = requestedFuel > 0.0
                    ? requestedThrust * (fuelUsed / requestedFuel)
                    : 0.0;

                var parameters = new DynamicsParameters
                {
                    Environment = environment,
                    HasEnvironment = true,
                    ConstantGravity = DoubleVector3.Zero,
                    ThrustUnit = directionLength > 0.0 ? thrustDirection / directionLength : DoubleVector3.Zero,
                    EffectiveThrust = effectiveThrust,
                    InitialMass = TotalMassKg,
                    FuelUsedThisStep = fuelUsed,
                    BallisticCoefficient = ballisticCoefficient
                };

                IntegrateStep(step, parameters);
                FuelKg = Math.Max(0.0, FuelKg - fuelUsed);
                if (FuelKg <= 0.0) EngineOn = false;
            }
        }

        /// <summary>
        /// Legacy constant-gravity overload retained for deterministic state
        /// tests; also integrated with RK4.
        /// </summary>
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

            int steps = SubstepCount(duration, maximumStep);
            double step = duration / steps;
            double directionLength = thrustDirection.Length;

            for (int i = 0; i < steps; i++)
            {
                double requestedThrust = ActiveThrust();
                double requestedFuel = (requestedThrust / (SpecificImpulseSeconds * StandardGravity)) * step;
                double fuelUsed = Math.Min(FuelKg, requestedFuel);
                double effectiveThrust = requestedFuel > 0.0
                    ? requestedThrust * (fuelUsed / requestedFuel)
                    : 0.0;

                var parameters = new DynamicsParameters
                {
                    Environment = default,
                    HasEnvironment = false,
                    ConstantGravity = gravity,
                    ThrustUnit = directionLength > 0.0 ? thrustDirection / directionLength : DoubleVector3.Zero,
                    EffectiveThrust = effectiveThrust,
                    InitialMass = TotalMassKg,
                    FuelUsedThisStep = fuelUsed,
                    BallisticCoefficient = 0.0
                };

                IntegrateStep(step, parameters);
                FuelKg = Math.Max(0.0, FuelKg - fuelUsed);
                if (FuelKg <= 0.0) EngineOn = false;
            }
        }

        private double ActiveThrust()
            => EngineOn && FuelKg > 0.0 && Throttle > 0.0 ? MaxThrustN * Throttle : 0.0;

        private static int SubstepCount(double duration, double maximumStep)
        {
            double requested = Math.Ceiling(duration / maximumStep);
            if (requested > MaximumSubstepsPerCall)
                throw new ArgumentOutOfRangeException(
                    nameof(duration), "The requested substep count exceeds the frame budget.");
            return Math.Max(1, (int)requested);
        }

        private void IntegrateStep(double step, DynamicsParameters parameters)
        {
            var state = new OrbitalState(Position, Velocity);
            OrbitalState k1 = Derivative(state, 0.0, parameters);
            OrbitalState k2 = Derivative(Advance(state, k1, step * 0.5), 0.5, parameters);
            OrbitalState k3 = Derivative(Advance(state, k2, step * 0.5), 0.5, parameters);
            OrbitalState k4 = Derivative(Advance(state, k3, step), 1.0, parameters);

            Position = state.Position + (step / 6.0) *
                (k1.Position + 2.0 * k2.Position + 2.0 * k3.Position + k4.Position);
            Velocity = state.Velocity + (step / 6.0) *
                (k1.Velocity + 2.0 * k2.Velocity + 2.0 * k3.Velocity + k4.Velocity);
        }

        private static OrbitalState Derivative(
            OrbitalState state,
            double stepFraction,
            DynamicsParameters parameters)
        {
            DoubleVector3 acceleration = parameters.HasEnvironment
                ? parameters.Environment.GravityAcceleration(state.Position) +
                  parameters.Environment.DragAcceleration(
                      state.Position, state.Velocity, parameters.BallisticCoefficient)
                : parameters.ConstantGravity;

            if (parameters.EffectiveThrust > 0.0)
            {
                double mass = parameters.InitialMass - parameters.FuelUsedThisStep * stepFraction;
                acceleration += parameters.ThrustUnit * (parameters.EffectiveThrust / mass);
            }

            return new OrbitalState(state.Velocity, acceleration);
        }

        private static OrbitalState Advance(OrbitalState state, OrbitalState derivative, double step)
            => new OrbitalState(
                state.Position + derivative.Position * step,
                state.Velocity + derivative.Velocity * step);

        private readonly struct DynamicsParameters
        {
            public FlightEnvironment Environment;
            public bool HasEnvironment;
            public DoubleVector3 ConstantGravity;
            public DoubleVector3 ThrustUnit;
            public double EffectiveThrust;
            public double InitialMass;
            public double FuelUsedThisStep;
            public double BallisticCoefficient;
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
