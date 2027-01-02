using System;
using UnityEngine;

namespace OrbitalSimulator.Core
{
    /// <summary>
    /// Визуальные планеты, атмосферные оболочки и небо.
    ///
    /// Тела строятся в истинном масштабе (радиусы в метрах совпадают с
    /// физикой <see cref="FlightEnvironment"/>), но позиционируются через
    /// <see cref="FloatingOrigin.WorldToLocalFloat"/> каждый кадр, поэтому
    /// плавающий оригин не ломает их положение, а джиттер float32 на
    /// масштабе планеты (доли метра) невидим. Тело в центре физики — то,
    /// чьё окружение передано в <see cref="Initialize"/> (Земля в игре);
    /// Луна и Марс — статичные далёкие визуальные объекты в тех же
    /// физических координатах (их относительное движение не моделируется).
    ///
    /// Атмосферная оболочка — инвертированная сфера с Fresnel-шейдером
    /// (<c>Resources/Shaders/Atmosphere</c>), её верхняя граница совпадает
    /// с <see cref="FlightEnvironment.AtmosphereCutoffAltitude"/>.
    /// Небо — процедурный скайбокс (<c>Resources/Shaders/Sky</c>): у
    /// поверхности дневной градиент и солнце, с высотой плавно переходит
    /// в звёздное поле. Ближняя/дальняя плоскости камеры подстраиваются
    /// под высоту, иначе планету в истинном масштабе не отрендерить.
    /// </summary>
    public sealed class PlanetVisuals : MonoBehaviour
    {
        private const string EarthTextureResource = "Textures/planet_earth";
        private const string EarthGlossTextureResource = "Textures/planet_earth_gloss";
        private const string CloudTextureResource = "Textures/planet_clouds";
        private const string MoonTextureResource = "Textures/planet_moon";
        private const string MarsTextureResource = "Textures/planet_mars";
        private const string StarTextureResource = "Textures/sky_stars";

        // Глобальная облачная оболочка Земли: отдельная сфера над поверхностью
        // с альфа-текстурой, вращается чуть быстрее планеты. Вместе с
        // билборд-кумулюсами облачной палубы даёт «погодный» слой и с
        // орбиты, и с подъёма.
        private const double CloudSphereAltitude = 6500.0;
        private const float CloudSphereSpinFactor = 1.12f;
        private const string AtmosphereShaderResource = "Shaders/Atmosphere";
        private const string SkyShaderResource = "Shaders/Sky";

        /// <summary>Далёкая плоскость: покрывает самое дальнее тело (Марс).</summary>
        public const double FarClipDistance = 3.5e9;

        // Статичные физические центры тел (метры, double-precision кадр).
        private static readonly DoubleVector3 MoonCenterPhysics =
            new DoubleVector3(384_400_000.0, 0.0, 0.0);
        private static readonly DoubleVector3 MarsCenterPhysics =
            new DoubleVector3(-9.0e8, 2.5e8, -1.8e9);
        private const double MoonRadius = 1_737_400.0;
        private const double MoonRotationRate = 2.6616994e-6;
        private const double MarsRadius = 3_389_500.0;
        private const double MarsRotationRate = 7.0882181e-5;
        private const double MarsAtmosphereAltitude = 125_000.0;

        private sealed class BodyVisual
        {
            public Transform Root;
            public DoubleVector3 CenterPhysics;
            public double RotationRate;
            public Material AtmosphereMaterial;
            public Transform Clouds;
        }

        private readonly System.Collections.Generic.List<BodyVisual> bodies =
            new System.Collections.Generic.List<BodyVisual>();

        private FlightEnvironment environment;
        private OrbitalGame orbitalGame;
        private RocketGameplay gameplay;
        private Material skyMaterial;
        private Material originalSkybox;
        private Light sunLight;
        private bool initialized;

        // Облачная палуба вокруг стартового комплекса: кластеры кумулюсов
        // на ~2,4 км (плюс редкие перистые «вискеры» выше). Центр — точка
        // старта на полюсе +Y физического кадра, вращение Земли её не
        // смещает, поэтому палуба статична относительно плоскости старта
        // и регистрируется в FloatingOrigin как обычный объект.
        private const double CloudDeckAltitude = 2400.0;
        private Transform cloudDeck;

