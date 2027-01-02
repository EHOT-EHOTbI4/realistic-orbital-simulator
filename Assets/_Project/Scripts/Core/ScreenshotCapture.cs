using System;
using System.IO;
using UnityEngine;

namespace OrbitalSimulator.Core
{
    /// <summary>
    /// Headless visual-audit capture mode for CI.
    ///
    /// The normal game is untouched unless the player is started with
    /// <c>-screenshotMode</c>. In that mode this component waits for the
    /// regular gameplay bootstrap, optionally places the rocket into a
    /// deterministic audit state, pins the camera to a named preset,
    /// captures one PNG with <see cref="ScreenCapture"/> (so the IMGUI HUD
    /// is included) and quits. GitHub Actions runs one process per shot:
    /// pad, complex, ascent and orbit.
    /// </summary>
    public sealed class ScreenshotCapture : MonoBehaviour
    {
        private const string ModeArg = "-screenshotMode";
        private const string ShotArg = "-screenshotShot";
        private const string DirectoryArg = "-screenshotDir";
        private const string WidthArg = "-screenshotWidth";
        private const string HeightArg = "-screenshotHeight";
        private const string WarmupArg = "-screenshotWarmup";

        private string shotName = "pad";
        private string outputDirectory;
        private int width = 1280;
        private int height = 720;
        private int warmupFrames = 120;
        private int frames;
        private bool prepared;
        private bool captureRequested;
        private int captureFrame = -1;

        private RocketGameplay gameplay;
        private OrbitalGame orbitalGame;
        private Camera camera;
        private Transform vessel;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (!HasArgument(ModeArg)) return;
            var host = new GameObject("ScreenshotCapture");
            host.AddComponent<ScreenshotCapture>();
        }

        private void Awake()
        {
            ParseArguments();
            Application.runInBackground = true;
            if (width > 0 && height > 0)
                Screen.SetResolution(width, height, FullScreenMode.Windowed);
        }

        private void Update()
        {
            if (captureRequested)
            {
                // ScreenCapture writes at the end of the frame; give the
                // player two more frames so the PNG is flushed before quit.
                if (captureFrame >= 0 && Time.frameCount >= captureFrame + 2)
                    Application.Quit(0);
                return;
            }

            frames++;
            if (gameplay == null)
            {
                gameplay = FindObjectOfType<RocketGameplay>();
                if (gameplay == null) return;
            }
            if (!gameplay.IsInitialized) return;

            if (!prepared)
            {
                if (!Prepare()) return;
                prepared = true;
            }

            if (frames < warmupFrames) return;
            PositionCamera();
            RequestCapture();
        }

        private void LateUpdate()
        {
            // RocketGameplay also drives the camera in Update. LateUpdate
            // runs after it, so the audit preset wins for the captured frame.
            if (!prepared || captureRequested) return;
            PositionCamera();
        }

        private bool Prepare()
        {
            orbitalGame = gameplay.GetComponent<OrbitalGame>();
            if (orbitalGame == null) orbitalGame = FindObjectOfType<OrbitalGame>();
            if (orbitalGame == null) return false;

            camera = orbitalGame.FollowCamera != null ? orbitalGame.FollowCamera : Camera.main;
            vessel = orbitalGame.VesselVisual;
            if (camera == null || vessel == null) return false;

            FlightEnvironment environment = gameplay.Environment;
            RocketFlightState rocket = gameplay.Rocket;
            if (rocket == null) return false;

            switch (shotName)
            {
                case "ascent":
                    rocket.SetKinematics(
                        new DoubleVector3(0.0, environment.Radius + 4200.0, 0.0),
                        new DoubleVector3(0.0, 320.0, 0.0));
                    orbitalGame.SetVesselState(new OrbitalState(rocket.Position, rocket.Velocity));
                    rocket.SetThrottle(0.65);
                    if (!rocket.EngineOn) rocket.ToggleEngine();
                    break;
                case "orbit":
                    rocket.SetKinematics(
                        new DoubleVector3(0.0, environment.Radius + 120000.0, 0.0),
                        new DoubleVector3(7600.0, 0.0, 0.0));
                    orbitalGame.SetVesselState(new OrbitalState(rocket.Position, rocket.Velocity));
                    rocket.Shutdown();
                    rocket.SetThrottle(0.0);
                    break;
                case "dawn":
                    // Рассветный кадр: солнце у горизонта, тёплый свет.
                    // Светлое «на солнце» направление — низко над севером
                    // физического кадра, чтобы терминатор коснулся старта.
                    SunToElevation(6.5f);
                    rocket.Shutdown();
                    rocket.SetThrottle(0.0);
                    break;
                case "complex":
                case "pad":
                default:
                    rocket.Shutdown();
                    rocket.SetThrottle(0.0);
                    break;
            }
            return true;
        }

