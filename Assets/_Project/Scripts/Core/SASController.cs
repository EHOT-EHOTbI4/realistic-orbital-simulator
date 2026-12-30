using System;

namespace OrbitalSimulator.Core
{
    public enum SASMode
    {
        StabilityAssist,
        HoldOrientation,
        Prograde,
        Retrograde,
        Normal,
        AntiNormal,
        Radial,
        AntiRadial
    }

    /// <summary>
    /// Stability Augmentation System. Computes a desired inertial orientation
    /// from the current orbital state and drives it through the same physical
    /// torque path as manual pitch/yaw/roll (never by setting a Transform).
    /// </summary>
    public sealed class SASController
    {
        private DoubleQuaternion heldOrientation = DoubleQuaternion.Identity;
        private bool holdCaptured;
        private DoubleQuaternion targetOverride;
        private bool hasTargetOverride;

        public SASMode Mode { get; private set; } = SASMode.StabilityAssist;
        public bool Enabled { get; set; } = true;
        public double ProportionalGain { get; set; } = 12.0;
        public double DerivativeGain { get; set; } = 6.0;
        public double DeadZoneRadians { get; set; } = 0.002;
        public double MaximumTorqueNm { get; set; } = 12_000.0;

        public DoubleQuaternion HeldOrientation => heldOrientation;

        public void SetMode(SASMode mode)
        {
            if (!Enum.IsDefined(typeof(SASMode), mode))
                throw new ArgumentOutOfRangeException(nameof(mode));
            Mode = mode;
            if (mode == SASMode.HoldOrientation)
                CaptureHold(DoubleQuaternion.Identity);
        }

        public void CaptureHold(DoubleQuaternion currentOrientation)
        {
            heldOrientation = currentOrientation.Normalized;
            holdCaptured = true;
        }

        public void ClearHold() => holdCaptured = false;

        public bool HasTargetOverride => hasTargetOverride;

        /// <summary>
        /// Overrides the orbital-frame target with an explicit inertial
        /// orientation (used by maneuver execution to steer along an arbitrary
        /// planned delta-v direction). The same proportional-derivative torque
        /// law is applied; only the target changes.
        /// </summary>
        public void SetTargetOverride(DoubleQuaternion orientation)
        {
            targetOverride = orientation.Normalized;
            hasTargetOverride = true;
        }

        public void ClearTargetOverride() => hasTargetOverride = false;

        /// <summary>
        /// Computes body-frame SAS torque. <paramref name="orbitVelocity"/> is
        /// the vessel velocity relative to the central body's inertial frame.
        /// </summary>
        public DoubleVector3 ComputeTorque(
            RocketAttitudeState attitude,
            DoubleVector3 position,
            DoubleVector3 orbitVelocity,
            double gravitationalParameter)
        {
            if (attitude == null) throw new ArgumentNullException(nameof(attitude));
            if (!Enabled) return DoubleVector3.Zero;
            if (!hasTargetOverride && Mode == SASMode.StabilityAssist) return DoubleVector3.Zero;

            DoubleQuaternion target = hasTargetOverride
                ? targetOverride
                : TargetOrientation(position, orbitVelocity, gravitationalParameter);
            DoubleVector3 errorBody = attitude.ToLocal(attitude.Orientation.RotationVectorTo(target));
            DoubleVector3 omega = attitude.AngularVelocity;

            DoubleVector3 command = DoubleVector3.Zero;
            for (int axis = 0; axis < 3; axis++)
            {
                double e = Component(errorBody, axis);
                double w = Component(omega, axis);
                bool errorActive = Math.Abs(e) > DeadZoneRadians || Math.Abs(w) > DeadZoneRadians;
                // e is the rotation vector from the current orientation to the
                // target, so a positive proportional torque rotates toward it.
                double unitCommand = errorActive
                    ? ProportionalGain * e - DerivativeGain * w
                    : 0.0;
                double inertiaScale = Component(attitude.PrincipalInertia, axis);
                SetComponent(ref command, axis, unitCommand * inertiaScale);
            }

            double magnitude = command.Length;
            return magnitude > MaximumTorqueNm
                ? command * (MaximumTorqueNm / magnitude)
                : command;
        }

        private DoubleQuaternion TargetOrientation(
            DoubleVector3 position,
            DoubleVector3 orbitVelocity,
            double gravitationalParameter)
        {
            DoubleVector3 up = position.Normalized;
            DoubleVector3 prograde = orbitVelocity.LengthSquared > 1e-8
                ? orbitVelocity.Normalized
                : TangentialFallback(position, gravitationalParameter);

            DoubleVector3 direction;
            DoubleVector3 referenceUp = up;
            switch (Mode)
            {
                case SASMode.HoldOrientation:
                    return holdCaptured ? heldOrientation : DoubleQuaternion.Identity;
                case SASMode.Prograde:
                    direction = prograde;
                    break;
                case SASMode.Retrograde:
                    direction = -prograde;
                    break;
                case SASMode.Normal:
                    direction = DoubleVector3.Cross(position, orbitVelocity).Normalized;
                    referenceUp = prograde;
                    break;
                case SASMode.AntiNormal:
                    direction = -DoubleVector3.Cross(position, orbitVelocity).Normalized;
                    referenceUp = prograde;
                    break;
                case SASMode.Radial:
                    direction = up;
                    referenceUp = prograde;
                    break;
                case SASMode.AntiRadial:
                    direction = -up;
                    referenceUp = prograde;
                    break;
                default:
                    return DoubleQuaternion.Identity;
            }
            return DoubleQuaternion.LookRotation(direction, referenceUp);
        }

        private static DoubleVector3 TangentialFallback(DoubleVector3 position, double mu)
        {
            double radius = position.Length;
            if (radius <= 0.0 || mu <= 0.0) return new DoubleVector3(0.0, 0.0, 1.0);
            DoubleVector3 radial = position / radius;
            DoubleVector3 pole = Math.Abs(radial.Z) < 0.9
                ? new DoubleVector3(0.0, 0.0, 1.0)
                : new DoubleVector3(1.0, 0.0, 0.0);
            return DoubleVector3.Cross(pole, radial).Normalized *
                Math.Sqrt(mu / radius);
        }

        private static double Component(DoubleVector3 v, int axis)
            => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;

        private static void SetComponent(ref DoubleVector3 v, int axis, double value)
        {
            if (axis == 0) v = new DoubleVector3(value, v.Y, v.Z);
            else if (axis == 1) v = new DoubleVector3(v.X, value, v.Z);
            else v = new DoubleVector3(v.X, v.Y, value);
        }
    }
}
