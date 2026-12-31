using System;
using System.Collections.Generic;

namespace OrbitalSimulator.Core
{
    /// <summary>
    /// Physical part-based rocket configuration. Owns dry mass, propellant,
    /// centre of mass, principal inertia tensor, engines, RCS/reaction wheels
    /// and the rigid-body attitude state. Every value here feeds the physics
    /// integrator; nothing is visual-only.
    /// Nodes are integer stages: parts attached to node 0 separate first,
    /// node 1 next, etc. The command/payload core has node int.MaxValue.
    /// </summary>
    public sealed class RocketAssembly
    {
        public const int CoreNode = int.MaxValue;

        private readonly List<RocketPart> parts = new List<RocketPart>();
        private readonly List<EngineModel> engines = new List<EngineModel>();
        private bool hasCorePart;

        public RocketAssembly(DoubleQuaternion orientation = default)
        {
            Attitude = new RocketAttitudeState(
                orientation.W == 0.0 && orientation.X == 0.0 && orientation.Y == 0.0 && orientation.Z == 0.0
                    ? DoubleQuaternion.Identity
                    : orientation,
                DoubleVector3.Zero,
                new DoubleVector3(1.0, 1.0, 1.0));
            AttitudeController = new RocketAttitudeController();
            Sas = new SASController();
            RecomputeDerivedData();
        }

        public IReadOnlyList<RocketPart> Parts => parts;
        public IReadOnlyList<EngineModel> Engines => engines;
        public RocketAttitudeState Attitude { get; private set; }
        public RocketAttitudeController AttitudeController { get; }
        public SASController Sas { get; }
        public EngineModel GimballedEngine { get; private set; }

        public double DryMassKg { get; private set; }
        public double TotalPropellantKg { get; private set; }
        public double TotalMassKg => DryMassKg + TotalPropellantKg;
        public DoubleVector3 CentreOfMassLocal { get; private set; }
        public DoubleVector3 PrincipalInertia { get; private set; }
        public double BallisticCoefficient { get; set; }
        public double CurrentAvailableThrustN { get; private set; }
        public double MaxAvailableThrustN { get; private set; }
        /// <summary>Full-throttle thrust capability of all fuelled engines,
        /// independent of current ignition/throttle commands.</summary>
        public double MaxThrustCapabilityN { get; private set; }
        public double RcsTorqueNm { get; private set; }
        public double ReactionWheelTorqueNm { get; private set; }

        public int LowestAttachNode { get; private set; } = CoreNode;
        /// <summary>True only while a core remains above a detachable node.
        /// A jettisoned stage contains a single node group and no core part,
        /// so it correctly reports false.</summary>
        public bool HasDetachableStage => hasCorePart && LowestAttachNode != CoreNode;

        public double DeltaVRemaining
        {
            get
            {
                double dry = DryMassKg;
                double propellant = TotalPropellantKg;
                if (propellant <= 0.0 || dry <= 0.0) return 0.0;

                // Piecewise rocket-equation integration across stages and
                // engines with differing specific impulses.
                double remaining = propellant;
                double mass = dry + remaining;
                double deltaV = 0.0;
                var groups = new List<Tuple<double, double>>();
                foreach (EngineModel engine in engines)
                {
                    if (engine.PropellantKg > 0.0)
                        groups.Add(Tuple.Create(engine.PropellantKg, engine.SpecificImpulseSeconds));
                }
                // Include tank propellant not directly owned by an engine using
                // the average active engine Isp (conservative engineering model).
                double enginePropellant = 0.0;
                double ispWeighted = 0.0;
                foreach (var group in groups)
                {
                    enginePropellant += group.Item1;
                    ispWeighted += group.Item1 * group.Item2;
                }
                double tankOnly = Math.Max(0.0, remaining - enginePropellant);
                if (tankOnly > 0.0)
                {
                    double isp = enginePropellant > 0.0 ? ispWeighted / enginePropellant : 300.0;
                    groups.Add(Tuple.Create(tankOnly, isp));
                }

                foreach (var group in groups)
                {
                    double burn = Math.Min(remaining, group.Item1);
                    if (burn <= 0.0) continue;
                    double nextMass = mass - burn;
                    deltaV += group.Item2 * RocketFlightState.StandardGravity * Math.Log(mass / nextMass);
                    remaining -= burn;
                    mass = nextMass;
                }
                return deltaV;
            }
        }

