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
    /// CI entry points (see .github/workflows/build.yml).
    /// Invoked by game-ci/unity-builder as:
    ///   OrbitalSimulator.Editor.BuildScript.BuildWindows64
    ///   OrbitalSimulator.Editor.BuildScript.BuildLinux64
    /// </summary>
    public static class BuildScript
    {
        private const string LaunchScenePath = "Assets/_Project/Scenes/LaunchScene.unity";

        [MenuItem("OrbitalSimulator/Build/Windows64 (CI)")]
        public static void BuildWindows64()
        {
            BuildPlayerInternal(
                platformLabel: "Windows",
                target: BuildTarget.StandaloneWindows64,
                outputDirectory: "build/StandaloneWindows64",
                executableName: "OrbitalSimulator.exe",
                // CI-образ windows-mono: backend задаём явно, а не полагаемся
                // на умолчание в настройках проекта.
                backend: ScriptingImplementation.Mono2x);
        }

        [MenuItem("OrbitalSimulator/Build/Linux64 (CI)")]
        public static void BuildLinux64()
        {
            // Для Unity 6.7 образа linux-mono не опубликовано, есть только
            // linux-il2cpp: Linux собираем через IL2CPP. Backend меняется
            // только на время этого билда в CI-контейнере.
            BuildPlayerInternal(
                platformLabel: "Linux",
                target: BuildTarget.StandaloneLinux64,
                outputDirectory: "build/StandaloneLinux64",
                executableName: "OrbitalSimulator",
                backend: ScriptingImplementation.IL2CPP);
        }

        private static void BuildPlayerInternal(
            string platformLabel,
            BuildTarget target,
            string outputDirectory,
            string executableName,
            ScriptingImplementation backend)
        {
            try
            {
                BuildPlayerInternalCore(platformLabel, target, outputDirectory, executableName, backend);
                // GameCI v6 also recognizes this marker. It is harmless with
                // earlier builder versions and makes the success unambiguous.
                Debug.Log("Build succeeded!");
            }
            catch (Exception exception)
            {
                Debug.LogError($"[BuildScript] {platformLabel} build failed: {exception}");
                // A custom GameCI buildMethod must explicitly return a
                // non-zero editor exit code when it fails. Throwing alone can
                // otherwise allow Unity to exit with code zero.
                EditorApplication.Exit(1);
                throw;
            }
        }

        // Smoke-материалы деталей в рантайме берут Shader.Find("Standard").
        // Шейдер, не используемый ни одним материалом сцены, Unity вырезает
        // из плеера стриппингом (без этого детали рендерятся малиновым
        // missing shader) — поэтому Standard включается всегда. В Unity 6
        // свойства alwaysIncludedShaders у GraphicsSettings нет: правим
        // сериализованное свойство m_AlwaysIncludedShaders актива настроек.
        private static void EnsureStandardShaderIncluded()
        {
            // Аудит Ф10: в рантайме Shader.Find используются не только
            // Standard (все процедурные материалы), но и Sprites/Default
            // (фолбэки MaterialLibrary/TerrainView/TrajectoryRenderer),
            // Unlit/Texture и Unlit/Color (PlanetVisuals/RocketGameplay).
            // Без Always Included стриппер билда может их выкинуть.
            string[] shaderNames = { "Standard", "Sprites/Default", "Unlit/Texture", "Unlit/Color" };

            try
            {
                UnityEngine.Object graphicsSettings =
                    UnityEngine.Rendering.GraphicsSettings.GetGraphicsSettings();
                if (graphicsSettings == null) return;

                var serialized = new SerializedObject(graphicsSettings);
                SerializedProperty shaders = serialized.FindProperty("m_AlwaysIncludedShaders");
                if (shaders == null || !shaders.isArray) return;

                foreach (string shaderName in shaderNames)
                {
                    Shader shader = Shader.Find(shaderName);
                    if (shader == null) continue;
                    bool present = false;
                    for (int i = 0; i < shaders.arraySize; i++)
                    {
                        if (shaders.GetArrayElementAtIndex(i).objectReferenceValue == shader)
                        {
                            present = true;
                            break;
                        }
                    }
                    if (present) continue;
                    int index = shaders.arraySize;
                    shaders.InsertArrayElementAtIndex(index);
                    shaders.GetArrayElementAtIndex(index).objectReferenceValue = shader;
                }
                serialized.ApplyModifiedProperties();
            }
            catch (Exception exception)
            {
                // Не валим сборку: в рантайме есть fallback на Sprites/Default.
                Debug.LogWarning(
                    $"[BuildScript] Не удалось добавить шейдеры в Always Included Shaders: {exception.Message}");
            }
        }

        private static void BuildPlayerInternalCore(
            string platformLabel,
            BuildTarget target,
            string outputDirectory,
            string executableName,
            ScriptingImplementation backend)
        {
            PlayerSettings.SetScriptingBackend(BuildTargetGroup.Standalone, backend);
            EnsureStandardShaderIncluded();

            EnsureLaunchScene();
            EnsureSceneInBuildSettings();
            EnsureShadowVariantSeed();

            string outputPath = Path.Combine(outputDirectory, executableName);
            Directory.CreateDirectory(outputDirectory);

            var options = new BuildPlayerOptions
            {
                scenes = GetEnabledScenes(),
                locationPathName = outputPath,
                target = target,
                options = BuildOptions.None,
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            if (report == null)
                throw new InvalidOperationException("Unity returned no build report.");

            BuildSummary summary = report.summary;
            if (summary.result != BuildResult.Succeeded)
            {
                throw new Exception(
                    $"{platformLabel} build failed: result={summary.result}, errors={summary.totalErrors}, " +
                    $"warnings={summary.totalWarnings}, output={outputPath}");
            }

            // Linux-игрок Unity может назвать OrbitalSimulator.x86_64 —
            // принимаем любой из двух вариантов имени.
            string producedPath = null;
            foreach (string candidate in new[] { outputPath, outputPath + ".x86_64" })
            {
                if (File.Exists(candidate))
                {
                    producedPath = candidate;
                    break;
                }
            }
            if (producedPath == null)
                throw new FileNotFoundException($"The {platformLabel} player was not produced.", outputPath);

            Debug.Log($"[BuildScript] {platformLabel} build succeeded: {producedPath} " +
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
        // Все материалы игры создаются в рантайме через Shader.Find("Standard").
        // Сборщик при этом вырезает стриппингом вариант приёма теней
        // (SHADOWS_SCREEN): в сцене нет ни одного материала Standard, а
        // alwaysIncludedShaders сохраняет лишь базовый вариант — в плеере
        // объекты не принимают тени. Seed-объект с материалом Standard
        // в сцене заставляет сборщик включить теневые варианты; сам объект
        // спрятан на 5 км под поверхностью (внутри планеты не виден).
        private static void EnsureShadowVariantSeed()
        {
            const string seedName = "ShadowVariantSeed";
            const string seedMaterialPath = "Assets/_Project/ShadowSeed.mat";

            try
            {
                Scene scene = EditorSceneManager.OpenScene(LaunchScenePath, OpenSceneMode.Single);
                foreach (GameObject rootObject in scene.GetRootGameObjects())
                {
                    if (rootObject.name == seedName) return;
                }

                Shader standard = Shader.Find("Standard");
                if (standard == null) return;

                Material material = AssetDatabase.LoadAssetAtPath<Material>(seedMaterialPath);
                if (material == null)
                {
                    material = new Material(standard);
                    AssetDatabase.CreateAsset(material, seedMaterialPath);
                }

                GameObject seed = GameObject.CreatePrimitive(PrimitiveType.Cube);
                seed.name = seedName;
                seed.transform.position = new Vector3(0f, -5000f, 0f);
                seed.GetComponent<MeshRenderer>().sharedMaterial = material;
                SceneManager.MoveGameObjectToScene(seed, scene);

                EditorSceneManager.SaveScene(scene);
                AssetDatabase.SaveAssets();
                Debug.Log("[BuildScript] Shadow variant seed added to launch scene.");
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"[BuildScript] Shadow variant seed failed: {exception.Message}");
            }
        }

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
