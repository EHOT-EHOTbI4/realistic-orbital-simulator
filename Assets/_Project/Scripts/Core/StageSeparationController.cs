using System;
using System.Collections.Generic;

namespace OrbitalSimulator.Core
{
    /// <summary>Physical record of a separated stage, integrated independently.</summary>
    public sealed class SeparatedStage
    {
        public SeparatedStage(
            RocketAssembly assembly,
            DoubleVector3 position,
            DoubleVector3 velocity,
            string name)
        {
            Assembly = assembly ?? throw new ArgumentNullException(nameof(assembly));
            Position = position;
            Velocity = velocity;
            Name = name;
        }

        public RocketAssembly Assembly { get; }
        public DoubleVector3 Position { get; private set; }
        public DoubleVector3 Velocity { get; private set; }
        public string Name { get; }
        public bool Impacted { get; private set; }

        public void Advance(FlightEnvironment environment, double duration, double maximumStep)
        {
            if (Impacted || duration <= 0.0) return;
            int steps = Math.Max(1, (int)Math.Ceiling(duration / maximumStep));
            double step = duration / steps;
            for (int i = 0; i < steps; i++)
            {
                DoubleVector3 gravity = environment.GravityAcceleration(Position);
                DoubleVector3 drag = environment.DragAcceleration(
                    Position, Velocity, Assembly.BallisticCoefficient);
                Velocity += (gravity + drag) * step;
                Position += Velocity * step;
                if (Position.Length <= environment.Radius)
                {
                    Position = Position.Normalized * (environment.Radius + 0.001);
                    Velocity = DoubleVector3.Zero;
                    Impacted = true;
                    break;
                }
            }
            Assembly.StepAttitude(duration, DoubleVector3.Zero);
        }
    }

    /// <summary>
    /// Performs physically continuous stage separation: preserves position and
    /// velocity at the instant of release, applies equal and opposite separation
    /// impulses (conserving total linear momentum), and hands the jettisoned
    /// stage to an independent physical object.
    /// </summary>
    public sealed class StageSeparationController
    {
        private readonly List<SeparatedStage> separated = new List<SeparatedStage>();

        public IReadOnlyList<SeparatedStage> SeparatedStages => separated;

        public bool CanSeparate(RocketFlightState rocket)
            => rocket != null && rocket.Assembly != null && rocket.Assembly.HasDetachableStage;

        public SeparatedStage Separate(
            RocketFlightState rocket,
            DoubleVector3 separationImpulseN,
            double separationImpulseSeconds = 0.5)
        {
            if (rocket == null) throw new ArgumentNullException(nameof(rocket));
            if (rocket.Assembly == null) throw new InvalidOperationException("Rocket has no physical assembly.");
            double dt = separationImpulseSeconds;
            if (dt <= 0.0 || double.IsNaN(dt) || double.IsInfinity(dt))
                throw new ArgumentOutOfRangeException(nameof(separationImpulseSeconds));

            RocketAssembly jettisoned = rocket.Assembly.SeparateStage(separationImpulseN);
            if (jettisoned == null) return null;

            DoubleVector3 impulseDeltaV = separationImpulseN * (dt / jettisoned.TotalMassKg);
            var stage = new SeparatedStage(
                jettisoned,
                rocket.Position,
                rocket.Velocity + impulseDeltaV,
                $"Stage {jettisoned.LowestAttachNode}");

            // Equal and opposite velocity change on the remaining vessel.
            double remainingMass = rocket.Assembly.TotalMassKg;
            if (remainingMass > 0.0)
                rocket.SetKinematics(
                    rocket.Position,
                    rocket.Velocity - separationImpulseN * (dt / remainingMass));

            rocket.DryMassKg = rocket.Assembly.DryMassKg;
            rocket.FuelKg = rocket.Assembly.TotalPropellantKg;
            rocket.Shutdown();
            separated.Add(stage);
            return stage;
        }

        public void AdvanceStages(FlightEnvironment environment, double duration, double maximumStep)
        {
            foreach (SeparatedStage stage in separated)
                stage.Advance(environment, duration, maximumStep);
        }

        public void Clear() => separated.Clear();
    }
}
