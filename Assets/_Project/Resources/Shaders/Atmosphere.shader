Shader "OrbitalSimulator/Atmosphere"
{
    Properties
    {
        _AtmoColor ("Atmosphere Color", Color) = (0.35, 0.55, 1.0, 1.0)
        _Power ("Fresnel Power", Float) = 3.5
        _Intensity ("Intensity", Float) = 1.6
        _FadeStart ("Camera Fade Start (m)", Float) = 60000
        _FadeEnd ("Camera Fade End (m)", Float) = 240000
        _CameraUp ("Camera Up From Center (world)", Vector) = (0, 1, 0, 0)
        _SunDirection ("Sun Direction (world)", Vector) = (1, 0, 0, 0)
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "ForceNoShadowCasting" = "True"
        }

        Pass
        {
            Name "Atmosphere"
            Blend One One
            ZWrite Off
            Cull Front

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "UnityCG.cginc"

            float4 _AtmoColor;
            float _Power;
            float _Intensity;
            float _FadeStart;
            float _FadeEnd;
            float4 _CameraUp;
            float4 _SunDirection;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                float3 worldNormal : TEXCOORD0;
                float3 worldPos : TEXCOORD1;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.worldNormal = normalize(
                    mul((float3x3)unity_ObjectToWorld, v.normal));
                float4 worldPos = mul(unity_ObjectToWorld, v.vertex);
                o.worldPos = worldPos.xyz;
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                float3 normal = normalize(i.worldNormal);
                float3 toCamera = _WorldSpaceCameraPos - i.worldPos;
                float camDistance = length(toCamera);
                float3 viewDir = normalize(toCamera);
                float fresnel = pow(clamp(
                    1.0 - abs(dot(viewDir, normal)), 0.0, 1.0), _Power);
                float sunAmount = clamp(
                    dot(normal, normalize(_SunDirection.xyz)) * 0.5 + 0.5,
                    0.0, 1.0);
                // Дистанционный fade: ближние к камере фрагменты (пол «под
                // ногами» при подъёме) гасим — на скользящих углах Fresnel
                // складывался в пересвет и белую рваную полосу.
                float fade = clamp(
                    (camDistance - _FadeStart) / (_FadeEnd - _FadeStart),
                    0.0, 1.0);
                // «Потолок» над камерой (нормаль смотрит из центра планеты
                // на камеру) гасим всегда: на орбите фрагменты купола между
                // зенитом и лимбом складывались в голубую стену с рёбрами
                // треугольников. Лимб (нормаль ⟂ вверх) остаётся светиться,
                // спад от лимба вверх даёт мягкое затухание гало.
                float ceiling = clamp(
                    dot(normal, normalize(_CameraUp.xyz)), 0.0, 1.0);
                float ceilingFade = 1.0 - smoothstep(0.12, 0.75, ceiling);
                float3 col = _AtmoColor.rgb * fresnel * _Intensity *
                    (0.25 + 0.75 * sunAmount) * fade * ceilingFade;
                // Тёплый тинт у терминатора: газовое свечение над ночной
                // стороной сдвигается в оранжево-розовое рассветное.
                float warm = pow(clamp(1.0 - sunAmount * 1.6, 0.0, 1.0), 1.6);
                col = lerp(col,
                    col * float3(1.3, 0.72, 0.42) + float3(0.22, 0.07, 0.0) *
                    fresnel, warm * 0.65);
                return half4(col, 1.0);
            }
            ENDCG
        }
    }

    Fallback Off
}
