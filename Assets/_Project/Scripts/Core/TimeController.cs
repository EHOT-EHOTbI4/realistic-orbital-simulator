using System;
using UnityEngine;

namespace OrbitalSimulator.Core
{
    /// <summary>
    /// Time-warp controller (Stage 2 foundation).
    /// NOTE: simply scaling Time.timeScale is NOT enough at high warp for
    /// orbital physics - the integrator must substep. This component owns
    /// the warp ladder and the effective scale so physics code can query a
    /// single source of truth; substepping arrives with Stage 2 physics.
    /// </summary>
    public sealed class TimeController : MonoBehaviour
    {
        public static readonly float[] WarpLadder =
        {
            1f, 5f, 10f, 50f, 100f, 1000f, 10000f, 100000f
        };

        private int warpIndex;

        public float CurrentScale => WarpLadder[warpIndex];
        public bool IsWarped => warpIndex > 0;

        public event Action<float> WarpChanged;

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
            Time.timeScale = CurrentScale;
            WarpChanged?.Invoke(CurrentScale);
        }

        private void OnDisable() => Time.timeScale = 1f;
    }
}
