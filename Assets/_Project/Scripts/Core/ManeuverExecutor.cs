using System;

namespace OrbitalSimulator.Core
{
    public enum ManeuverExecutionStatus
    {
        Idle,
        Steering,
        Burning,
        Completed,
        Failed
    }

    public enum ManeuverFailureReason
    {
        None,
        UnreachableDeltaV,
        InsufficientPropellant
    }

    /// <summary>
    /// Executes planned maneuver nodes using real engine thrust and propellant.
    /// For each node in planner order the executor:
    ///  1. preflights the required delta-v against the assembly rocket-equation
    ///     capability (an unreachable node is failed without burning fuel),
    ///  2. steers the vehicle toward the required inertial delta-v direction
    ///     through the SAS target override (same physical torque path as
    ///     manual/SAS flight), starting early enough for the slew,
    ///  3. burns with a throttle shaped by the remaining delta-v so engine
    ///     spool/response lag cannot overshoot, centred on the node time, and
    ///  4. subtracts only thrust delta-v delivered by the integrator
    ///     (<see cref="RocketFlightState.LastThrustDeltaV"/>) from the
    ///     requirement — gravity and drag never count as burn progress.
    /// If propellant is exhausted mid-burn the node fails instead of
    /// reporting success.
    /// </summary>
    public sealed class ManeuverExecutor
    {
        private const double CompletionToleranceMetersPerSecond = 0.25;
        private const double AlignmentMinimumDot = 0.985;
        private const double MaximumAngularVelocityForBurnRadiansPerSecond = 0.25;
        // Horizon over which the throttle command winds down as the remaining
        // delta-v approaches zero; longer than the engine response lag, so
        // the burn settles without overshoot.
        private const double ThrottleHorizonSeconds = 1.0;

        private readonly ManeuverPlanner planner;
        private OrbitalState referenceState;
        private double environmentMu;
        private bool initialized;

        private int nextNodeIndex;
        private int activeNodeIndex = -1;
        private DoubleVector3 requiredDeltaVVector = DoubleVector3.Zero;
        private DoubleVector3 requiredUnit = DoubleVector3.Zero;
        private DoubleVector3 remainingInertialDeltaV = DoubleVector3.Zero;
        private DoubleVector3 totalAppliedDeltaV = DoubleVector3.Zero;
        private SASController steeringSas;

        public ManeuverExecutor(ManeuverPlanner planner)
        {
            this.planner = planner ?? throw new ArgumentNullException(nameof(planner));
        }

        public ManeuverExecutionStatus Status { get; private set; } = ManeuverExecutionStatus.Idle;
        public ManeuverFailureReason LastFailureReason { get; private set; } = ManeuverFailureReason.None;
        public bool IsExecuting => activeNodeIndex >= 0;
        public int ActiveNodeIndex => activeNodeIndex;
        public int CompletedNodeCount { get; private set; }
        public int FailedNodeCount { get; private set; }
        public double RemainingDeltaV => remainingInertialDeltaV.Length;
        public DoubleVector3 RemainingDeltaVVector => remainingInertialDeltaV;
        public double ActiveRequiredDeltaV => requiredDeltaVVector.Length;
        public DoubleVector3 TotalAppliedDeltaV => totalAppliedDeltaV;
        public double ElapsedTime { get; private set; }
        public double LeadTime { get; private set; }

        public void Reset(OrbitalState state, double gravitationalParameter)
        {
            ClearSteeringOverride();
            referenceState = state;
            environmentMu = gravitationalParameter;
            initialized = true;
            nextNodeIndex = 0;
            activeNodeIndex = -1;
            requiredDeltaVVector = DoubleVector3.Zero;
            requiredUnit = DoubleVector3.Zero;
            remainingInertialDeltaV = DoubleVector3.Zero;
            totalAppliedDeltaV = DoubleVector3.Zero;
            ElapsedTime = 0.0;
            LeadTime = 0.0;
            CompletedNodeCount = 0;
            FailedNodeCount = 0;
            Status = ManeuverExecutionStatus.Idle;
            LastFailureReason = ManeuverFailureReason.None;
        }

        /// <summary>
        /// Computes the required inertial thrust direction and engine command
        /// for the next integration step. Returns the desired direction (zero
        /// when no burn is scheduled or active). Steering toward the target is
        /// requested through the SAS override as a side effect while a node is
        /// active; the caller applies <paramref name="engineIgnited"/> /
        /// <paramref name="targetThrottle"/> to the rocket.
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
                deltaTime <= 0.0 || double.IsNaN(deltaTime) || double.IsInfinity(deltaTime))
                return DoubleVector3.Zero;

