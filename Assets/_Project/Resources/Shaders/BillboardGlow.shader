Shader "OrbitalSimulator/BillboardGlow"
{
    // Аддитивный светящийся билборд (свечение факела двигателя): квад
    // разворачивается лицом к камере в вершинном шейдере, цвет умножается
    // на радиальную текстуру. Альфа-канал _GlowColor — множитель яркости.
    Properties
    {
        _MainTex ("Glow Sprite", 2D) = "white" {}
        _GlowColor ("Glow Color", Color) = (1, 0.6, 0.2, 1)
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent+100"
            "IgnoreProjector" = "True"
            "ForceNoShadowCasting" = "True"
        }

        Pass
        {
            Name "Glow"
            Blend SrcAlpha One
            ZWrite Off
            Cull Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _GlowColor;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            v2f vert(appdata v)
            {
                v2f o;
                float3 center = mul(unity_ObjectToWorld, float4(0, 0, 0, 1)).xyz;
                float3 xAxis = mul((float3x3)unity_ObjectToWorld, float3(1, 0, 0));
                float3 yAxis = mul((float3x3)unity_ObjectToWorld, float3(0, 1, 0));
                float scaleX = length(xAxis);
                float scaleY = length(yAxis);
                float3 right = normalize(UNITY_MATRIX_V[0].xyz);
                float3 up = normalize(UNITY_MATRIX_V[1].xyz);
                float3 pos = center
                    + right * (v.vertex.x * scaleX)
                    + up * (v.vertex.y * scaleY);
                o.vertex = UnityWorldToClipPos(pos);
                o.uv = v.uv;
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                half4 tex = tex2D(_MainTex, i.uv);
                return half4(_GlowColor.rgb, tex.a * _GlowColor.a);
            }
            ENDCG
        }
    }

    Fallback Off
}
