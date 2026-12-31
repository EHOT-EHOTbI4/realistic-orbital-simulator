using System;
using UnityEngine;

namespace OrbitalSimulator.Core
{
    /// <summary>
    /// Double-precision quaternion for spacecraft attitude. Unity's Quaternion
    /// uses float32; orbital attitude integration over long warped intervals
    /// needs double precision. Local axes: +X right, +Y forward (thrust),
    /// +Z up, consistent with <see cref="RocketAttitudeState"/>.
    /// </summary>
    [Serializable]
    public readonly struct DoubleQuaternion : IEquatable<DoubleQuaternion>
    {
        public readonly double X;
        public readonly double Y;
        public readonly double Z;
        public readonly double W;

        public DoubleQuaternion(double x, double y, double z, double w)
        {
            double norm = Math.Sqrt(x * x + y * y + z * z + w * w);
            if (norm <= 0.0 || double.IsNaN(norm) || double.IsInfinity(norm))
                throw new ArgumentException("Quaternion must have a finite non-zero norm.");
            X = x / norm;
            Y = y / norm;
            Z = z / norm;
            W = w / norm;
        }

        // Raw components without renormalisation. Arithmetic on quaternions
        // (derivatives such as 0.5 * q * omega, RK4 stage combinations) must
        // preserve magnitude — including the legitimate zero derivative at
        // omega = 0 — so operators below use this constructor. Only values
        // that represent orientations should be normalised, via the public
        // constructor or <see cref="Normalized"/>.
        private DoubleQuaternion(double x, double y, double z, double w, bool rawComponents)
        {
            X = x;
            Y = y;
            Z = z;
            W = w;
        }

        private static DoubleQuaternion FromComponents(double x, double y, double z, double w)
            => new DoubleQuaternion(x, y, z, w, true);

        public static DoubleQuaternion Identity => new DoubleQuaternion(0.0, 0.0, 0.0, 1.0);

        /// <summary>Right-handed rotation of <paramref name="angleRadians"/> about a unit axis.</summary>
        public static DoubleQuaternion FromAxisAngle(DoubleVector3 axis, double angleRadians)
        {
            double length = axis.Length;
            if (length <= 0.0 || double.IsNaN(length) || double.IsInfinity(length))
                throw new ArgumentException("Axis must have a finite non-zero length.", nameof(axis));
            double half = 0.5 * angleRadians;
            double sine = Math.Sin(half) / length;
            return new DoubleQuaternion(axis.X * sine, axis.Y * sine, axis.Z * sine, Math.Cos(half));
        }

        public DoubleVector3 Rotate(DoubleVector3 vector)
        {
            // t = 2 * (q_xyz x v), v' = v + w*t + q_xyz x t
            DoubleVector3 q = new DoubleVector3(X, Y, Z);
            DoubleVector3 t = 2.0 * DoubleVector3.Cross(q, vector);
            return vector + W * t + DoubleVector3.Cross(q, t);
        }

        public DoubleVector3 Unrotate(DoubleVector3 vector)
        {
            DoubleVector3 q = new DoubleVector3(-X, -Y, -Z);
            DoubleVector3 t = 2.0 * DoubleVector3.Cross(q, vector);
            return vector + W * t + DoubleVector3.Cross(q, t);
        }

        /// <summary>Concatenation: applies <paramref name="right"/> first, then this rotation.</summary>
        public static DoubleQuaternion operator *(DoubleQuaternion a, DoubleQuaternion b)
            => FromComponents(
                a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y,
                a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X,
                a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W,
                a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z);

        /// <summary>Quaternion product with a pure quaternion (0, omega), scaled by 0.5.
        /// This is a derivative (qDot = 0.5 * q * (0, omega_body)); at omega = 0 it is
        /// legitimately the zero quaternion, so it must not be renormalised.</summary>
        public static DoubleQuaternion operator *(DoubleQuaternion q, DoubleVector3 omega)
            => FromComponents(
                0.5 * (q.W * omega.X + q.Y * omega.Z - q.Z * omega.Y),
                0.5 * (q.W * omega.Y + q.Z * omega.X - q.X * omega.Z),
                0.5 * (q.W * omega.Z + q.X * omega.Y - q.Y * omega.X),
                0.5 * (-q.X * omega.X - q.Y * omega.Y - q.Z * omega.Z));

        public static DoubleQuaternion operator +(DoubleQuaternion a, DoubleQuaternion b)
            => FromComponents(a.X + b.X, a.Y + b.Y, a.Z + b.Z, a.W + b.W);

        public static DoubleQuaternion operator -(DoubleQuaternion a, DoubleQuaternion b)
            => FromComponents(a.X - b.X, a.Y - b.Y, a.Z - b.Z, a.W - b.W);

        public static DoubleQuaternion operator *(double s, DoubleQuaternion q)
            => FromComponents(s * q.X, s * q.Y, s * q.Z, s * q.W);

        public static DoubleQuaternion operator *(DoubleQuaternion q, double s) => s * q;

        public DoubleQuaternion Conjugate => FromComponents(-X, -Y, -Z, W);

        /// <summary>Unit quaternion with the same direction. The zero quaternion
        /// (e.g. a zero derivative, or <c>default</c>) has no direction and
        /// normalises to <see cref="Identity"/>; non-finite input throws.</summary>
        public DoubleQuaternion Normalized
        {
            get
            {
                double norm = Math.Sqrt(X * X + Y * Y + Z * Z + W * W);
                if (norm == 0.0) return Identity;
                if (double.IsNaN(norm) || double.IsInfinity(norm))
                    throw new ArgumentException("Quaternion must have a finite norm.");
                return FromComponents(X / norm, Y / norm, Z / norm, W / norm);
            }
        }

        /// <summary>Shortest geodesic from this orientation to <paramref name="target"/> as a rotation vector.</summary>
        public DoubleVector3 RotationVectorTo(DoubleQuaternion target)
        {
            DoubleQuaternion delta = target * Conjugate;
            if (delta.W < 0.0)
                delta = FromComponents(-delta.X, -delta.Y, -delta.Z, -delta.W);

            DoubleVector3 axis = new DoubleVector3(delta.X, delta.Y, delta.Z);
            double sine = axis.Length;
            if (sine < 1e-12)
                return (2.0 * axis) * (1.0 + 0.5 * delta.X * delta.X / (delta.W * delta.W));
            double angle = 2.0 * Math.Atan2(sine, delta.W);
            return axis * (angle / sine);
        }

        /// <summary>Shortest angular distance in radians between two orientations.</summary>
        public double AngleTo(DoubleQuaternion target)
            => RotationVectorTo(target).Length;

        public Quaternion ToUnity()
        {
            // Прямое копирование компонентов между RH-физикой и LH-Unity
            // переставляет оси: визуальный корпус оказывался повёрнут на
            // 90° относительно физического (ракета «лежала на боку» при
            // вертикальном старте). Собираем Unity-поворот через образы
            // локальных осей: +Z — по образу физики +Z, +Y — как можно
            // ближе к образу физики +Y (ось корпуса — доминантная).
            Vector3 localZ = Rotate(new DoubleVector3(0.0, 0.0, 1.0))
                .ToVector3RelativeTo(DoubleVector3.Zero);
            Vector3 localY = Rotate(new DoubleVector3(0.0, 1.0, 0.0))
                .ToVector3RelativeTo(DoubleVector3.Zero);
            return Quaternion.LookRotation(localZ, localY);
        }

        public static DoubleQuaternion FromUnity(Quaternion q)
            => new DoubleQuaternion(q.x, q.y, q.z, q.w);

        /// <summary>Builds an orientation where local +Y points along <paramref name="forward"/>
        /// and local +Z is as close as possible to <paramref name="up"/>.</summary>
        public static DoubleQuaternion LookRotation(DoubleVector3 forward, DoubleVector3 up)
        {
            DoubleVector3 y = forward.Normalized;
            if (y.LengthSquared <= 0.0)
                throw new ArgumentException("Forward direction must be non-zero.", nameof(forward));
            DoubleVector3 x = DoubleVector3.Cross(y, up);
            if (x.LengthSquared < 1e-18)
            {
                DoubleVector3 fallback = Math.Abs(y.Z) < 0.9
                    ? new DoubleVector3(0.0, 0.0, 1.0)
                    : new DoubleVector3(1.0, 0.0, 0.0);
                x = DoubleVector3.Cross(y, fallback);
            }
            x = x.Normalized;
            DoubleVector3 z = DoubleVector3.Cross(x, y).Normalized;

            // Columns of the rotation matrix R are (x, y, z):
            //   R = [ x.X y.X z.X ]
            //       [ x.Y y.Y z.Y ]
            //       [ x.Z y.Z z.Z ]
            // Standard branch-stable matrix-to-quaternion conversion
            // (mRC denotes row R, column C of that layout).
            double m00 = x.X, m01 = y.X, m02 = z.X;
            double m10 = x.Y, m11 = y.Y, m12 = z.Y;
            double m20 = x.Z, m21 = y.Z, m22 = z.Z;
            double trace = m00 + m11 + m22;
            double qw, qx, qy, qz;
            if (trace > 0.0)
            {
                double s = Math.Sqrt(trace + 1.0) * 2.0; // s = 4 * qw
                qw = 0.25 * s;
                qx = (m21 - m12) / s;
                qy = (m02 - m20) / s;
                qz = (m10 - m01) / s;
            }
            else if (m00 > m11 && m00 > m22)
            {
                double s = Math.Sqrt(1.0 + m00 - m11 - m22) * 2.0; // s = 4 * qx
                qw = (m21 - m12) / s;
                qx = 0.25 * s;
                qy = (m01 + m10) / s;
                qz = (m02 + m20) / s;
            }
            else if (m11 > m22)
            {
                double s = Math.Sqrt(1.0 + m11 - m00 - m22) * 2.0; // s = 4 * qy
                qw = (m02 - m20) / s;
                qx = (m01 + m10) / s;
                qy = 0.25 * s;
                qz = (m12 + m21) / s;
            }
            else
            {
                double s = Math.Sqrt(1.0 + m22 - m00 - m11) * 2.0; // s = 4 * qz
                qw = (m10 - m01) / s;
                qx = (m02 + m20) / s;
                qy = (m12 + m21) / s;
                qz = 0.25 * s;
            }
            return new DoubleQuaternion(qx, qy, qz, qw);
        }

        public bool Equals(DoubleQuaternion other)
            => X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z) && W.Equals(other.W);

        public override bool Equals(object obj) => obj is DoubleQuaternion other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(X, Y, Z, W);

        public override string ToString() => $"({X:R}, {Y:R}, {Z:R}, {W:R})";
    }
}
