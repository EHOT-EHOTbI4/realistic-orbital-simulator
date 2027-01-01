using System;
using System.Collections.Generic;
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
        private bool initialized;
        private SASMode[] sasModes = (SASMode[])Enum.GetValues(typeof(SASMode));
        private int sasModeIndex;
        private StringBuilder hud = new StringBuilder(1024);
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
            if (!initialized) return;

            // TEMP DEBUG (убрать после диагностики осколков Этапа A):
            // Numpad1 террейн, Numpad2 оболочки атмосфер, Numpad3 поверхности планет.
            Keyboard debugKeyboard = Keyboard.current;
            if (debugKeyboard != null)
            {
                if (debugKeyboard[Key.Numpad1].wasPressedThisFrame && terrainView != null)
                    terrainView.gameObject.SetActive(!terrainView.gameObject.activeSelf);
                if (debugKeyboard[Key.Numpad2].wasPressedThisFrame && planetVisuals != null)
                    planetVisuals.ToggleShells();
                if (debugKeyboard[Key.Numpad3].wasPressedThisFrame && planetVisuals != null)
                    planetVisuals.ToggleSurfaces();
            }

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
            EnsureAstronaut();
            if (trajectoryRenderer == null)
                trajectoryRenderer = GetComponentInChildren<TrajectoryRenderer>(true);
            initialized = true;
            SyncVisuals();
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
                GameObject visual = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                visual.name = "EVA Astronaut";
                visual.transform.SetParent(transform, false);
                visual.transform.localPosition = Vector3.zero;
                visual.transform.localScale = new Vector3(0.6f, 1.0f, 0.6f);
                Collider collider = visual.GetComponent<Collider>();
                if (collider != null) collider.enabled = false;
                Renderer renderer = visual.GetComponent<Renderer>();
                if (renderer != null)
                    renderer.sharedMaterial = SmokeMaterial(new Color(0.92f, 0.94f, 0.97f));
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

            BuildAssemblyVisuals(assembly, vessel);
        }

        private void CreateSeparatedStageVisual(SeparatedStage stage)
        {
            if (stage == null) return;
            var host = new GameObject("Separated Stage " + stage.Name);
            host.transform.SetParent(transform, false);
            BuildAssemblyVisuals(stage.Assembly, host.transform);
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

        private static void BuildAssemblyVisuals(RocketAssembly source, Transform parent)
        {
            foreach (RocketPart part in source.Parts)
            {
                PrimitiveType primitive = PrimitiveForPart(part);
                GameObject partObject = GameObject.CreatePrimitive(primitive);
                partObject.name = "Part_" + part.Name;

                Transform partTransform = partObject.transform;
                partTransform.SetParent(parent, false);
                // Локальные оси корпуса совпадают с локальными осями Unity-объекта:
                // X — вправо, Y — к носу, Z — «вверх» корпуса.
                partTransform.localPosition = new Vector3(
                    (float)part.PositionLocal.X,
                    (float)part.PositionLocal.Y,
                    (float)part.PositionLocal.Z);
                partTransform.localRotation = Quaternion.identity;
                partTransform.localScale = ScaleForPart(part, primitive);

                Collider collider = partObject.GetComponent<Collider>();
                if (collider != null) collider.enabled = false;

                Renderer renderer = partObject.GetComponent<Renderer>();
                if (renderer != null) renderer.sharedMaterial = PartMaterial(part);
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
                        MaterialKind.DarkMetal, Color.white, 2f, part.Type.ToString());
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

        private static PrimitiveType PrimitiveForPart(RocketPart part)
        {
            switch (part.Type)
            {
                case RocketPartType.LiquidEngine:
                case RocketPartType.SolidBoosters:
                    // Примитива-конуса в Unity нет; сопло — цилиндр по размеру
                    // детали (уже бака и короче), что читается как секция двигателя.
                    return PrimitiveType.Cylinder;
                case RocketPartType.CommandModule:
                    return PrimitiveType.Capsule;
                case RocketPartType.RcsThruster:
                case RocketPartType.ReactionWheel:
                case RocketPartType.Payload:
                    return PrimitiveType.Cube;
                default:
                    return PrimitiveType.Cylinder;
            }
        }

        private static Vector3 ScaleForPart(RocketPart part, PrimitiveType primitive)
        {
            DoubleVector3 size = part.SizeMeters;
            // Цилиндр и капсула в Unity имеют высоту 2 и диаметр 1.
            float heightScale = primitive == PrimitiveType.Cylinder ||
                                primitive == PrimitiveType.Capsule
                ? 0.5f
                : 1.0f;
            return new Vector3(
                Mathf.Max(0.01f, (float)size.X),
                Mathf.Max(0.01f, (float)size.Y * heightScale),
                Mathf.Max(0.01f, (float)size.Z));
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

        private void SyncVisuals()
        {
            if (!initialized || orbitalGame == null || orbitalGame.VesselVisual == null) return;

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
                }
            }
            SynchronizeSeparatedStageVisuals();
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

        private void SyncCamera()
        {
            Camera camera = orbitalGame.FollowCamera != null ? orbitalGame.FollowCamera : Camera.main;
            Transform rocketTransform = orbitalGame.VesselVisual;
            if (camera == null || rocketTransform == null) return;

            if (session.Mode == GameplayMode.Eva && astronautVisual != null)
            {
                Vector3 offset = rocketTransform.TransformDirection(new Vector3(0.0f, 3.0f, -8.0f));
                camera.transform.position = astronautVisual.position + offset;
                LookAt(camera, astronautVisual.position, rocketTransform.up);
            }
            else if (session.Mode == GameplayMode.RocketInterior)
            {
                // Вид вдоль корпуса назад от носа: весь стек уходит вдаль
                // вниз по кадру. Вперёд от командного модуля полезная
                // нагрузка закрывает обзор на этой компоновке, а сбоку
                // корпус под широким углом не помещается в FOV 60°.
                camera.transform.position = rocketTransform.position +
                    rocketTransform.up * 6.8f - rocketTransform.forward * 2.4f;
                LookAt(camera,
                    rocketTransform.position - rocketTransform.up * 16.0f -
                    rocketTransform.forward * 0.6f,
                    rocketTransform.forward);
            }
            else
            {
                // Exterior: умеренная дистанция (~37 м вместо 85 м), а «верх»
                // кадра задан осью корпуса. Раньше верхом было мировое +Y,
                // и вертикально стоящая ракета выглядела лежащей на боку.
                camera.transform.position = rocketTransform.position +
                    rocketTransform.up * 6.0f - rocketTransform.forward * 36.0f;
                LookAt(camera,
                    rocketTransform.position + rocketTransform.up * 3.0f,
                    rocketTransform.up);
            }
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

            // Полупрозрачная штатная подложка тонет в ярком небе — свой
            // непрозрачный тёмный стиль для обеих панелей HUD.
            if (hudPanelStyle == null)
            {
                var tex = new Texture2D(1, 1);
                tex.SetPixel(0, 0, new Color(0.05f, 0.07f, 0.10f, 0.85f));
                tex.Apply();
                hudPanelStyle = new GUIStyle(GUI.skin.box);
                hudPanelStyle.normal.background = tex;
            }
            GUI.Box(new Rect(10.0f, 10.0f, 760.0f, 240.0f), string.Empty, hudPanelStyle);
            GUI.Label(new Rect(20.0f, 20.0f, 740.0f, 220.0f), hud.ToString());
            GUI.Box(new Rect(10.0f, 254.0f, 990.0f, 66.0f), string.Empty, hudPanelStyle);
            GUI.Label(
                new Rect(20.0f, 262.0f, 970.0f, 52.0f),
                "W/S throttle | SPACE engine | T stage | I/K pitch J/L yaw U/O roll | B zero controls | V SAS\n" +
                "F cockpit/exterior | E EVA/dock | G add node | ,/. warp | R reset\n" +
                "EVA: WASD + SPACE/Q jetpack (inertial) | dock needs <=5 m and <=0.5 m/s relative");
        }
    }
}