        public bool AddPart(RocketPart part)
        {
            if (part == null) throw new ArgumentNullException(nameof(part));
            if (part.AttachNode < 0) throw new ArgumentException("Attach node must be non-negative.");
            parts.Add(part);
            if (part.Engine != null)
                engines.Add(part.Engine);
            RecomputeDerivedData();
            return true;
        }

        /// <summary>
        /// Узел активной ступени: двигатели горят только на нём. Это младший
        /// из ещё не отделённых узлов, а для сборки без отделяемых ступеней —
        /// ядро. Раньше команда зажигания включала все двигатели сразу,
        /// включая верхнюю ступень сквозь нижнюю.
        /// </summary>
        public int ActiveStageNode => LowestAttachNode;

        /// <summary>
        /// Validates that detachable parts form contiguous stage groups and
        /// that at least one core part exists. Returns false when invalid.
        /// Node numbering need not start at zero: after the lowest stage has
        /// separated, the remaining groups stay contiguous from their minimum.
        /// </summary>
        public bool ValidateConnections()
        {
            if (parts.Count == 0) return false;
            bool hasCore = false;
            var nodes = new HashSet<int>();
            foreach (RocketPart part in parts)
            {
                if (part.AttachNode == CoreNode) hasCore = true;
                else nodes.Add(part.AttachNode);
            }
            if (!hasCore) return false;
            if (nodes.Count == 0) return true;
            var ordered = new List<int>(nodes);
            ordered.Sort();
            for (int i = 1; i < ordered.Count; i++)
            {
                if (ordered[i] != ordered[i - 1] + 1) return false;
            }
            return true;
        }

        public void SetEngineCommands(bool ignited, double throttle)
        {
            foreach (RocketPart part in parts)
            {
                EngineModel engine = part.Engine;
                if (engine == null) continue;

                double engineThrottle;
                if (engine == GimballedEngine || GimballedEngine == null)
                    engineThrottle = throttle;
                else if (!engine.CanGimbal && engine.Type == EngineType.Solid)
                    engineThrottle = 1.0;
                else
                    engineThrottle = throttle;

                // Горят только двигатели активной ступени; двигатели верхних
                // ступеней физически закрыты ещё не отделёнными частями ниже.
                engine.SetCommand(ignited && part.AttachNode == ActiveStageNode, engineThrottle);
            }
            RecomputeThrust();
        }

        public void UpdateEngineResponse(double deltaTime)
        {
            foreach (EngineModel engine in engines)
                engine.UpdateResponse(deltaTime);
            RecomputeThrust();
        }

