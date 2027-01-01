using System;
using UnityEngine;

namespace OrbitalSimulator.Core
{
    /// <summary>
    /// Runtime bridge between the deterministic flight model and Unity scene objects.
    /// The scene remains a small smoke scene until the full HDRP/gameplay stages land.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class OrbitalGame : MonoBehaviour
    {
        public const double EarthGravitationalParameter = 3.986004418e14;
        public const double EarthRadius = 6_371_000.0;

        [SerializeField] private double initialAltitude = 400_000.0;
        [SerializeField] private double maximumStep = 1.0;
        [SerializeField] private double referenceDensity = 0.0;
        [SerializeField] private double scaleHeight = 8_000.0;
        [SerializeField] private double ballisticCoefficient = 0.0;
        [SerializeField] private float cameraDistance = 100.0f;
        [SerializeField] private float cameraHeight = 50.0f;
        [SerializeField] private Transform vesselVisual;
        [SerializeField] private Camera followCamera;

        private OrbitalFlightModel model;
        private FloatingOrigin floatingOrigin;
        private TimeController timeController;

        public bool IsInitialized => model != null;
        public OrbitalState VesselState => model.VesselState;
        public OrbitalFlightModel FlightModel => model;
        public FloatingOrigin OriginController => floatingOrigin;
        public TimeController WarpController => timeController;
        public Transform VesselVisual => vesselVisual;
        public Camera FollowCamera => followCamera;
        public bool AutomaticSimulation { get; set; } = true;
        public bool AutomaticCamera { get; set; } = true;

        private void Awake()
        {
            ConfigureLighting();
            EnsureInitialized();
        }

        // Базовая схема света (Этап 6 / Ф5): холодное небо + тёплая земля
        // в ambient, отражения металлов от небосвода и мягкие тени солнца.
        // Глобальный fog не включаем: при истинных дистанциях до Луны/Марса
        // он утонил бы их в цвет тумана; атмосфера уже есть оболочкой планеты.
        private static void ConfigureLighting()
        {
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.36f, 0.44f, 0.60f);
            RenderSettings.ambientEquatorColor = new Color(0.33f, 0.36f, 0.40f);
            RenderSettings.ambientGroundColor = new Color(0.30f, 0.27f, 0.21f);
            RenderSettings.defaultReflectionMode =
                UnityEngine.Rendering.DefaultReflectionMode.Skybox;

            QualitySettings.shadowDistance = 150f;
            QualitySettings.shadowResolution = ShadowResolution.High;
            int configured = 0;
            foreach (Light light in FindObjectsByType<Light>(FindObjectsSortMode.None))
            {
                if (light.type != LightType.Directional) continue;
                light.intensity = 1.35f;
                light.shadows = LightShadows.Hard;
                light.shadowBias = 0.02f;
                light.shadowNormalBias = 0.06f;
                light.shadowNearPlane = 0.2f;
                configured++;
                Debug.Log($"[Lighting] '{light.gameObject.name}' shadows={light.shadows}, " +
                          $"intensity={light.intensity}, cullingMask={light.cullingMask}");
            }
            Debug.Log($"[Lighting] directional lights configured: {configured}, " +
                      $"shadowDistance={QualitySettings.shadowDistance}, " +
                      $"shadowQuality={QualitySettings.shadows}, " +
                      $"shadowResolution={QualitySettings.shadowResolution}");

            // ДИАГНОСТИКА ТЕНЕЙ: рантайм-солнце вместо сценного, сценное гасится.
            // Если тени появятся — проблема в объекте сценного света;
            // если нет — в глобальной конфигурации (камера/каскады/варианты).
            var sunObject = new GameObject("SunRuntime");
            sunObject.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            Light runtimeSun = sunObject.AddComponent<Light>();
            runtimeSun.type = LightType.Directional;
            runtimeSun.intensity = 1.35f;
            runtimeSun.shadows = LightShadows.Soft;
            runtimeSun.shadowBias = 0.0f;
            runtimeSun.shadowNormalBias = 0.0f;
            runtimeSun.shadowNearPlane = 0.5f;
            Debug.Log($"[Lighting] runtime sun shadows={runtimeSun.shadows}");
            foreach (Light light in FindObjectsByType<Light>(FindObjectsSortMode.None))
            {
                if (light.type == LightType.Directional && light != runtimeSun)
                {
                    light.intensity = 0f;
                    Debug.Log($"[Lighting] scene sun '{light.gameObject.name}' zeroed for shadow test");
                }
            }
        }

