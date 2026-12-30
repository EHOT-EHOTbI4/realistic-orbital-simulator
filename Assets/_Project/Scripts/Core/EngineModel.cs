using System;

namespace OrbitalSimulator.Core
{
    public enum EngineType
    {
        Liquid,
        Solid
    }

    /// <summary>
    /// Physical engine with thrust, specific impulse, gimbal range and torque
    /// lever arm relative to the vessel centre of mass. Thrust acts along the
    /// local +Y axis, deflected by the gimbal angles about local X and Z.
    /// </summary>
    public sealed class EngineModel
    {
        public EngineModel(
            string name,
            EngineType type,
            double maxThrustN,
            double specificImpulseSeconds,
            double dryMassKg,
            double propellantCapacityKg,
            double gimbalRangeDegrees = 0.0,
            DoubleVector3 positionLocal = default,
            double ignitionSpoolSeconds = 0.0,
            double throttleResponsePerSecond = 4.0)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Engine name is required.", nameof(name));
            if (!IsPositiveFinite(maxThrustN)) throw new ArgumentOutOfRangeException(nameof(maxThrustN));
            if (!IsPositiveFinite(specificImpulseSeconds)) throw new ArgumentOutOfRangeException(nameof(specificImpulseSeconds));
            if (!IsNonNegativeFinite(dryMassKg)) throw new ArgumentOutOfRangeException(nameof(dryMassKg));
            if (!IsNonNegativeFinite(propellantCapacityKg)) throw new ArgumentOutOfRangeException(nameof(propellantCapacityKg));
            if (double.IsNaN(gimbalRangeDegrees) || double.IsInfinity(gimbalRangeDegrees) ||
                gimbalRangeDegrees < 0.0 || gimbalRangeDegrees > 30.0)
                throw new ArgumentOutOfRangeException(nameof(gimbalRangeDegrees));
            if (double.IsNaN(ignitionSpoolSeconds) || double.IsInfinity(ignitionSpoolSeconds) ||
                ignitionSpoolSeconds < 0.0)
                throw new ArgumentOutOfRangeException(nameof(ignitionSpoolSeconds));
            if (!IsPositiveFinite(throttleResponsePerSecond))
                throw new ArgumentOutOfRangeException(nameof(throttleResponsePerSecond));

            Name = name;
            Type = type;
            MaxThrustN = maxThrustN;
            SpecificImpulseSeconds = specificImpulseSeconds;
            DryMassKg = dryMassKg;
            PropellantCapacityKg = propellantCapacityKg;
            PropellantKg = propellantCapacityKg;
            GimbalRangeRadians = gimbalRangeDegrees * Math.PI / 180.0;
            PositionLocal = positionLocal;
            IgnitionSpoolSeconds = ignitionSpoolSeconds;
            ThrottleResponsePerSecond = throttleResponsePerSecond;
        }

        public string Name { get; }
        public EngineType Type { get; }
        public double MaxThrustN { get; }
        public double SpecificImpulseSeconds { get; }
        public double DryMassKg { get; }
        public double PropellantCapacityKg { get; }
        public double PropellantKg { get; private set; }
        public double GimbalRangeRadians { get; }
        public DoubleVector3 PositionLocal { get; }
        public double IgnitionSpoolSeconds { get; }
        public double ThrottleResponsePerSecond { get; }

        private double ignitionElapsedSeconds;

        public bool IsIgnited { get; private set; }
        public double Throttle { get; private set; }
        public double EffectiveThrottle { get; private set; }
        public double GimbalPitch { get; private set; }
        public double GimbalYaw { get; private set; }

        public bool HasFuel => PropellantKg > 0.0;
        public double CurrentThrustN => IsIgnited && HasFuel
            ? MaxThrustN * EffectiveThrottle
            : 0.0;
        public double MaxMassFlowKgPerSecond => MaxThrustN / (SpecificImpulseSeconds * RocketFlightState.StandardGravity);
        public bool CanGimbal => GimbalRangeRadians > 0.0;