        /// <summary>
        /// Burns propellant for one step. Tank parts are the authoritative
        /// reservoir, shared by every engine on the same stage node: engines
        /// are served sequentially (in part order) and each engine's actual
        /// consumption is deducted from its node's tanks (proportionally to
        /// their current contents) before the next engine is refuelled.
        /// Total consumption across all engines on a node therefore never
        /// exceeds that node's tank stock — no engine gets independent
        /// access to the full shared reserve, and no propellant is created.
        /// <see cref="EngineModel.PropellantKg"/> is a per-step working
        /// snapshot refuelled from the node's tanks here; when the node has
        /// tanks but they are empty the snapshot is synchronised to zero so
        /// a dry engine cannot keep burning phantom fuel. Nodes without any
        /// tank parts keep the engine's own reservoir untouched (legacy
        /// standalone-engine model). Engines that consume nothing leave
        /// every tank untouched.
        /// </summary>
        public void AdvancePropellant(double deltaTime)
        {
            if (deltaTime <= 0.0 || double.IsNaN(deltaTime) || double.IsInfinity(deltaTime)) return;

            foreach (RocketPart part in parts)
            {
                EngineModel engine = part.Engine;
                if (engine == null) continue;

                // Current tank stock on this engine's node, after deductions
                // by engines already served this step.
                bool nodeHasTanks = false;
                double nodeTankTotal = 0.0;
                foreach (RocketPart tank in parts)
                {
                    if (!tank.HasPropellant || tank.AttachNode != part.AttachNode) continue;
                    nodeHasTanks = true;
                    nodeTankTotal += tank.PropellantKg;
                }

                if (nodeHasTanks && engine.PropellantCapacityKg > 0.0)
                    engine.Refuel(nodeTankTotal);

                double before = engine.PropellantKg;
                engine.Consume(deltaTime);
                double used = Math.Max(0.0, before - engine.PropellantKg);
                if (used <= 0.0 || !nodeHasTanks) continue;

                // Deduct exactly what this engine consumed from the shared
                // node tanks before serving the next engine, so the summed
                // consumption of all engines stays within the tank stock.
                double remaining = Math.Max(0.0, nodeTankTotal - used);
                foreach (RocketPart tank in parts)
                {
                    if (!tank.HasPropellant || tank.AttachNode != part.AttachNode) continue;
                    if (nodeTankTotal <= 0.0) continue;
                    double factor = remaining / nodeTankTotal;
                    tank.PropellantKg = Math.Min(tank.PropellantCapacityKg, tank.PropellantKg * factor);
                }
            }
            RecomputeDerivedData();
        }

        /// <summary>World (inertial) thrust vector from all active engines.</summary>
        public DoubleVector3 TotalThrustInertial(DoubleQuaternion orientation)
        {
            DoubleVector3 total = DoubleVector3.Zero;
            foreach (EngineModel engine in engines)
            {
                double thrust = engine.CurrentThrustN;
                if (thrust > 0.0)
                    total += orientation.Rotate(engine.LocalThrustDirection()) * thrust;
            }
            return total;
        }

        public double TotalMassFlowKgPerSecond
        {
            get
            {
                double flow = 0.0;
                foreach (EngineModel engine in engines) flow += engine.MaxMassFlowKgPerSecond * engine.EffectiveThrottle;
                return flow;
            }
        }

        public bool AnyEngineIgnited
        {
            get
            {
                foreach (EngineModel engine in engines)
                    if (engine.IsIgnited && engine.EffectiveThrottle > 0.0) return true;
                return false;
            }
        }

        public void StepAttitude(double deltaTime, DoubleVector3 externalTorque)
        {
            Attitude.Advance(deltaTime, (omega, q) => externalTorque, deltaTime);
        }

        /// <summary>
        /// Separates the lowest-numbered detachable node and returns it as an
        /// independent assembly with preserved mass, attitude and angular
        /// velocity, plus the separation impulse applied to each assembly.
        /// Both assemblies receive equal and opposite momentum changes.
        /// </summary>
        public RocketAssembly SeparateStage(DoubleVector3 separationImpulseN)
        {
            if (!HasDetachableStage) return null;
            if (!ValidateConnections()) throw new InvalidOperationException("Rocket assembly connections are invalid.");

            int node = LowestAttachNode;
            var jettisonedParts = new List<RocketPart>();
            foreach (RocketPart part in parts)
                if (part.AttachNode == node) jettisonedParts.Add(part);

            var stage = new RocketAssembly(Attitude.Orientation);
            foreach (RocketPart part in jettisonedParts)
            {
                parts.Remove(part);
                engines.Remove(part.Engine);
                if (GimballedEngine == part.Engine) GimballedEngine = null;
                // The jettisoned stage keeps its current propellant state;
                // separation must not create or destroy mass.
                stage.AddPart(part);
            }
            stage.Attitude.SetState(Attitude.Orientation, Attitude.AngularVelocity);
            stage.SetEngineCommands(false, 0.0);
            SetEngineCommands(false, 0.0);

            RecomputeDerivedData();
            stage.RecomputeDerivedData();

            // Equal and opposite linear impulse: deltaP = J, -J.
            stage.SeparationLinearImpulse = separationImpulseN;
            SeparationLinearImpulse = -separationImpulseN;
            return stage;
        }

