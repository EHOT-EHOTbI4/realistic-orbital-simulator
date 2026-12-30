using System;

namespace OrbitalSimulator.Core
{
    /// <summary>
    /// Double-precision rigid-body attitude state in the inertial frame.
    /// Local axes: +X right, +Y forward (main engine thrust axis), +Z up.
    /// Angular velocity is expressed in the body frame; the inertia tensor is
    /// diagonal in the body frame (principal axes) and may change with fuel
    /// load and stage configuration.
    /// </summary>
    public sealed class RocketAttitudeState
    {
        private const int MaximumSubstepsPerCall = 16384;

        public RocketAttitudeState(
            DoubleQuaternion orientation,
            DoubleVector3 angularVelocity,
            DoubleVector3 principalInertia)
        {
            if (!IsPositiveFinite(principalInertia.X) || !IsPositiveFinite(principalInertia.Y) ||
                !IsPositiveFinite(principalInertia.Z))
                throw new ArgumentException("Principal moments of inertia must be positive and finite.",
                    nameof(principalInertia));
            if (!IsFiniteVector(angularVelocity))
                throw new ArgumentException("Angular velocity must be finite.", nameof(angularVelocity));

            Orientation = orientation.Normalized;
            AngularVelocity = angularVelocity;
            PrincipalInertia = principalInertia;
        }

        public DoubleQuaternion Orientation { get; private set; }
        /// <summary>Body-frame angular velocity in rad/s.</summary>
        public DoubleVector3 AngularVelocity { get; private set; }
        /// <summary>Body-frame principal moments of inertia (Ixx, Iyy, Izz) in kg*m^2.</summary>
        public DoubleVector3 PrincipalInertia { get; private set; }

        /// <summary>Inertial direction of the local +Y (thrust) axis.</summary>
        public DoubleVector3 Forward => Orientation.Rotate(new DoubleVector3(0.0, 1.0, 0.0));
        public DoubleVector3 Right => Orientation.Rotate(new DoubleVector3(1.0, 0.0, 0.0));
        public DoubleVector3 Up => Orientation.Rotate(new DoubleVector3(0.0, 0.0, 1.0));

        /// <summary>Rotates an inertial vector into the body frame.</summary>
        public DoubleVector3 ToLocal(DoubleVector3 inertial) => Orientation.Unrotate(inertial);

        /// <summary>Rotates a body-frame vector into the inertial frame.</summary>
        public DoubleVector3 ToInertial(DoubleVector3 local) => Orientation.Rotate(local);

        public void SetInertia(DoubleVector3 principalInertia)
        {
            if (!IsPositiveFinite(principalInertia.X) || !IsPositiveFinite(principalInertia.Y) ||
                !IsPositiveFinite(principalInertia.Z))
                throw new ArgumentException("Principal moments of inertia must be positive and finite.",
                    nameof(principalInertia));
            PrincipalInertia = principalInertia;
        }

        public void SetState(DoubleQuaternion orientation, DoubleVector3 angularVelocity)
        {
            if (!IsFiniteVector(angularVelocity))
                throw new ArgumentException("Angular velocity must be finite.", nameof(angularVelocity));
            Orientation = orientation.Normalized;
            AngularVelocity = angularVelocity;
        }

        /// <summary>
        /// Integrates Euler's rigid-body equations with applied body-frame
        /// torque using bounded RK4 substeps and quaternion renormalisation.
        /// tau = I * omega_dot + omega x (I * omega).
        /// </summary>
        public void Advance(
            double duration,
            Func<DoubleVector3, DoubleQuaternion, DoubleVector3> torqueFunction,
            double maximumStep = 0.05)
        {
            if (duration < 0.0 || double.IsNaN(duration) || double.IsInfinity(duration))
                throw new ArgumentOutOfRangeException(nameof(duration));
            if (torqueFunction == null) throw new ArgumentNullException(nameof(torqueFunction));
            if (!IsPositiveFinite(maximumStep)) throw new ArgumentOutOfRangeException(nameof(maximumStep));
            if (duration == 0.0) return;

            double requested = Math.Ceiling(duration / maximumStep);
            if (requested > MaximumSubstepsPerCall)
                throw new ArgumentOutOfRangeException(nameof(duration), "Attitude substep budget exceeded.");
            int steps = Math.Max(1, (int)requested);
            double step = duration / steps;

            for (int i = 0; i < steps; i++)
                IntegrateSubstep(step, torqueFunction);
        }

        private void IntegrateSubstep(
            double step,
            Func<DoubleVector3, DoubleQuaternion, DoubleVector3> torqueFunction)
        {
            DoubleQuaternion q = Orientation;
            DoubleVector3 w = AngularVelocity;

            AngularDerivative(q, w, torqueFunction, out DoubleQuaternion k1q, out DoubleVector3 k1w);
            DoubleQuaternion q2 = (q + 0.5 * step * k1q).Normalized;
            DoubleVector3 w2 = w + 0.5 * step * k1w;
            AngularDerivative(q2, w2, torqueFunction, out DoubleQuaternion k2q, out DoubleVector3 k2w);
            DoubleQuaternion q3 = (q + 0.5 * step * k2q).Normalized;
            DoubleVector3 w3 = w + 0.5 * step * k2w;
            AngularDerivative(q3, w3, torqueFunction, out DoubleQuaternion k3q, out DoubleVector3 k3w);
            DoubleQuaternion q4 = (q + step * k3q).Normalized;
            DoubleVector3 w4 = w + step * k3w;
            AngularDerivative(q4, w4, torqueFunction, out DoubleQuaternion k4q, out DoubleVector3 k4w);

            DoubleQuaternion next = q + (step / 6.0) * (k1q + 2.0 * k2q + 2.0 * k3q + k4q);
            DoubleVector3 nextOmega = w + (step / 6.0) * (k1w + 2.0 * k2w + 2.0 * k3w + k4w);
            double omega = nextOmega.Length;
            if (omega > 8.0) nextOmega *= 8.0 / omega;

            Orientation = next.Normalized;
            AngularVelocity = nextOmega;
        }

        private void AngularDerivative(
            DoubleQuaternion q,
            DoubleVector3 w,
            Func<DoubleVector3, DoubleQuaternion, DoubleVector3> torqueFunction,
            out DoubleQuaternion qDot,
            out DoubleVector3 wDot)
        {
            DoubleVector3 torque = torqueFunction(w, q);
            if (!IsFiniteVector(torque))
                throw new InvalidOperationException("Attitude torque must be finite.");

            DoubleVector3 iw = new DoubleVector3(
                PrincipalInertia.X * w.X,
                PrincipalInertia.Y * w.Y,
                PrincipalInertia.Z * w.Z);
            DoubleVector3 gyroscopic = DoubleVector3.Cross(w, iw);
            wDot = new DoubleVector3(
                (torque.X - gyroscopic.X) / PrincipalInertia.X,
                (torque.Y - gyroscopic.Y) / PrincipalInertia.Y,
                (torque.Z - gyroscopic.Z) / PrincipalInertia.Z);
            qDot = q * w;
        }

        private static bool IsPositiveFinite(double value)
            => value > 0.0 && !double.IsNaN(value) && !double.IsInfinity(value);

        private static bool IsFiniteVector(DoubleVector3 value)
            => IsFinite(value.X) && IsFinite(value.Y) && IsFinite(value.Z);

        private static bool IsFinite(double value)
            => !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
