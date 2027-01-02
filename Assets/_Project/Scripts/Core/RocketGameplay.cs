using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;

namespace OrbitalSimulator.Core
{
    /// <summary>
    /// Playable controls for the launch scene: physical rocket assembly,
    /// attitude/SAS/gimbal control, staging, trajectory visualisation,
    /// maneuver nodes, cockpit/exterior and inertial EVA/docking
    /// (the rocket keeps flying while the astronaut is outside).
    /// </summary>
    [RequireComponent(typeof(OrbitalGame))]
    [DisallowMultipleComponent]
    public sealed class RocketGameplay : MonoBehaviour
    {
        private const double MaxFrameSimulationSeconds = 0.25;

        [SerializeField] private bool allowEva = true;
        [SerializeField] private double launchAltitude = 100.0;
        [SerializeField] private float evaAcceleration = 8.0f;
        [SerializeField] private Transform astronautVisual;
        private AstronautVisual astronautFigure;

        // Частицы выхлопа и пыль площадки (Ф9): пул мешей-сфер под общим
        // холдером, зарегистрированным в FloatingOrigin (сдвигается при
        // rebase вместе с миром). Симуляция — в локальных осях холдера.
        private readonly List<ExhaustPuff> exhaustPuffs = new List<ExhaustPuff>();
        private Transform exhaustHolder;
        private float exhaustAccumulator;
        private float dustAccumulator;

        private sealed class ExhaustPuff
        {
            public Transform Node;
            public Vector3 Velocity;
            public float Age;
            public float Life;
            public float StartScale;
            public float Grow;
            public float Drag;
            public float Flatten = 1f;
        }
        [SerializeField] private TrajectoryRenderer trajectoryRenderer;

        private OrbitalGame orbitalGame;
        private RocketFlightState rocket;
        private RocketAssembly assembly;
        private StageSeparationController separationController;
        private ManeuverPlanner maneuverPlanner;
        private ManeuverExecutor maneuverExecutor;
        private GameplaySession session;
        private FlightEnvironment environment;
        private PlanetVisuals planetVisuals;
        private TerrainView terrainView;
        private TerrainScatter terrainScatter;
        private LaunchComplex launchComplex;
        private bool initialized;
        private SASMode[] sasModes = (SASMode[])Enum.GetValues(typeof(SASMode));
        private int sasModeIndex;
        private StringBuilder hud = new StringBuilder(1024);
        // Debug-панель (полная телеметрия) отделена от игрового HUD и
        // включается клавишей ` (Backquote); по умолчанию выключена.
        private bool debugHudVisible;

        // Камера (Ф7): свободная орбита вокруг объекта в exterior/EVA,
        // обзор мышью в interior, пресеты Digit1/2/3. Текущие значения
        // плавно догоняют целевые (демпфирование), смена режима игры
        // сбрасывает орбиту в дефолт этого режима.
        private float camYaw;
        private float camPitch = 0.09f;
        private float camDistance = 38f;
        private float camYawTarget;
        private float camPitchTarget = 0.09f;
        private float camDistanceTarget = 38f;
        private float lookYaw;
        private float lookPitch;
        private float lookYawTarget;
        private float lookPitchTarget;
        private GameplayMode camMode = GameplayMode.RocketInterior;
        private bool camModeSeen;
        private bool padView;
        private bool chaseView;
        // Инерциальное ускорение ранца на текущий кадр; локальная команда
        // клавиш преобразуется через ориентацию корпуса в ReadEvaAcceleration.
        private DoubleVector3 evaJetpackAcceleration = DoubleVector3.Zero;
        // Хост-объекты визуализации отделившихся ступеней (по одному на ступень).
        private readonly List<Transform> separatedStageVisuals = new List<Transform>();

        public bool IsInitialized => initialized;
        public RocketFlightState Rocket => rocket;
        public RocketAssembly Assembly => assembly;
        public GameplaySession Session => session;
        public Transform AstronautVisual => astronautVisual;
        public FlightEnvironment Environment => environment;
        /// <summary>Позиция ракеты в double-precision кадре физики.</summary>
        public DoubleVector3 RocketPosition =>
            rocket != null ? rocket.Position : DoubleVector3.Zero;
        public StageSeparationController SeparationController => separationController;
        public ManeuverPlanner ManeuverPlanner => maneuverPlanner;
        public ManeuverExecutor ManeuverExecutor => maneuverExecutor;
        public TrajectoryRenderer TrajectoryRenderer => trajectoryRenderer;

        /// <summary>Сколько отделившихся ступеней сейчас имеет визуализацию в сцене.</summary>
        public int SeparatedStageVisualCount => separatedStageVisuals.Count;

        private void Awake()
        {
            EnsureInitialized();
        }

        private void Update()
        {
            Keyboard toggleKeyboard = Keyboard.current;
            if (toggleKeyboard != null && toggleKeyboard[Key.Backquote].wasPressedThisFrame)
                debugHudVisible = !debugHudVisible;

            if (!initialized) return;

            try
            {
                HandleInput();
                // Ракета интегрируется всегда — в том числе в EVA: астронавт
                // является независимым телом, а не «пассивным оффсетом»,
                // и корабль нельзя замораживать на время выхода наружу.
                double seconds = orbitalGame.WarpController != null
                    ? orbitalGame.WarpController.FrameSimulationSeconds(Time.unscaledDeltaTime)
                    : Math.Min(Time.unscaledDeltaTime, MaxFrameSimulationSeconds);
                AdvancePhysics(seconds);
                SyncVisuals();
            }
            catch (Exception exception)
            {
                Debug.LogError($"[RocketGameplay] Gameplay stopped: {exception}");
                enabled = false;
            }
        }

        public bool Undock()
        {
            EnsureInitialized();
            // Астронавт стартует с инерциальной скоростью летящей ракеты,
            // поэтому относительная скорость в момент выхода равна нулю.
            if (!allowEva || !session.Undock(true, rocket.Position, rocket.Velocity, assembly.Attitude.Orientation))
                return false;
            rocket.Shutdown();
            rocket.SetThrottle(0.0);
            evaJetpackAcceleration = DoubleVector3.Zero;
            SyncVisuals();
            return true;
        }

        public bool Dock()
        {
            EnsureInitialized();
            if (!session.Dock()) return false;
            SyncVisuals();
            return true;
        }

        public void AdvanceSimulation(double seconds)
        {
            EnsureInitialized();
            if (seconds < 0.0 || double.IsNaN(seconds) || double.IsInfinity(seconds))
                throw new ArgumentOutOfRangeException(nameof(seconds));
            AdvancePhysics(seconds);
            SyncVisuals();
        }

        public bool SeparateStage()
        {
            EnsureInitialized();
            // Импульс в контроллере прикладывается к отбрасываемой ступени.
            // Ступень уходит назад вдоль оси корпуса (против направления носа),
            // остающаяся ракета получает равный противоположный импульс вперёд.
            // Раньше здесь ошибочно передавался импульс вдоль носа, и ступень
            // ускорялась в сторону остающейся ракеты.
            DoubleVector3 impulse = assembly.Attitude.Forward * -8000.0;
            SeparatedStage stage = separationController.Separate(rocket, impulse);
            if (stage == null) return false;
            CreateSeparatedStageVisual(stage);
            RebuildVehicleVisuals();
            SyncVisuals();
            return true;
        }

        public void CycleSasMode(int direction = 1)
        {
            EnsureInitialized();
            sasModeIndex = (sasModeIndex + direction + sasModes.Length) % sasModes.Length;
            assembly.Sas.SetMode(sasModes[sasModeIndex]);
            if (sasModes[sasModeIndex] == SASMode.HoldOrientation)
                assembly.Sas.CaptureHold(assembly.Attitude.Orientation);
        }

        public void SetSasMode(SASMode mode)
        {
            EnsureInitialized();
            assembly.Sas.SetMode(mode);
            int index = Array.IndexOf(sasModes, mode);
            if (index >= 0) sasModeIndex = index;
        }

        public void AddManeuverNode(double timeFromNow, double prograde, double normal, double radial)
        {
            EnsureInitialized();
            if (!maneuverExecutor.IsExecuting)
            {
                // Rebase the plan onto the current state: drop already
                // executed nodes, shift pending node times by the executor
                // clock elapsed since the last reset (their times were
                // relative to that older epoch), then start a fresh epoch
                // now. Without the shift, pending nodes would be delayed by
                // the elapsed time on every add.
                int executed = maneuverExecutor.CompletedNodeCount + maneuverExecutor.FailedNodeCount;
                double elapsed = maneuverExecutor.ElapsedTime;
                var pending = new System.Collections.Generic.List<ManeuverNode>();
                for (int i = executed; i < maneuverPlanner.Nodes.Count; i++)
                {
                    ManeuverNode node = maneuverPlanner.Nodes[i];
                    double rebasedTime = Math.Max(0.0, node.TimeFromNow - elapsed);
                    pending.Add(new ManeuverNode(rebasedTime, node.Prograde, node.Normal, node.Radial));
                }
                maneuverPlanner.Clear();
                foreach (ManeuverNode node in pending)
                    maneuverPlanner.AddNode(node);
                maneuverPlanner.AddNode(new ManeuverNode(timeFromNow, prograde, normal, radial));
                maneuverExecutor.Reset(
                    new OrbitalState(rocket.Position, rocket.Velocity),
                    environment.GravitationalParameter);
            }
            else
            {
                // A burn is in progress: keep the executor clock/reference
                // state, and convert the delay-from-now into absolute
                // executor-clock time so the queued node fires at the
                // intended moment instead of at the old epoch.
                double absoluteTime = maneuverExecutor.ElapsedTime + timeFromNow;
                maneuverPlanner.AddNode(new ManeuverNode(absoluteTime, prograde, normal, radial));
            }
        }

        public void ResetGame()
        {
            EnsureInitialized();
            InitializeVehicle();
            SyncVisuals();
        }

