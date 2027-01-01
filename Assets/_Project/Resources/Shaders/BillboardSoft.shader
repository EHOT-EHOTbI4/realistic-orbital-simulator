Shader "OrbitalSimulator/BillboardSoft"
{
    // Мягкий альфа-билборд: квад разворачивается лицом к камере в
    // вершинном шейдере (оси камеры берутся из строк матрицы вида),
    // поэтому трансформ объекта может быть статичным. Используется для
    // облачной палубы, дыма выхлопа и придонной пыли.
    Properties
    {
        _MainTex ("Soft Sprite", 2D) = "white" {}
        _Tint ("Tint", Color) = (1, 1, 1, 1)
        _Alpha ("Alpha Scale", Range(0, 1)) = 0.85
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
            "ForceNoShadowCasting" = "True"
        }

        Pass
        {
            Name "Soft"
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _Tint;
            float _Alpha;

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
                // Строки матрицы вида — базис камеры в мировых координатах.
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
                half4 col = _Tint * tex;
                col.a *= _Alpha;
                return col;
            }
            ENDCG
        }
    }

    Fallback Off
}
