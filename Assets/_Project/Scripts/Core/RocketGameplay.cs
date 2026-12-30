using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace OrbitalSimulator.Core
{
    /// <summary>
    /// Playable smoke controls for the launch scene: cockpit/exterior modes,
    /// physical thrust and staging under <see cref="FlightEnvironment"/>,
    /// warp-aware substepping, plus a local EVA/docking loop.
    /// </summary>
    [RequireComponent(typeof(OrbitalGame))]
    [DisallowMultipleComponent]
    public sealed class RocketGameplay : MonoBehaviour
    {
        private const double MaxFrameSimulationSeconds = 0.25;

        [SerializeField] private bool allowEva = true;
        [SerializeField] private double launchAltitude = 100.0;
        [SerializeField] private double dryMassKg = 10_000.0;
        [SerializeField] private double fuelKg = 5_000.0;
        [SerializeField] private double maxThrustN = 200_000.0;
        [SerializeField] private double specificImpulseSeconds = 300.0;
        [SerializeField] private double ballisticCoefficient = 0.00025;
        [SerializeField] private float evaAcceleration = 8.0f;
        [SerializeField] private Transform astronautVisual;

        private OrbitalGame orbitalGame;
        private RocketFlightState rocket;
        private GameplaySession session;
        private FlightEnvironment environment;
        private bool initialized;

        public bool IsInitialized => initialized;
        public RocketFlightState Rocket => rocket;
        public GameplaySession Session => session;
        public Transform AstronautVisual => astronautVisual;
        public FlightEnvironment Environment => environment;

        private void Awake()
        {
            EnsureInitialized();
        }

        private void Update()
        {
            if (!initialized) return;

            try
            {
                HandleInput();
                if (session.Mode != GameplayMode.Eva)
                {
                    double seconds = orbitalGame.WarpController != null
                        ? orbitalGame.WarpController.FrameSimulationSeconds(Time.unscaledDeltaTime)
                        : Math.Min(Time.unscaledDeltaTime, MaxFrameSimulationSeconds);
                    AdvanceRocket(seconds);
                }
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
            // The smoke increment permits local EVA from either rocket view.
            // A serialized switch can disable it for mission-specific rules.
            if (!allowEva || !session.Undock(true)) return false;

            // EVA is a local smoke mode: hold the rocket state while the astronaut
            // moves relative to it. Full relative orbital EVA remains a later stage.
            rocket.Shutdown();
            rocket.SetThrottle(0.0);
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

        /// <summary>Deterministic entry point for tests and future flight UI.</summary>
        public void AdvanceSimulation(double seconds)
        {
            EnsureInitialized();
            if (seconds < 0.0 || double.IsNaN(seconds) || double.IsInfinity(seconds))
                throw new ArgumentOutOfRangeException(nameof(seconds));
            if (session.Mode != GameplayMode.Eva) AdvanceRocket(seconds);
            SyncVisuals();
        }

        public void ResetGame()
        {
            if (!initialized)
            {
                EnsureInitialized();
                return;
            }

            rocket = CreateRocket();
            session.Reset();
            orbitalGame.SetVesselState(new OrbitalState(rocket.Position, rocket.Velocity));
            if (orbitalGame.WarpController != null)
                orbitalGame.WarpController.SetWarp(1.0f);
            Time.timeScale = 1.0f;
            SyncVisuals();
        }

        private void EnsureInitialized()
        {
            if (initialized) return;

            orbitalGame = GetComponent<OrbitalGame>();
            if (orbitalGame == null)
                orbitalGame = gameObject.AddComponent<OrbitalGame>();
            orbitalGame.AutomaticSimulation = false;
            orbitalGame.AutomaticCamera = false;

            environment = FlightEnvironment.Earth;
            rocket = CreateRocket();
            session = new GameplaySession();
            orbitalGame.SetVesselState(new OrbitalState(rocket.Position, rocket.Velocity));
            EnsureAstronaut();
            initialized = true;
            SyncVisuals();
        }

        private RocketFlightState CreateRocket()
        {
            double altitude = NonNegativeOr(launchAltitude, 100.0);
            DoubleVector3 position = new DoubleVector3(environment.Radius + altitude, 0.0, 0.0);
            return new RocketFlightState(
                position,
                DoubleVector3.Zero,
                PositiveOr(dryMassKg, 10_000.0),
                NonNegativeOr(fuelKg, 5_000.0),
                PositiveOr(maxThrustN, 200_000.0),
                PositiveOr(specificImpulseSeconds, 300.0),
                2,
                NonNegativeOr(ballisticCoefficient, 0.0));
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
                DoubleVector3 acceleration = ReadEvaAcceleration();
                session.MoveEva(acceleration, controlDelta);
                return;
            }

            if (keyboard[Key.W].isPressed)
                rocket.SetThrottle(rocket.Throttle + controlDelta * 0.5);
            if (keyboard[Key.S].isPressed)
                rocket.SetThrottle(rocket.Throttle - controlDelta * 0.5);
            if (keyboard[Key.Space].wasPressedThisFrame) rocket.ToggleEngine();
            if (keyboard[Key.T].wasPressedThisFrame) rocket.Stage();
            if (keyboard[Key.F].wasPressedThisFrame) session.ToggleInteriorExterior();
            if (keyboard[Key.E].wasPressedThisFrame) Undock();
        }

        private DoubleVector3 ReadEvaAcceleration()
        {
            if (orbitalGame.VesselVisual == null) return DoubleVector3.Zero;

            Keyboard keyboard = Keyboard.current;
            if (keyboard == null) return DoubleVector3.Zero;

            // GameplaySession stores EVA coordinates in the rocket's local frame.
            Vector3 direction = Vector3.zero;
            if (keyboard[Key.W].isPressed) direction += Vector3.forward;
            if (keyboard[Key.S].isPressed) direction -= Vector3.forward;
            if (keyboard[Key.A].isPressed) direction -= Vector3.right;
            if (keyboard[Key.D].isPressed) direction += Vector3.right;
            if (keyboard[Key.Space].isPressed) direction += Vector3.up;
            if (keyboard[Key.Q].isPressed) direction -= Vector3.up;
            if (direction.sqrMagnitude <= 0.001f) return DoubleVector3.Zero;

            float acceleration = Mathf.Max(0.1f, evaAcceleration);
            return DoubleVector3.FromVector3(direction.normalized) * acceleration;
        }

        private void AdvanceRocket(double requestedSeconds)
        {
            if (requestedSeconds <= 0.0 || double.IsNaN(requestedSeconds) ||
                double.IsInfinity(requestedSeconds)) return;

            ConstrainToSurface();
            int steps = TimeController.SubstepsFor(requestedSeconds, 0.05);
            double step = requestedSeconds / steps;
            DoubleVector3 thrustDirection = rocket.Position.Normalized;

            for (int i = 0; i < steps; i++)
            {
                rocket.Advance(step, environment, thrustDirection, rocket.BallisticCoefficient, step);
                ConstrainToSurface();
            }
            orbitalGame.SetVesselState(new OrbitalState(rocket.Position, rocket.Velocity));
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
            // A 1 mm clearance keeps radial * radius from rounding to just below
            // the reference radius in double precision.
            rocket.SetKinematics(radial * (environment.Radius + 0.001), velocity);
        }

        private void SyncVisuals()
        {
            if (!initialized || orbitalGame == null || orbitalGame.VesselVisual == null) return;

            SyncRocketOrientation();
            bool eva = session.Mode == GameplayMode.Eva;
            if (astronautVisual != null)
            {
                astronautVisual.gameObject.SetActive(eva);
                if (eva)
                {
                    Transform rocketTransform = orbitalGame.VesselVisual;
                    Vector3 localOffset = ToFloat(session.EvaOffset);
                    astronautVisual.position = rocketTransform.position +
                        rocketTransform.TransformDirection(localOffset);
                }
            }
            SyncCamera();
        }

        private void SyncRocketOrientation()
        {
            Transform vessel = orbitalGame.VesselVisual;
            DoubleVector3 radial = rocket.Position.Normalized;
            if (radial.LengthSquared <= 0.0) return;

            // Capsule local up points away from Earth; local forward follows the
            // tangential velocity, with a stable fallback for a vertical launch.
            DoubleVector3 tangent = rocket.Velocity -
                radial * DoubleVector3.Dot(rocket.Velocity, radial);
            if (tangent.LengthSquared < 0.000001)
            {
                DoubleVector3 fallback = new DoubleVector3(0.0, 0.0, 1.0);
                tangent = fallback - radial * DoubleVector3.Dot(fallback, radial);
            }
            if (tangent.LengthSquared < 0.000001)
            {
                DoubleVector3 fallback = new DoubleVector3(0.0, 1.0, 0.0);
                tangent = fallback - radial * DoubleVector3.Dot(fallback, radial);
            }
            if (tangent.LengthSquared <= 0.0) return;

            Vector3 up = ToFloat(radial);
            Vector3 forward = ToFloat(tangent.Normalized);
            if (up.sqrMagnitude <= 0.001f || forward.sqrMagnitude <= 0.001f) return;
            vessel.rotation = Quaternion.LookRotation(forward, up);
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
                LookAt(camera, astronautVisual.position);
            }
            else if (session.Mode == GameplayMode.RocketInterior)
            {
                camera.transform.position = rocketTransform.position +
                    rocketTransform.up * 2.0f - rocketTransform.forward * 3.0f;
                LookAt(camera, rocketTransform.position + rocketTransform.up * 20.0f);
            }
            else
            {
                camera.transform.position = rocketTransform.position +
                    rocketTransform.up * 30.0f - rocketTransform.forward * 80.0f;
                LookAt(camera, rocketTransform.position);
            }
        }

        private static void LookAt(Camera camera, Vector3 target)
        {
            Vector3 direction = target - camera.transform.position;
            if (direction.sqrMagnitude <= 0.001f) return;

            Vector3 forward = direction.normalized;
            Vector3 up = Mathf.Abs(Vector3.Dot(forward, Vector3.up)) > 0.99f
                ? Vector3.forward
                : Vector3.up;
            camera.transform.rotation = Quaternion.LookRotation(forward, up);
        }

        private static Vector3 ToFloat(DoubleVector3 value)
            => new Vector3((float)value.X, (float)value.Y, (float)value.Z);

        private bool TryGetElements(out OrbitalElements elements)
        {
            elements = default;
            DoubleVector3 velocity = rocket.Velocity;
            DoubleVector3 angularMomentum = DoubleVector3.Cross(rocket.Position, velocity);
            if (velocity.LengthSquared <= 0.0 || angularMomentum.Length <= 1e-6)
                return false;

            try
            {
                elements = OrbitalElements.FromState(
                    rocket.Position, velocity, environment.GravitationalParameter);
                return true;
            }
            catch (ArgumentException)
            {
                return false;
            }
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
            if (!initialized || session == null || rocket == null) return;

            double altitude = environment.Altitude(rocket.Position);
            double density = environment.DensityAt(rocket.Position);
            float warp = orbitalGame.WarpController != null
                ? orbitalGame.WarpController.CurrentScale
                : 1.0f;
            string orbitLine;
            if (TryGetElements(out OrbitalElements elements))
            {
                double period = elements.OrbitalPeriod(environment.GravitationalParameter);
                string periodText = double.IsInfinity(period)
                    ? "ESCAPE"
                    : (period / 60.0).ToString("F1") + " min";
                orbitLine = $"APO: {FormatDistance(elements.ApoapsisAltitude(environment.Radius))}  " +
                    $"PERI: {FormatDistance(elements.PeriapsisAltitude(environment.Radius))}  " +
                    $"e: {elements.Eccentricity:F3}  T: {periodText}";
            }
            else
            {
                orbitLine = "ORBIT: sub-orbital / non-Keplerian state";
            }

            GUI.Box(new Rect(10.0f, 10.0f, 560.0f, 250.0f), string.Empty);
            string status =
                $"MODE: {session.Mode}  WARP: x{warp:F0}\n" +
                $"THROTTLE: {rocket.Throttle:P0}  ENGINE: {(rocket.EngineOn ? "ON" : "OFF")}  " +
                $"TWR: {rocket.ThrustToWeightRatio(environment):F2}\n" +
                $"MASS: {rocket.TotalMassKg:F0} kg  FUEL: {rocket.FuelKg:F0} kg  " +
                $"DV LEFT: {rocket.DeltaVRemaining:F0} m/s  STAGES: {rocket.StagesRemaining}\n" +
                $"SPEED: {rocket.Velocity.Length:F1} m/s  ALT: {altitude:F0} m  " +
                $"AIR DENSITY: {density:E2} kg/m3\n" +
                orbitLine + "\n" +
                $"EVA OFFSET: {session.EvaOffset.Length:F1} m  DOCK: {(session.CanDock ? "YES" : "NO")}";
            GUI.Label(new Rect(20.0f, 20.0f, 540.0f, 230.0f), status);
            GUI.Label(
                new Rect(10.0f, 270.0f, 960.0f, 70.0f),
                "W/S throttle | SPACE engine | T stage | F cockpit/exterior | E EVA/dock | R reset | ,/. warp\n" +
                "EVA: WASD local move | SPACE/Q up/down | E dock when close");
        }

        private static double PositiveOr(double value, double fallback)
            => value > 0.0 && !double.IsNaN(value) && !double.IsInfinity(value) ? value : fallback;

        private static double NonNegativeOr(double value, double fallback)
            => value >= 0.0 && !double.IsNaN(value) && !double.IsInfinity(value) ? value : fallback;
    }
}
