using System;
using System.Collections.Generic;
using UnityEngine;

namespace OrbitalSimulator.Core
{
    /// <summary>Наборы PBR-материалов Этапа A (Built-in RP, Standard shader).</summary>
    public enum MaterialKind
    {
        PaintedWhite,
        PaintedGrey,
        Concrete,
        Asphalt,
        DarkMetal,
        RustMetal,
        Hazard,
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
            if (normal != null && material.HasProperty("_BumpMap"))
            {
                material.SetTexture("_BumpMap", normal);
                material.SetTextureScale("_BumpMap", new Vector2(textureScale, textureScale));
                material.SetFloat("_BumpScale", 1.0f);
                material.EnableKeyword("_NORMALMAP");
            }
            if (gloss != null && material.HasProperty("_MetallicGlossMap"))
            {
                material.SetTexture("_MetallicGlossMap", gloss);
                material.SetTextureScale("_MetallicGlossMap", new Vector2(textureScale, textureScale));
                material.SetFloat("_Metallic", 1.0f);
                material.SetFloat("_Glossiness", 1.0f);
            }
            material.name = "ROS_" + kind + keySuffix;

            cache[key] = material;
            return material;
        }

        private static Texture2D LoadTexture(string name)
        {
            Texture2D texture = Resources.Load<Texture2D>("Textures/" + name);
            if (texture != null) texture.wrapMode = TextureWrapMode.MirroredRepeat;
            return texture;
        }
    }
}
