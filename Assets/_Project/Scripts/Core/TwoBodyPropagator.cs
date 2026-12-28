using System;
using UnityEngine;

namespace OrbitalSimulator.Core
{
    /// <summary>
    /// Exact two-body propagation with universal variables. This is preferable to
    /// repeated Euler integration for coasting trajectories: circular, elliptical,
    /// parabolic-limit and hyperbolic states share one implementation.
    /// </summary>
    public static class TwoBodyPropagator
    {
        private const int MaxIterations = 100;
        private const double ConvergenceTolerance = 1e-10;

        public static OrbitalState Propagate(
            DoubleVector3 position,
            DoubleVector3 velocity,
            double gravitationalParameter,
            double deltaTime)
        {
            if (gravitationalParameter <= 0.0 || double.IsNaN(gravitationalParameter) ||
                double.IsInfinity(gravitationalParameter))
                throw new ArgumentOutOfRangeException(nameof(gravitationalParameter));
            if (double.IsNaN(deltaTime) || double.IsInfinity(deltaTime))
                throw new ArgumentOutOfRangeException(nameof(deltaTime));

            double initialRadius = position.Length;
            double initialSpeedSquared = DoubleVector3.Dot(velocity, velocity);
            if (initialRadius <= 0.0)
                throw new ArgumentException("Position must have a non-zero radius.", nameof(position));

            double inverseSemiMajorAxis = 2.0 / initialRadius -
                initialSpeedSquared / gravitationalParameter;
            double radialVelocityTerm = DoubleVector3.Dot(position, velocity) /
                Math.Sqrt(gravitationalParameter);
            double sqrtMu = Math.Sqrt(gravitationalParameter);

            double chi = InitialGuess(
                deltaTime,
                initialRadius,
                inverseSemiMajorAxis,
                radialVelocityTerm,
                sqrtMu);

            double z = 0.0;
            double c = 0.5;
            double s = 1.0 / 6.0;
            bool converged = false;

            for (int iteration = 0; iteration < MaxIterations; iteration++)
            {
                z = inverseSemiMajorAxis * chi * chi;
                Stumpff(z, out c, out s);

                double residual = radialVelocityTerm * chi * chi * c +
                    (1.0 - inverseSemiMajorAxis * initialRadius) * chi * chi * chi * s +
                    initialRadius * chi - sqrtMu * deltaTime;
                double derivative = radialVelocityTerm * chi * (1.0 - z * s) +
                    (1.0 - inverseSemiMajorAxis * initialRadius) * chi * chi * c + initialRadius;

                if (Math.Abs(derivative) <= double.Epsilon)
                    throw new InvalidOperationException("Two-body propagation encountered a singular derivative.");

                double correction = residual / derivative;
                chi -= correction;

                if (Math.Abs(correction) <= ConvergenceTolerance * Math.Max(1.0, Math.Abs(chi)))
                {
                    converged = true;
                    break;
                }
            }

            if (!converged)
                throw new InvalidOperationException("Two-body propagation did not converge; reduce the integration step.");

            z = inverseSemiMajorAxis * chi * chi;
            Stumpff(z, out c, out s);

            double f = 1.0 - chi * chi / initialRadius * c;
            double g = deltaTime - chi * chi * chi / sqrtMu * s;
            DoubleVector3 nextPosition = f * position + g * velocity;

            double nextRadius = nextPosition.Length;
            if (nextRadius <= 0.0)
                throw new InvalidOperationException("Propagation produced a singular collision state.");

            double fDot = sqrtMu / (nextRadius * initialRadius) * chi * (z * s - 1.0);
            double gDot = 1.0 - chi * chi / nextRadius * c;
            DoubleVector3 nextVelocity = fDot * position + gDot * velocity;

            return new OrbitalState(nextPosition, nextVelocity);
        }

        public static OrbitalState[] Substep(
            DoubleVector3 position,
            DoubleVector3 velocity,
            double gravitationalParameter,
            double duration,
            double maximumStep)
        {
            if (maximumStep <= 0.0 || double.IsNaN(maximumStep) || double.IsInfinity(maximumStep))
                throw new ArgumentOutOfRangeException(nameof(maximumStep));
            if (double.IsNaN(duration) || double.IsInfinity(duration))
                throw new ArgumentOutOfRangeException(nameof(duration));

            int steps = Math.Max(1, (int)Math.Ceiling(Math.Abs(duration) / maximumStep));
            double step = duration / steps;
            var states = new OrbitalState[steps + 1];
            states[0] = new OrbitalState(position, velocity);

            for (int i = 1; i < states.Length; i++)
            {
                states[i] = Propagate(states[i - 1].Position, states[i - 1].Velocity,
                    gravitationalParameter, step);
            }
            return states;
        }

        private static double InitialGuess(
            double deltaTime,
            double radius,
            double inverseSemiMajorAxis,
            double radialVelocityTerm,
            double sqrtMu)
        {
            if (inverseSemiMajorAxis > 1e-10)
                return sqrtMu * deltaTime * inverseSemiMajorAxis;

            if (inverseSemiMajorAxis < -1e-10)
            {
                double semiMajorAxis = 1.0 / inverseSemiMajorAxis;
                double sign = deltaTime >= 0.0 ? 1.0 : -1.0;
                double numerator = -2.0 * sqrtMu * sqrtMu * inverseSemiMajorAxis * deltaTime;
                double denominator = radialVelocityTerm + sign * Math.Sqrt(-sqrtMu * sqrtMu * semiMajorAxis) *
                    (1.0 - radius * inverseSemiMajorAxis);
                double argument = numerator / denominator;
                if (argument > 0.0 && !double.IsInfinity(argument) && !double.IsNaN(argument))
                    return sign * Math.Sqrt(-semiMajorAxis) * Math.Log(argument);
            }

            return sqrtMu * deltaTime / radius;
        }

        private static void Stumpff(double z, out double c, out double s)
        {
            const double epsilon = 1e-6;
            if (z > epsilon)
            {
                double sqrtZ = Math.Sqrt(z);
                c = (1.0 - Math.Cos(sqrtZ)) / z;
                s = (sqrtZ - Math.Sin(sqrtZ)) / (sqrtZ * sqrtZ * sqrtZ);
            }
            else if (z < -epsilon)
            {
                double sqrtNegativeZ = Math.Sqrt(-z);
                c = (Math.Cosh(sqrtNegativeZ) - 1.0) / -z;
                s = (Math.Sinh(sqrtNegativeZ) - sqrtNegativeZ) /
                    (sqrtNegativeZ * sqrtNegativeZ * sqrtNegativeZ);
            }
            else
            {
                // Taylor expansion avoids cancellation at and near parabolic energy.
                c = 0.5 - z / 24.0 + z * z / 720.0 - z * z * z / 40320.0;
                s = 1.0 / 6.0 - z / 120.0 + z * z / 5040.0 - z * z * z / 362880.0;
            }
        }
    }

    /// <summary>Double-precision position and velocity, SI units.</summary>
    public readonly struct OrbitalState
    {
        public readonly DoubleVector3 Position;
        public readonly DoubleVector3 Velocity;

        public OrbitalState(DoubleVector3 position, DoubleVector3 velocity)
        {
            Position = position;
            Velocity = velocity;
        }

        public double SpecificEnergy(double gravitationalParameter)
            => 0.5 * DoubleVector3.Dot(Velocity, Velocity) -
                gravitationalParameter / Position.Length;

        public DoubleVector3 SpecificAngularMomentum()
            => DoubleVector3.Cross(Position, Velocity);
    }
}