        private void InitializeVehicle()
        {
            environment = FlightEnvironment.Earth;
            double altitude = launchAltitude >= 0.0 && !double.IsNaN(launchAltitude)
                ? launchAltitude : 100.0;
            // Старт у полюса +Y физики: совпадает с «вверх» Unity-сцены и
            // skybox (+Y мира). На экваторе +X радиаль физики была
            // перпендикулярна мировому верху неба — горизонт на кадрах
            // оказывался вертикальным при вертикальной ракете.
            DoubleVector3 surfacePosition = new DoubleVector3(0.0, environment.Radius + altitude, 0.0);
            // Initial inertial attitude: local +Y (thrust) radial outward (+Y),
            // local +Z north (+Z), local +X anti-spin tangent (+X).
            DoubleQuaternion initialOrientation = DoubleQuaternion.LookRotation(
                new DoubleVector3(0.0, 1.0, 0.0),
                new DoubleVector3(0.0, 0.0, 1.0));
            assembly = RocketAssembly.CreateStarterVehicle(initialOrientation);
            rocket = new RocketFlightState(
                surfacePosition,
                DoubleVector3.Zero,
                assembly.DryMassKg,
                assembly.TotalPropellantKg,
                900_000.0,
                300.0,
                2,
                assembly.BallisticCoefficient);
            rocket.Assembly = assembly;
            rocket.SetThrottle(0.0);
            rocket.AttitudeControls = default;
            rocket.Sas = assembly.Sas;
            separationController = new StageSeparationController();
            maneuverPlanner = new ManeuverPlanner();
            maneuverExecutor = new ManeuverExecutor(maneuverPlanner);
            maneuverExecutor.Reset(new OrbitalState(rocket.Position, rocket.Velocity),
                environment.GravitationalParameter);
            session = new GameplaySession();
            sasModeIndex = 0;
            if (orbitalGame != null)
            {
                orbitalGame.SetVesselState(new OrbitalState(rocket.Position, rocket.Velocity));
                if (orbitalGame.WarpController != null)
                    orbitalGame.WarpController.SetWarp(1.0f);
            }
            Time.timeScale = 1.0f;
            evaJetpackAcceleration = DoubleVector3.Zero;
            ClearSeparatedStageVisuals();
            RebuildVehicleVisuals();
        }

        private void EnsureInitialized()
        {
            if (initialized) return;

            orbitalGame = GetComponent<OrbitalGame>();
            if (orbitalGame == null)
                orbitalGame = gameObject.AddComponent<OrbitalGame>();
            orbitalGame.AutomaticSimulation = false;
            orbitalGame.AutomaticCamera = false;

            InitializeVehicle();
            EnsurePlanetVisuals();
            EnsureTerrainView();
            EnsureTerrainScatter();
            EnsureLaunchComplex();
            EnsureAstronaut();
            if (trajectoryRenderer == null)
                trajectoryRenderer = GetComponentInChildren<TrajectoryRenderer>(true);
            initialized = true;
            SyncVisuals();
        }

        private void EnsureLaunchComplex()
        {
            if (launchComplex != null) return;

            try
            {
                var complexObject = new GameObject("LaunchComplexHost");
                launchComplex = complexObject.AddComponent<LaunchComplex>();
                launchComplex.Initialize(environment, orbitalGame);
            }
            catch (Exception exception)
            {
                Debug.LogWarning("RocketGameplay: launch complex failed, continuing without it: " +
                                 exception.Message);
                launchComplex = null;
            }
        }

        private void EnsureTerrainScatter()
        {
            if (terrainScatter != null) return;

            try
            {
                var scatterObject = new GameObject("TerrainScatterHost");
                terrainScatter = scatterObject.AddComponent<TerrainScatter>();
                terrainScatter.Initialize(environment, orbitalGame);
            }
            catch (Exception exception)
            {
                // Детализация ближнего плана не должна ломать игру.
                Debug.LogWarning("RocketGameplay: terrain scatter failed, continuing without it: " +
                                 exception.Message);
                terrainScatter = null;
            }
        }

        private void EnsureTerrainView()
        {
            if (terrainView != null) return;

            try
            {
                var terrainObject = new GameObject("TerrainView");
                terrainView = terrainObject.AddComponent<TerrainView>();
                terrainView.Initialize(environment, orbitalGame);
            }
            catch (Exception exception)
            {
                // Рельеф не должен ломать игровой процесс: физика мягко
                // откатится к сфере планеты (TerrainModel без карты).
                terrainView = null;
                Debug.LogError($"TerrainView: {exception}");
            }
        }

        private void EnsurePlanetVisuals()
        {
            if (planetVisuals != null) return;

            try
            {
                var visualsObject = new GameObject("PlanetVisuals");
                planetVisuals = visualsObject.AddComponent<PlanetVisuals>();
                planetVisuals.Initialize(environment, orbitalGame, this);
            }
            catch (Exception exception)
            {
                // Визуалы планет не должны ломать игровой процесс.
                planetVisuals = null;
                Debug.LogError($"PlanetVisuals: {exception}");
            }
        }

        private void EnsureAstronaut()
        {
            if (astronautVisual == null)
            {
                // Сегментный скафандр вместо примитивной капсулы (Ф8).
                var visual = new GameObject("EVA Astronaut");
                visual.transform.SetParent(transform, false);
                visual.transform.localPosition = Vector3.zero;
                astronautFigure = OrbitalSimulator.Core.AstronautVisual.Build(visual.transform);
                astronautVisual = visual.transform;
            }
            astronautVisual.gameObject.SetActive(false);
            orbitalGame.OriginController.Register(astronautVisual);
        }

        private void HandleInput()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null) return;

            double controlDelta = Math.Min(Time.unscaledDeltaTime, MaxFrameSimulationSeconds);
            HandleCameraInput(keyboard);
            if (keyboard[Key.R].wasPressedThisFrame)
            {
                ResetGame();
                return;
            }
            if (keyboard[Key.Comma].wasPressedThisFrame && orbitalGame.WarpController != null)
                orbitalGame.WarpController.WarpDown();
            if (keyboard[Key.Period].wasPressedThisFrame && orbitalGame.WarpController != null)
                orbitalGame.WarpController.WarpUp();

            if (session.Mode == GameplayMode.Eva)
            {
                if (keyboard[Key.E].wasPressedThisFrame) Dock();
                // Только запоминаем инерциальное ускорение ранца на этот кадр;
                // сам шаг EVA выполняется в том же подшаге, что и шаг ракеты.
                evaJetpackAcceleration = ReadEvaAcceleration();
                return;
            }
            evaJetpackAcceleration = DoubleVector3.Zero;

            AttitudeControls controls = rocket.AttitudeControls;
            if (keyboard[Key.I].isPressed) controls.Pitch -= controlDelta * 1.5;
            if (keyboard[Key.K].isPressed) controls.Pitch += controlDelta * 1.5;
            if (keyboard[Key.J].isPressed) controls.Yaw -= controlDelta * 1.5;
            if (keyboard[Key.L].isPressed) controls.Yaw += controlDelta * 1.5;
            if (keyboard[Key.U].isPressed) controls.Roll -= controlDelta * 1.5;
            if (keyboard[Key.O].isPressed) controls.Roll += controlDelta * 1.5;
            controls.Pitch = Math.Max(-1.0, Math.Min(1.0, controls.Pitch));
            controls.Yaw = Math.Max(-1.0, Math.Min(1.0, controls.Yaw));
            controls.Roll = Math.Max(-1.0, Math.Min(1.0, controls.Roll));
            if (keyboard[Key.B].wasPressedThisFrame)
            {
                controls.Pitch = 0.0;
                controls.Yaw = 0.0;
                controls.Roll = 0.0;
            }
            controls.GimbalPitch = controls.Pitch * (assembly.GimballedEngine != null
                ? assembly.GimballedEngine.GimbalRangeRadians : 0.0);
            controls.GimbalYaw = controls.Yaw * (assembly.GimballedEngine != null
                ? assembly.GimballedEngine.GimbalRangeRadians : 0.0);
            rocket.AttitudeControls = controls;

