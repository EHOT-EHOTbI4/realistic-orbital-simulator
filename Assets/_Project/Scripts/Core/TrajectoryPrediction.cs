using System;

namespace OrbitalSimulator.Core
{
    /// <summary>One physics-derived point on a predicted coasting trajectory.</summary>
    public readonly struct TrajectorySample
    {
        public readonly double Time;
        public readonly DoubleVector3 Position;
        public readonly DoubleVector3 Velocity;

        public TrajectorySample(double time, DoubleVector3 position, DoubleVector3 velocity)
        {
            Time = time;
            Position = position;
            Velocity = velocity;
        }
    }

    /// <summary>
    /// Samples a future coasting trajectory using exact two-body propagation
    /// from the initial state at every sample time, so error does not accumulate
    /// across the prediction horizon.
    /// </summary>
    public static class TrajectoryPrediction
    {
        public static TrajectorySample[] Sample(
            OrbitalState initialState,
            double gravitationalParameter,
            double duration,
            int sampleCount)
        {
            if (gravitationalParameter <= 0.0 || double.IsNaN(gravitationalParameter) ||
                double.IsInfinity(gravitationalParameter))
                throw new ArgumentOutOfRangeException(nameof(gravitationalParameter));
            if (duration < 0.0 || double.IsNaN(duration) || double.IsInfinity(duration))
                throw new ArgumentOutOfRangeException(nameof(duration));
            if (sampleCount < 2 || sampleCount > 4096)
                throw new ArgumentOutOfRangeException(nameof(sampleCount));

            var samples = new TrajectorySample[sampleCount];
            double step = duration / (sampleCount - 1);
            for (int i = 0; i < sampleCount; i++)
            {
                double time = step * i;
                OrbitalState state = time == 0.0
                    ? initialState
                    : TwoBodyPropagator.Propagate(
                        initialState.Position,
                        initialState.Velocity,
                        gravitationalParameter,
                        time);
                samples[i] = new TrajectorySample(time, state.Position, state.Velocity);
            }
            return samples;
        }
    }
}
