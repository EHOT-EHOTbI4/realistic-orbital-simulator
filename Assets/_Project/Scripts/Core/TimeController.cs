using System;
using UnityEngine;

namespace OrbitalSimulator.Core
{
    /// <summary>
    /// Time-warp ladder and per-frame simulation budget.
    /// Time.timeScale is intentionally NOT modified: warping must advance the
    /// double-precision physics with bounded substeps, not scale the render
    /// clock (which would destabilise UI, input and the integrator).
    /// </summary>
    public sealed class TimeController : MonoBehaviour
    {
        public static readonly float[] WarpLadder =
        {
            1f, 5f, 10f, 50f, 100f, 1000f, 10000f, 100000f
        };

        public const int MaximumSubstepsPerFrame = 400;
        public const double MaximumUnscaledDelta = 0.25;

        private int warpIndex;

        public float CurrentScale => WarpLadder[warpIndex];
        public bool IsWarped => warpIndex > 0;

        public event Action<float> WarpChanged;

        /// <summary>Requested simulated seconds for this frame, before substep budgeting.</summary>
        public double FrameSimulationSeconds(double unscaledDelta)
        {
            if (double.IsNaN(unscaledDelta) || double.IsInfinity(unscaledDelta) || unscaledDelta <= 0.0)
                return 0.0;
            double bounded = Math.Min(unscaledDelta, MaximumUnscaledDelta);
            return bounded * CurrentScale;
        }

        /// <summary>
        /// Number of integration substeps for a requested duration, capped by
        /// <see cref="MaximumSubstepsPerFrame"/>. The caller uses the cap to
        /// derive a stable effective step instead of silently dropping time.
        /// </summary>
        public static int SubstepsFor(double duration, double maximumStep)
        {
            if (duration <= 0.0 || maximumStep <= 0.0) return 1;
            int requested = (int)Math.Ceiling(duration / maximumStep);
            return Math.Max(1, Math.Min(MaximumSubstepsPerFrame, requested));
        }

        public void SetWarp(float scale)
        {
            int best = 0;
            float bestDiff = float.MaxValue;
            for (int i = 0; i < WarpLadder.Length; i++)
            {
                float diff = Mathf.Abs(WarpLadder[i] - scale);
                if (diff < bestDiff)
                {
                    bestDiff = diff;
                    best = i;
                }
            }
            SetWarpIndex(best);
        }

        public void WarpUp() => SetWarpIndex(Mathf.Min(warpIndex + 1, WarpLadder.Length - 1));

        public void WarpDown() => SetWarpIndex(Mathf.Max(warpIndex - 1, 0));

        private void SetWarpIndex(int index)
        {
            if (index == warpIndex)
                return;
            warpIndex = index;
            WarpChanged?.Invoke(CurrentScale);
        }
    }
}
