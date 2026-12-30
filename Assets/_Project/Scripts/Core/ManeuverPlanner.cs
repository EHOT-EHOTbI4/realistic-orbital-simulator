using System;
using System.Collections.Generic;

namespace OrbitalSimulator.Core
{
    /// <summary>
    /// Sequential maneuver node planner and executor. Predicts the state at
    /// each node using the exact two-body propagator, derives inertial delta-v
    /// from the orbital frame, and computes the resulting post-burn orbit.
    /// Execution is handled by the physics integrator consuming delta-v via
    /// real thrust and propellant flow.
    /// </summary>
    public sealed class ManeuverPlanner
    {
        private readonly List<ManeuverNode> nodes = new List<ManeuverNode>();

        public IReadOnlyList<ManeuverNode> Nodes => nodes;
        public double TotalDeltaVMagnitude
        {
            get
            {
                double sum = 0.0;
                foreach (ManeuverNode node in nodes) sum += node.DeltaVMagnitude;
                return sum;
            }
        }

        public void AddNode(ManeuverNode node)
        {
            nodes.Add(node);
            nodes.Sort((a, b) => a.TimeFromNow.CompareTo(b.TimeFromNow));
        }

        public void RemoveNode(int index) => nodes.RemoveAt(index);
        public void Clear() => nodes.Clear();

        /// <summary>State immediately before a node, including all earlier burns.</summary>
        public OrbitalState StateAtNode(
            int index,
            OrbitalState initialState,
            double gravitationalParameter)
        {
            if (index < 0 || index >= nodes.Count) throw new ArgumentOutOfRangeException(nameof(index));
            OrbitalState state = initialState;
            double previousTime = 0.0;
            for (int i = 0; i <= index; i++)
            {
                ManeuverNode node = nodes[i];
                state = TwoBodyPropagator.Propagate(
                    state.Position, state.Velocity, gravitationalParameter,
                    node.TimeFromNow - previousTime);
                if (i < index)
                {
                    DoubleVector3 deltaV = node.InertialDeltaV(state.Position, state.Velocity);
                    state = new OrbitalState(state.Position, state.Velocity + deltaV);
                }
                previousTime = node.TimeFromNow;
            }
            return state;
        }

        public DoubleVector3 DeltaVAtNode(
            int index,
            OrbitalState initialState,
            double gravitationalParameter)
        {
            OrbitalState state = StateAtNode(index, initialState, gravitationalParameter);
            return nodes[index].InertialDeltaV(state.Position, state.Velocity);
        }

        public OrbitalState StateAfterAllNodes(
            OrbitalState initialState,
            double gravitationalParameter)
        {
            OrbitalState state = initialState;
            double previousTime = 0.0;
            foreach (ManeuverNode node in nodes)
            {
                state = TwoBodyPropagator.Propagate(
                    state.Position, state.Velocity, gravitationalParameter,
                    node.TimeFromNow - previousTime);
                DoubleVector3 deltaV = node.InertialDeltaV(state.Position, state.Velocity);
                state = new OrbitalState(state.Position, state.Velocity + deltaV);
                previousTime = node.TimeFromNow;
            }
            return state;
        }

        public OrbitalElements PredictedElements(
            OrbitalState initialState,
            double gravitationalParameter)
        {
            OrbitalState final = StateAfterAllNodes(initialState, gravitationalParameter);
            return OrbitalElements.FromState(final.Position, final.Velocity, gravitationalParameter);
        }

        /// <summary>Impulse required for a Hohmann transfer to a circular target radius.</summary>
        public static ManeuverNode HohmannTransfer(
            OrbitalState initialState,
            double gravitationalParameter,
            double targetRadius)
        {
            OrbitalElements elements = OrbitalElements.FromState(
                initialState.Position, initialState.Velocity, gravitationalParameter);
            double r1 = initialState.Position.Length;
            if (r1 <= 0.0 || targetRadius <= 0.0)
                throw new ArgumentException("Orbit radii must be positive.");

            double transferSemiMajor = 0.5 * (r1 + targetRadius);
            double transferPeriapsisSpeed = Math.Sqrt(
                gravitationalParameter * (2.0 / r1 - 1.0 / transferSemiMajor));
            double circularSpeed = Math.Sqrt(gravitationalParameter / r1);
            double deltaV = transferPeriapsisSpeed - circularSpeed;

            // Approximate time from the current true anomaly to periapsis.
            double meanMotion = Math.Sqrt(gravitationalParameter /
                (elements.SemiMajorAxis * elements.SemiMajorAxis * elements.SemiMajorAxis));
            double eccentricAnomaly = Math.Atan2(
                Math.Sqrt(1.0 - elements.Eccentricity * elements.Eccentricity) *
                    Math.Sin(elements.TrueAnomaly),
                elements.Eccentricity + Math.Cos(elements.TrueAnomaly));
            double meanAnomaly = eccentricAnomaly - elements.Eccentricity * Math.Sin(eccentricAnomaly);
            double timeToPeriapsis = (2.0 * Math.PI - meanAnomaly) / meanMotion;

            return new ManeuverNode(timeToPeriapsis, deltaV, 0.0, 0.0);
        }
    }
}