        /// <summary>
        /// Создаёт визуалы тел для окружения <paramref name="flightEnvironment"/>
        /// (тело в центре физики) плюс Луну и Марс как далёкие объекты.
        /// </summary>
        public void Initialize(FlightEnvironment flightEnvironment,
            OrbitalGame game, RocketGameplay rocketGameplay)
        {
            environment = flightEnvironment;
            orbitalGame = game;
            gameplay = rocketGameplay;

            // Сфера 384×256: с высоты подъёма силуэт горизонта планеты и
            // лимб атмосферы должны быть гладкими (64 сегмента давали
            // рваный «пилой» край облачного слоя на скриншотах).
            Mesh sphereMesh = CreateSphereMesh(384, 256);

            bodies.Add(CreateBody(
                "Earth", EarthTextureResource, DoubleVector3.Zero,
                environment.Radius, environment.RotationRate,
                sphereMesh,
                new Color(0.32f, 0.52f, 1.0f), atmospherePower: 2.7f,
                atmosphereIntensity: 1.25f,
                atmosphereAltitude: environment.AtmosphereCutoffAltitude,
                glossResource: EarthGlossTextureResource,
                withClouds: true));

            bodies.Add(CreateBody(
                "Moon", MoonTextureResource, MoonCenterPhysics,
                MoonRadius, MoonRotationRate, sphereMesh,
                Color.black, atmospherePower: 4.0f, atmosphereIntensity: 0.0f,
                atmosphereAltitude: 0.0));

            bodies.Add(CreateBody(
                "Mars", MarsTextureResource, MarsCenterPhysics,
                MarsRadius, MarsRotationRate, sphereMesh,
                new Color(0.80f, 0.50f, 0.30f), atmospherePower: 3.2f,
                atmosphereIntensity: 0.5f,
                atmosphereAltitude: MarsAtmosphereAltitude));

            SetupSkybox();
            ConfigureCameraPlanes();
            initialized = true;
        }

