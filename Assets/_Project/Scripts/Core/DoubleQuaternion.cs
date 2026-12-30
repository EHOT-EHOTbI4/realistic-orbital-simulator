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
            => new DoubleQuaternion(
                a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y,
                a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X,
                a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W,
                a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z);

        /// <summary>Quaternion product with a pure quaternion (0, omega), scaled by 0.5.</summary>
        public static DoubleQuaternion operator *(DoubleQuaternion q, DoubleVector3 omega)
            => new DoubleQuaternion(
                0.5 * (q.W * omega.X + q.Y * omega.Z - q.Z * omega.Y),
                0.5 * (q.W * omega.Y + q.Z * omega.X - q.X * omega.Z),
                0.5 * (q.W * omega.Z + q.X * omega.Y - q.Y * omega.X),
                0.5 * (-q.X * omega.X - q.Y * omega.Y - q.Z * omega.Z));

        public static DoubleQuaternion operator +(DoubleQuaternion a, DoubleQuaternion b)
            => new DoubleQuaternion(a.X + b.X, a.Y + b.Y, a.Z + b.Z, a.W + b.W);

        public static DoubleQuaternion operator -(DoubleQuaternion a, DoubleQuaternion b)
            => new DoubleQuaternion(a.X - b.X, a.Y - b.Y, a.Z - b.Z, a.W - b.W);

        public static DoubleQuaternion operator *(double s, DoubleQuaternion q)
            => new DoubleQuaternion(s * q.X, s * q.Y, s * q.Z, s * q.W);

        public static DoubleQuaternion operator *(DoubleQuaternion q, double s) => s * q;

        public DoubleQuaternion Conjugate => new DoubleQuaternion(-X, -Y, -Z, W);

        public DoubleQuaternion Normalized => new DoubleQuaternion(X, Y, Z, W);

        /// <summary>Shortest geodesic from this orientation to <paramref name="target"/> as a rotation vector.</summary>
        public DoubleVector3 RotationVectorTo(DoubleQuaternion target)
        {
            DoubleQuaternion delta = target * Conjugate;
            if (delta.W < 0.0)
                delta = new DoubleQuaternion(-delta.X, -delta.Y, -delta.Z, -delta.W);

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
            => new Quaternion((float)X, (float)Y, (float)Z, (float)W);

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

            // Columns of the rotation matrix are (x, y, z).
            double trace = x.X + y.Y + z.Z;
            double qw, qx, qy, qz;
            if (trace > 0.0)
            {
                double s = 0.5 / Math.Sqrt(trace + 1.0);
                qw = 0.25 / s;
                qx = (z.Y - y.Z) * s;
                qy = (x.Z - z.X) * s;
                qz = (y.X - x.Y) * s;
            }
            else if (x.X > y.Y && x.X > z.Z)
            {
                double s = 2.0 * Math.Sqrt(1.0 + x.X - y.Y - z.Z);
                qw = (z.Y - y.Z) / s;
                qx = 0.25 * s;
                qy = (x.Y + y.X) / s;
                qz = (x.Z + z.X) / s;
            }
            else if (y.Y > z.Z)
            {
                double s = 2.0 * Math.Sqrt(1.0 + y.Y - x.X - z.Z);
                qw = (x.Z - z.X) / s;
                qx = (x.Y + y.X) / s;
                qy = 0.25 * s;
                qz = (y.Z + z.Y) / s;
            }
            else
            {
                double s = 2.0 * Math.Sqrt(1.0 + z.Z - x.X - y.Y);
                qw = (y.X - x.Y) / s;
                qx = (x.Z + z.X) * 0.5 / s * 2.0;
                qy = (y.Z + z.Y) * 0.5 / s * 2.0;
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