        private void Update()
        {
            if (model == null) return;

            try
            {
                // Warp is applied to the physics clock with a bounded substep
                // budget; Time.timeScale stays at 1 so UI and input are unaffected.
                if (AutomaticSimulation && timeController != null)
                {
                    AdvanceModel(timeController.FrameSimulationSeconds(Time.unscaledDeltaTime));
                }
                SyncVisual();
            }
            catch (Exception exception)
            {
                Debug.LogError($"[OrbitalGame] Simulation stopped: {exception}");
                enabled = false;
            }
        }

        /// <summary>Deterministic entry point for tests and future UI controls.</summary>
        public void AdvanceSimulation(double seconds)
        {
            EnsureInitialized();
            AdvanceModel(seconds);
            SyncVisual();
        }

        /// <summary>Accepts an externally controlled double-precision vessel state.</summary>
        public void SetVesselState(OrbitalState state)
        {
            EnsureInitialized();
            model.SetState(state);
            SyncVisual();
        }

        public void ResetOrbit()
        {
            EnsureInitialized();
            model.SetCircularOrbit(initialAltitude);
            floatingOrigin.ShiftOrigin(model.VesselState.Position);
            SyncVisual();
        }

        public void SetTimeWarp(float scale)
        {
            EnsureInitialized();
            timeController.SetWarp(scale);
        }

        public void WarpUp()
        {
            EnsureInitialized();
            timeController.WarpUp();
        }

        public void WarpDown()
        {
            EnsureInitialized();
            timeController.WarpDown();
        }

        private void EnsureInitialized()
        {
            if (model != null) return;

            model = new OrbitalFlightModel(EarthGravitationalParameter, EarthRadius);
            model.SetCircularOrbit(initialAltitude);

            floatingOrigin = GetComponent<FloatingOrigin>();
            if (floatingOrigin == null)
                floatingOrigin = gameObject.AddComponent<FloatingOrigin>();

            timeController = GetComponent<TimeController>();
            if (timeController == null)
                timeController = gameObject.AddComponent<TimeController>();

            EnsureVisual();
            followCamera = followCamera != null ? followCamera : Camera.main;
            floatingOrigin.Register(vesselVisual);
            if (followCamera != null)
                floatingOrigin.Register(followCamera.transform);

            // Establish the double-precision origin before the first float sync.
            floatingOrigin.ShiftOrigin(model.VesselState.Position);
            timeController.SetWarp(1.0f);
            Time.timeScale = 1.0f;
            SyncVisual();
        }

        private void EnsureVisual()
        {
            if (vesselVisual != null) return;

            // Пустой рут: визуал корабля собирает RocketGameplay из профильных
            // мешей деталей. Примитив-капсула здесь была заглушкой и могла
            // оказаться видимой при пустом поле сцены.
            var visual = new GameObject("Rocket / Orbital Vessel");
            visual.transform.SetParent(transform, false);
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localScale = Vector3.one;

            vesselVisual = visual.transform;
        }

        private void AdvanceModel(double seconds)
        {
            if (seconds <= 0.0) return;

            bool useDrag = referenceDensity > 0.0 && ballisticCoefficient > 0.0;
            double budget = useDrag ? TimeController.MaximumSubstepsPerFrame : 200.0;
            double minimumStep = useDrag ? 0.05 : Math.Min(1.0, ValidMaximumStep());
            double step = Math.Max(seconds / budget, minimumStep);

            model.Advance(seconds, step, referenceDensity, scaleHeight, ballisticCoefficient);
        }

        private double ValidMaximumStep()
            => maximumStep > 0.0 && !double.IsNaN(maximumStep) && !double.IsInfinity(maximumStep)
                ? maximumStep
                : 1.0;

        private void SyncVisual()
        {
            if (model == null || vesselVisual == null || floatingOrigin == null) return;

            DoubleVector3 worldPosition = model.VesselState.Position;
            floatingOrigin.TryRebase(worldPosition);
            vesselVisual.position = floatingOrigin.WorldToLocalFloat(worldPosition);
            if (AutomaticCamera) SyncCamera();
        }

        private void SyncCamera()
        {
            if (followCamera == null || vesselVisual == null) return;

            Vector3 offset = new Vector3(
                0.0f,
                Mathf.Max(1.0f, cameraHeight),
                -Mathf.Max(1.0f, cameraDistance));
            followCamera.transform.position = vesselVisual.position + offset;
            Vector3 direction = vesselVisual.position - followCamera.transform.position;
            if (direction.sqrMagnitude > 0.001f)
                followCamera.transform.rotation = Quaternion.LookRotation(direction, Vector3.up);
        }
    }
}