        public DoubleVector3 SeparationLinearImpulse { get; private set; } = DoubleVector3.Zero;

        public void ApplySeparationImpulse()
        {
            if (SeparationLinearImpulse.LengthSquared <= 0.0) return;
            // Caller applies to RocketFlightState; consumed here to avoid repeats.
            SeparationLinearImpulse = DoubleVector3.Zero;
        }

        private void RecomputeThrust()
        {
            CurrentAvailableThrustN = 0.0;
            MaxAvailableThrustN = 0.0;
            MaxThrustCapabilityN = 0.0;
            foreach (RocketPart part in parts)
            {
                EngineModel engine = part.Engine;
                if (engine == null) continue;

                CurrentAvailableThrustN += engine.CurrentThrustN;
                MaxAvailableThrustN += engine.MaxThrustN * engine.EffectiveThrottle;
                // Предлётная тяговая возможность — только активная ступень:
                // верхняя ступень не может создать тягу, пока нижняя на месте.
                if (part.AttachNode == ActiveStageNode && engine.PropellantKg > 0.0)
                    MaxThrustCapabilityN += engine.MaxThrustN;
            }
        }

        public void RecomputeDerivedData()
        {
            double dry = 0.0;
            double propellant = 0.0;
            int lowest = CoreNode;
            bool core = false;
            foreach (RocketPart part in parts)
            {
                dry += part.DryMassKg;
                propellant += part.PropellantKg;
                if (part.AttachNode == CoreNode) core = true;
                if (part.AttachNode < lowest) lowest = part.AttachNode;
            }
            DryMassKg = dry;
            TotalPropellantKg = propellant;
            LowestAttachNode = lowest;
            hasCorePart = core;

            double totalMass = TotalMassKg;
            DoubleVector3 weighted = DoubleVector3.Zero;
            foreach (RocketPart part in parts)
                weighted += part.PositionLocal * part.CurrentMassKg;
            CentreOfMassLocal = totalMass > 0.0 ? weighted / totalMass : DoubleVector3.Zero;

            DoubleVector3 inertia = DoubleVector3.Zero;
            foreach (RocketPart part in parts)
            {
                DoubleVector3 local = part.LocalInertia();
                DoubleVector3 r = CentreOfMassLocal - part.PositionLocal;
                inertia += new DoubleVector3(
                    local.X + part.CurrentMassKg * (r.Y * r.Y + r.Z * r.Z),
                    local.Y + part.CurrentMassKg * (r.X * r.X + r.Z * r.Z),
                    local.Z + part.CurrentMassKg * (r.X * r.X + r.Y * r.Y));
            }
            PrincipalInertia = new DoubleVector3(
                Math.Max(1.0, inertia.X),
                Math.Max(1.0, inertia.Y),
                Math.Max(1.0, inertia.Z));
            Attitude.SetInertia(PrincipalInertia);

            double rcsTorqueNm = 0.0;
            double reactionWheelTorqueNm = 0.0;
            foreach (RocketPart part in parts)
            {
                rcsTorqueNm += part.RcsTorqueNm;
                reactionWheelTorqueNm += part.ReactionWheelTorqueNm;
            }
            RcsTorqueNm = rcsTorqueNm;
            ReactionWheelTorqueNm = reactionWheelTorqueNm;
            AttitudeController.RcsTorqueNm = Math.Max(AttitudeController.RcsTorqueNm, rcsTorqueNm);
            AttitudeController.ReactionWheelTorqueNm = Math.Max(AttitudeController.ReactionWheelTorqueNm, reactionWheelTorqueNm);

            // Карданный двигатель переизбирается по фактическому составу:
            // после отделения ступени с первым карданным двигателем им становится
            // следующий подходящий, а не «никто» до конца полёта.
            GimballedEngine = null;
            foreach (RocketPart part in parts)
            {
                if (part.Engine != null && part.Engine.CanGimbal)
                {
                    GimballedEngine = part.Engine;
                    break;
                }
            }

            RecomputeThrust();
        }

