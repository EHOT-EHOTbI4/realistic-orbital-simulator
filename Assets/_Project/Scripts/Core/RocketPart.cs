using System;

namespace OrbitalSimulator.Core
{
    public enum RocketPartType
    {
        FuelTank,
        LiquidEngine,
        SolidBoosters,
        Decoupler,
        CommandModule,
        Payload,
        RcsThruster,
        ReactionWheel
    }

    /// <summary>
    /// A physical component of a rocket assembly: own dry mass, optional
    /// propellant, attachment node, position relative to the vessel reference
    /// frame and inertia contribution. Parts are pure data/physics objects
    /// independent of Unity GameObjects.
    /// </summary>
    public sealed class RocketPart
    {
        public RocketPart(
            string name,
            RocketPartType type,
            double dryMassKg,
            double propellantCapacityKg = 0.0,
            int attachNode = 0,
            DoubleVector3 positionLocal = default,
            EngineModel engine = null,
            double rcsTorqueNm = 0.0,
            double reactionWheelTorqueNm = 0.0,
            DoubleVector3 sizeMeters = default)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Part name is required.", nameof(name));
            if (dryMassKg < 0.0 || double.IsNaN(dryMassKg) || double.IsInfinity(dryMassKg))
                throw new ArgumentOutOfRangeException(nameof(dryMassKg));
            if (propellantCapacityKg < 0.0 || double.IsNaN(propellantCapacityKg) ||
                double.IsInfinity(propellantCapacityKg))
                throw new ArgumentOutOfRangeException(nameof(propellantCapacityKg));
            if (attachNode < 0) throw new ArgumentOutOfRangeException(nameof(attachNode));
            if (rcsTorqueNm < 0.0 || double.IsNaN(rcsTorqueNm) || double.IsInfinity(rcsTorqueNm))
                throw new ArgumentOutOfRangeException(nameof(rcsTorqueNm));
            if (reactionWheelTorqueNm < 0.0 || double.IsNaN(reactionWheelTorqueNm) ||
                double.IsInfinity(reactionWheelTorqueNm))
                throw new ArgumentOutOfRangeException(nameof(reactionWheelTorqueNm));

            Name = name;
            Type = type;
            DryMassKg = dryMassKg;
            PropellantCapacityKg = propellantCapacityKg;
            PropellantKg = propellantCapacityKg;
            AttachNode = attachNode;
            PositionLocal = positionLocal;
            Engine = engine;
            RcsTorqueNm = rcsTorqueNm;
            ReactionWheelTorqueNm = reactionWheelTorqueNm;
            SizeMeters = sizeMeters.LengthSquared > 0.0
                ? sizeMeters
                : new DoubleVector3(1.0, 2.0, 1.0);
        }

        public string Name { get; }
        public RocketPartType Type { get; }
        public double DryMassKg { get; }
        public double PropellantCapacityKg { get; }
        public double PropellantKg { get; internal set; }
        public double CurrentMassKg => DryMassKg + PropellantKg;
        public int AttachNode { get; }
        public DoubleVector3 PositionLocal { get; }
        public EngineModel Engine { get; }
        public double RcsTorqueNm { get; }
        public double ReactionWheelTorqueNm { get; }
        public DoubleVector3 SizeMeters { get; }

        public bool HasPropellant => PropellantCapacityKg > 0.0;

        /// <summary>Diagonal inertia of this part about its own centre of mass.</summary>
        public DoubleVector3 LocalInertia()
        {
            double m = CurrentMassKg;
            double sx2 = SizeMeters.X * SizeMeters.X;
            double sy2 = SizeMeters.Y * SizeMeters.Y;
            double sz2 = SizeMeters.Z * SizeMeters.Z;
            return new DoubleVector3(
                m * (sy2 + sz2) / 12.0,
                m * (sx2 + sz2) / 12.0,
                m * (sx2 + sy2) / 12.0);
        }

        public RocketPart Clone()
            => new RocketPart(
                Name, Type, DryMassKg, PropellantCapacityKg, AttachNode, PositionLocal,
                Engine != null ? new EngineModel(
                    Engine.Name, Engine.Type, Engine.MaxThrustN, Engine.SpecificImpulseSeconds,
                    Engine.DryMassKg, Engine.PropellantCapacityKg,
                    Engine.GimbalRangeRadians * 180.0 / Math.PI, Engine.PositionLocal,
                    Engine.IgnitionSpoolSeconds, Engine.ThrottleResponsePerSecond) : null,
                RcsTorqueNm, ReactionWheelTorqueNm, SizeMeters);
    }
}
