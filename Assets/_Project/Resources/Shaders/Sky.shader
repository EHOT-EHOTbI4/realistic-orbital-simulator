Shader "OrbitalSimulator/Sky"
{
    Properties
    {
        _StarTex ("Starfield (equirect)", 2D) = "black" {}
        _SunDirection ("Sun Direction (world, to sun)", Vector) = (0, 1, 0, 0)
        _SpaceMix ("Space Mix (0=day sky, 1=space)", Range(0, 1)) = 0
        _ZenithColor ("Day Zenith", Color) = (0.20, 0.42, 0.85, 1)
        _HorizonColor ("Day Horizon", Color) = (0.76, 0.86, 0.96, 1)
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Background"
            "Queue" = "Background"
            "PreviewType" = "Skybox"
        }

        Pass
        {
            Name "Sky"
            Cull Off
            ZWrite Off
            ZTest LEqual

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "UnityCG.cginc"

            sampler2D _StarTex;
            float4 _SunDirection;
            float _SpaceMix;
            float4 _ZenithColor;
            float4 _HorizonColor;

            struct appdata
            {
                float4 vertex : POSITION;
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                float3 dir : TEXCOORD0;
            };

            v2f vert(appdata v)
            {
                v2f o;
                // Направление взгляда — позиция вершины в объектном
                // пространстве (скайбокс центрируется на камере).
                o.dir = v.vertex.xyz;
                float4 pos = UnityObjectToClipPos(v.vertex);
                pos.z = pos.w; // глубина на дальней плоскости
                o.vertex = pos;
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                float3 dir = normalize(i.dir);
                float3 sunDir = normalize(_SunDirection.xyz);

                // Дневное небо: градиент зенит->горизонт + свечение солнца.
                float h = clamp(dir.y, -1.0, 1.0);
                float dayT = pow(clamp(h, 0.0, 1.0), 0.55);
                half3 day = lerp(_HorizonColor.rgb, _ZenithColor.rgb, dayT);
                // Световая дымка у горизонта: полоса светлого воздуха
                // отделяет землю от неба, «утепляет» стык кадра.
                day = lerp(day, _HorizonColor.rgb * 1.06,
                           pow(1.0 - abs(h), 8.0) * 0.45);
                // Закатный тинт: при низком солнце тёплое зарево со
                // стороны солнца у горизонта.
                float sunset = (1.0 - smoothstep(0.08, 0.34, sunDir.y)) *
                    clamp(dot(dir, sunDir) * 0.5 + 0.5, 0.0, 1.0);
                day = lerp(day,
                    day * float3(1.28, 0.78, 0.5) + float3(0.3, 0.09, 0.02) *
                    pow(sunset, 2.0), clamp(sunset, 0.0, 1.0) * 0.7);
                // Ниже горизонта — продолжение дымки к бледному цвету.
                day = lerp(day, _HorizonColor.rgb * 0.85,
                           clamp(-h * 3.0, 0.0, 1.0));

                float sunAmount = max(dot(dir, sunDir), 0.0);
                day += float3(1.0, 0.95, 0.85) * pow(sunAmount, 600.0) * 4.0;
                day += float3(1.0, 0.9, 0.7) * pow(sunAmount, 24.0) * 0.18;

                // Космос: звёздное поле (equirectangular) + слабое
                // свечение солнечного диска/гало.
                float u = atan2(dir.z, dir.x) / 6.28318530718 + 0.5;
                float v = asin(clamp(dir.y, -1.0, 1.0)) / 3.14159265359 + 0.5;
                half3 stars = tex2D(_StarTex, float2(u, v)).rgb;
                half3 space = stars
                    + float3(1.0, 0.97, 0.9) * pow(sunAmount, 1200.0) * 6.0
                    + float3(0.9, 0.85, 0.75) * pow(sunAmount, 90.0) * 0.10;

                half3 col = lerp(day, space, _SpaceMix);
                return half4(col, 1.0);
            }
            ENDCG
        }
    }

    Fallback Off
}