        private BodyVisual CreateBody(string name, string textureResource,
            DoubleVector3 centerPhysics, double radius, double rotationRate,
            Mesh sphereMesh, Color atmosphereColor, float atmospherePower,
            float atmosphereIntensity, double atmosphereAltitude,
            string glossResource = null, bool withClouds = false)
        {
            var root = new GameObject(name);
            root.transform.SetParent(transform, false);

            var surface = new GameObject("Surface");
            surface.transform.SetParent(root.transform, false);
            // Меш — единичная сфера радиуса 1: масштаб равен радиусу, не диаметру.
            surface.transform.localScale = Vector3.one * (float)radius;
            var surfaceRenderer = surface.AddComponent<MeshFilter>();
            surfaceRenderer.sharedMesh = sphereMesh;
            var surfaceMeshRenderer = surface.AddComponent<MeshRenderer>();
            surfaceMeshRenderer.material = CreateSurfaceMaterial(
                textureResource, glossResource);
            surfaceMeshRenderer.shadowCastingMode =
                UnityEngine.Rendering.ShadowCastingMode.Off;
            surfaceMeshRenderer.receiveShadows = false;

            Transform clouds = null;
            if (withClouds)
            {
                Texture2D cloudTexture = Resources.Load<Texture2D>(CloudTextureResource);
                if (cloudTexture != null)
                {
                    var cloudShell = new GameObject("Clouds");
                    cloudShell.transform.SetParent(root.transform, false);
                    cloudShell.transform.localScale =
                        Vector3.one * (float)(radius + CloudSphereAltitude);
                    var cloudFilter = cloudShell.AddComponent<MeshFilter>();
                    cloudFilter.sharedMesh = sphereMesh;
                    var cloudRenderer = cloudShell.AddComponent<MeshRenderer>();
                    var cloudMaterial = new Material(Shader.Find("Standard"));
                    cloudMaterial.SetInt("_SrcBlend",
                        (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                    cloudMaterial.SetInt("_DstBlend",
                        (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                    cloudMaterial.SetInt("_ZWrite", 0);
                    cloudMaterial.SetInt("_Cull", 0); // видны и изнутри оболочки
                    cloudMaterial.EnableKeyword("_ALPHABLEND_ON");
                    cloudMaterial.mainTexture = cloudTexture;
                    if (cloudMaterial.HasProperty("_Smoothness"))
                        cloudMaterial.SetFloat("_Smoothness", 0f);
                    if (cloudMaterial.HasProperty("_Metallic"))
                        cloudMaterial.SetFloat("_Metallic", 0f);
                    cloudMaterial.renderQueue = 2995;
                    cloudRenderer.material = cloudMaterial;
                    cloudRenderer.shadowCastingMode =
                        UnityEngine.Rendering.ShadowCastingMode.Off;
                    cloudRenderer.receiveShadows = false;
                    clouds = cloudShell.transform;
                }
                else
                {
                    Debug.LogWarning(
                        "PlanetVisuals: текстура облаков не найдена, оболочка пропущена.");
                }
            }

            Material atmosphereMaterial = null;
            if (atmosphereAltitude > 0.0 && atmosphereIntensity > 0.0f)
            {
                Shader atmosphereShader =
                    Resources.Load<Shader>(AtmosphereShaderResource);
                if (atmosphereShader != null)
                {
                    atmosphereMaterial = new Material(atmosphereShader);
                    atmosphereMaterial.SetColor("_AtmoColor", atmosphereColor);
                    atmosphereMaterial.SetFloat("_Power", atmospherePower);
                    atmosphereMaterial.SetFloat("_Intensity", atmosphereIntensity);
                    // Фрагменты оболочки рядом с камерой (пол «под ногами»
                    // при подъёме, стенка над головой на орбите) гасим по
                    // дистанции: на скользящих углах Fresnel выжигал
                    // белую полосу в кадре ascent.
                    atmosphereMaterial.SetFloat("_FadeStart", 60000f);
                    atmosphereMaterial.SetFloat("_FadeEnd", 240000f);

                    var shell = new GameObject("Atmosphere");
                    shell.transform.SetParent(root.transform, false);
                    double shellRadius = radius + atmosphereAltitude;
                    shell.transform.localScale =
                        Vector3.one * (float)shellRadius;
                    var shellFilter = shell.AddComponent<MeshFilter>();
                    shellFilter.sharedMesh = sphereMesh;
                    var shellRenderer = shell.AddComponent<MeshRenderer>();
                    shellRenderer.material = atmosphereMaterial;
                    shellRenderer.shadowCastingMode =
                        UnityEngine.Rendering.ShadowCastingMode.Off;
                    shellRenderer.receiveShadows = false;
                }
                else
                {
                    Debug.LogWarning(
                        "PlanetVisuals: шейдер атмосферы не найден, оболочка пропущена.");
                }
            }

            return new BodyVisual
            {
                Root = root.transform,
                CenterPhysics = centerPhysics,
                RotationRate = rotationRate,
                AtmosphereMaterial = atmosphereMaterial,
                Clouds = clouds,
            };
        }

        private static Material CreateSurfaceMaterial(string textureResource,
            string glossResource = null)
        {
            Shader shader = Shader.Find("Standard");
            if (shader == null) shader = Shader.Find("Unlit/Texture");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            var material = new Material(shader);

            Texture2D texture = Resources.Load<Texture2D>(textureResource);
            if (texture != null)
            {
                texture.wrapMode = TextureWrapMode.Repeat;
                material.mainTexture = texture;
            }
            else
            {
                Debug.LogWarning(
                    $"PlanetVisuals: текстура {textureResource} не найдена.");
            }

            if (material.HasProperty("_Smoothness"))
                material.SetFloat("_Smoothness", 0.0f);
            if (material.HasProperty("_Metallic"))
                material.SetFloat("_Metallic", 0.0f);

            // Карта гладкости (океан глянцевый, суша матовая): солнечный
            // блик на воде с орбиты — главный «оживляющий» эффект планеты.
            if (!string.IsNullOrEmpty(glossResource))
            {
                Texture2D gloss = Resources.Load<Texture2D>(glossResource);
                if (gloss != null && material.HasProperty("_MetallicGlossMap"))
                {
                    material.SetTexture("_MetallicGlossMap", gloss);
                    material.EnableKeyword("_METALLICGLOSSMAP");
                    material.SetFloat("_Smoothness", 1.0f);
                }
            }
            return material;
        }

        private void SetupSkybox()
        {
            Shader skyShader = Resources.Load<Shader>(SkyShaderResource);
            Texture2D starTexture = Resources.Load<Texture2D>(StarTextureResource);
            if (skyShader == null || starTexture == null)
            {
                Debug.LogWarning(
                    "PlanetVisuals: не найдены шейдер неба или текстура звёзд; скайбокс сцены сохранён.");
                return;
            }

            starTexture.wrapMode = TextureWrapMode.Repeat;
            originalSkybox = RenderSettings.skybox;
            skyMaterial = new Material(skyShader);
            skyMaterial.SetTexture("_StarTex", starTexture);
            RenderSettings.skybox = skyMaterial;
        }

        private void ConfigureCameraPlanes()
        {
            Camera camera = orbitalGame != null ? orbitalGame.FollowCamera : null;
            if (camera == null) return;
            camera.farClipPlane = (float)FarClipDistance;
        }

        private void Update()
        {
            if (!initialized || orbitalGame == null || gameplay == null ||
                !gameplay.IsInitialized)
                return;

            DoubleVector3 rocketPosition = gameplay.RocketPosition;
            FloatingOrigin origin = orbitalGame.OriginController;
            if (origin == null) return;

            EnsureCloudDeck();

            double simSeconds = orbitalGame.WarpController != null
                ? orbitalGame.WarpController.FrameSimulationSeconds(
                    Time.unscaledDeltaTime)
                : Math.Min(Time.unscaledDeltaTime, 0.1);

            Vector3 sunDirection = GetSunDirection();

            foreach (BodyVisual body in bodies)
            {
                body.Root.position = origin.WorldToLocalFloat(body.CenterPhysics);
                if (body.RotationRate != 0.0 && simSeconds > 0.0)
                {
                    float degrees = (float)(body.RotationRate * simSeconds *
                        (180.0 / Math.PI));
                    body.Root.Rotate(Vector3.up, degrees, Space.World);
                    if (body.Clouds != null)
                        body.Clouds.Rotate(
                            Vector3.up, degrees * CloudSphereSpinFactor,
                            Space.World);
                }

                if (body.AtmosphereMaterial != null)
                {
                    body.AtmosphereMaterial.SetVector(
                        "_SunDirection",
                        new Vector4(sunDirection.x, sunDirection.y,
                            sunDirection.z, 0.0f));
                    // Вверх из центра планеты на камеру: шейдер атмосферы
                    // гасит «потолок» над камерой (голубая стена на орбите),
                    // оставляя лимб светиться.
                    Vector3 cameraUp = Vector3.up;
                    Camera updateCamera = orbitalGame.FollowCamera;
                    if (updateCamera != null && body.Root != null)
                    {
                        Vector3 delta = updateCamera.transform.position -
                            body.Root.position;
                        if (delta.sqrMagnitude > 1f) cameraUp = delta.normalized;
                    }
                    body.AtmosphereMaterial.SetVector(
                        "_CameraUp",
                        new Vector4(cameraUp.x, cameraUp.y, cameraUp.z, 0.0f));
                }
            }

            double altitude = Math.Max(0.0, environment.Altitude(rocketPosition));

            if (skyMaterial != null)
            {
                skyMaterial.SetVector("_SunDirection",
                    new Vector4(sunDirection.x, sunDirection.y, sunDirection.z, 0.0f));
                skyMaterial.SetFloat("_SpaceMix",
                    (float)SpaceMixForAltitude(altitude));
            }

            Camera camera = orbitalGame.FollowCamera;
            if (camera != null)
            {
                camera.nearClipPlane = (float)ComputeNearPlane(altitude);
                // Far у поверхности уменьшаем: при постоянном 3.5e9 м карты
                // теней теряют точность глубины (весь диапазон уходит на
                // межпланетные дистанции). С высотой far растёт и к ~1000 км
                // перекрывает Луну (384 млн м) и Марс.
                float far = (float)Math.Min(FarClipDistance,
                    Math.Max(2.0e4, altitude * 400.0));
                if (Math.Abs(camera.farClipPlane - far) > 1f)
                    camera.farClipPlane = far;
            }
        }

        private void EnsureCloudDeck()
        {
            if (cloudDeck != null || orbitalGame == null) return;
            FloatingOrigin origin = orbitalGame.OriginController;
            if (origin == null) return;

            cloudDeck = new GameObject("CloudDeck").transform;
            cloudDeck.SetParent(transform, false);
            cloudDeck.position = origin.WorldToLocalFloat(
                new DoubleVector3(0.0, environment.Radius + CloudDeckAltitude, 0.0));
            origin.Register(cloudDeck);

            Mesh quad = BillboardFX.SpriteQuad();
            Material cloudMaterial = BillboardFX.CloudMaterial();
            Material wispMaterial = BillboardFX.WispMaterial();

            var rng = new System.Random(20270102);
            // Кластеры кумулюсов: 26 «шапок» по 7–10 пухов в пределах
            // 26 км от старта, высота кванта ±160 м вокруг палубы.
            for (int cluster = 0; cluster < 26; cluster++)
            {
                double angle = rng.NextDouble() * Math.PI * 2.0;
                double radius = Math.Sqrt(rng.NextDouble()) * 26000.0;
                float centerX = (float)(Math.Cos(angle) * radius);
                float centerZ = (float)(Math.Sin(angle) * radius);
                int puffs = 7 + rng.Next(4);
                for (int p = 0; p < puffs; p++)
                {
                    double spreadAngle = rng.NextDouble() * Math.PI * 2.0;
                    double spread = Math.Abs(Gaussian(rng)) * 1900.0;
                    float size = 620f + (float)rng.NextDouble() * 1500f;
                    AddCloudPuff(quad, cloudMaterial, new Vector3(
                        centerX + (float)(Math.Cos(spreadAngle) * spread),
                        (float)(Gaussian(rng) * 160.0),
                        centerZ + (float)(Math.Sin(spreadAngle) * spread)),
                        new Vector2(size, size * 0.62f));
                }
            }

            // Перистые «вискеры» на ~1,7 км выше палубы: огромные и почти
            // прозрачные, дают слоистость неба с земли и с подъёма.
            for (int wisp = 0; wisp < 10; wisp++)
            {
                double angle = rng.NextDouble() * Math.PI * 2.0;
                double radius = Math.Sqrt(rng.NextDouble()) * 30000.0;
                float size = 3200f + (float)rng.NextDouble() * 2000f;
                AddCloudPuff(quad, wispMaterial, new Vector3(
                    (float)(Math.Cos(angle) * radius),
                    1700f + (float)rng.NextDouble() * 300f,
                    (float)(Math.Sin(angle) * radius)),
                    new Vector2(size, size * 0.30f));
            }
        }

        private void AddCloudPuff(Mesh quad, Material material,
            Vector3 localPosition, Vector2 size)
        {
            var puff = new GameObject("CloudPuff");
            puff.transform.SetParent(cloudDeck, false);
            puff.transform.localPosition = localPosition;
            puff.transform.localScale = new Vector3(size.x, size.y, 1f);
            var filter = puff.AddComponent<MeshFilter>();
            filter.sharedMesh = quad;
            var renderer = puff.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        private static double Gaussian(System.Random rng)
        {
            double u1 = 1.0 - rng.NextDouble();
            double u2 = rng.NextDouble();
            return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Sin(2.0 * Math.PI * u2);
        }

        private Vector3 GetSunDirection()
        {
            if (sunLight == null)
            {
                Light[] lights = FindObjectsOfType<Light>();
                foreach (Light candidate in lights)
                {
                    if (candidate.type == LightType.Directional)
                    {
                        sunLight = candidate;
                        break;
                    }
                }
            }

            // DirectionalLight светит вдоль transform.forward:
            // направление НА солнце — наоборот.
            return sunLight != null ? -sunLight.transform.forward : Vector3.up;
        }

        private void OnDestroy()
        {
            if (skyMaterial != null && RenderSettings.skybox == skyMaterial)
                RenderSettings.skybox = originalSkybox;
        }

        /// <summary>
        /// Ближняя плоскость камеры под высоту над поверхностью: у
        /// поверхности нужна точность для ракеты рядом, в космосе —
        /// глубина до планеты и обратно.
        /// </summary>
        public static double ComputeNearPlane(double altitude)
        {
            // Потолок 2 м обязателен: interior-камера смотрит на детали
            // с ~7 м, exterior — с ~36 м; ближняя плоскость выше этого
            // срезала бы саму ракету на высоте.
            // Коэффициент 0.002 (был 0.0002): на ~1 км высоты near-plane
            // обязан быть ~2 м, иначе разрешение глубины на дистанции
            // террейна (~2 км) грубее метра — и меш террейна мерцает
            // со сферой планеты треугольниками (осколки Этапа A).
            double value = altitude * 0.002;
            if (value < 0.25) return 0.25;
            if (value > 2.0) return 2.0;
            return value;
        }

        /// <summary>Доля «космоса» в небе: 0 у поверхности, 1 выше ~120 км.</summary>
        public static double SpaceMixForAltitude(double altitude)
        {
            double t = (altitude - 8_000.0) / 112_000.0;
            if (t <= 0.0) return 0.0;
            if (t >= 1.0) return 1.0;
            return t * t * (3.0 - 2.0 * t);
        }

        /// <summary>
        /// Единичная UV-сфера (радиус 1) с дублированным швом по долготе:
        /// текстуры equirectangular тайлятся по X без шва. Полюса на ±Y,
        /// v=1 на северном полюсе — как в генерируемых текстурах.
        /// </summary>
        public static Mesh CreateSphereMesh(int segments, int rings)
        {
            if (segments < 3) throw new ArgumentOutOfRangeException(nameof(segments));
            if (rings < 2) throw new ArgumentOutOfRangeException(nameof(rings));

            int columns = segments + 1;
            int rows = rings + 1;
            var vertices = new Vector3[columns * rows];
            var normals = new Vector3[columns * rows];
            var uvs = new Vector2[columns * rows];

            for (int row = 0; row < rows; row++)
            {
                double phi = Math.PI * row / rings; // 0 на северном полюсе
                double sinPhi = Math.Sin(phi);
                double cosPhi = Math.Cos(phi);
                for (int col = 0; col < columns; col++)
                {
                    double theta = 2.0 * Math.PI * col / segments;
                    var direction = new Vector3(
                        (float)(sinPhi * Math.Cos(theta)),
                        (float)cosPhi,
                        (float)(sinPhi * Math.Sin(theta)));
                    int index = row * columns + col;
                    vertices[index] = direction;
                    normals[index] = direction;
                    uvs[index] = new Vector2((float)col / segments,
                        1.0f - (float)row / rings);
                }
            }

            int quadCount = segments * rings;
            var triangles = new int[quadCount * 6];
            int t = 0;
            for (int row = 0; row < rings; row++)
            {
                for (int col = 0; col < segments; col++)
                {
                    int a = row * columns + col;
                    int b = a + 1;
                    int c = a + columns;
                    int d = c + 1;
                    triangles[t++] = a;
                    triangles[t++] = c;
                    triangles[t++] = b;
                    triangles[t++] = b;
                    triangles[t++] = c;
                    triangles[t++] = d;
                }
            }

            var mesh = new Mesh
            {
                name = "PlanetSphere",
                vertices = vertices,
                normals = normals,
                uv = uvs,
                triangles = triangles,
            };
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