        /// <summary>Factory for the player's starter launch vehicle (real SI masses).</summary>
        public static RocketAssembly CreateStarterVehicle(DoubleQuaternion orientation = default)
        {
            var assembly = new RocketAssembly(orientation);
            // Booster stage (node 0)
            assembly.AddPart(new RocketPart(
                "Booster Tank", RocketPartType.FuelTank, 1_500.0, 9_000.0, 0,
                new DoubleVector3(0.0, -12.0, 0.0), sizeMeters: new DoubleVector3(2.4, 10.0, 2.4)));
            assembly.AddPart(new RocketPart(
                "Booster Engine", RocketPartType.LiquidEngine, 900.0, 0.0, 0,
                new DoubleVector3(0.0, -17.0, 0.0),
                engine: new EngineModel("Main Liquid Engine", EngineType.Liquid,
                    900_000.0, 300.0, 900.0, 9_000.0, 6.0, new DoubleVector3(0.0, -17.0, 0.0),
                    0.2, 4.0),
                sizeMeters: new DoubleVector3(1.4, 2.5, 1.4)));
            assembly.AddPart(new RocketPart(
                "Stage Decoupler", RocketPartType.Decoupler, 200.0, 0.0, 0,
                new DoubleVector3(0.0, -6.5, 0.0), sizeMeters: new DoubleVector3(2.4, 0.4, 2.4)));
            // Upper stage (node 1)
            assembly.AddPart(new RocketPart(
                "Upper Tank", RocketPartType.FuelTank, 600.0, 3_000.0, 1,
                new DoubleVector3(0.0, -2.5, 0.0), sizeMeters: new DoubleVector3(2.0, 6.0, 2.0)));
            assembly.AddPart(new RocketPart(
                "Vacuum Engine", RocketPartType.LiquidEngine, 450.0, 0.0, 1,
                new DoubleVector3(0.0, -6.0, 0.0),
                engine: new EngineModel("Upper Stage Engine", EngineType.Liquid,
                    220_000.0, 340.0, 450.0, 3_000.0, 4.0, new DoubleVector3(0.0, -6.0, 0.0),
                    0.1, 5.0),
                sizeMeters: new DoubleVector3(1.2, 2.0, 1.2)));
            // Core (command + payload + control)
            assembly.AddPart(new RocketPart(
                "Command Module", RocketPartType.CommandModule, 1_200.0, 0.0, CoreNode,
                new DoubleVector3(0.0, 2.0, 0.0), rcsTorqueNm: 8_000.0,
                sizeMeters: new DoubleVector3(2.4, 3.0, 2.4)));
            assembly.AddPart(new RocketPart(
                "Science Payload", RocketPartType.Payload, 1_000.0, 0.0, CoreNode,
                new DoubleVector3(0.0, 4.5, 0.0), sizeMeters: new DoubleVector3(2.0, 2.0, 2.0)));
            assembly.AddPart(new RocketPart(
                "RCS Thruster Block", RocketPartType.RcsThruster, 80.0, 0.0, CoreNode,
                new DoubleVector3(0.0, 1.0, 0.0), rcsTorqueNm: 6_000.0,
                sizeMeters: new DoubleVector3(0.8, 0.8, 0.8)));
            assembly.AddPart(new RocketPart(
                "Reaction Wheel Assembly", RocketPartType.ReactionWheel, 120.0, 0.0, CoreNode,
                new DoubleVector3(0.0, 1.5, 0.0), reactionWheelTorqueNm: 2_500.0,
                sizeMeters: new DoubleVector3(0.8, 0.8, 0.8)));
            assembly.BallisticCoefficient = 0.00015;
            assembly.RecomputeDerivedData();
            return assembly;
        }
    }
}