        public void SetGimbal(double pitchRadians, double yawRadians)
        {
            double limit = GimbalRangeRadians;
            GimbalPitch = Clamp(pitchRadians, -limit, limit);
            GimbalYaw = Clamp(yawRadians, -limit, limit);
        }

        public void SetCommand(bool ignited, double targetThrottle)
        {
            IsIgnited = ignited && HasFuel;
            Throttle = Clamp(targetThrottle, 0.0, 1.0);
        }

        public void UpdateResponse(double deltaTime)
        {
            if (deltaTime < 0.0 || double.IsNaN(deltaTime) || double.IsInfinity(deltaTime))
                throw new ArgumentOutOfRangeException(nameof(deltaTime));

            double target = IsIgnited && HasFuel ? Throttle : 0.0;
            if (target <= 0.0) ignitionElapsedSeconds = 0.0;
            else ignitionElapsedSeconds += deltaTime;

            double maxDelta = ThrottleResponsePerSecond * deltaTime;
            double difference = target - EffectiveThrottle;
            EffectiveThrottle += Math.Max(-maxDelta, Math.Min(maxDelta, difference));
            if (IgnitionSpoolSeconds > 0.0 && target > 0.0)
            {
                // Spool limit grows with time since ignition, not with the
                // length of an individual response step.
                double spoolLimit = Math.Min(1.0, ignitionElapsedSeconds / IgnitionSpoolSeconds);
                EffectiveThrottle = Math.Min(EffectiveThrottle, spoolLimit);
            }
            if (!HasFuel)
            {
                IsIgnited = false;
                EffectiveThrottle = 0.0;
            }
        }

        /// <summary>Local-frame unit direction of thrust after gimbal deflection.
        /// Sign convention: a positive pitch command deflects the thrust vector
        /// from +Y toward +X and a positive yaw command toward -Z, so that for
        /// an engine mounted behind the centre of mass (r along -Y) the torque
        /// tau = r x F aligns with the +Z pitch and +X yaw control axes used by
        /// <see cref="RocketAttitudeController"/>.</summary>
        public DoubleVector3 LocalThrustDirection()
        {
            DoubleQuaternion gimbal = DoubleQuaternion.FromAxisAngle(
                new DoubleVector3(0.0, 0.0, 1.0), -GimbalPitch) *
                DoubleQuaternion.FromAxisAngle(
                    new DoubleVector3(1.0, 0.0, 0.0), -GimbalYaw);
            return gimbal.Rotate(new DoubleVector3(0.0, 1.0, 0.0));
        }

        /// <summary>Consumes propellant for a step and returns actual thrust (N).</summary>
        public double Consume(double deltaTime)
        {
            if (deltaTime <= 0.0 || !IsIgnited || EffectiveThrottle <= 0.0 || !HasFuel)
                return 0.0;

            double requested = MaxMassFlowKgPerSecond * EffectiveThrottle * deltaTime;
            double used = Math.Min(PropellantKg, requested);
            PropellantKg = Math.Max(0.0, PropellantKg - used);
            double actualThrust = requested > 0.0
                ? MaxThrustN * EffectiveThrottle * (used / requested)
                : 0.0;
            if (!HasFuel)
            {
                IsIgnited = false;
                EffectiveThrottle = 0.0;
            }
            return actualThrust;
        }

        public void Refuel(double propellantKg)
        {
            if (!IsNonNegativeFinite(propellantKg))
                throw new ArgumentOutOfRangeException(nameof(propellantKg));
            PropellantKg = Math.Min(PropellantCapacityKg, propellantKg);
        }

        public void Shutdown()
        {
            IsIgnited = false;
            Throttle = 0.0;
            EffectiveThrottle = 0.0;
        }

        private static double Clamp(double value, double min, double max)
            => value < min ? min : value > max ? max : value;

        private static bool IsPositiveFinite(double value)
            => value > 0.0 && !double.IsNaN(value) && !double.IsInfinity(value);

        private static bool IsNonNegativeFinite(double value)
            => value >= 0.0 && !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
