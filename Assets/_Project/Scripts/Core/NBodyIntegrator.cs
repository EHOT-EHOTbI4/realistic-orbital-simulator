using System;
using System.Collections.Generic;

namespace OrbitalSimulator.Core
{
    /// <summary>Point-mass N-body state with leapfrog (kick-drift-kick) integration.</summary>
    public sealed class NBodyIntegrator
    {
        public const double DefaultGravitationalConstant = 6.67430e-11;

        private readonly List<Body> bodies = new List<Body>();
        private readonly double gravitationalConstant;

        public NBodyIntegrator(double gravitationalConstant = DefaultGravitationalConstant)
        {
            if (gravitationalConstant <= 0.0 || double.IsNaN(gravitationalConstant) ||
                double.IsInfinity(gravitationalConstant))
                throw new ArgumentOutOfRangeException(nameof(gravitationalConstant));
            this.gravitationalConstant = gravitationalConstant;
        }

        public IReadOnlyList<Body> Bodies => bodies;

        public int AddBody(DoubleVector3 position, DoubleVector3 velocity, double mass)
        {
            if (mass <= 0.0 || double.IsNaN(mass) || double.IsInfinity(mass))
                throw new ArgumentOutOfRangeException(nameof(mass));

            double gravitationalParameter = gravitationalConstant * mass;
            if (double.IsNaN(gravitationalParameter) || double.IsInfinity(gravitationalParameter))
                throw new ArgumentOutOfRangeException(nameof(mass), "The resulting gravitational parameter is not finite.");

            bodies.Add(new Body(position, velocity, mass, gravitationalParameter));
            return bodies.Count - 1;
        }

        public void SetState(int index, DoubleVector3 position, DoubleVector3 velocity)
        {
            Body body = bodies[index];
            bodies[index] = new Body(position, velocity, body.Mass, body.GravitationalParameter);
        }

        public OrbitalState GetState(int index)
        {
            Body body = bodies[index];
            return new OrbitalState(body.Position, body.Velocity);
        }

        public void Step(double deltaTime)
        {
            if (deltaTime <= 0.0 || double.IsNaN(deltaTime) || double.IsInfinity(deltaTime))
                throw new ArgumentOutOfRangeException(nameof(deltaTime));
            if (bodies.Count == 0) return;

            DoubleVector3[] accelerations = Accelerations();
            for (int i = 0; i < bodies.Count; i++)
            {
                Body body = bodies[i];
                DoubleVector3 velocity = body.Velocity + accelerations[i] * (0.5 * deltaTime);
                DoubleVector3 position = body.Position + velocity * deltaTime;
                bodies[i] = new Body(position, velocity, body.Mass, body.GravitationalParameter);
            }

            DoubleVector3[] nextAccelerations = Accelerations();
            for (int i = 0; i < bodies.Count; i++)
            {
                Body body = bodies[i];
                DoubleVector3 velocity = body.Velocity + nextAccelerations[i] * (0.5 * deltaTime);
                bodies[i] = new Body(body.Position, velocity, body.Mass, body.GravitationalParameter);
            }
        }

        private DoubleVector3[] Accelerations()
        {
            var result = new DoubleVector3[bodies.Count];
            for (int i = 0; i < bodies.Count; i++)
            {
                DoubleVector3 acceleration = DoubleVector3.Zero;
                for (int j = 0; j < bodies.Count; j++)
                {
                    if (i == j) continue;
                    Body other = bodies[j];
                    DoubleVector3 displacement = other.Position - bodies[i].Position;
                    double distanceSquared = displacement.LengthSquared;
                    if (distanceSquared <= 0.0)
                        throw new InvalidOperationException("Two bodies occupy the same position.");
                    double distance = Math.Sqrt(distanceSquared);
                    // other.GravitationalParameter is G * other.Mass.
                    acceleration += (other.GravitationalParameter / distanceSquared) *
                        displacement.Normalized;
                }
                result[i] = acceleration;
            }
            return result;
        }

        public readonly struct Body
        {
            public readonly DoubleVector3 Position;
            public readonly DoubleVector3 Velocity;
            public readonly double Mass;
            public readonly double GravitationalParameter;

            internal Body(DoubleVector3 position, DoubleVector3 velocity, double mass,
                double gravitationalParameter)
            {
                Position = position;
                Velocity = velocity;
                Mass = mass;
                GravitationalParameter = gravitationalParameter;
            }
        }
    }
}
