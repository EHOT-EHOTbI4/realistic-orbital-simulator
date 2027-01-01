using System;
using System.Collections.Generic;
using UnityEngine;

namespace OrbitalSimulator.Core
{
    /// <summary>Наборы PBR-материалов (Built-in RP, Standard shader).</summary>
    public enum MaterialKind
    {
        PaintedWhite,
        PaintedGrey,
        Concrete,
        Asphalt,
        DarkMetal,
        RustMetal,
        Hazard,
        SignalOrange,
        HeatMetal,
        GlassDark,
    }

    /// <summary>
    /// Единая библиотека материалов: карты генерируются
    /// <c>Tools/generate_materials.py</c> (albedo / normal / metallicGloss,
    /// где R — металличность, A — гладкость). Материалы кэшируются;
    /// варианты с оттенком создаются через <see cref="GetTinted"/>.
    /// Fallback при отсутствии шейдера/текстур — плоский Standard-цвет,
    /// чтобы визуал никогда не ломал игровой процесс.
    /// </summary>
    public static class MaterialLibrary
    {
        private static readonly Dictionary<string, Material> cache =
            new Dictionary<string, Material>();

        private static readonly Dictionary<MaterialKind, string> prefixes =
            new Dictionary<MaterialKind, string>
            {
                { MaterialKind.PaintedWhite, "mat_painted_white" },
                { MaterialKind.PaintedGrey, "mat_painted_grey" },
                { MaterialKind.Concrete, "mat_concrete" },
                { MaterialKind.Asphalt, "mat_asphalt" },
                { MaterialKind.DarkMetal, "mat_dark_metal" },
                { MaterialKind.RustMetal, "mat_rust_metal" },
                { MaterialKind.Hazard, "mat_hazard" },
                { MaterialKind.SignalOrange, "mat_signal_orange" },
                { MaterialKind.HeatMetal, "mat_heat_metal" },
                { MaterialKind.GlassDark, "mat_glass_dark" },
            };

        // Скалярные metallic/glossiness по видам: те же значения, что лежат
        // в metallicGloss-картах генератора. Нужны, если карта по какой-то
        // причине не применилась: скаляр 1.0 без карты дал бы чёрный металл.
        private static readonly Dictionary<MaterialKind, Vector2> scalars =
            new Dictionary<MaterialKind, Vector2>
            {
                { MaterialKind.PaintedWhite, new Vector2(0.08f, 0.52f) },
                { MaterialKind.PaintedGrey, new Vector2(0.25f, 0.42f) },
                { MaterialKind.Concrete, new Vector2(0.0f, 0.22f) },
                { MaterialKind.Asphalt, new Vector2(0.0f, 0.14f) },
                { MaterialKind.DarkMetal, new Vector2(0.88f, 0.45f) },
                { MaterialKind.RustMetal, new Vector2(0.40f, 0.30f) },
                { MaterialKind.Hazard, new Vector2(0.12f, 0.38f) },
                { MaterialKind.SignalOrange, new Vector2(0.05f, 0.48f) },
                { MaterialKind.HeatMetal, new Vector2(0.85f, 0.38f) },
                { MaterialKind.GlassDark, new Vector2(0.10f, 0.92f) },
            };

        public static Material Get(MaterialKind kind)
        {
            return GetTinted(kind, Color.white, 1f, string.Empty);
        }

        /// <summary>
        /// Материал с повторением карт <paramref name="textureScale"/> раз
        /// и тонировкой цветом (Standard умножает карту на _Color).
        /// </summary>
        public static Material GetTinted(MaterialKind kind, Color tint, float textureScale, string keySuffix)
        {
            string key = kind + "|" + keySuffix;
            if (cache.TryGetValue(key, out Material existing)) return existing;

            Shader shader = Shader.Find("Standard");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            Material material = shader != null
                ? new Material(shader)
                : new Material(Shader.Find("Hidden/InternalErrorShader"));

            string prefix = prefixes[kind];
            Texture2D albedo = LoadTexture(prefix + "_albedo");
            Texture2D normal = LoadTexture(prefix + "_normal");
            Texture2D gloss = LoadTexture(prefix + "_metallicgloss");

            if (material.HasProperty("_MainTex"))
            {
                material.mainTexture = albedo;
                material.mainTextureScale = new Vector2(textureScale, textureScale);
            }
            if (albedo != null && material.HasProperty("_Color")) material.color = tint;
            bool normalApplied = false;
            if (normal != null && normal.width > 1 && material.HasProperty("_BumpMap"))
            {
                material.SetTexture("_BumpMap", normal);
                material.SetTextureScale("_BumpMap", new Vector2(textureScale, textureScale));
                material.SetFloat("_BumpScale", 1.0f);
                material.EnableKeyword("_NORMALMAP");
                normalApplied = true;
            }

            // ВНИМАНИЕ: _MetallicGlossMap в плеере давал чёрную ракету при
            // живых текстурах (smoke Этапа A: gloss=True, но детали чёрные —
            // карта в рантайме читается не так, как в PNG). Пока используем
            // скалярные metallic/glossiness по видам; карты gloss лежат в
            // репозитории и вернутся с нормальными .meta в редакторе.
            bool glossApplied = false;
            if (scalars.TryGetValue(kind, out Vector2 scalar))
            {
                if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", scalar.x);
                if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", scalar.y);
            }

            material.name = "ROS_" + kind + keySuffix;
            string shaderName = shader != null ? shader.name : "null";
            Debug.Log($"[MatLib] {material.name}: shader={shaderName} " +
                      $"albedo={albedo != null} normal={normalApplied} " +
                      $"glossLoaded={gloss != null} glossApplied={glossApplied}");

            cache[key] = material;
            return material;
        }

        private static Texture2D LoadTexture(string name)
        {
            Texture2D texture = Resources.Load<Texture2D>("Textures/" + name);
            if (texture != null) texture.wrapMode = TextureWrapMode.Mirror;
            return texture;
        }
    }
}
