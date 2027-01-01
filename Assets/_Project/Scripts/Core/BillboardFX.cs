using System.Collections.Generic;
using UnityEngine;

namespace OrbitalSimulator.Core
{
    /// <summary>
    /// Процедурные мягкие спрайты и билборд-материалы для визуальных
    /// эффектов: облачная палуба, выхлоп двигателя, придонная пыль и
    /// свечение факелов.
    ///
    /// Текстуры генерируются один раз детерминированно (без внешних
    /// ассетов), рисуются шейдерами <c>OrbitalSimulator/BillboardSoft</c>
    /// и <c>OrbitalSimulator/BillboardGlow</c>, которые разворачивают квад
    /// лицом к камере в вершинном шейдере. За счёт этого объекты остаются
    /// статичными трансформами и не тратят CPU на разворот каждый кадр,
    /// а плавающий оригин продолжает работать как обычно.
    /// </summary>
    public static class BillboardFX
    {
        private const string SoftShaderName = "OrbitalSimulator/BillboardSoft";
        private const string GlowShaderName = "OrbitalSimulator/BillboardGlow";

        private static Texture2D puffTexture;
        private static Texture2D glowTexture;
        private static Mesh spriteQuad;
        private static Material smokeMaterial;
        private static Material cloudMaterial;
        private static Material wispMaterial;
        private static readonly Dictionary<Color, Material> glowMaterials =
            new Dictionary<Color, Material>();

        /// <summary>Квад ±0.5 с UV 0..1 для билборд-шейдеров.</summary>
        public static Mesh SpriteQuad()
        {
            if (spriteQuad != null) return spriteQuad;

            var vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3(0.5f, -0.5f, 0f),
                new Vector3(-0.5f, 0.5f, 0f),
                new Vector3(0.5f, 0.5f, 0f),
            };
            var uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f) };
            var triangles = new[] { 0, 2, 1, 1, 2, 3 };
            spriteQuad = new Mesh
            {
                name = "SpriteQuad",
                vertices = vertices,
                uv = uv,
                triangles = triangles,
            };
            spriteQuad.RecalculateBounds();
            return spriteQuad;
        }

        /// <summary>
        /// Мягкий «пух» (облако/дым): несколько наложенных гауссовых
        /// клякс внутри круглой огибающей, чуть темнее к низу спрайта.
        /// </summary>
        public static Texture2D PuffTexture()
        {
            if (puffTexture != null) return puffTexture;

            const int size = 128;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true);
            texture.wrapMode = TextureWrapMode.Clamp;

            var rng = new System.Random(20270102);
            const int blobCount = 9;
            var blobX = new float[blobCount];
            var blobY = new float[blobCount];
            var blobR = new float[blobCount];
            var blobA = new float[blobCount];
            for (int b = 0; b < blobCount; b++)
            {
                blobX[b] = 0.36f + (float)rng.NextDouble() * 0.28f - 0.5f;
                blobY[b] = 0.36f + (float)rng.NextDouble() * 0.28f - 0.5f;
                blobR[b] = 0.13f + (float)rng.NextDouble() * 0.17f;
                blobA[b] = 0.38f + (float)rng.NextDouble() * 0.32f;
            }

            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size - 0.5f;
                    float v = (y + 0.5f) / size - 0.5f;
                    float a = 0f;
                    for (int b = 0; b < blobCount; b++)
                    {
                        float dx = u - blobX[b];
                        float dy = v - blobY[b];
                        a += blobA[b] * Mathf.Exp(-(dx * dx + dy * dy) / (blobR[b] * blobR[b]) * 2.2f);
                    }

                    // Круглая огибающая: к краям спрайта альфа гаснет.
                    float edge = Mathf.Clamp01((0.48f - Mathf.Sqrt(u * u + v * v)) / 0.16f);
                    a = Mathf.Clamp01(a) * Mathf.SmoothStep(0f, 1f, edge);

                    // Нижняя часть облака слегка темнее (теневая кромка).
                    float shade = 0.80f + 0.20f * Mathf.Clamp01(v + 0.5f);
                    pixels[y * size + x] = new Color(shade, shade, shade * 1.02f, a);
                }
            }

            texture.SetPixels(pixels);
            texture.Apply(true, true);
            puffTexture = texture;
            return puffTexture;
        }

        /// <summary>
        /// Радиальное свечение (факел): яркое ядро + широкое слабое гало.
        /// </summary>
        public static Texture2D GlowTexture()
        {
            if (glowTexture != null) return glowTexture;

            const int size = 128;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true);
            texture.wrapMode = TextureWrapMode.Clamp;

            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size - 0.5f;
                    float v = (y + 0.5f) / size - 0.5f;
                    float d2 = (u * u + v * v) * 4f;
                    float a = Mathf.Exp(-d2 * 6.5f) + Mathf.Exp(-d2 * 1.8f) * 0.30f;
                    pixels[y * size + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(a));
                }
            }

            texture.SetPixels(pixels);
            texture.Apply(true, true);
            glowTexture = texture;
            return glowTexture;
        }

        private static Material SoftMaterial(string name, Color tint, float alpha)
        {
            Shader shader = Shader.Find(SoftShaderName);
            if (shader == null) shader = Shader.Find("Sprites/Default");
            var material = shader != null
                ? new Material(shader)
                : new Material(Shader.Find("Hidden/InternalErrorShader"));
            material.name = name;
            material.mainTexture = PuffTexture();
            material.SetColor("_Tint", tint);
            material.SetFloat("_Alpha", alpha);
            return material;
        }

        /// <summary>Дым выхлопа: тёплый светло-серый, полупрозрачный.</summary>
        public static Material SmokeMaterial()
        {
            if (smokeMaterial == null)
                smokeMaterial = SoftMaterial(
                    "ROS_FX_Smoke", new Color(0.93f, 0.91f, 0.89f, 1f), 0.52f);
            return smokeMaterial;
        }

        /// <summary>Кумулюс облачной палубы: белый, плотный.</summary>
        public static Material CloudMaterial()
        {
            if (cloudMaterial == null)
                cloudMaterial = SoftMaterial(
                    "ROS_FX_Cloud", new Color(1f, 0.99f, 0.97f, 1f), 0.85f);
            return cloudMaterial;
        }

        /// <summary>Высокие перистые «вискеры»: белёсые, едва заметные.</summary>
        public static Material WispMaterial()
        {
            if (wispMaterial == null)
                wispMaterial = SoftMaterial(
                    "ROS_FX_Wisp", new Color(1f, 1f, 1f, 1f), 0.38f);
            return wispMaterial;
        }

        /// <summary>Аддитивное свечение факела (кэш по цвету).</summary>
        public static Material GlowMaterial(Color color)
        {
            if (glowMaterials.TryGetValue(color, out Material material))
                return material;

            Shader shader = Shader.Find(GlowShaderName);
            if (shader == null) shader = Shader.Find("Sprites/Default");
            material = shader != null
                ? new Material(shader)
                : new Material(Shader.Find("Hidden/InternalErrorShader"));
            material.name = "ROS_FX_Glow";
            material.mainTexture = GlowTexture();
            material.SetColor("_GlowColor", color);
            glowMaterials[color] = material;
            return material;
        }
    }
}
