using System;

namespace OrbitalSimulator.Core
{
    /// <summary>
    /// Powered vessel state with double-precision SI kinematics, rocket-equation
    /// propellant flow and bounded RK4 substeps. Gravity and aerodynamic drag
    /// come from <see cref="FlightEnvironment"/>. When coupled to a
    /// <see cref="RocketAssembly"/>, thrust direction and attitude torque come
    /// from the real part configuration and physical <see cref="RocketAttitudeState"/>.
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

        /// <summary>Inertial thrust-only delta-v delivered by the most recent
        /// <see cref="AdvanceCoupled"/> step (gravity and drag excluded), computed
        /// with the same RK4 mass weighting as the velocity update.</summary>
        public DoubleVector3 LastThrustDeltaV { get; private set; } = DoubleVector3.Zero;

        /// <summary>Optional physical assembly driving thrust direction and torque.</summary>
        public RocketAssembly Assembly { get; set; }
        public AttitudeControls AttitudeControls { get; set; }
        public SASController Sas { get; set; }

        /// <summary>Current propellant mass flow in kg/s while the engine fires.</summary>
        public double MassFlowRate => Assembly != null
            ? Assembly.TotalMassFlowKgPerSecond
            : EngineOn && FuelKg > 0.0
                ? (MaxThrustN * Throttle) / (SpecificImpulseSeconds * StandardGravity)
                : 0.0;

        /// <summary>Ideal rocket-equation delta-v remaining (m/s).</summary>
        public double DeltaVRemaining => Assembly != null
            ? Assembly.DeltaVRemaining
            : FuelKg <= 0.0
                ? 0.0
                : SpecificImpulseSeconds * StandardGravity * Math.Log(TotalMassKg / DryMassKg);

        /// <summary>Pre-flight thrust-to-weight capability: full-throttle
        /// thrust of all fuelled engines over current weight. Independent of
        /// whether the engines are currently ignited.</summary>
        public double ThrustToWeightRatio(FlightEnvironment environment)
        {
            double thrust = Assembly != null ? Assembly.MaxThrustCapabilityN : MaxThrustN;
            return thrust / (TotalMassKg * environment.SurfaceGravity);
        }

        public void SetThrottle(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
                throw new ArgumentOutOfRangeException(nameof(value));
            Throttle = Math.Max(0.0, Math.Min(1.0, value));
            if (Assembly != null && !EngineOn) Assembly.SetEngineCommands(false, Throttle);
        }

        public void ToggleEngine()
        {
            EngineOn = !EngineOn;
            if (EngineOn && FuelKg <= 0.0 && Assembly == null) EngineOn = false;
            if (Assembly != null) Assembly.SetEngineCommands(EngineOn, Throttle);
        }

        public void Shutdown()
        {
            EngineOn = false;
            Assembly?.SetEngineCommands(false, 0.0);
        }

        public void SetKinematics(DoubleVector3 position, DoubleVector3 velocity)
        {
            if (!IsFiniteVector(position) || !IsFiniteVector(velocity))
                throw new ArgumentException("Rocket kinematics must be finite.");
            Position = position;
            Velocity = velocity;
        }

