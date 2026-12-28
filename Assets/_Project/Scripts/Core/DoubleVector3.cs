using System;
using UnityEngine;

namespace OrbitalSimulator.Core
{
    /// <summary>
    /// Double-precision 3D vector for orbital-scale coordinates (metres).
    /// Unity's Vector3 is float32 (~7 significant digits): at 1e8 m from the
    /// origin that is ~10 m of jitter. Orbital state is integrated with
    /// this type and only rebased to float relative to the floating origin
    /// (see FloatingOrigin) immediately before being applied to a Transform.
    /// </summary>
    [Serializable]
    public readonly struct DoubleVector3 : IEquatable<DoubleVector3>
    {
        public readonly double X;
        public readonly double Y;
        public readonly double Z;

        public DoubleVector3(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public static DoubleVector3 Zero => new DoubleVector3(0.0, 0.0, 0.0);

        public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);

        public double LengthSquared => X * X + Y * Y + Z * Z;

        public DoubleVector3 Normalized
        {
            get
            {
                double len = Length;
                return len > 0.0 ? this / len : Zero;
            }
        }

        public static DoubleVector3 operator +(DoubleVector3 a, DoubleVector3 b)
            => new DoubleVector3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

        public static DoubleVector3 operator -(DoubleVector3 a, DoubleVector3 b)
            => new DoubleVector3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

        public static DoubleVector3 operator -(DoubleVector3 a)
            => new DoubleVector3(-a.X, -a.Y, -a.Z);

        public static DoubleVector3 operator *(DoubleVector3 a, double s)
            => new DoubleVector3(a.X * s, a.Y * s, a.Z * s);

        public static DoubleVector3 operator *(double s, DoubleVector3 a) => a * s;

        public static DoubleVector3 operator /(DoubleVector3 a, double s)
            => new DoubleVector3(a.X / s, a.Y / s, a.Z / s);

        public static double Dot(DoubleVector3 a, DoubleVector3 b)
            => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        public static DoubleVector3 Cross(DoubleVector3 a, DoubleVector3 b)
            => new DoubleVector3(
                a.Y * b.Z - a.Z * b.Y,
                a.Z * b.X - a.X * b.Z,
                a.X * b.Y - a.Y * b.X);

        public static double Distance(DoubleVector3 a, DoubleVector3 b) => (a - b).Length;

        public static DoubleVector3 FromVector3(Vector3 v)
            => new DoubleVector3(v.x, v.y, v.z);

        /// <summary>
        /// Cast to float ONLY after subtracting a nearby origin
        /// (typically <see cref="FloatingOrigin.Origin"/>). Casting an
        /// absolute world position to Vector3 reintroduces jitter.
        /// </summary>
        public Vector3 ToVector3RelativeTo(DoubleVector3 origin)
        {
            DoubleVector3 rel = this - origin;
            return new Vector3((float)rel.X, (float)rel.Y, (float)rel.Z);
        }

        public bool Equals(DoubleVector3 other)
            => X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z);

        public override bool Equals(object obj)
            => obj is DoubleVector3 other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(X, Y, Z);

        public override string ToString() => $"({X:R}, {Y:R}, {Z:R})";
    }
}