            RocketAssembly assembly = rocket.Assembly;
            SASController sas = rocket.Sas ?? assembly.Sas;
            double capabilityThrust = assembly.MaxThrustCapabilityN;

            // Propellant exhausted (or engines dry) while a node is active:
            // the burn cannot be completed, so fail the node honestly.
            if (activeNodeIndex >= 0 && capabilityThrust <= 0.0)
            {
                FailActiveNode(ManeuverFailureReason.InsufficientPropellant);
                return DoubleVector3.Zero;
            }

            if (activeNodeIndex < 0)
            {
                if (nextNodeIndex >= planner.Nodes.Count) return DoubleVector3.Zero;

                ManeuverNode node = planner.Nodes[nextNodeIndex];
                OrbitalState nodeState = planner.StateAtNode(nextNodeIndex, referenceState, environmentMu);
                DoubleVector3 requiredVector = node.InertialDeltaV(nodeState.Position, nodeState.Velocity);
                double requiredMagnitude = node.DeltaVMagnitude;

                if (requiredMagnitude <= CompletionToleranceMetersPerSecond)
                {
                    // Trivial node: nothing to steer or burn.
                    requiredDeltaVVector = requiredVector;
                    nextNodeIndex++;
                    CompletedNodeCount++;
                    Status = ManeuverExecutionStatus.Completed;
                    LastFailureReason = ManeuverFailureReason.None;
                    remainingInertialDeltaV = DoubleVector3.Zero;
                    return DoubleVector3.Zero;
                }

                double accelerationCapability = capabilityThrust / Math.Max(1.0, assembly.TotalMassKg);
                double burnDurationEstimate = accelerationCapability > 0.0
                    ? requiredMagnitude / accelerationCapability
                    : double.PositiveInfinity;
                double burnLead = double.IsInfinity(burnDurationEstimate)
                    ? double.PositiveInfinity
                    : 0.5 * burnDurationEstimate + 0.5 * ThrottleHorizonSeconds;
                double slewLead = EstimateSlewSeconds(assembly, sas, requiredVector);
                double activationTime = node.TimeFromNow - burnLead - slewLead;
                double nextTime = ElapsedTime + deltaTime;
                if (nextTime < activationTime) return DoubleVector3.Zero;

                // Preflight: never start a burn the propellant cannot finish.
                double capabilityDeltaV = assembly.DeltaVRemaining;
                double preflightTolerance = Math.Max(0.5, 0.02 * requiredMagnitude);
                if (requiredMagnitude > capabilityDeltaV + preflightTolerance)
                {
                    requiredDeltaVVector = requiredVector;
                    remainingInertialDeltaV = requiredVector;
                    nextNodeIndex++;
                    FailedNodeCount++;
                    Status = ManeuverExecutionStatus.Failed;
                    LastFailureReason = ManeuverFailureReason.UnreachableDeltaV;
                    return DoubleVector3.Zero;
                }

                activeNodeIndex = nextNodeIndex;
                requiredDeltaVVector = requiredVector;
                requiredUnit = requiredVector.Normalized;
                remainingInertialDeltaV = requiredVector;
                steeringSas = sas;
                LeadTime = burnLead;
                Status = ManeuverExecutionStatus.Steering;
            }

            // Burn direction is fixed inertially at activation (requiredUnit).
            // Chasing the residual vector would let small off-axis delivery
            // rotate the target away from the nose and stall the burn in
            // Steering; instead throttle/completion use the remaining
            // delta-v projected onto the required direction, and any small
            // perpendicular residual is reported via TotalAppliedDeltaV.
            double projectedRemaining = DoubleVector3.Dot(remainingInertialDeltaV, requiredUnit);
            if (remainingInertialDeltaV.Length <= CompletionToleranceMetersPerSecond ||
                projectedRemaining <= CompletionToleranceMetersPerSecond)
            {
                CompleteActiveNode();
                return DoubleVector3.Zero;
            }

            DoubleVector3 desired = requiredUnit.LengthSquared > 0.0
                ? requiredUnit
                : remainingInertialDeltaV.Normalized;

            if (steeringSas != null)
            {
                DoubleVector3 referenceUp = currentState.Position.LengthSquared > 0.0
                    ? currentState.Position.Normalized
                    : new DoubleVector3(0.0, 0.0, 1.0);
                steeringSas.SetTargetOverride(DoubleQuaternion.LookRotation(desired, referenceUp));
            }

            if (capabilityThrust <= 0.0 || assembly.TotalPropellantKg <= 0.0)
            {
                FailActiveNode(ManeuverFailureReason.InsufficientPropellant);
                return desired;
            }

