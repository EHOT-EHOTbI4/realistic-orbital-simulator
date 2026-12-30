using System;

namespace OrbitalSimulator.Core
{
    public struct AttitudeControls
    {
        public double Pitch;
        public double Yaw;
        public double Roll;
        /// <summary>Gimbal pitch command about local +Z, radians.</summary>
        public double GimbalPitch;
        /// <summary>Gimbal yaw command about local +X, radians.</summary>
        public double GimbalYaw;
    }

    /// <summary>
    /// Converts player pitch/yaw/roll commands and gimbal deflection into
    /// physical body-frame torques (RCS + reaction wheels + engine gimbal).
    /// The controller never mutates a Unity Transform.
    /// </summary>
    public sealed class RocketAttitudeController
    {
        public double RcsTorqueNm { get; set; }
        public double ReactionWheelTorqueNm { get; set; }
        public double ReactionWheelMaxAngularSpeed { get; set; }
        public double AngularDamping { get; set; }
        public double MaximumTorqueNm { get; set; }

        // Body axes: local +X right (yaw), +Y forward (roll), +Z up (pitch).
        public DoubleVector3 ControlTorqueAxisPitch => new DoubleVector3(0.0, 0.0, 1.0);
        public DoubleVector3 ControlTorqueAxisYaw => new DoubleVector3(1.0, 0.0, 0.0);
        public DoubleVector3 ControlTorqueAxisRoll => new DoubleVector3(0.0, 1.0, 0.0);

        public RocketAttitudeController(
            double rcsTorqueNm = 12_000.0,
            double reactionWheelTorqueNm = 3_000.0,
            double reactionWheelMaxAngularSpeed = 1.5,
            double angularDamping = 0.0,
            double maximumTorqueNm = 200_000.0)
        {
            RcsTorqueNm = NonNegative(rcsTorqueNm);
            ReactionWheelTorqueNm = NonNegative(reactionWheelTorqueNm);
            ReactionWheelMaxAngularSpeed = Positive(reactionWheelMaxAngularSpeed);
            AngularDamping = NonNegative(angularDamping);
            MaximumTorqueNm = Positive(maximumTorqueNm);
        }

        public DoubleVector3 ComputeTorque(
            AttitudeControls controls,
            RocketAttitudeState attitude,
            EngineModel gimballedEngine,
            double actualThrustN)
        {
            if (attitude == null) throw new ArgumentNullException(nameof(attitude));

            DoubleVector3 axisTorque = new DoubleVector3(
                Clamp(controls.Yaw, -1.0, 1.0) * RcsTorqueNm,
                Clamp(controls.Roll, -1.0, 1.0) * ReactionWheelTorqueNm,
                Clamp(controls.Pitch, -1.0, 1.0) * RcsTorqueNm);

            DoubleVector3 torque = axisTorque;

            if (gimballedEngine != null && actualThrustN > 0.0 && gimballedEngine.CanGimbal)
            {
                gimballedEngine.SetGimbal(controls.GimbalPitch, controls.GimbalYaw);
                DoubleVector3 thrustLocal = gimballedEngine.LocalThrustDirection() * actualThrustN;
                // Torque on the vessel about its centre of mass from the thrust
                // force F applied at the engine mount r: tau = r x F.
                torque += DoubleVector3.Cross(gimballedEngine.PositionLocal, thrustLocal);
            }

            if (AngularDamping > 0.0)
            {
                DoubleVector3 omega = attitude.AngularVelocity;
                torque -= new DoubleVector3(
                    omega.X * AngularDamping * attitude.PrincipalInertia.X,
                    omega.Y * AngularDamping * attitude.PrincipalInertia.Y,
                    omega.Z * AngularDamping * attitude.PrincipalInertia.Z);
            }

            double magnitude = torque.Length;
            if (magnitude > MaximumTorqueNm)
                torque *= MaximumTorqueNm / magnitude;
            return torque;
        }

        private static double Clamp(double value, double min, double max)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return 0.0;
            return value < min ? min : value > max ? max : value;
        }

        private static double NonNegative(double value)
            => value >= 0.0 && !double.IsNaN(value) && !double.IsInfinity(value)
                ? value
                : throw new ArgumentOutOfRangeException(nameof(value));

        private static double Positive(double value)
            => value > 0.0 && !double.IsNaN(value) && !double.IsInfinity(value)
                ? value
                : throw new ArgumentOutOfRangeException(nameof(value));
    }
}