        // Наклон directional-света (солнца сцены) до заданной высоты над
        // горизонтом. Азимут фиксирован, чтобы закатная сторона и огни
        // городов попали в кадр dawn.
        private static void SunToElevation(float degreesAboveHorizon)
        {
            Light sun = null;
            foreach (Light candidate in UnityEngine.Object.FindObjectsOfType<Light>())
            {
                if (candidate.type == LightType.Directional)
                {
                    sun = candidate;
                    break;
                }
            }
            if (sun == null) return;

            float elevation = degreesAboveHorizon * Mathf.Deg2Rad;
            // Куда светит луч (forward) — от солнца к сцене: вниз под углом.
            Vector3 forward = new Vector3(
                Mathf.Cos(elevation) * 0.55f,
                -Mathf.Sin(elevation),
                Mathf.Cos(elevation) * 0.84f).normalized;
            sun.transform.rotation = Quaternion.LookRotation(
                forward, Vector3.up);
            sun.color = new Color(1f, 0.72f, 0.5f);
            sun.intensity = 1.15f;
        }

        private void PositionCamera()
        {
            if (camera == null || vessel == null) return;

            // Цель и офсет подбирались по скриншотам Ф10: pad смотрел в
            // пустое небо над ракетой, ascent не показывал облака/столб
            // пламени целиком. Пусть каждая поза кадра фиксирует и высоту
            // центра внимания, и офсет камеры.
            Vector3 center;
            Vector3 offset;
            switch (shotName)
            {
                case "complex":
                    // Wide three-quarter view: rocket + service tower in
                    // the foreground, VAB and fuel farm receding behind.
                    center = vessel.position + vessel.up * 8f;
                    offset = new Vector3(95f, 44f, -120f);
                    break;
                case "ascent":
                    center = vessel.position + vessel.up * 4f;
                    offset = new Vector3(30f, -24f, -48f);
                    break;
                case "orbit":
                    center = vessel.position + vessel.up * 4f;
                    offset = new Vector3(28f, 10f, -38f);
                    break;
                case "dawn":
                    // Рассветный силуэт: камера низко, ракета и башня
                    // против зарева; дальность чуть больше pad.
                    center = vessel.position + vessel.up * 4f;
                    offset = new Vector3(38f, 2f, 26f);
                    break;
                case "pad":
                default:
                    // Полноракурсный кадр с юго-востока: башня (8.6 м по X,
                    // −3 м по Z) остаётся слева от линии взгляда. Корень
                    // стека висит на ~17 м над землёй (стек уходит на −17),
                    // поэтому прицел на +5 м и камера на +15 м над корнем:
                    // постамент, вся ракета и верх башни в кадре.
                    center = vessel.position + vessel.up * 5f;
                    offset = new Vector3(32f, 10f, 20f);
                    break;
            }

            camera.transform.position = center + vessel.rotation * offset;
            LookAt(camera, center, vessel.up);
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

        private void RequestCapture()
        {
            if (string.IsNullOrEmpty(outputDirectory))
                outputDirectory = Path.Combine(Application.persistentDataPath, "screenshots");
            Directory.CreateDirectory(outputDirectory);

            string path = Path.Combine(outputDirectory, shotName + ".png");
            Debug.Log($"[ScreenshotCapture] Capturing {shotName} to {path} at frame {Time.frameCount}");
            ScreenCapture.CaptureScreenshot(path);
            captureRequested = true;
            captureFrame = Time.frameCount;
        }

        private void ParseArguments()
        {
            string shot = GetArgumentValue(ShotArg);
            if (!string.IsNullOrEmpty(shot)) shotName = shot.Trim().ToLowerInvariant();

            string directory = GetArgumentValue(DirectoryArg);
            if (!string.IsNullOrEmpty(directory)) outputDirectory = directory;

            width = GetIntArgument(WidthArg, width);
            height = GetIntArgument(HeightArg, height);
            warmupFrames = Math.Max(1, GetIntArgument(WarmupArg, warmupFrames));
        }

        private static bool HasArgument(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static string GetArgumentValue(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            }
            return null;
        }

        private static int GetIntArgument(string name, int fallback)
        {
            string value = GetArgumentValue(name);
            return int.TryParse(value, out int parsed) ? parsed : fallback;
        }
    }
}