            DoubleVector3 forward = assembly.Attitude.Forward;
            double alignment = DoubleVector3.Dot(forward, desired);
            double angularVelocity = assembly.Attitude.AngularVelocity.Length;
            bool aligned = alignment >= AlignmentMinimumDot &&
                           angularVelocity <= MaximumAngularVelocityForBurnRadiansPerSecond;
            if (!aligned)
            {
                Status = ManeuverExecutionStatus.Steering;
                return desired;
            }

            Status = ManeuverExecutionStatus.Burning;
            double acceleration = capabilityThrust / Math.Max(1.0, assembly.TotalMassKg);
            double throttle = acceleration > 0.0
                ? projectedRemaining / (acceleration * ThrottleHorizonSeconds)
                : 0.0;
            targetThrottle = Math.Max(0.01, Math.Min(1.0, throttle));
            engineIgnited = true;
            return desired;
        }

        /// <summary>
        /// Records thrust delta-v actually delivered by the integrator during
        /// the current substep (see <see cref="RocketFlightState.LastThrustDeltaV"/>).
        /// Subtracted vectorially from the active node's requirement; calls
        /// made while no node is active are ignored, so manual burns and
        /// gravity/drag velocity changes never count as maneuver progress.
        /// </summary>
        public void RecordAppliedDeltaV(DoubleVector3 thrustDeltaV)
        {
            if (double.IsNaN(thrustDeltaV.X) || double.IsNaN(thrustDeltaV.Y) || double.IsNaN(thrustDeltaV.Z) ||
                double.IsInfinity(thrustDeltaV.X) || double.IsInfinity(thrustDeltaV.Y) || double.IsInfinity(thrustDeltaV.Z))
                throw new ArgumentException("Applied delta-v must be finite.", nameof(thrustDeltaV));
            if (activeNodeIndex < 0) return;

            totalAppliedDeltaV += thrustDeltaV;
            remainingInertialDeltaV -= thrustDeltaV;

            double projectedRemaining = DoubleVector3.Dot(remainingInertialDeltaV, requiredUnit);
            if (remainingInertialDeltaV.Length <= CompletionToleranceMetersPerSecond ||
                projectedRemaining <= CompletionToleranceMetersPerSecond)
                CompleteActiveNode();
        }

        public void AdvanceClock(double deltaTime)
        {
            if (deltaTime < 0.0 || double.IsNaN(deltaTime) || double.IsInfinity(deltaTime))
                throw new ArgumentOutOfRangeException(nameof(deltaTime));
            ElapsedTime += deltaTime;
        }

        private void CompleteActiveNode()
        {
            CompletedNodeCount++;
            Status = ManeuverExecutionStatus.Completed;
            LastFailureReason = ManeuverFailureReason.None;
            activeNodeIndex = -1;
            nextNodeIndex++;
            remainingInertialDeltaV = DoubleVector3.Zero;
            ClearSteeringOverride();
        }

        private void FailActiveNode(ManeuverFailureReason reason)
        {
            FailedNodeCount++;
            Status = ManeuverExecutionStatus.Failed;
            LastFailureReason = reason;
            activeNodeIndex = -1;
            nextNodeIndex++;
            // remainingInertialDeltaV intentionally kept: it reports the
            // undelivered delta-v.
            ClearSteeringOverride();
        }

        private void ClearSteeringOverride()
        {
            if (steeringSas != null) steeringSas.ClearTargetOverride();
            steeringSas = null;
        }

        private static double EstimateSlewSeconds(
            RocketAssembly assembly,
            SASController sas,
            DoubleVector3 requiredVector)
        {
            if (requiredVector.LengthSquared <= 0.0) return 0.0;
            double dot = DoubleVector3.Dot(assembly.Attitude.Forward, requiredVector.Normalized);
            dot = Math.Max(-1.0, Math.Min(1.0, dot));
            double angle = Math.Acos(dot);
            if (angle < 0.01) return 0.0;

            double torque = sas != null ? sas.MaximumTorqueNm : 12_000.0;
            DoubleVector3 inertia = assembly.Attitude.PrincipalInertia;
            double inertiaMax = Math.Max(Math.Abs(inertia.X), Math.Max(Math.Abs(inertia.Y), Math.Abs(inertia.Z)));
            double angularAcceleration = torque / Math.Max(1.0, inertiaMax);
            // Accelerate/decelerate slew profile with margin for PD settling.
            return 2.0 * Math.Sqrt(angle / angularAcceleration) * 1.25 + 0.75;
        }
    }
}
