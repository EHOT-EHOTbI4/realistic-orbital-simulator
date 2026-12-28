using System;
using System.Collections.Generic;
using UnityEngine;

namespace OrbitalSimulator.Core
{
    /// <summary>
    /// Floating origin (Stage 2 foundation): keeps the active vessel near
    /// (0,0,0) in float scene space while its true orbital position is held
    /// in double precision elsewhere. When the vessel drifts further than
    /// <see cref="RebaseDistance"/> from the origin, every registered
    /// transform is shifted by the same delta so relative geometry is
    /// preserved and float jitter disappears.
    ///
    /// Full integration with orbital bodies / physics substepping lands in
    /// Stage 2; this component provides the origin bookkeeping + shifting.
    /// </summary>
    public sealed class FloatingOrigin : MonoBehaviour
    {
        [SerializeField] private double rebaseDistance = 2000.0;

        private readonly List<Transform> bodies = new List<Transform>();

        /// <summary>World-space position (double) that maps to float (0,0,0).</summary>
        public DoubleVector3 Origin { get; private set; } = DoubleVector3.Zero;

        public double RebaseDistance
        {
            get => rebaseDistance;
            set => rebaseDistance = Math.Max(1.0, value);
        }

        public event Action<DoubleVector3> OriginShifted;

        public void Register(Transform body)
        {
            if (body != null && !bodies.Contains(body))
                bodies.Add(body);
        }

        public void Unregister(Transform body) => bodies.Remove(body);

        /// <summary>Rebase if <paramref name="focusWorldPosition"/> is too far from the origin.</summary>
        public bool TryRebase(DoubleVector3 focusWorldPosition)
        {
            if ((focusWorldPosition - Origin).LengthSquared <= rebaseDistance * rebaseDistance)
                return false;

            ShiftOrigin(focusWorldPosition);
            return true;
        }

        public void ShiftOrigin(DoubleVector3 newOrigin)
        {
            Vector3 deltaFloat = (Origin - newOrigin).ToVector3RelativeTo(DoubleVector3.Zero);
            Origin = newOrigin;

            for (int i = bodies.Count - 1; i >= 0; i--)
            {
                Transform body = bodies[i];
                if (body == null)
                {
                    bodies.RemoveAt(i);
                    continue;
                }
                body.position += deltaFloat;
            }

            OriginShifted?.Invoke(Origin);
        }

        public Vector3 WorldToLocalFloat(DoubleVector3 worldPosition)
            => worldPosition.ToVector3RelativeTo(Origin);
    }
}
