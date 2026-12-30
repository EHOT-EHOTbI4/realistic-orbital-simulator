using System;

namespace OrbitalSimulator.Core
{
    /// <summary>
    /// Executes planned maneuver nodes using real engine thrust and propellant.
    /// Uses a conservative thrust-limited start time so the burn is centred on
    /// the node, commands the engine and attitude toward the required impulse,
    /// and tracks the actual delta-v delivered by the physics integrator.
    /// </summary>
    public sealed class ManeuverExecutor
    {
        private readonly ManeuverPlanner planner;
        private OrbitalState referenceState;
        private double environmentMu;
        private int activeNodeIndex = -1;
        private DoubleVector3 remainingInertialDeltaV = DoubleVector3.Zero;
        private DoubleVector3 totalAppliedDeltaV = DoubleVector3.Zero;
        private bool initialized;

        public ManeuverExecutor(ManeuverPlanner planner)
        {
            this.planner = planner ?? throw new ArgumentNullException(nameof(planner));
        }

        public bool IsExecuting => activeNodeIndex >= 0;
        public int ActiveNodeIndex => activeNodeIndex;
        public double RemainingDeltaV => remainingInertialDeltaV.Length;
        public DoubleVector3 TotalAppliedDeltaV => totalAppliedDeltaV;
        public double ElapsedTime { get; private set; }
        public double LeadTime { get; private set; }

        public void Reset(OrbitalState state, double gravitationalParameter)
        {
            referenceState = state;
            environmentMu = gravitationalParameter;
            activeNodeIndex = -1;
            remainingInertialDeltaV = DoubleVector3.Zero;
            totalAppliedDeltaV = DoubleVector3.Zero;
            ElapsedTime = 0.0;
            LeadTime = 0.0;
            initialized = true;
        }

        /// <summary>
        /// Computes the required inertial thrust direction and engine command
        /// for the current frame. Returns Zero when no burn is scheduled.
        /// </summary>
        public DoubleVector3 Update(
            OrbitalState currentState,
            RocketFlightState rocket,
            FlightEnvironment environment,
            double deltaTime,
            out bool engineIgnited,
            out double targetThrottle)
        {
            engineIgnited = false;
            targetThrottle = 0.0;
            if (!initialized || rocket == null || rocket.Assembly == null ||
                deltaTime <= 0.0 || planner.Nodes.Count == 0)
                return DoubleVector3.Zero;

            double availableThrust = rocket.Assembly.MaxAvailableThrustN;
            if (availableThrust <= 0.0) return DoubleVector3.Zero;
            double maxAcceleration = availableThrust / Math.Max(1.0, rocket.Assembly.TotalMassKg);
            double nextTime = ElapsedTime + deltaTime;

            while (activeNodeIndex + 1 < planner.Nodes.Count)
            {
                int candidate = activeNodeIndex + 1;
                ManeuverNode node = planner.Nodes[candidate];
                double lead = Math.Min(node.TimeFromNow * 0.5,
                    0.5 * planner.TotalDeltaVMagnitude / Math.Max(0.001, maxAcceleration));
                if (nextTime < node.TimeFromNow - lead) break;
                if (activeNodeIndex >= 0) break;
                activeNodeIndex = candidate;
                LeadTime = lead;
                OrbitalState nodeState = planner.StateAtNode(
                    candidate, referenceState, environmentMu);
                remainingInertialDeltaV = node.InertialDeltaV(
                    nodeState.Position, nodeState.Velocity);
            }

            double remaining = remainingInertialDeltaV.Length;
            if (activeNodeIndex < 0 || remaining <= 0.1) return DoubleVector3.Zero;

            DoubleVector3 desired = remainingInertialDeltaV / remaining;
            DoubleVector3 actualThrust = rocket.Assembly.TotalThrustInertial(rocket.Assembly.Attitude.Orientation);
            double actualMagnitude = actualThrust.Length;
            double alignment = actualMagnitude > 0.0
                ? DoubleVector3.Dot(actualThrust / actualMagnitude, desired)
                : 1.0;

            if (alignment < 0.985) return desired;

            engineIgnited = true;
            double burnTime = remaining / Math.Max(0.001, maxAcceleration);
            targetThrottle = Math.Max(0.05, Math.Min(1.0,
                (deltaTime / Math.Max(0.001, burnTime)) * 1.2));
            return desired;
        }

        /// <summary>Records actual delivered delta-v from thrust integration.</summary>
        public void RecordAppliedDeltaV(DoubleVector3 inertialDeltaV)
        {
            totalAppliedDeltaV += inertialDeltaV;
            double current = remainingInertialDeltaV.Length;
            double updated = Math.Max(0.0, current - inertialDeltaV.Length);
            remainingInertialDeltaV = current > 0.0
                ? remainingInertialDeltaV * (updated / current)
                : DoubleVector3.Zero;
        }

        public void AdvanceClock(double deltaTime) => ElapsedTime += deltaTime;
    }
}
