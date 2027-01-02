Shader "OrbitalSimulator/PlanetNight"
{
    // Поверхность планеты с ночной стороной: собственное ламбертово
    // освещение по направлению солнца + эмиссия огней городов, гаснущая
    // на дневной стороне. Замена Standard на Земле: стандартная эмиссия
    // светила бы и днём, а вариант _EMISSION мог бы быть вырезан
    // стриппингом из билда. Обычный шейдер (не мипается в альфа-мозаику,
    // gloss-карты не использует).
    Properties
    {
        _MainTex ("Albedo (equirect)", 2D) = "white" {}
        _LightsTex ("Night Lights", 2D) = "black" {}
        _SunDirection ("Sun Direction (to sun, world)", Vector) = (0, 1, 0, 0)
        _NightIntensity ("Night Lights Intensity", Range(0, 3)) = 1.35
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "Geometry-10"
        }

        Pass
        {
            Name "Surface"
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "UnityCG.cginc"

            sampler2D _MainTex;
            sampler2D _LightsTex;
            float4 _SunDirection;
            float _NightIntensity;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 worldNormal : TEXCOORD1;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.worldNormal = normalize(
                    mul((float3x3)unity_ObjectToWorld, v.normal));
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                half3 albedo = tex2D(_MainTex, i.uv).rgb;
                float3 normal = normalize(i.worldNormal);
                float ndl = dot(normal, normalize(_SunDirection.xyz));

                // Мягкий терминатор: день от ~0.15, ночь ниже -0.1.
                float day = smoothstep(-0.1, 0.15, ndl);
                float lambert = saturate(ndl);

                half3 lit = albedo * (0.035 + 1.15 * lambert);
                // Рассветный тёплый оттенок у терминатора.
                float dusk = smoothstep(0.32, 0.02, abs(ndl)) *
                    smoothstep(-0.25, 0.1, ndl);
                lit *= lerp(half3(1.0, 1.0, 1.0),
                    half3(1.18, 0.94, 0.82), dusk * 0.6);

                // Огни городов только на ночной стороне.
                half3 lights = tex2D(_LightsTex, i.uv).rgb;
                float night = 1.0 - day;
                lit += lights * _NightIntensity *
                    (0.15 + 0.85 * night * night);

                return half4(lit, 1.0);
            }
            ENDCG
        }
    }

    Fallback "Unlit/Texture"
}
