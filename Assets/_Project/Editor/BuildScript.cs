using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OrbitalSimulator.Editor
{
    /// <summary>
    /// CI entry point (see .github/workflows/build.yml).
    /// Invoked by game-ci/unity-builder as:
    ///   OrbitalSimulator.Editor.BuildScript.BuildWindows64
    /// </summary>
    public static class BuildScript
    {
        private const string LaunchScenePath = "Assets/_Project/Scenes/LaunchScene.unity";
        private const string OutputDirectory = "build/StandaloneWindows64";
        private const string OutputExecutable = "OrbitalSimulator.exe";

        [MenuItem("OrbitalSimulator/Build/Windows64 (CI)")]
        public static void BuildWindows64()
        {
            try
            {
                BuildWindows64Internal();
                // GameCI v6 also recognizes this marker. It is harmless with
                // earlier builder versions and makes the success unambiguous.
                Debug.Log("Build succeeded!");
            }
            catch (Exception exception)
            {
                Debug.LogError($"[BuildScript] Windows build failed: {exception}");
                // A custom GameCI buildMethod must explicitly return a
                // non-zero editor exit code when it fails. Throwing alone can
                // otherwise allow Unity to exit with code zero.
                EditorApplication.Exit(1);
                throw;
            }
        }

        private static void BuildWindows64Internal()
        {
            // The CI image is windows-mono; make the backend explicit rather
            // than relying on a project-settings default.
            PlayerSettings.SetScriptingBackend(
                BuildTargetGroup.Standalone,
                ScriptingImplementation.Mono2x);

            EnsureLaunchScene();
            EnsureSceneInBuildSettings();

            string outputPath = Path.Combine(OutputDirectory, OutputExecutable);
            Directory.CreateDirectory(OutputDirectory);

            var options = new BuildPlayerOptions
            {
                scenes = GetEnabledScenes(),
                locationPathName = outputPath,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None,
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            if (report == null)
                throw new InvalidOperationException("Unity returned no build report.");

            BuildSummary summary = report.summary;
            if (summary.result != BuildResult.Succeeded)
            {
                throw new Exception(
                    $"Windows build failed: result={summary.result}, errors={summary.totalErrors}, " +
                    $"warnings={summary.totalWarnings}, output={outputPath}");
            }

            if (!File.Exists(outputPath))
                throw new FileNotFoundException("The Windows player was not produced.", outputPath);

            Debug.Log($"[BuildScript] Windows build succeeded: {outputPath} " +
                      $"({summary.totalSize} bytes, {summary.totalErrors} errors).");
        }

        private static string[] GetEnabledScenes()
        {
            var scenes = new System.Collections.Generic.List<string>();
            foreach (EditorBuildSettingsScene scene in EditorBuildSettings.scenes)
            {
                if (scene.enabled && !string.IsNullOrEmpty(scene.path))
                    scenes.Add(scene.path);
            }

            if (scenes.Count == 0)
                throw new Exception("No enabled scenes in EditorBuildSettings. " +
                                    "Add Assets/_Project/Scenes/LaunchScene.unity (Build Settings).");
            return scenes.ToArray();
        }

        private static void EnsureSceneInBuildSettings()
        {
            foreach (EditorBuildSettingsScene scene in EditorBuildSettings.scenes)
            {
                if (scene.path == LaunchScenePath)
                    return;
            }

            var list = new System.Collections.Generic.List<EditorBuildSettingsScene>(EditorBuildSettings.scenes)
            {
                new EditorBuildSettingsScene(LaunchScenePath, true)
            };
            EditorBuildSettings.scenes = list.ToArray();
        }

        /// <summary>
        /// Bootstraps a minimal launch scene if none exists yet, so the
        /// very first CI build (before a scene was saved from the Editor)
        /// still produces a player. A hand-saved scene is never overwritten.
        /// </summary>
        private static void EnsureLaunchScene()
        {
            if (File.Exists(LaunchScenePath))
                return;

            Directory.CreateDirectory(Path.GetDirectoryName(LaunchScenePath));

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var cameraObject = new GameObject("Main Camera")
            {
                tag = "MainCamera"
            };
            cameraObject.AddComponent<Camera>();
            cameraObject.transform.position = new Vector3(0f, 100f, -100f);
            cameraObject.transform.rotation = Quaternion.Euler(25f, 0f, 0f);

            var lightObject = new GameObject("Directional Light (Sun)");
            lightObject.AddComponent<Light>();
            lightObject.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            EditorSceneManager.SaveScene(scene, LaunchScenePath);
            AssetDatabase.Refresh();
            Debug.Log($"[BuildScript] Bootstrapped launch scene at {LaunchScenePath}");
        }
    }
}
