Shader "OrbitalSimulator/PostStack"
{
    // Лёгкий стек пост-обработки: bright pass (0), сепарабельный блюр (1/2)
    // и композит (3): ACES-тонмаппинг, bloom, виньетка, контраст/сатурация
    // и упрощённый edge-aware антиалиасинг. Код написан defensive-стилем
    // под транслятор Cg->GLSL (llvmpipe): без скалярных свиззлов, без
    // ветвлений во фрагменте, без локальных переменных с именами
    // встроенных функций (step и т.п.).
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
        _BloomTex ("Bloom", 2D) = "black" {}
        _Texel ("Texel Sizes", Vector) = (0.001, 0.001, 0.002, 0.002)
        _Threshold ("Bloom Threshold", Float) = 0.8
        _BlurScale ("Blur Radius Scale", Float) = 1
        _Exposure ("Exposure", Float) = 1.06
        _BloomIntensity ("Bloom Intensity", Float) = 0.55
        _Vignette ("Vignette", Range(0, 1)) = 0.34
        _Contrast ("Contrast", Range(0.5, 1.6)) = 1.05
        _Saturation ("Saturation", Range(0, 2)) = 1.08
    }

    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        CGINCLUDE
        #include "UnityCG.cginc"

        sampler2D _MainTex;
        sampler2D _BloomTex;
        float4 _Texel;
        float _Threshold;
        float _BlurScale;
        float _Exposure;
        float _BloomIntensity;
        float _Vignette;
        float _Contrast;
        float _Saturation;

        v2f_img vertPost(appdata_img v)
        {
            v2f_img o;
            o.pos = UnityObjectToClipPos(v.vertex);
            o.uv = v.texcoord.xy;
            return o;
        }
        ENDCG

        Pass
        {
            Name "Bright"
            CGPROGRAM
            #pragma vertex vertPost
            #pragma fragment fragBright

            half4 fragBright(v2f_img i) : SV_Target
            {
                half3 c = tex2D(_MainTex, i.uv).rgb;
                float brightness = max(c.r, max(c.g, c.b));
                float soft = saturate(
                    (brightness - _Threshold) / max(brightness, 1e-4));
                return half4(c * soft, 1.0);
            }
            ENDCG
        }

        Pass
        {
            Name "BlurH"
            CGPROGRAM
            #pragma vertex vertPost
            #pragma fragment fragBlurH

            half4 fragBlurH(v2f_img i) : SV_Target
            {
                float stepSize = _Texel.z * _BlurScale;
                half3 sum = tex2D(_MainTex, i.uv).rgb * 0.2270270270;
                sum += tex2D(_MainTex, i.uv + float2(stepSize * 1.3846, 0)).rgb * 0.3162162162;
                sum += tex2D(_MainTex, i.uv - float2(stepSize * 1.3846, 0)).rgb * 0.3162162162;
                sum += tex2D(_MainTex, i.uv + float2(stepSize * 3.2308, 0)).rgb * 0.0702702703;
                sum += tex2D(_MainTex, i.uv - float2(stepSize * 3.2308, 0)).rgb * 0.0702702703;
                return half4(sum, 1.0);
            }
            ENDCG
        }

        Pass
        {
            Name "BlurV"
            CGPROGRAM
            #pragma vertex vertPost
            #pragma fragment fragBlurV

            half4 fragBlurV(v2f_img i) : SV_Target
            {
                float stepSize = _Texel.w * _BlurScale;
                half3 sum = tex2D(_MainTex, i.uv).rgb * 0.2270270270;
                sum += tex2D(_MainTex, i.uv + float2(0, stepSize * 1.3846)).rgb * 0.3162162162;
                sum += tex2D(_MainTex, i.uv - float2(0, stepSize * 1.3846)).rgb * 0.3162162162;
                sum += tex2D(_MainTex, i.uv + float2(0, stepSize * 3.2308)).rgb * 0.0702702703;
                sum += tex2D(_MainTex, i.uv - float2(0, stepSize * 3.2308)).rgb * 0.0702702703;
                return half4(sum, 1.0);
            }
            ENDCG
        }

        Pass
        {
            Name "Composite"
            CGPROGRAM
            #pragma vertex vertPost
            #pragma fragment fragComposite

            half4 fragComposite(v2f_img i) : SV_Target
            {
                // Edge-aware антиалиасинг (без ветвлений): на резком
                // перепаде яркости подмешиваем среднее 5 выборок.
                half3 c = tex2D(_MainTex, i.uv).rgb;
                half3 cR = tex2D(_MainTex, i.uv + float2(_Texel.x, 0)).rgb;
                half3 cL = tex2D(_MainTex, i.uv - float2(_Texel.x, 0)).rgb;
                half3 cU = tex2D(_MainTex, i.uv + float2(0, _Texel.y)).rgb;
                half3 cD = tex2D(_MainTex, i.uv - float2(0, _Texel.y)).rgb;
                half3 neighbours = (cR + cL + cU + cD) * 0.25;
                float lC = dot(c, half3(0.299, 0.587, 0.114));
                float lN = dot(neighbours, half3(0.299, 0.587, 0.114));
                float edge = saturate((abs(lC - lN) - 0.045) * 10.0);
                c = lerp(c, (c * 2.0 + cR + cL + cU + cD) * 0.16666666, edge);

                c *= _Exposure;
                c += tex2D(_BloomTex, i.uv).rgb * _BloomIntensity;

                // ACES (аппроксимация Narkowicz) в линейном пространстве;
                // sRGB-конверсию делает Unity на выходе в бэкбуфер.
                c = clamp((c * (2.51 * c + 0.03)) /
                    (c * (2.43 * c + 0.59) + 0.14), 0.0, 1.0);

                float luma = dot(c, half3(0.2126, 0.7152, 0.0722));
                c = lerp(half3(luma, luma, luma), c, _Saturation);
                c = clamp((c - 0.42) * _Contrast + 0.42, 0.0, 1.0);

                float2 fromCenter = (i.uv - 0.5) * float2(1.35, 1.0);
                float vign = 1.0 - _Vignette *
                    smoothstep(0.18, 0.62, dot(fromCenter, fromCenter));
                c *= vign;

                return half4(c, 1.0);
            }
            ENDCG
        }
    }

    Fallback Off
}
