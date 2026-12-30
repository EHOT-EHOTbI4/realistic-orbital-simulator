using System;
using UnityEngine;

namespace OrbitalSimulator.Core
{
    /// <summary>
    /// Renders predicted orbital trajectories and apoapsis/periapsis markers
    /// from <see cref="TrajectoryPrediction"/> and <see cref="ManeuverPlanner"/>.
    /// All points are rebased through <see cref="FloatingOrigin"/> before being
    /// assigned to Unity transforms, avoiding float jitter at orbital distances.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class TrajectoryRenderer : MonoBehaviour
    {
        [SerializeField] private int sampleCount = 96;
        [SerializeField] private double predictionDuration = 0.0;
        [SerializeField] private Color orbitColor = new Color(0.25f, 0.85f, 1.0f, 0.85f);
        [SerializeField] private Color plannedColor = new Color(1.0f, 0.72f, 0.2f, 0.9f);
        [SerializeField] private float markerSize = 12.0f;

        private LineRenderer orbitLine;
        private LineRenderer plannedLine;
        private Transform apoapsisMarker;
        private Transform periapsisMarker;
        private Material lineMaterial;
        private Material plannedMaterial;
        private Material markerMaterial;
        private DoubleVector3 lastFocus = new DoubleVector3(double.NaN, 0.0, 0.0);

        public bool Visible { get; set; } = true;
        public int SampleCount => Mathf.Clamp(sampleCount, 8, 512);

        public void Render(
            OrbitalState state,
            FlightEnvironment environment,
            FloatingOrigin origin,
            ManeuverPlanner planner = null)
        {
            if (!Visible) return;
            if (environment.GravitationalParameter <= 0.0 || origin == null) return;

            EnsureVisuals();
            OrbitalElements elements;
            try
            {
                elements = OrbitalElements.FromState(
                    state.Position, state.Velocity, environment.GravitationalParameter);
            }
            catch (ArgumentException)
            {
                return;
            }

            double period = elements.OrbitalPeriod(environment.GravitationalParameter);
            double horizon = predictionDuration > 0.0
                ? predictionDuration
                : double.IsInfinity(period) ? 5400.0 : Math.Min(period, 10_800.0);

            try
            {
                orbitLine.enabled = true;
                UpdateLine(orbitLine, TrajectoryPrediction.Sample(
                    state, environment.GravitationalParameter, horizon, SampleCount), origin);

                if (planner != null && planner.Nodes.Count > 0)
                {
                    OrbitalState post = planner.StateAfterAllNodes(
                        state, environment.GravitationalParameter);
                    UpdateLine(plannedLine, TrajectoryPrediction.Sample(
                        post, environment.GravitationalParameter, horizon, SampleCount), origin);
                    plannedLine.enabled = true;
                }
                else
                {
                    plannedLine.enabled = false;
                }
            }
            catch (Exception exception) when (
                exception is InvalidOperationException || exception is ArgumentException)
            {
                // Degenerate states (e.g. near-radial plunge trajectories whose
                // Kepler solution is singular at the centre) have no drawable
                // prediction. Hide the preview instead of stopping gameplay.
                orbitLine.enabled = false;
                plannedLine.enabled = false;
                apoapsisMarker.gameObject.SetActive(false);
                periapsisMarker.gameObject.SetActive(false);
                lastFocus = state.Position;
                return;
            }

            PlaceMarker(apoapsisMarker, elements.PositionAtTrueAnomaly(Math.PI), origin, elements.ApoapsisRadius);
            PlaceMarker(periapsisMarker, elements.PositionAtTrueAnomaly(0.0), origin, elements.PeriapsisRadius);
            lastFocus = state.Position;
        }

        private void EnsureVisuals()
        {
            if (orbitLine != null && originShiftSubscribed) return;
            originShiftSubscribed = true;

            lineMaterial = CreateMaterial(orbitColor);
            plannedMaterial = CreateMaterial(plannedColor);
            markerMaterial = CreateMaterial(new Color(0.3f, 0.95f, 0.55f, 0.9f));

            orbitLine = CreateLine("Predicted Orbit", lineMaterial);
            plannedLine = CreateLine("Planned Orbit", plannedMaterial);
            plannedLine.enabled = false;

            apoapsisMarker = CreateMarker("Apoapsis", new Color(0.35f, 0.9f, 0.55f, 1.0f));
            periapsisMarker = CreateMarker("Periapsis", new Color(1.0f, 0.55f, 0.3f, 1.0f));
        }

        private bool originShiftSubscribed;

        private LineRenderer CreateLine(string name, Material material)
        {
            GameObject host = new GameObject(name);
            host.transform.SetParent(transform, false);
            LineRenderer line = host.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.positionCount = SampleCount;
            line.startWidth = 0.004f;
            line.endWidth = 0.004f;
            line.material = material;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            return line;
        }

        private Transform CreateMarker(string name, Color color)
        {
            GameObject marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            marker.name = name;
            marker.transform.SetParent(transform, false);
            marker.transform.localScale = Vector3.one * markerSize;
            Collider collider = marker.GetComponent<Collider>();
            if (collider != null) collider.enabled = false;
            Renderer renderer = marker.GetComponent<Renderer>();
            if (renderer != null) renderer.sharedMaterial = CreateMaterial(color);
            return marker.transform;
        }

        private static Material CreateMaterial(Color color)
        {
            Shader shader = Shader.Find("Sprites/Default");
            if (shader == null) shader = Shader.Find("Unlit/Color");
            Material material = shader != null ? new Material(shader) : new Material(Shader.Find("Hidden/InternalErrorShader"));
            if (material.HasProperty("_Color")) material.color = color;
            return material;
        }

        private static void UpdateLine(
            LineRenderer line,
            TrajectorySample[] samples,
            FloatingOrigin origin)
        {
            line.positionCount = samples.Length;
            for (int i = 0; i < samples.Length; i++)
                line.SetPosition(i, origin.WorldToLocalFloat(samples[i].Position));
        }

        private void PlaceMarker(
            Transform marker,
            DoubleVector3 worldPosition,
            FloatingOrigin origin,
            double boundRadius)
        {
            if (double.IsInfinity(worldPosition.Length) || double.IsNaN(worldPosition.X))
            {
                marker.gameObject.SetActive(false);
                return;
            }
            marker.gameObject.SetActive(true);
            marker.position = origin.WorldToLocalFloat(worldPosition);
            if (boundRadius > 0.0)
                marker.localScale = Vector3.one * Mathf.Max(1.0f, markerSize);
        }

        public DoubleVector3 LastFocus => lastFocus;
    }
}