        /// <summary>
        /// Synchronizes the legacy mass fields from a physical assembly after
        /// structural changes such as stage separation.
        /// </summary>
        public void SetMasses(double dryMassKg, double fuelKg)
        {
            if (!IsPositiveFinite(dryMassKg)) throw new ArgumentOutOfRangeException(nameof(dryMassKg));
            if (!IsNonNegativeFinite(fuelKg)) throw new ArgumentOutOfRangeException(nameof(fuelKg));
            DryMassKg = dryMassKg;
            FuelKg = fuelKg;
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
                ConstrainToSurface(environment);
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

        /// <summary>
        /// Full coupled translational + rotational RK4 step driven by a
        /// physical <see cref="RocketAssembly"/>. Energy and momentum are
        /// integrated with the same substep for both translational and
        /// rotational dynamics.
        /// </summary>
        public void AdvanceCoupled(FlightEnvironment environment, double step)
        {
            LastThrustDeltaV = DoubleVector3.Zero;
            if (Assembly == null || step <= 0.0) return;

            RocketAttitudeState attitude = Assembly.Attitude;
            RocketAttitudeController attitudeController = Assembly.AttitudeController;
            SASController sas = Sas ?? Assembly.Sas;

            Assembly.UpdateEngineResponse(step);
            DoubleVector3 torque = DoubleVector3.Zero;
            if (sas != null)
            {
                torque += sas.ComputeTorque(
                    attitude, Position, Velocity, environment.GravitationalParameter);
            }
            torque += attitudeController.ComputeTorque(
                AttitudeControls, attitude, Assembly.GimballedEngine, Assembly.CurrentAvailableThrustN);

            DoubleVector3 thrustInertial = Assembly.TotalThrustInertial(attitude.Orientation);
            double totalMass = Assembly.TotalMassKg;
            double massFlow = Assembly.TotalMassFlowKgPerSecond;
            double requestedFuel = massFlow * step;
            double fuelUsed = Math.Min(Assembly.TotalPropellantKg, requestedFuel);

            // On a fuel-exhaustion step the engines cannot sustain the
            // commanded thrust for the whole step: scale it by the fraction
            // of requested propellant actually available (as the legacy
            // Advance path does), instead of crediting a full step of thrust.
            double effectiveThrust = Assembly.CurrentAvailableThrustN;
            if (requestedFuel > 0.0 && fuelUsed < requestedFuel)
                effectiveThrust *= fuelUsed / requestedFuel;

            var parameters = new DynamicsParameters
            {
                Environment = environment,
                HasEnvironment = true,
                ConstantGravity = DoubleVector3.Zero,
                ThrustUnit = thrustInertial,
                EffectiveThrust = effectiveThrust,
                InitialMass = totalMass,
                FuelUsedThisStep = fuelUsed,
                BallisticCoefficient = Assembly.BallisticCoefficient
            };

            var state = new OrbitalState(Position, Velocity);
            OrbitalState k1 = Derivative(state, 0.0, parameters);
            OrbitalState k2 = Derivative(Advance(state, k1, step * 0.5), 0.5, parameters);
            OrbitalState k3 = Derivative(Advance(state, k2, step * 0.5), 0.5, parameters);
            OrbitalState k4 = Derivative(Advance(state, k3, step), 1.0, parameters);

            Position = state.Position + (step / 6.0) *
                (k1.Position + 2.0 * k2.Position + 2.0 * k3.Position + k4.Position);
            Velocity = state.Velocity + (step / 6.0) *
                (k1.Velocity + 2.0 * k2.Velocity + 2.0 * k3.Velocity + k4.Velocity);

            Assembly.AdvancePropellant(step);
            Assembly.StepAttitude(step, torque);
            ConstrainToSurface(environment);
            DryMassKg = Assembly.DryMassKg;
            FuelKg = Assembly.TotalPropellantKg;
            EngineOn = Assembly.AnyEngineIgnited;
            MaxThrustN = Assembly.MaxThrustCapabilityN;

            // Thrust-only delta-v for this step, using the same RK4 weights
            // and stage masses as the velocity update above, so maneuver
            // accounting matches the integrator exactly (gravity/drag excluded).
            double thrustMagnitude = thrustInertial.Length;
            if (effectiveThrust > 0.0 && thrustMagnitude > 0.0 && totalMass > 0.0)
            {
                double massMid = Math.Max(1.0, totalMass - 0.5 * fuelUsed);
                double massEnd = Math.Max(1.0, totalMass - fuelUsed);
                double integral = (step / 6.0) *
                    (1.0 / totalMass + 4.0 / massMid + 1.0 / massEnd);
                LastThrustDeltaV = (thrustInertial / thrustMagnitude) * (effectiveThrust * integral);
            }
        }

        /// <summary>
        /// Контакт с поверхностью по габаритам сборки: опорная высота —
        /// максимальная проекция деталей вдоль локального «вниз»
        /// (цилиндрическая опорная функция по оси корпуса +Y). Позиция
        /// проецируется наружу по радиусу, входящая радиальная скорость
        /// гасится. Без сборки (legacy-режимы) ограничение не применяется.
        /// </summary>
        private void ConstrainToSurface(FlightEnvironment environment)
        {
            if (Assembly == null) return;

            double radius = Position.Length;
            if (radius <= 0.0 || double.IsNaN(radius) || double.IsInfinity(radius)) return;

            DoubleVector3 radial = Position / radius;
            DoubleVector3 downLocal = Assembly.Attitude.Orientation.Unrotate(radial * -1.0);
            double axial = Math.Abs(downLocal.Y);
            double lateral = Math.Sqrt(Math.Max(0.0, 1.0 - axial * axial));

            double support = 0.0;
            bool hasParts = false;
            foreach (RocketPart part in Assembly.Parts)
            {
                DoubleVector3 size = part.SizeMeters;
                double halfLength = 0.5 * Math.Max(0.0, size.Y);
                double boundingRadius = 0.5 * Math.Sqrt(
                    Math.Max(0.0, size.X * size.X + size.Z * size.Z));
                double partSupport = DoubleVector3.Dot(part.PositionLocal, downLocal)
                    + halfLength * axial
                    + boundingRadius * lateral;
                if (!hasParts || partSupport > support) support = partSupport;
                hasParts = true;
            }
            if (!hasParts) return;

            // У стартового района Земля — радиус поверхности с рельефом,
            // в остальных местах (и без карты высот) — радиус планеты.
            double surfaceRadius = TerrainModel.SurfaceRadiusAt(environment, Position);
            double minRadius = surfaceRadius + support;
            if (radius >= minRadius) return;

            Position = radial * minRadius;
            double radialSpeed = DoubleVector3.Dot(Velocity, radial);
            if (radialSpeed < 0.0) Velocity -= radial * radialSpeed;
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
                double thrustMagnitude = parameters.ThrustUnit.Length;
                if (thrustMagnitude > 0.0)
                    acceleration += (parameters.ThrustUnit / thrustMagnitude) * (parameters.EffectiveThrust / mass);
            }

            return new OrbitalState(state.Velocity, acceleration);
        }

        private static OrbitalState Advance(OrbitalState state, OrbitalState derivative, double step)
            => new OrbitalState(
                state.Position + derivative.Position * step,
                state.Velocity + derivative.Velocity * step);

        private struct DynamicsParameters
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
