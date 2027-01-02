using UnityEngine;

namespace OrbitalSimulator.Core
{
    /// <summary>
    /// Лёгкий стек пост-обработки Built-in RP без внешних пакетов:
    /// ACES-тонмаппинг, bloom с мягким порогом, виньетка, контраст/сатурация
    /// и упрощённый edge-aware антиалиасинг. Четыре прохода собственного
    /// шейдера <c>Resources/Shaders/PostStack</c>, блум в половинном
    /// разрешении. Подключается к игровой камере из <see cref="OrbitalGame"/>;
    /// при отсутствии шейдера просто пропускает кадр без изменений.
    /// </summary>
    public sealed class PostStack : MonoBehaviour
    {
        private const string ShaderResource = "Shaders/PostStack";

        public float exposure = 1.06f;
        public float bloomIntensity = 0.55f;
        public float bloomThreshold = 0.8f;
        public float vignette = 0.34f;
        public float contrast = 1.05f;
        public float saturation = 1.08f;

        private Material material;

        private void EnsureMaterial()
        {
            if (material != null) return;
            Shader shader = Resources.Load<Shader>(ShaderResource);
            if (shader == null)
            {
                Debug.LogWarning(
                    "PostStack: шейдер пост-обработки не найден, кадр идёт без обработки.");
                enabled = false;
                return;
            }
            material = new Material(shader);
        }

        private void OnRenderImage(RenderTexture source, RenderTexture destination)
        {
            EnsureMaterial();
            if (material == null)
            {
                Graphics.Blit(source, destination);
                return;
            }

            // Защита от частично скомпилированного шейдера: если хоть
            // один проход не прошёл компиляцию в среде рендера, кадр
            // идёт без обработки вместо чёрного экрана.
            if (material.passCount < 4)
            {
                Debug.LogWarning(
                    $"PostStack: шейдер собрался с {material.passCount} проходами, обработка отключена.");
                enabled = false;
                Graphics.Blit(source, destination);
                return;
            }

            // Блум в половинном разрешении: bright pass -> 3 итерации
            // сепарабельного гауссова блюра с растущим радиусом.
            int w = Mathf.Max(2, source.width / 2);
            int h = Mathf.Max(2, source.height / 2);
            RenderTexture bloomA =
                RenderTexture.GetTemporary(w, h, 0, source.format);
            RenderTexture bloomB =
                RenderTexture.GetTemporary(w, h, 0, source.format);

            material.SetVector("_Texel", new Vector4(
                1f / source.width, 1f / source.height, 1f / w, 1f / h));
            material.SetFloat("_Threshold", bloomThreshold);

            Graphics.Blit(source, bloomA, material, 0);
            for (int i = 0; i < 3; i++)
            {
                material.SetFloat("_BlurScale", 1f + i * 1.6f);
                Graphics.Blit(bloomA, bloomB, material, 1);
                Graphics.Blit(bloomB, bloomA, material, 2);
            }

            material.SetTexture("_BloomTex", bloomA);
            material.SetFloat("_Exposure", exposure);
            material.SetFloat("_BloomIntensity", bloomIntensity);
            material.SetFloat("_Vignette", vignette);
            material.SetFloat("_Contrast", contrast);
            material.SetFloat("_Saturation", saturation);
            Graphics.Blit(source, destination, material, 3);

            RenderTexture.ReleaseTemporary(bloomA);
            RenderTexture.ReleaseTemporary(bloomB);
        }
    }
}