            if (keyboard[Key.W].isPressed)
                rocket.SetThrottle(rocket.Throttle + controlDelta * 0.5);
            if (keyboard[Key.S].isPressed)
                rocket.SetThrottle(rocket.Throttle - controlDelta * 0.5);
            if (keyboard[Key.Space].wasPressedThisFrame) rocket.ToggleEngine();
            if (keyboard[Key.T].wasPressedThisFrame) SeparateStage();
            if (keyboard[Key.V].wasPressedThisFrame) CycleSasMode();
            if (keyboard[Key.F].wasPressedThisFrame) session.ToggleInteriorExterior();
            if (keyboard[Key.E].wasPressedThisFrame) Undock();
            if (keyboard[Key.G].wasPressedThisFrame)
            {
                AddManeuverNode(60.0, 100.0, 0.0, 0.0);
            }
        }

        /// <summary>
        /// Команда ранца в локальной системе корпуса, преобразованная
        /// в инерциальную систему через физическую ориентацию ракеты.
        /// Локальные оси корпуса: +X вправо, +Y к носу (тяга), +Z «вверх» корпуса.
        /// Раскладка клавиш сохранена прежней: W/S — вдоль +Z корпуса,
        /// A/D — вдоль +X, Space/Q — вдоль +Y (к носу/сзади).
        /// </summary>
        private DoubleVector3 ReadEvaAcceleration()
        {
            if (assembly == null) return DoubleVector3.Zero;
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null) return DoubleVector3.Zero;

            DoubleVector3 local = DoubleVector3.Zero;
            if (keyboard[Key.W].isPressed) local += new DoubleVector3(0.0, 0.0, 1.0);
            if (keyboard[Key.S].isPressed) local -= new DoubleVector3(0.0, 0.0, 1.0);
            if (keyboard[Key.A].isPressed) local -= new DoubleVector3(1.0, 0.0, 0.0);
            if (keyboard[Key.D].isPressed) local += new DoubleVector3(1.0, 0.0, 0.0);
            if (keyboard[Key.Space].isPressed) local += new DoubleVector3(0.0, 1.0, 0.0);
            if (keyboard[Key.Q].isPressed) local -= new DoubleVector3(0.0, 1.0, 0.0);
            if (local.LengthSquared <= 0.001) return DoubleVector3.Zero;

            DoubleVector3 inertial = assembly.Attitude.Orientation.Rotate(local.Normalized);
            return inertial * Math.Max(0.1, evaAcceleration);
        }

        /// <summary>
        /// Единый физический шаг: ракета (манёвры, тяга, ориентация, отделение
        /// ступеней) и, в EVA, астронавт интегрируются в одних и тех же
        /// подшагах. Ракета никогда не замораживается на время EVA.
        /// </summary>
        private void AdvancePhysics(double requestedSeconds)
        {
            if (requestedSeconds <= 0.0 || double.IsNaN(requestedSeconds) ||
                double.IsInfinity(requestedSeconds)) return;

            ConstrainToSurface();
            int steps = TimeController.SubstepsFor(requestedSeconds, 0.05);
            double step = requestedSeconds / steps;

            bool maneuverEngaged = false;
            for (int i = 0; i < steps; i++)
            {
                // The executor decides steering/ignition/throttle for this
                // substep; while a node is engaged it owns the engine command
                // and manual attitude controls are zeroed.
                DoubleVector3 desiredDirection = maneuverExecutor.Update(
                    new OrbitalState(rocket.Position, rocket.Velocity),
                    rocket,
                    environment,
                    step,
                    out bool engineIgnited,
                    out double targetThrottle);
                _ = desiredDirection;
                bool maneuverControl = maneuverEngaged || maneuverExecutor.IsExecuting || engineIgnited;
                if (maneuverControl)
                {
                    maneuverEngaged = true;
                    rocket.AttitudeControls = default;
                    ApplyManeuverEngineCommand(engineIgnited, targetThrottle);
                }

                rocket.AdvanceCoupled(environment, step);
                // Only thrust delta-v delivered by the integrator counts
                // toward the maneuver (gravity/drag excluded).
                maneuverExecutor.RecordAppliedDeltaV(rocket.LastThrustDeltaV);
                maneuverExecutor.AdvanceClock(step);

                if (maneuverEngaged && !maneuverExecutor.IsExecuting)
                {
                    rocket.Shutdown();
                    rocket.SetThrottle(0.0);
                    maneuverEngaged = false;
                }
                separationController.AdvanceStages(environment, step, 0.05);
                if (session.Mode == GameplayMode.Eva)
                {
                    // Шаг EVA получает состояние ракеты после её подшага;
                    // гравитацию астронавт считает в своей собственной точке,
                    // поэтому приливная разница возникает естественно,
                    // а не добавляется вручную.
                    session.AdvanceEva(
                        environment,
                        new OrbitalState(rocket.Position, rocket.Velocity),
                        evaJetpackAcceleration,
                        step);
                }
                ConstrainToSurface();
            }
            orbitalGame.SetVesselState(new OrbitalState(rocket.Position, rocket.Velocity));
        }

        private void ApplyManeuverEngineCommand(bool ignited, double throttle)
        {
            double clampedThrottle = Math.Max(0.0, Math.Min(1.0, throttle));
            rocket.SetThrottle(clampedThrottle);
            if (ignited)
            {
                if (!rocket.EngineOn)
                    rocket.ToggleEngine();
                else
                    assembly.SetEngineCommands(true, clampedThrottle);
            }
            else if (rocket.EngineOn)
            {
                rocket.Shutdown();
            }
        }

        // ------------------------------------------------------------------
        // Визуализация сборки по физическим деталям (smoke-уровень графики:
        // примитивы, но каждый примитив соответствует реальной детали
        // RocketAssembly с её позицией и размером из физической модели).
        // Полноценные PBR-модели и HDRP-ассеты остаются отдельным этапом.
        // ------------------------------------------------------------------

        /// <summary>
        /// Строит/перестраивает дочерние примитивы ракеты по деталям сборки.
        /// Вызывается при инициализации и после каждого отделения ступени,
        /// поэтому отброшенная секция исчезает с ракеты в тот же момент.
        /// </summary>
        private void RebuildVehicleVisuals()
        {
            if (orbitalGame == null || orbitalGame.VesselVisual == null || assembly == null) return;

            Transform vessel = orbitalGame.VesselVisual;
            vessel.localScale = Vector3.one;
            Renderer vesselRenderer = vessel.GetComponent<Renderer>();
            if (vesselRenderer != null) vesselRenderer.enabled = false;

            for (int i = vessel.childCount - 1; i >= 0; i--)
                Destroy(vessel.GetChild(i).gameObject);

            enginePlumes.Clear();
            BuildAssemblyVisuals(assembly, vessel, true);
        }

        private void CreateSeparatedStageVisual(SeparatedStage stage)
        {
            if (stage == null) return;
            var host = new GameObject("Separated Stage " + stage.Name);
            host.transform.SetParent(transform, false);
            BuildAssemblyVisuals(stage.Assembly, host.transform, false);
            separatedStageVisuals.Add(host.transform);
            SynchronizeSeparatedStageVisuals();
        }

        private void ClearSeparatedStageVisuals()
        {
            foreach (Transform visual in separatedStageVisuals)
            {
                if (visual != null) Destroy(visual.gameObject);
            }
            separatedStageVisuals.Clear();
        }

        private void SynchronizeSeparatedStageVisuals()
        {
            if (separationController == null || orbitalGame == null ||
                orbitalGame.OriginController == null) return;

            int count = Math.Min(separatedStageVisuals.Count, separationController.SeparatedStages.Count);
            for (int i = 0; i < count; i++)
            {
                Transform visual = separatedStageVisuals[i];
                if (visual == null) continue;
                SeparatedStage stage = separationController.SeparatedStages[i];
                visual.position = orbitalGame.OriginController.WorldToLocalFloat(stage.Position);
                visual.rotation = stage.Assembly.Attitude.Orientation.ToUnity();
                visual.gameObject.SetActive(!stage.Impacted);
            }
        }

        private readonly List<EnginePlume> enginePlumes = new List<EnginePlume>();

        private void BuildAssemblyVisuals(RocketAssembly source, Transform parent, bool mainVessel)
        {
            foreach (RocketPart part in source.Parts)
            {
                var partObject = new GameObject("Part_" + part.Name);

                Transform partTransform = partObject.transform;
                partTransform.SetParent(parent, false);
                // Локальные оси корпуса совпадают с локальными осями Unity-объекта:
                // X — вправо, Y — к носу, Z — «вверх» корпуса. Меши деталей
                // строятся в истинном размере (профили по SizeMeters), поэтому
                // рут-трансформ сборки остаётся единичным.
                partTransform.localPosition = new Vector3(
                    (float)part.PositionLocal.X,
                    (float)part.PositionLocal.Y,
                    (float)part.PositionLocal.Z);
                partTransform.localRotation = Quaternion.identity;
                partTransform.localScale = Vector3.one;

                var filter = partObject.AddComponent<MeshFilter>();
                filter.sharedMesh = PartMesh(part);
                var renderer = partObject.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = PartMaterial(part);

                AddPartDetails(partObject, part, mainVessel);
            }
        }

        // PBR-материал детали: набор карт по типу части, оттенок — прежний
        // PartColor (белые карты умножаются на цвет). Тёмные детали
        // (двигатели) берут тёмный металл без тонировки.
        private static Material PartMaterial(RocketPart part)
        {
            switch (part.Type)
            {
                case RocketPartType.LiquidEngine:
                case RocketPartType.SolidBoosters:
                    return MaterialLibrary.GetTinted(
                        MaterialKind.HeatMetal, Color.white, 1f, part.Type.ToString());
                case RocketPartType.RcsThruster:
                case RocketPartType.ReactionWheel:
                    return MaterialLibrary.GetTinted(
                        MaterialKind.DarkMetal, Color.white, 1f, part.Type.ToString());
                case RocketPartType.Decoupler:
                case RocketPartType.Payload:
                    return MaterialLibrary.GetTinted(
                        MaterialKind.PaintedGrey, PartColor(part), 2f, part.Type.ToString());
                case RocketPartType.CommandModule:
                    return MaterialLibrary.GetTinted(
                        MaterialKind.PaintedWhite, PartColor(part), 2f, part.Type.ToString());
                default:
                    return MaterialLibrary.GetTinted(
                        MaterialKind.PaintedWhite, PartColor(part), 2f, part.Type.ToString() + "d");
            }
        }

        // Дефолтный материал примитивов в плеере рендерится малиновым
        // (missing shader) — это было видно на настоящем скриншоте
        // Linux-билда. Для smoke-визуализации берём освещаемый Standard:
        // BuildScript добавляет его в alwaysIncludedShaders, иначе Unity
        // вырезает шейдер из плеера стриппингом. Fallback — Sprites/Default
        // (плоский цвет, но гарантированно в билде, как в TrajectoryRenderer).
        private static GUIStyle hudPanelStyle;

        private static readonly Dictionary<Color, Material> smokeMaterials =
            new Dictionary<Color, Material>();

        private static Material SmokeMaterial(Color color)
        {
            if (!smokeMaterials.TryGetValue(color, out Material material))
            {
                Shader shader = Shader.Find("Standard");
                if (shader == null) shader = Shader.Find("Sprites/Default");
                if (shader == null) shader = Shader.Find("Unlit/Color");
                material = shader != null
                    ? new Material(shader)
                    : new Material(Shader.Find("Hidden/InternalErrorShader"));
                if (material.HasProperty("_Color")) material.color = color;
                if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", 0.08f);
                if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", 0.45f);
                smokeMaterials[color] = material;
            }
            return material;
        }

        private static Color PartColor(RocketPart part)
        {
            switch (part.Type)
            {
                case RocketPartType.LiquidEngine:
                case RocketPartType.SolidBoosters:
                    return new Color(0.32f, 0.36f, 0.42f);
                case RocketPartType.Decoupler:
                    return new Color(0.25f, 0.29f, 0.35f);
                case RocketPartType.CommandModule:
                    return new Color(0.92f, 0.88f, 0.78f);
                case RocketPartType.Payload:
                    return new Color(0.55f, 0.68f, 0.82f);
                case RocketPartType.RcsThruster:
                case RocketPartType.ReactionWheel:
                    return new Color(0.45f, 0.52f, 0.62f);
                default:
                    return new Color(0.80f, 0.84f, 0.88f);
            }
        }

        // Профильный меш детали по её размеру: баки — эллиптические крышки,
        // двигатели — колокол сопла, КМ — корпус с конической верхней частью,
        // оборудование — скошеные коробки. Геометрия строится в истинном
        // размере детали (SizeMeters), рут сборки остаётся единичным.
        private static Mesh PartMesh(RocketPart part)
        {
            float sx = Mathf.Max(0.01f, (float)part.SizeMeters.X);
            float sy = Mathf.Max(0.01f, (float)part.SizeMeters.Y);
            float sz = Mathf.Max(0.01f, (float)part.SizeMeters.Z);
            float radius = Mathf.Max(sx, sz) * 0.5f;

            switch (part.Type)
            {
                case RocketPartType.FuelTank:
                    float cap = Math.Min(radius * 0.55f, sy * 0.28f);
                    return MeshBuilders.Lathe("Tank_" + part.Name,
                        MeshBuilders.TankProfile(radius, sy, cap), 40, 2f);
                case RocketPartType.LiquidEngine:
                case RocketPartType.SolidBoosters:
                    return MeshBuilders.Lathe("Engine_" + part.Name,
                        EngineBellProfile(radius, sy), 36, 1f);
                case RocketPartType.CommandModule:
                    return MeshBuilders.Lathe("CM_" + part.Name,
                        CommandModuleProfile(radius, sy), 40, 2f);
                case RocketPartType.Payload:
                    return MeshBuilders.BeveledBox("Payload_" + part.Name,
                        new Vector3(sx, sy, sz), 0.12f, 3, 2f);
                case RocketPartType.RcsThruster:
                case RocketPartType.ReactionWheel:
                    return MeshBuilders.BeveledBox("Equip_" + part.Name,
                        new Vector3(sx, sy, sz), 0.08f, 3, 1f);
                default:
                    return MeshBuilders.Lathe("Cyl_" + part.Name,
                        MeshBuilders.CylinderProfile(radius, sy), 32, 2f);
            }
        }

        private static List<Vector2> EngineBellProfile(float radius, float height)
        {
            float half = height * 0.5f;
            return new List<Vector2>
            {
                new Vector2(0f, -half),
                new Vector2(radius * 0.88f, -half),
                new Vector2(radius * 0.97f, -half + height * 0.08f),
                new Vector2(radius * 0.62f, -height * 0.15f),
                new Vector2(radius * 0.50f, height * 0.15f),
                new Vector2(radius * 0.55f, half),
                new Vector2(0f, half),
            };
        }

        private static List<Vector2> CommandModuleProfile(float radius, float height)
        {
            float half = height * 0.5f;
            return new List<Vector2>
            {
                new Vector2(0f, -half),
                new Vector2(radius * 0.90f, -half + 0.03f),
                new Vector2(radius, -half + Math.Min(0.35f, height * 0.18f)),
                new Vector2(radius, height * 0.08f),
                new Vector2(radius * 0.78f, height * 0.32f),
                new Vector2(radius * 0.44f, height * 0.45f),
                new Vector2(radius * 0.30f, half - 0.06f),
                new Vector2(0f, half),
            };
        }

        // Мелкие узлы поверх основного меша детали: стыковочные кольца,
        // трубопроводы, иллюминаторы, сопла РДУ и факел двигателя.
        // Всё — дочерние меши в локальной системе детали (Y — к носу).
        private void AddPartDetails(GameObject partObject, RocketPart part, bool mainVessel)
        {
            Transform root = partObject.transform;
            float sx = (float)part.SizeMeters.X;
            float sy = (float)part.SizeMeters.Y;
            float sz = (float)part.SizeMeters.Z;
            float radius = Mathf.Max(sx, sz) * 0.5f;
            float half = sy * 0.5f;

            switch (part.Type)
            {
                case RocketPartType.FuelTank:
                    AddBand(root, radius * 1.012f, sy * 0.30f, 0.10f,
                        MaterialLibrary.Get(MaterialKind.PaintedGrey));
                    AddBand(root, radius * 1.012f, -sy * 0.30f, 0.10f,
                        MaterialLibrary.Get(MaterialKind.PaintedGrey));
                    float pipeX = radius + 0.07f;
                    var pipeMesh = MeshBuilders.Tube("TankPipe_" + part.Name,
                        new List<Vector3>
                        {
                            new Vector3(pipeX, -half + 0.25f, radius * 0.35f),
                            new Vector3(pipeX, half - 0.25f, radius * 0.35f),
                        }, 0.05f, 10, 1f);
                    AddChildMesh(root, "TankPipe", pipeMesh,
                        MaterialLibrary.Get(MaterialKind.DarkMetal),
                        Vector3.zero, Quaternion.identity);
                    break;
                case RocketPartType.LiquidEngine:
                case RocketPartType.SolidBoosters:
                    AddEnginePlume(root, part, radius, half, mainVessel);
                    break;
                case RocketPartType.CommandModule:
                    AddBand(root, radius * 0.92f, sy * 0.22f, 0.30f,
                        MaterialLibrary.Get(MaterialKind.GlassDark));
                    AddBand(root, radius * 1.01f, -sy * 0.05f, 0.22f,
                        MaterialLibrary.Get(MaterialKind.SignalOrange));
                    AddBand(root, radius * 1.005f, -half + 0.16f, 0.30f,
                        MaterialLibrary.Get(MaterialKind.HeatMetal));
                    var probeMesh = MeshBuilders.Lathe("DockProbe",
                        MeshBuilders.CylinderProfile(0.16f, 0.35f), 16, 1f);
                    AddChildMesh(root, "DockProbe", probeMesh,
                        MaterialLibrary.Get(MaterialKind.DarkMetal),
                        new Vector3(0f, half + 0.12f, 0f), Quaternion.identity);
                    AddRcsBlocks(root, radius, sy * 0.30f);
                    break;
                case RocketPartType.Decoupler:
                    AddBand(root, radius * 1.015f, 0f, sy * 0.45f,
                        MaterialLibrary.Get(MaterialKind.SignalOrange));
                    break;
                case RocketPartType.Payload:
                    var panelMesh = MeshBuilders.BeveledBox("Panel",
                        new Vector3(0.07f, sy * 0.82f, sz * 0.72f), 0.03f, 2, 2f);
                    Material panelMaterial = MaterialLibrary.Get(MaterialKind.GlassDark);
                    AddChildMesh(root, "PanelL", panelMesh, panelMaterial,
                        new Vector3(-(sx * 0.5f + 0.06f), 0f, 0f), Quaternion.identity);
                    AddChildMesh(root, "PanelR", panelMesh, panelMaterial,
                        new Vector3(sx * 0.5f + 0.06f, 0f, 0f), Quaternion.identity);
                    break;
                case RocketPartType.RcsThruster:
                    AddRcsNozzles(root, sx, sz);
                    break;
                case RocketPartType.ReactionWheel:
                    var wheelMesh = MeshBuilders.Lathe("WheelTop",
                        MeshBuilders.CylinderProfile(Math.Min(sx, sz) * 0.32f, 0.18f), 20, 1f);
                    AddChildMesh(root, "WheelTop", wheelMesh,
                        MaterialLibrary.Get(MaterialKind.SignalOrange),
                        new Vector3(0f, half + 0.06f, 0f), Quaternion.identity);
                    break;
            }
        }

        private static void AddBand(Transform parent, float radius, float y, float height, Material material)
        {
            Mesh mesh = MeshBuilders.Lathe("Band",
                MeshBuilders.CylinderProfile(radius, height), 32, 2f);
            AddChildMesh(parent, "Band", mesh, material,
                new Vector3(0f, y, 0f), Quaternion.identity);
        }

        private static MeshRenderer AddChildMesh(Transform parent, string name, Mesh mesh,
            Material material, Vector3 position, Quaternion rotation)
        {
            var child = new GameObject(name);
            child.transform.SetParent(parent, false);
            child.transform.localPosition = position;
            child.transform.localRotation = rotation;
            child.transform.localScale = Vector3.one;
            var filter = child.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            var renderer = child.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            return renderer;
        }

        private static void AddRcsBlocks(Transform root, float radius, float y)
        {
            var podMesh = MeshBuilders.BeveledBox("RcsPod",
                new Vector3(0.34f, 0.30f, 0.34f), 0.06f, 2, 1f);
            Material material = MaterialLibrary.Get(MaterialKind.HeatMetal);
            float offset = radius * 0.80f;
            AddChildMesh(root, "RcsPod", podMesh, material,
                new Vector3(offset, y, 0f), Quaternion.identity);
            AddChildMesh(root, "RcsPod", podMesh, material,
                new Vector3(-offset, y, 0f), Quaternion.identity);
            AddChildMesh(root, "RcsPod", podMesh, material,
                new Vector3(0f, y, offset), Quaternion.identity);
            AddChildMesh(root, "RcsPod", podMesh, material,
                new Vector3(0f, y, -offset), Quaternion.identity);
        }

        private static void AddRcsNozzles(Transform root, float sx, float sz)
        {
            var nozzleMesh = MeshBuilders.Lathe("RcsNozzle",
                MeshBuilders.CylinderProfile(0.07f, 0.22f), 12, 1f);
            Material material = MaterialLibrary.Get(MaterialKind.HeatMetal);
            float hx = sx * 0.5f;
            float hz = sz * 0.5f;
            var rotZ = Quaternion.Euler(0f, 0f, 90f);
            var rotX = Quaternion.Euler(90f, 0f, 0f);
            AddChildMesh(root, "RcsNozzle", nozzleMesh, material,
                new Vector3(hx + 0.08f, 0f, 0f), rotZ);
            AddChildMesh(root, "RcsNozzle", nozzleMesh, material,
                new Vector3(-hx - 0.08f, 0f, 0f), rotZ);
            AddChildMesh(root, "RcsNozzle", nozzleMesh, material,
                new Vector3(0f, 0f, hz + 0.08f), rotX);
            AddChildMesh(root, "RcsNozzle", nozzleMesh, material,
                new Vector3(0f, 0f, -hz - 0.08f), rotX);
        }

        // Факел двигателя: внешний аддитивно-светящийся конус + яркое ядро
        // + точечный свет на освещаемые поверхности. Управляется из
        // SyncVisuals по тяге главного корабля.
        private void AddEnginePlume(Transform root, RocketPart part, float radius, float half, bool mainVessel)
        {
            bool solid = part.Type == RocketPartType.SolidBoosters;
            float nozzleRadius = radius * 0.88f;
            // Колокол Лаваля у жидкостного двигателя: горло под деталью,
            // расширяется к срезу. Факел стартует от среза колокола.
            float bellLength = solid ? 0f : radius * 1.15f;
            if (bellLength > 0f)
            {
                var bellProfile = new List<Vector2>
                {
                    new Vector2(radius * 0.55f, 0f),
                    new Vector2(radius * 0.62f, -bellLength * 0.35f),
                    new Vector2(radius * 0.92f, -bellLength * 0.75f),
                    new Vector2(radius * 1.22f, -bellLength),
                };
                Mesh bellMesh = MeshBuilders.Lathe(
                    "EngineBell_" + part.Name, bellProfile, 20, 1f);
                AddChildMesh(root, "EngineBell", bellMesh,
                    MaterialLibrary.Get(MaterialKind.HeatMetal),
                    new Vector3(0f, -half + 0.02f, 0f), Quaternion.identity);
            }

            // Длина факела от радиуса сопла (была от высоты детали
            // двигателя — сопла получались крошечными): ~9 радиусов дают
            // читаемый столб пламени при диаметре сопла ~2 м.
            float flameLength = nozzleRadius * (solid ? 8.0f : 9.5f);

            var flameRoot = new GameObject("EngineFlame");
            flameRoot.transform.SetParent(root, false);
            flameRoot.transform.localPosition = new Vector3(
                0f, -half - bellLength + 0.04f, 0f);
            flameRoot.transform.localRotation = Quaternion.identity;
            flameRoot.transform.localScale = Vector3.one;

            // Расширяющийся профиль «недорасширенного» факела: узкий выход
            // из сопла, расширение к середине, плавное схлопывание в хвост.
            var profile = new List<Vector2>
            {
                new Vector2(0f, -flameLength),
                new Vector2(nozzleRadius * 0.45f, -flameLength * 0.80f),
                new Vector2(nozzleRadius * 0.92f, -flameLength * 0.58f),
                new Vector2(nozzleRadius * 1.32f, -flameLength * 0.30f),
                new Vector2(nozzleRadius * 1.18f, -flameLength * 0.10f),
                new Vector2(nozzleRadius * 0.92f, -0.02f),
                new Vector2(nozzleRadius * 0.55f, 0f),
                new Vector2(0f, 0.03f),
            };
            Mesh flameMesh = MeshBuilders.Lathe("Flame", profile, 24, 1f);
            AddChildMesh(flameRoot.transform, "FlameOuter", flameMesh,
                EngineFlameMaterial(false), Vector3.zero, Quaternion.identity);
            var core = AddChildMesh(flameRoot.transform, "FlameCore", flameMesh,
                EngineFlameMaterial(true), Vector3.zero, Quaternion.identity);
            core.transform.localScale = new Vector3(0.45f, 0.55f, 0.45f);

            // Световые пятна на корпусе/стартовом столе: два аддитивных
            // билборда — у среза сопла и в средней трети факела.
            MeshRenderer glowNear = AddChildMesh(flameRoot.transform, "FlameGlowNear",
                BillboardFX.SpriteQuad(),
                BillboardFX.GlowMaterial(new Color(1f, 0.62f, 0.22f, 0.9f)),
                new Vector3(0f, -flameLength * 0.06f, 0f), Quaternion.identity);
            glowNear.transform.localScale = new Vector3(
                nozzleRadius * 5.5f, nozzleRadius * 5.5f, 1f);
            MeshRenderer glowMid = AddChildMesh(flameRoot.transform, "FlameGlowMid",
                BillboardFX.SpriteQuad(),
                BillboardFX.GlowMaterial(new Color(1f, 0.45f, 0.12f, 0.7f)),
                new Vector3(0f, -flameLength * 0.35f, 0f), Quaternion.identity);
            glowMid.transform.localScale = new Vector3(
                nozzleRadius * 4.2f, nozzleRadius * 4.2f, 1f);

            var lightObject = new GameObject("EngineLight");
            lightObject.transform.SetParent(flameRoot.transform, false);
            lightObject.transform.localPosition =
                new Vector3(0f, -flameLength * 0.18f, 0f);
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1f, 0.58f, 0.22f);
            light.range = 34f;
            light.intensity = 0f;

            flameRoot.SetActive(false);
            enginePlumes.Add(new EnginePlume
            {
                Root = flameRoot.transform,
                Light = light,
                MainVessel = mainVessel,
            });
        }

        private static Material flameOuterMaterial;
        private static Material flameCoreMaterial;

        private static Material EngineFlameMaterial(bool core)
        {
            if (core && flameCoreMaterial != null) return flameCoreMaterial;
            if (!core && flameOuterMaterial != null) return flameOuterMaterial;

            var material = new Material(Shader.Find("Standard"));
            material.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            material.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            material.SetInt("_ZWrite", 0);
            material.SetInt("_Cull", (int)UnityEngine.Rendering.CullMode.Off);
            material.EnableKeyword("_ALPHABLEND_ON");
            material.EnableKeyword("_EMISSION");
            material.renderQueue = 3000;
            if (core)
            {
                material.color = new Color(1f, 0.88f, 0.55f, 0.9f);
                material.SetColor("_EmissionColor", new Color(1f, 0.86f, 0.5f) * 4.0f);
                flameCoreMaterial = material;
            }
            else
            {
                material.color = new Color(1f, 0.45f, 0.10f, 0.45f);
                material.SetColor("_EmissionColor", new Color(1f, 0.38f, 0.06f) * 2.6f);
                flameOuterMaterial = material;
            }
            return material;
        }

        private sealed class EnginePlume
        {
            public Transform Root;
            public Light Light;
            public bool MainVessel;
        }

        private void ConstrainToSurface()
        {
            double radius = rocket.Position.Length;
            if (radius >= environment.Radius) return;
            DoubleVector3 radial = radius > 0.000001
                ? rocket.Position / radius
                : new DoubleVector3(1.0, 0.0, 0.0);
            DoubleVector3 velocity = rocket.Velocity;
            double radialSpeed = DoubleVector3.Dot(velocity, radial);
            if (radialSpeed < 0.0) velocity -= radial * radialSpeed;
            rocket.SetKinematics(radial * (environment.Radius + 0.001), velocity);
        }

        // Фейковая мягкая тень под аппаратом: карты теней в тестовой среде
        // llvmpipe недоступны, а «заземлить» ракету на старте необходимо.
        // Радиальный градиент-квад лежит на террейне под корнем стека,
        // альфа гаснет с высотой — над ~130 м тень выключается.
        private Transform vehicleShadow;
        private MeshRenderer vehicleShadowRenderer;
        private static Texture2D radialShadowTexture;

        private static Texture2D RadialShadowTexture()
        {
            if (radialShadowTexture != null) return radialShadowTexture;
            const int size = 64;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true);
            texture.wrapMode = TextureWrapMode.Clamp;
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size * 2f - 1f;
                    float v = (y + 0.5f) / size * 2f - 1f;
                    float d = Mathf.Sqrt(u * u + v * v);
                    float a = Mathf.Clamp01(1f - d);
                    a = a * a * (3f - 2f * a);
                    pixels[y * size + x] = new Color(1f, 1f, 1f, a);
                }
            }
            texture.SetPixels(pixels);
            texture.Apply(true, true);
            radialShadowTexture = texture;
            return radialShadowTexture;
        }

        private void EnsureVehicleShadow()
        {
            if (vehicleShadow != null) return;
            vehicleShadow = new GameObject("VehicleShadow").transform;
            vehicleShadow.SetParent(orbitalGame.VesselVisual.parent, false);
            var filter = vehicleShadow.gameObject.AddComponent<MeshFilter>();
            var mesh = new Mesh
            {
                name = "ShadowQuad",
                vertices = new[]
                {
                    new Vector3(-0.5f, 0f, -0.5f),
                    new Vector3(0.5f, 0f, -0.5f),
                    new Vector3(-0.5f, 0f, 0.5f),
                    new Vector3(0.5f, 0f, 0.5f),
                },
                uv = new[]
                {
                    new Vector2(0f, 0f), new Vector2(1f, 0f),
                    new Vector2(0f, 1f), new Vector2(1f, 1f),
                },
                triangles = new[] { 0, 2, 1, 1, 2, 3 },
            };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            filter.sharedMesh = mesh;
            vehicleShadowRenderer = vehicleShadow.gameObject.AddComponent<MeshRenderer>();
            var material = new Material(Shader.Find("Standard"));
            material.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            material.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            material.SetInt("_ZWrite", 0);
            material.EnableKeyword("_ALPHABLEND_ON");
            material.color = new Color(0f, 0f, 0f, 0.42f);
            material.mainTexture = RadialShadowTexture();
            material.renderQueue = 2600;
            vehicleShadowRenderer.sharedMaterial = material;
            vehicleShadowRenderer.shadowCastingMode =
                UnityEngine.Rendering.ShadowCastingMode.Off;
            vehicleShadowRenderer.receiveShadows = false;
        }

        private void UpdateVehicleShadow()
        {
            if (vehicleShadowRenderer == null && initialized) EnsureVehicleShadow();
            if (vehicleShadow == null) return;

            double altitude = rocket.Position.Length - environment.Radius;
            if (altitude > 130.0)
            {
                vehicleShadow.gameObject.SetActive(false);
                return;
            }
            if (!vehicleShadow.gameObject.activeSelf)
                vehicleShadow.gameObject.SetActive(true);

            // Тень живёт в стартовом районе: высота грунта под центром
            // площадки (стек при старте всегда над этой точкой).
            double groundHeight = TerrainModel.IsLoaded
                ? TerrainModel.HeightAt(0.0, 0.0)
                : 0.0;
            DoubleVector3 groundPhysics = new DoubleVector3(
                0.0, environment.Radius + groundHeight + 0.06, 0.0);
            vehicleShadow.position = orbitalGame.OriginController
                .WorldToLocalFloat(groundPhysics);
            DoubleVector3 normal = TerrainModel.NormalAt(0.0, 0.0);
            vehicleShadow.rotation = Quaternion.FromToRotation(
                Vector3.up,
                new Vector3((float)normal.X, (float)normal.Y, (float)normal.Z));

            float fade = 1f - Mathf.SmoothStep(30f, 110f, (float)altitude);
            var material = vehicleShadowRenderer.sharedMaterial;
            Color color = material.color;
            color.a = 0.42f * fade;
            material.color = color;
        }

        private void SyncVisuals()
        {
            if (!initialized || orbitalGame == null || orbitalGame.VesselVisual == null) return;

            UpdateVehicleShadow();

            Transform vessel = orbitalGame.VesselVisual;
            vessel.rotation = assembly.Attitude.Orientation.ToUnity();
            bool eva = session.Mode == GameplayMode.Eva;
            if (astronautVisual != null)
            {
                astronautVisual.gameObject.SetActive(eva);
                if (eva)
                {
                    // Астронавт — независимое инерциальное тело: его мировая
                    // позиция берётся из double-precision состояния через
                    // FloatingOrigin, а не из локального оффсета ракеты.
                    astronautVisual.position =
                        orbitalGame.OriginController.WorldToLocalFloat(session.AstronautPosition);
                    astronautVisual.rotation = vessel.rotation;
                    if (astronautFigure != null)
                    {
                        var accelWorld = new Vector3(
                            (float)evaJetpackAcceleration.X,
                            (float)evaJetpackAcceleration.Y,
                            (float)evaJetpackAcceleration.Z);
                        Vector3 accelLocal =
                            Quaternion.Inverse(vessel.rotation) * accelWorld;
                        astronautFigure.Tick(Time.deltaTime, accelLocal);
                    }
                }
            }
            SynchronizeSeparatedStageVisuals();
            // Факелы двигателей главного корабля следуют за тягой; у
            // отделённых ступеней факелы погашены.
            float plumeThrottle = rocket != null && rocket.EngineOn ? (float)rocket.Throttle : 0f;
            for (int i = enginePlumes.Count - 1; i >= 0; i--)
            {
                EnginePlume plume = enginePlumes[i];
                if (plume == null || plume.Root == null)
                {
                    enginePlumes.RemoveAt(i);
                    continue;
                }
                float level = plume.MainVessel ? plumeThrottle : 0f;
                bool burning = level > 0.02f;
                plume.Root.gameObject.SetActive(burning);
                if (burning)
                {
                    float flicker = 0.94f + 0.10f * Mathf.Sin(Time.time * 37f + i * 1.7f);
                    float width = 0.75f + 0.25f * level;
                    plume.Root.localScale = new Vector3(
                        width,
                        (0.30f + 0.85f * level) * flicker,
                        width);
                }
                if (plume.Light != null) plume.Light.intensity = burning ? level * 5f : 0f;
                if (burning && plume.MainVessel)
                {
                    float spawnDt = Time.deltaTime;
                    exhaustAccumulator += spawnDt * (5f + 24f * level);
                    while (exhaustAccumulator >= 1f)
                    {
                        exhaustAccumulator -= 1f;
                        SpawnExhaustPuff(plume.Root.position, level, orbitalGame.VesselVisual);
                    }
                    double altitudeAboveSurface = rocket.Position.Length - environment.Radius;
                    if (altitudeAboveSurface < 45.0)
                    {
                        dustAccumulator += spawnDt * 26f * level;
                        while (dustAccumulator >= 1f)
                        {
                            dustAccumulator -= 1f;
                            SpawnDustPuff(plume.Root.position, level,
                                orbitalGame.VesselVisual, (float)altitudeAboveSurface);
                        }
                    }
                }
            }
            UpdateExhaustPuffs(Time.deltaTime);
            if (trajectoryRenderer != null)
            {
                trajectoryRenderer.Render(
                    new OrbitalState(rocket.Position, rocket.Velocity),
                    environment,
                    orbitalGame.OriginController,
                    maneuverPlanner);
            }
            SyncCamera();
        }

        private void HandleCameraInput(Keyboard keyboard)
        {
            if (keyboard[Key.Digit1].wasPressedThisFrame) ResetCameraView(false);
            if (keyboard[Key.Digit2].wasPressedThisFrame &&
                session.Mode == GameplayMode.RocketExterior)
            {
                padView = !padView;
                if (padView) chaseView = false;
            }
            if (keyboard[Key.Digit3].wasPressedThisFrame &&
                session.Mode == GameplayMode.RocketExterior)
            {
                chaseView = !chaseView;
                if (chaseView) padView = false;
            }

            Mouse mouse = Mouse.current;
            if (mouse == null) return;
            Vector2 delta = mouse.delta.ReadValue();
            bool dragging = mouse.leftButton.isPressed || mouse.rightButton.isPressed;
            if (dragging && (Mathf.Abs(delta.x) > 0.01f || Mathf.Abs(delta.y) > 0.01f))
            {
                padView = false;
                chaseView = false;
                const float sens = 0.0042f;
                if (session.Mode == GameplayMode.RocketInterior)
                {
                    lookYawTarget = Mathf.Clamp(lookYawTarget + delta.x * sens, -1.15f, 1.15f);
                    lookPitchTarget = Mathf.Clamp(lookPitchTarget + delta.y * sens, -0.62f, 0.62f);
                }
                else
                {
                    camYawTarget += delta.x * sens;
                    camPitchTarget = Mathf.Clamp(camPitchTarget + delta.y * sens, -1.45f, 1.45f);
                }
            }
            float scroll = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(scroll) > 0.01f && session.Mode != GameplayMode.RocketInterior)
            {
                padView = false;
                chaseView = false;
                CameraDistanceLimits(out float minD, out float maxD);
                camDistanceTarget = Mathf.Clamp(
                    camDistanceTarget * Mathf.Exp(-scroll * 0.0011f), minD, maxD);
            }
            // Клавиатурный зум: колесо недоступно в ряде окружений
            // (InputSystem под Xvfb не видит wheel-события xdotool).
            if (session.Mode != GameplayMode.RocketInterior)
            {
                float zoomRate = 0f;
                if (keyboard[Key.Z].isPressed) zoomRate += 1f;
                if (keyboard[Key.X].isPressed) zoomRate -= 1f;
                if (zoomRate != 0f)
                {
                    padView = false;
                    chaseView = false;
                    CameraDistanceLimits(out float minZ, out float maxZ);
                    camDistanceTarget = Mathf.Clamp(
                        camDistanceTarget * Mathf.Exp(
                            -zoomRate * Time.unscaledDeltaTime * 1.6f), minZ, maxZ);
                }
            }
        }

        private void CameraDistanceLimits(out float minD, out float maxD)
        {
            if (session.Mode == GameplayMode.Eva)
            {
                minD = 1.2f;
                maxD = 120f;
                return;
            }
            float span = VesselSpanMeters();
            minD = Mathf.Clamp(span * 0.32f, 4f, 200f);
            maxD = Mathf.Clamp(span * 220f, 800f, 20000f);
        }

        private float VesselSpanMeters()
        {
            if (assembly == null || assembly.Parts == null || assembly.Parts.Count == 0) return 24f;
            double minY = double.MaxValue;
            double maxY = double.MinValue;
            foreach (RocketPart part in assembly.Parts)
            {
                double half = Math.Abs(part.SizeMeters.Y) * 0.5;
                minY = Math.Min(minY, part.PositionLocal.Y - half);
                maxY = Math.Max(maxY, part.PositionLocal.Y + half);
            }
            double span = maxY - minY;
            return span > 0.5 && !double.IsNaN(span) ? (float)span : 24f;
        }

        private void ResetCameraView(bool snap)
        {
            padView = false;
            chaseView = false;
            lookYawTarget = 0f;
            lookPitchTarget = 0f;
            lookYaw = 0f;
            lookPitch = 0f;
            if (session.Mode == GameplayMode.Eva)
            {
                camYawTarget = 0f;
                camPitchTarget = 0.36f;
                camDistanceTarget = 8.5f;
            }
            else
            {
                camYawTarget = 0f;
                camPitchTarget = 0.09f;
                camDistanceTarget = Mathf.Clamp(VesselSpanMeters() * 1.55f, 12f, 800f);
            }
            if (snap)
            {
                camYaw = camYawTarget;
                camPitch = camPitchTarget;
                camDistance = camDistanceTarget;
            }
        }

        private void EnsureExhaustPool()
        {
            if (exhaustHolder != null) return;
            exhaustHolder = new GameObject("ExhaustPuffs").transform;
            exhaustHolder.SetParent(transform, false);
            exhaustHolder.position = orbitalGame.OriginController.WorldToLocalFloat(
                new DoubleVector3(0.0, environment.Radius, 0.0));
            orbitalGame.OriginController.Register(exhaustHolder);
            // Мягкие билборды вместо капсул: «шары» из лейтра выглядели
            // как оторванные твёрдые объекты в кадре ascent.
            Mesh puffMesh = BillboardFX.SpriteQuad();
            Material puffMaterial = BillboardFX.SmokeMaterial();
            for (int i = 0; i < 80; i++)
            {
                var node = new GameObject("Puff");
                node.transform.SetParent(exhaustHolder, false);
                var filter = node.AddComponent<MeshFilter>();
                filter.sharedMesh = puffMesh;
                var renderer = node.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = puffMaterial;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                node.SetActive(false);
                exhaustPuffs.Add(new ExhaustPuff { Node = node.transform });
            }
        }

        private ExhaustPuff NextPuff()
        {
            foreach (ExhaustPuff puff in exhaustPuffs)
                if (!puff.Node.gameObject.activeSelf) return puff;
            return exhaustPuffs[0];
        }

        private void SpawnExhaustPuff(Vector3 worldPosition, float level, Transform vesselVisual)
        {
            EnsureExhaustPool();
            ExhaustPuff puff = NextPuff();
            Vector3 exhaustDir = vesselVisual.rotation * Vector3.down;
            DoubleVector3 v = rocket.Velocity;
            var rocketVel = new Vector3((float)v.X, (float)v.Y, (float)v.Z);
            Vector3 spread = new Vector3(
                UnityEngine.Random.Range(-1f, 1f),
                UnityEngine.Random.Range(-1f, 1f),
                UnityEngine.Random.Range(-1f, 1f)) * 0.8f;
            // Атмосфера у полюса в инерциальной системе почти неподвижна:
            // дым быстро теряет скорость полёта (Drag), оставаясь следом.
            puff.Velocity = rocketVel * 0.15f + exhaustDir * (6f + 15f * level) + spread;
            puff.Node.position = worldPosition + exhaustDir * 0.6f;
            puff.Age = 0f;
            puff.Life = UnityEngine.Random.Range(1.2f, 1.9f);
            puff.StartScale = 0.55f + level * 0.9f;
            puff.Grow = 3.2f;
            puff.Drag = 2.2f;
            puff.Flatten = 1f;
            puff.Node.localScale = Vector3.one * puff.StartScale;
            puff.Node.gameObject.SetActive(true);
        }

        private void SpawnDustPuff(Vector3 nozzleWorld, float level,
            Transform vesselVisual, float altitudeAboveSurface)
        {
            EnsureExhaustPool();
            ExhaustPuff puff = NextPuff();
            Vector3 up = vesselVisual.up;
            float drop = Mathf.Clamp(altitudeAboveSurface - 17f, 1.5f, 26f);
            Vector3 center = nozzleWorld - up * drop;
            float angle = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
            float radius = UnityEngine.Random.Range(3f, 9f);
            Vector3 radial = vesselVisual.right * Mathf.Cos(angle) +
                vesselVisual.forward * Mathf.Sin(angle);
            puff.Node.position = center + radial * radius + up * UnityEngine.Random.Range(0f, 0.5f);
            puff.Velocity = radial * (3f + 5f * level) + up * 0.6f;
            puff.Age = 0f;
            puff.Life = UnityEngine.Random.Range(1.6f, 2.6f);
            puff.StartScale = UnityEngine.Random.Range(1.3f, 2.2f);
            puff.Grow = 3.4f;
            puff.Drag = 0.9f;
            puff.Flatten = 0.5f;
            puff.Node.localScale = new Vector3(
                puff.StartScale, puff.StartScale * puff.Flatten, puff.StartScale);
            puff.Node.gameObject.SetActive(true);
        }

        private void UpdateExhaustPuffs(float deltaTime)
        {
            foreach (ExhaustPuff puff in exhaustPuffs)
            {
                if (!puff.Node.gameObject.activeSelf) continue;
                puff.Age += deltaTime;
                if (puff.Age >= puff.Life)
                {
                    puff.Node.gameObject.SetActive(false);
                    continue;
                }
                puff.Velocity *= Mathf.Max(0f, 1f - deltaTime * puff.Drag);
                puff.Node.localPosition += puff.Velocity * deltaTime;
                float k = puff.Age / puff.Life;
                float scale = puff.StartScale * (1f + (puff.Grow - 1f) * k);
                if (k > 0.8f) scale *= 1f - (k - 0.8f) / 0.2f;
                scale = Mathf.Max(scale, 0.001f);
                puff.Node.localScale = new Vector3(scale, scale * puff.Flatten, scale);
            }
        }

        private void SyncCamera()
        {
            Camera camera = orbitalGame.FollowCamera != null ? orbitalGame.FollowCamera : Camera.main;
            Transform rocketTransform = orbitalGame.VesselVisual;
            if (camera == null || rocketTransform == null) return;

            if (!camModeSeen || session.Mode != camMode)
            {
                camMode = session.Mode;
                camModeSeen = true;
                ResetCameraView(true);
            }

            float dt = Mathf.Max(Time.unscaledDeltaTime, 0f);
            float damp = 1f - Mathf.Exp(-dt * 10f);
            float yawDeltaDeg = Mathf.DeltaAngle(
                camYaw * Mathf.Rad2Deg, camYawTarget * Mathf.Rad2Deg);
            camYaw += yawDeltaDeg * Mathf.Deg2Rad * damp;
            camPitch += (camPitchTarget - camPitch) * damp;
            camDistance += (camDistanceTarget - camDistance) * damp;

            if (session.Mode == GameplayMode.RocketInterior)
            {
                // Вид вдоль корпуса назад от носа: весь стек уходит вдаль
                // вниз по кадру. Вперёд от командного модуля полезная
                // нагрузка закрывает обзор на этой компоновке, а сбоку
                // корпус под широким углом не помещается в FOV 60°.
                // Drag мыши добавляет обзорные yaw/pitch-офсеты.
                lookYaw += (lookYawTarget - lookYaw) * damp;
                lookPitch += (lookPitchTarget - lookPitch) * damp;
                Vector3 pos = rocketTransform.position +
                    rocketTransform.up * 6.8f - rocketTransform.forward * 2.4f;
                camera.transform.position = pos;
                Vector3 baseForward = (
                    rocketTransform.position - rocketTransform.up * 16.0f -
                    rocketTransform.forward * 0.6f - pos).normalized;
                Quaternion yawQ = Quaternion.AngleAxis(
                    lookYaw * Mathf.Rad2Deg, rocketTransform.up);
                Vector3 fwd = yawQ * baseForward;
                Vector3 right = Vector3.Cross(rocketTransform.up, fwd);
                if (right.sqrMagnitude > 0.001f)
                {
                    right.Normalize();
                    fwd = Quaternion.AngleAxis(-lookPitch * Mathf.Rad2Deg, right) * fwd;
                }
                camera.transform.rotation =
                    Quaternion.LookRotation(fwd, yawQ * rocketTransform.forward);
                return;
            }

            bool eva = session.Mode == GameplayMode.Eva && astronautVisual != null;
            Vector3 center = eva
                ? astronautVisual.position
                : rocketTransform.position + rocketTransform.up * 3.0f;
            Quaternion frame = rocketTransform.rotation;

            if (!eva && padView)
            {
                // Пресет «у земли»: сбоку и ниже центра — на старте это
                // ракурс с уровня площадки (~4-5 м над бетоном).
                camera.transform.position = center +
                    frame * new Vector3(27f, -18f, 0f);
                LookAt(camera, center, rocketTransform.up);
                return;
            }
            if (!eva && chaseView && rocket != null && rocket.Velocity.Length > 2.0)
            {
                // Трёхчетвертной chase: строго за кормой при вертикальном
                // взлёте камера оказывается в сопле — добавляем боковой
                // и верхний сдвиги, дистанция масштабируется от орбиты.
                DoubleVector3 v = rocket.Velocity;
                var dir = new Vector3((float)v.X, (float)v.Y, (float)v.Z).normalized;
                Vector3 side = Vector3.Cross(dir, rocketTransform.up);
                side = side.sqrMagnitude > 0.01f
                    ? side.normalized
                    : rocketTransform.right;
                camera.transform.position = center - dir * (camDistance * 0.55f) +
                    side * (camDistance * 0.50f) +
                    rocketTransform.up * (camDistance * 0.42f);
                LookAt(camera, center, rocketTransform.up);
                return;
            }

            // Свободная орбита в системе корпуса: yaw=0/pitch≈0 смотрит
            // с носа вбок-«спереди» (прежний дефолтный ракурс exterior).
            float cosP = Mathf.Cos(camPitch);
            var localDir = new Vector3(
                Mathf.Sin(camYaw) * cosP, Mathf.Sin(camPitch), -Mathf.Cos(camYaw) * cosP);
            camera.transform.position = center + frame * localDir * camDistance;
            LookAt(camera, center, rocketTransform.up);
        }

        private static void LookAt(Camera camera, Vector3 target, Vector3 upHint)
        {
            Vector3 direction = target - camera.transform.position;
            if (direction.sqrMagnitude <= 0.001f) return;
            Vector3 forward = direction.normalized;
            Vector3 up = upHint;
            if (Mathf.Abs(Vector3.Dot(forward, upHint.normalized)) > 0.99f)
            {
                up = Mathf.Abs(forward.z) < 0.99f ? Vector3.forward : Vector3.right;
            }
            camera.transform.rotation = Quaternion.LookRotation(forward, up);
        }

        private static string FormatDistance(double metres)
        {
            if (double.IsNaN(metres)) return "N/A";
            if (double.IsInfinity(metres)) return "ESCAPE";
            return Math.Abs(metres) >= 1000.0
                ? $"{metres / 1000.0:F1} km"
                : $"{metres:F0} m";
        }

        // ---- Игровой HUD: дизайн-система (Этап 7 / Ф6) ----
        // Координаты — в референсных пикселях 1920x1080, GUI.matrix
        // масштабирует под реальное разрешение. Палитра: нейтральный
        // тёмный + сигнальный оранжевый акцент; debug — отдельной
        // панелью по клавише `.
        private static GUIStyle hudTitleStyle;
        private static GUIStyle hudLabelStyle;
        private static GUIStyle hudValueStyle;
        private static GUIStyle hudBigStyle;
        private static GUIStyle hudSmallStyle;
        private static GUIStyle hudDebugStyle;
        private static Texture2D hudWhiteTex;
        private static readonly Color HudAccent = new Color(1.0f, 0.48f, 0.10f);
        private static readonly Color HudTextHi = new Color(0.92f, 0.95f, 1.0f);
        private static readonly Color HudTextDim = new Color(0.60f, 0.68f, 0.78f);
        private static readonly Color HudGood = new Color(0.35f, 0.85f, 0.45f);

        private static void EnsureHudStyles()
        {
            if (hudTitleStyle != null) return;

            hudPanelStyle = new GUIStyle(GUI.skin.box);
            var panelTex = new Texture2D(1, 1);
            panelTex.SetPixel(0, 0, new Color(0.04f, 0.06f, 0.09f, 0.80f));
            panelTex.Apply();
            hudPanelStyle.normal.background = panelTex;
            hudPanelStyle.border = new RectOffset(1, 1, 1, 1);

            hudWhiteTex = new Texture2D(1, 1);
            hudWhiteTex.SetPixel(0, 0, Color.white);
            hudWhiteTex.Apply();

            hudTitleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15,
                fontStyle = FontStyle.Bold,
            };
            hudTitleStyle.normal.textColor = HudTextDim;
            hudLabelStyle = new GUIStyle(GUI.skin.label) { fontSize = 12 };
            hudLabelStyle.normal.textColor = HudTextDim;
            hudValueStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 22,
                fontStyle = FontStyle.Bold,
            };
            hudValueStyle.normal.textColor = HudTextHi;
            hudBigStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 34,
                fontStyle = FontStyle.Bold,
            };
            hudBigStyle.normal.textColor = HudTextHi;
            hudSmallStyle = new GUIStyle(GUI.skin.label) { fontSize = 13 };
            hudSmallStyle.normal.textColor = HudTextHi;
            hudDebugStyle = new GUIStyle(GUI.skin.label) { fontSize = 12 };
            hudDebugStyle.normal.textColor = HudTextHi;
        }

        private static void HudPanel(Rect rect)
        {
            GUI.Box(rect, string.Empty, hudPanelStyle);
            GUI.color = new Color(HudAccent.r, HudAccent.g, HudAccent.b, 0.85f);
            GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width, 3f), hudWhiteTex);
            GUI.color = Color.white;
        }

        private static void HudBar(Rect rect, float fraction, Color fill)
        {
            GUI.color = new Color(0.16f, 0.20f, 0.26f, 0.95f);
            GUI.DrawTexture(rect, hudWhiteTex);
            GUI.color = fill;
            float w = rect.width * Mathf.Clamp01(fraction);
            if (w > 0.5f) GUI.DrawTexture(new Rect(rect.x, rect.y, w, rect.height), hudWhiteTex);
            GUI.color = Color.white;
        }

        private static void HudChip(Rect rect, string text, Color color)
        {
            GUI.color = new Color(0.10f, 0.13f, 0.18f, 0.95f);
            GUI.DrawTexture(rect, hudWhiteTex);
            GUI.color = Color.white;
            var style = new GUIStyle(hudSmallStyle)
            {
                alignment = TextAnchor.MiddleCenter,
                fontStyle = FontStyle.Bold,
            };
            style.normal.textColor = color;
            GUI.Label(rect, text, style);
        }

        private static string FormatAltitude(double meters)
        {
            if (Math.Abs(meters) >= 100000.0)
                return (meters / 1000.0).ToString("N0", CultureInfo.InvariantCulture) + " km";
            return meters.ToString("N0", CultureInfo.InvariantCulture) + " m";
        }

        private void DrawStatusRow(float x, float y, string label, string value, Color valueColor)
        {
            GUI.Label(new Rect(x, y, 110f, 20f), label, hudLabelStyle);
            var style = new GUIStyle(hudSmallStyle);
            style.normal.textColor = valueColor;
            GUI.Label(new Rect(x + 118f, y, 176f, 20f), value, style);
        }

        private void DrawFlightHud(float refW, float refH, double altitude, float warp, OrbitalElements elements)
        {
            const float pad = 24f;
            var main = new Rect(pad, pad, 452f, 308f);
            HudPanel(main);
            float x = main.x + 18f;
            float w = main.width - 36f;

            GUI.Label(new Rect(x, main.y + 14f, 260f, 20f), "ORBITAL SIMULATOR", hudTitleStyle);
            string modeLabel = session.Mode == GameplayMode.RocketInterior
                ? "ROCKET INTERIOR"
                : session.Mode == GameplayMode.RocketExterior ? "ROCKET EXTERIOR" : "EVA";
            HudChip(new Rect(main.x + main.width - 178f, main.y + 12f, 160f, 24f),
                modeLabel, HudAccent);
            GUI.Label(new Rect(x, main.y + 36f, w, 16f),
                "WARP x" + warp.ToString("F0", CultureInfo.InvariantCulture), hudLabelStyle);

            float labelY = main.y + 58f;
            GUI.Label(new Rect(x, labelY, 200f, 16f), "ALTITUDE", hudLabelStyle);
            GUI.Label(new Rect(x + 216f, labelY, 200f, 16f), "VELOCITY", hudLabelStyle);
            GUI.Label(new Rect(x, labelY + 16f, 210f, 42f),
                altitude.ToString("N0", CultureInfo.InvariantCulture) + " m", hudBigStyle);
            GUI.Label(new Rect(x + 216f, labelY + 16f, 200f, 42f),
                rocket.Velocity.Length.ToString("F1", CultureInfo.InvariantCulture) + " m/s", hudBigStyle);

            float apoY = labelY + 64f;
            GUI.Label(new Rect(x, apoY, 200f, 16f), "APOAPSIS", hudLabelStyle);
            GUI.Label(new Rect(x + 216f, apoY, 200f, 16f), "PERIAPSIS", hudLabelStyle);
            string apoText = "-";
            string periText = "-";
            if (elements.SemiMajorAxis != 0.0)
            {
                apoText = FormatAltitude(elements.ApoapsisAltitude(environment.Radius));
                periText = FormatAltitude(elements.PeriapsisAltitude(environment.Radius));
            }
            GUI.Label(new Rect(x, apoY + 16f, 210f, 30f), apoText, hudValueStyle);
            GUI.Label(new Rect(x + 216f, apoY + 16f, 200f, 30f), periText, hudValueStyle);

            float thrY = apoY + 56f;
            GUI.Label(new Rect(x, thrY, 160f, 18f), "THROTTLE", hudLabelStyle);
            Color engineChipColor = assembly.AnyEngineIgnited
                ? Color.Lerp(HudGood, new Color(0.75f, 1f, 0.8f),
                    0.5f + 0.5f * Mathf.Sin(Time.time * 6f))
                : HudTextDim;
            HudChip(new Rect(x + w - 210f, thrY - 2f, 92f, 22f),
                assembly.AnyEngineIgnited ? "ENG ON" : "ENG OFF",
                engineChipColor);
            GUI.Label(new Rect(x + w - 106f, thrY - 3f, 88f, 24f),
                rocket.Throttle.ToString("P0", CultureInfo.InvariantCulture), hudValueStyle);
            HudBar(new Rect(x, thrY + 24f, w, 13f), (float)rocket.Throttle, HudAccent);

            float fuelY = thrY + 52f;
            double capacity = 0.0;
            foreach (RocketPart part in assembly.Parts) capacity += part.PropellantCapacityKg;
            float fuelFraction = capacity > 0.0
                ? (float)(assembly.TotalPropellantKg / capacity)
                : 0f;
            GUI.Label(new Rect(x, fuelY, 140f, 18f), "PROPELLANT", hudLabelStyle);
            GUI.Label(new Rect(x + w - 180f, fuelY - 1f, 180f, 20f),
                assembly.TotalPropellantKg.ToString("N0", CultureInfo.InvariantCulture) + " kg",
                hudSmallStyle);
            HudBar(new Rect(x, fuelY + 24f, w, 13f), fuelFraction,
                new Color(0.35f, 0.70f, 0.95f));
            GUI.Label(new Rect(x, fuelY + 46f, w, 18f),
                "DV " + assembly.DeltaVRemaining.ToString("N0", CultureInfo.InvariantCulture) +
                " m/s   |   MASS " + assembly.TotalMassKg.ToString("N0", CultureInfo.InvariantCulture) + " kg",
                hudSmallStyle);

            // Статусная панель справа внизу.
            bool eva = session.Mode == GameplayMode.Eva;
            float statusH = eva ? 206f : 140f;
            var status = new Rect(refW - 324f, refH - statusH - pad, 300f, statusH);
            HudPanel(status);
            float sx = status.x + 18f;
            GUI.Label(new Rect(sx, status.y + 12f, 200f, 20f), "SYSTEMS", hudTitleStyle);
            float ry = status.y + 40f;
            DrawStatusRow(sx, ry, "STAGE",
                assembly.HasDetachableStage ? "READY" : "CORE",
                assembly.HasDetachableStage ? HudGood : HudTextHi);
            ry += 22f;
            DrawStatusRow(sx, ry, "SAS", assembly.Sas.Mode.ToString(), HudTextHi);
            ry += 22f;
            DrawStatusRow(sx, ry, "MANEUVER", maneuverExecutor.Status.ToString(), HudTextHi);
            ry += 22f;
            DrawStatusRow(sx, ry, "NODES",
                maneuverPlanner.Nodes.Count.ToString(CultureInfo.InvariantCulture), HudTextHi);
            if (eva)
            {
                ry += 22f;
                DrawStatusRow(sx, ry, "EVA OFFSET",
                    session.EvaOffset.Length.ToString("F1", CultureInfo.InvariantCulture) + " m", HudTextHi);
                ry += 22f;
                DrawStatusRow(sx, ry, "REL VELOCITY",
                    session.EvaVelocity.Length.ToString("F1", CultureInfo.InvariantCulture) + " m/s", HudTextHi);
                ry += 22f;
                DrawStatusRow(sx, ry, "DOCK",
                    session.CanDock ? "READY" : "NO",
                    session.CanDock ? HudGood : HudTextDim);
            }

            // Подсказки управления слева внизу.
            var help = new Rect(pad, refH - 128f, 620f, 104f);
            HudPanel(help);
            GUI.Label(new Rect(help.x + 18f, help.y + 10f, help.width - 36f, 88f),
                "W/S throttle | SPACE engine | T stage | I/K pitch J/L yaw U/O roll | B zero | V SAS\n" +
                "F view | E EVA/dock | G maneuver node | ,/. warp | R reset | ` debug\n" +
                "Camera: drag orbit/look | wheel or Z/X zoom | 1 reset | 2 pad | 3 chase\n" +
                "EVA jetpack: WASD + SPACE/Q (inertial)", hudSmallStyle);

            // Прицел в ракетных режимах.
            if (!eva)
            {
                float cx = refW * 0.5f;
                float cy = refH * 0.5f;
                GUI.color = new Color(1f, 1f, 1f, 0.35f);
                GUI.DrawTexture(new Rect(cx - 14f, cy - 1f, 10f, 2f), hudWhiteTex);
                GUI.DrawTexture(new Rect(cx + 4f, cy - 1f, 10f, 2f), hudWhiteTex);
                GUI.DrawTexture(new Rect(cx - 1f, cy - 14f, 2f, 10f), hudWhiteTex);
                GUI.DrawTexture(new Rect(cx - 1f, cy + 4f, 2f, 10f), hudWhiteTex);
                GUI.color = Color.white;
            }
        }

        private void DrawDebugHud(float refW)
        {
            var rect = new Rect(refW - 664f, 24f, 640f, 252f);
            HudPanel(rect);
            GUI.Label(new Rect(rect.x + 18f, rect.y + 12f, 300f, 20f), "DEBUG", hudTitleStyle);
            GUI.Label(new Rect(rect.x + 18f, rect.y + 36f, rect.width - 36f, rect.height - 48f),
                hud.ToString(), hudDebugStyle);
        }

        private void OnGUI()
        {
            if (!initialized || session == null || rocket == null || assembly == null) return;

            double altitude = environment.Altitude(rocket.Position);
            double density = environment.DensityAt(rocket.Position);
            float warp = orbitalGame.WarpController != null
                ? orbitalGame.WarpController.CurrentScale
                : 1.0f;
            DoubleVector3 omega = assembly.Attitude.AngularVelocity;
            AttitudeControls c = rocket.AttitudeControls;
            OrbitalElements elements;
            try
            {
                elements = OrbitalElements.FromState(
                    rocket.Position, rocket.Velocity, environment.GravitationalParameter);
            }
            catch (ArgumentException)
            {
                elements = default;
            }
            double period = elements.OrbitalPeriod(environment.GravitationalParameter);
            string periodText = double.IsInfinity(period)
                ? "ESCAPE"
                : (period / 60.0).ToString("F1") + " min";

            hud.Clear();
            hud.Append("MODE: ").Append(session.Mode).Append("  WARP: x").Append(warp.ToString("F0")).Append('\n');
            hud.Append("THROTTLE: ").Append(rocket.Throttle.ToString("P0"))
               .Append("  ENGINE: ").Append(assembly.AnyEngineIgnited ? "ON" : "OFF")
               .Append("  TWR: ").Append(rocket.ThrustToWeightRatio(environment).ToString("F2")).Append('\n');
            hud.Append("MASS: ").Append(assembly.TotalMassKg.ToString("F0")).Append(" kg  FUEL: ")
               .Append(assembly.TotalPropellantKg.ToString("F0")).Append(" kg  DV: ")
               .Append(assembly.DeltaVRemaining.ToString("F0")).Append(" m/s  STAGES: ")
               .Append(assembly.HasDetachableStage ? "YES" : "CORE").Append('\n');
            hud.Append("SPEED: ").Append(rocket.Velocity.Length.ToString("F1")).Append(" m/s  ALT: ")
               .Append(altitude.ToString("F0")).Append(" m  AIR: ").Append(density.ToString("E2")).Append('\n');
            if (elements.SemiMajorAxis != 0.0)
            {
                hud.Append("APO: ").Append(FormatDistance(elements.ApoapsisAltitude(environment.Radius)))
                   .Append("  PERI: ").Append(FormatDistance(elements.PeriapsisAltitude(environment.Radius)))
                   .Append("  e: ").Append(elements.Eccentricity.ToString("F3"))
                   .Append("  T: ").Append(periodText).Append('\n');
            }
            else
            {
                hud.Append("APO: N/A  PERI: N/A  ORBIT: sub-orbital\n");
            }
            hud.Append("SAS: ").Append(assembly.Sas.Mode)
               .Append("  P/Y/R: ").Append(c.Pitch.ToString("F2")).Append('/')
               .Append(c.Yaw.ToString("F2")).Append('/').Append(c.Roll.ToString("F2"))
               .Append("  w: ").Append(omega.X.ToString("F2")).Append('/')
               .Append(omega.Y.ToString("F2")).Append('/').Append(omega.Z.ToString("F2")).Append('\n');
            hud.Append("PARTS: ").Append(assembly.Parts.Count)
               .Append("  ENGINES: ").Append(assembly.Engines.Count)
               .Append("  THRUST: ").Append(assembly.CurrentAvailableThrustN.ToString("F0")).Append(" N")
               .Append("  SEPARATED: ").Append(separationController.SeparatedStages.Count).Append('\n');
            hud.Append("EVA OFFSET: ").Append(session.EvaOffset.Length.ToString("F1"))
               .Append(" m  EVA REL V: ").Append(session.EvaVelocity.Length.ToString("F1"))
               .Append(" m/s  DOCK: ").Append(session.CanDock ? "YES" : "NO")
               .Append("  NODES: ").Append(maneuverPlanner.Nodes.Count)
               .Append("  DV PLAN: ").Append(maneuverPlanner.TotalDeltaVMagnitude.ToString("F0")).Append(" m/s")
               .Append("  MNVR: ").Append(maneuverExecutor.Status)
               .Append('/').Append(maneuverExecutor.RemainingDeltaV.ToString("F0")).Append(" m/s");

            // Игровой HUD по дизайн-системе; полная телеметрия выше
            // (hud StringBuilder) доступна в debug-панели по клавише `.
            EnsureHudStyles();
            float scale = Mathf.Clamp(Screen.height / 1080f, 0.65f, 2f);
            float refW = Screen.width / scale;
            float refH = Screen.height / scale;
            Matrix4x4 previousMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity,
                new Vector3(scale, scale, 1f));
            try
            {
                DrawFlightHud(refW, refH, altitude, warp, elements);
                if (debugHudVisible) DrawDebugHud(refW);
            }
            finally
            {
                GUI.matrix = previousMatrix;
            }
        }
    }
}
