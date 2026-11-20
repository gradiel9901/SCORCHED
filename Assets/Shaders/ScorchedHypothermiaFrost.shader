Shader "Scorched/PostProcessing/ScorchedHypothermiaFrost"
{
    Properties
    {
        _MainTex ("Source Texture", 2D) = "white" {}
        _IceFrostTex ("Hypothermia Ice Crystal Mask", 2D) = "black" {}
        _RaindropNormalTex ("Camera Lens Raindrops Normal", 2D) = "bump" {}
        _HypothermiaNormalized ("Hypothermia (0 - 1)", Range(0, 1)) = 0
        _RainIntensity ("Lens Raindrop Intensity (0 - 1)", Range(0, 1)) = 0
        _VignetteIntensity ("Frost Vignette Intensity", Range(0, 1)) = 0
        _VignetteRadius ("Frost Vignette Radius", Range(0.1, 0.9)) = 0.58
        _FrostColor ("Icy Vignette Color", Color) = (0.08, 0.62, 0.88, 1.0)
        _ShiverStrength ("Cold Shiver Tremor", Float) = 0
        _DoubleVisionIntensity ("Freezing Diplopia", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
        }
        LOD 100
        ZWrite Off
        ZTest Always
        Cull Off

        Pass
        {
            Name "ScorchedHypothermiaFrostPass"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            TEXTURE2D(_IceFrostTex);
            SAMPLER(sampler_IceFrostTex);
            TEXTURE2D(_RaindropNormalTex);
            SAMPLER(sampler_RaindropNormalTex);

            CBUFFER_START(UnityPerMaterial)
                float _HypothermiaNormalized;
                float _RainIntensity;
                float _VignetteIntensity;
                float _VignetteRadius;
                half4 _FrostColor;
                float _ShiverStrength;
                float _DoubleVisionIntensity;
            CBUFFER_END

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float2 uv = input.texcoord.xy;
                float dist = length(uv - 0.5) * 1.414;
                float edgeMask = smoothstep(0.22, 0.78, dist);

                float2 sampleUV = uv;

                // Camera lens raindrop refraction (outdoors in Monsoon or early hypothermia)
                if (_RainIntensity > 0.01 || _HypothermiaNormalized > 0.08)
                {
                    float dropWeight = max(_RainIntensity, smoothstep(0.08, 0.45, _HypothermiaNormalized) * 0.75);
                    float2 dropUV = uv * float2(2.2, 1.4) + float2(0.0, _Time.y * 0.06);
                    half3 dropN = UnpackNormalScale(SAMPLE_TEXTURE2D(_RaindropNormalTex, sampler_RaindropNormalTex, dropUV), 1.0);
                    sampleUV += dropN.xy * (0.012 * dropWeight * smoothstep(0.16, 0.62, dist));
                }

                // Freezing cold shiver tremor in Mid/Late stages (peripheral weighted to protect aim)
                if (_ShiverStrength > 0.0001)
                {
                    float sx = sin(_Time.y * 38.0) * 0.6 + sin(_Time.y * 57.0) * 0.4;
                    float sy = cos(_Time.y * 43.0);
                    sampleUV += float2(sx, sy) * _ShiverStrength * (0.35 + 0.65 * edgeMask);
                }

                sampleUV = clamp(sampleUV, 0.001, 0.999);
                half3 finalRGB = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, sampleUV).rgb;

                // Late stage freezing double-vision ghosting
                if (_DoubleVisionIntensity > 0.0005)
                {
                    float2 gOff = float2(cos(_Time.y * 6.5), sin(_Time.y * 8.2) * 0.45) * _DoubleVisionIntensity;
                    half3 ghostA = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, clamp(sampleUV + gOff, 0.001, 0.999)).rgb;
                    half3 ghostB = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, clamp(sampleUV - gOff, 0.001, 0.999)).rgb;
                    finalRGB = lerp(finalRGB, (finalRGB + ghostA + ghostB) * 0.3333, saturate(_DoubleVisionIntensity * 120.0) * 0.45);
                }

                // Cold cyan desaturation & subtle peripheral frost crystal rim (preserves situational visibility)
                if (_VignetteIntensity > 0.001 || _HypothermiaNormalized > 0.10)
                {
                    half frostAlpha = SAMPLE_TEXTURE2D(_IceFrostTex, sampler_IceFrostTex, uv).a;
                    float vigFactor = smoothstep(_VignetteRadius + 0.16, _VignetteRadius + 0.58, dist);
                    float crystalEncrust = saturate(vigFactor * (0.14 + frostAlpha * 0.85) * _VignetteIntensity * 0.42);
                    float fineIce = saturate(vigFactor * frostAlpha * frostAlpha * _VignetteIntensity * 0.65);

                    half lum = dot(finalRGB, half3(0.299, 0.587, 0.114));
                    half3 coldTint = lerp(finalRGB, half3(lum * 0.72, lum * 0.94, lum * 1.18), crystalEncrust * 0.45);
                    half3 iceHighlight = lerp(_FrostColor.rgb * 0.85, half3(0.86, 0.96, 1.0), fineIce);
                    finalRGB = lerp(coldTint, iceHighlight, saturate(crystalEncrust * 0.24 + fineIce * 0.28));
                }

                return half4(finalRGB, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
