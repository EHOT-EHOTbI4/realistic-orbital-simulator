using System;

namespace OrbitalSimulator.Core
{
    public enum GameplayMode
    {
        RocketInterior,
        RocketExterior,
        Eva
    }

    /// <summary>Pure state machine for cockpit, exterior and EVA transitions.</summary>
    public sealed class GameplaySession
    {
        public const double DockingRadius = 5.0;
        public const double MaximumEvaSpeed = 20.0;

        public GameplayMode Mode { get; private set; } = GameplayMode.RocketInterior;
        public DoubleVector3 EvaOffset { get; private set; } = DoubleVector3.Zero;
        public DoubleVector3 EvaVelocity { get; private set; } = DoubleVector3.Zero;
        public bool CanDock => Mode == GameplayMode.Eva && EvaOffset.Length <= DockingRadius;

        public bool Undock(bool allowed)
        {
            if (!allowed || Mode == GameplayMode.Eva) return false;
            Mode = GameplayMode.Eva;
            EvaOffset = new DoubleVector3(4.0, 0.0, 0.0);
            EvaVelocity = DoubleVector3.Zero;
            return true;
        }

        public bool Dock()
        {
            if (!CanDock) return false;
            Mode = GameplayMode.RocketInterior;
            EvaOffset = DoubleVector3.Zero;
            EvaVelocity = DoubleVector3.Zero;
            return true;
        }

        public void ToggleInteriorExterior()
        {
            if (Mode == GameplayMode.RocketInterior)
                Mode = GameplayMode.RocketExterior;
            else if (Mode == GameplayMode.RocketExterior)
                Mode = GameplayMode.RocketInterior;
        }

        /// <summary>Moves the astronaut in rocket-local metres with mild damping.</summary>
        public void MoveEva(DoubleVector3 acceleration, double deltaTime)
        {
            if (deltaTime < 0.0 || double.IsNaN(deltaTime) || double.IsInfinity(deltaTime))
                throw new ArgumentOutOfRangeException(nameof(deltaTime));
            if (Mode != GameplayMode.Eva || deltaTime == 0.0) return;

            EvaVelocity += acceleration * deltaTime;
            EvaVelocity *= Math.Exp(-0.8 * deltaTime);
            double speed = EvaVelocity.Length;
            if (speed > MaximumEvaSpeed)
                EvaVelocity = EvaVelocity * (MaximumEvaSpeed / speed);
            EvaOffset += EvaVelocity * deltaTime;
        }

        public void Reset()
        {
            Mode = GameplayMode.RocketInterior;
            EvaOffset = DoubleVector3.Zero;
            EvaVelocity = DoubleVector3.Zero;
        }
    }
}
