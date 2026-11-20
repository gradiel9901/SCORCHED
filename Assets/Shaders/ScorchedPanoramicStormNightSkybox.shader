Shader "Scorched/Sky/ScorchedPanoramicStormNightSkybox"
{
    Properties
    {
        _MainTex ("Panoramic Storm Night Sky (2:1)", 2D) = "black" {}
        _CloudDetailTex ("Rolling Storm Mist Detail", 2D) = "gray" {}
        _Tint ("Sky Tint", Color) = (0.85, 0.90, 0.98, 1.0)
        _Exposure ("Exposure", Range(0.2, 2.5)) = 1.05
        _CloudWindPhase ("Runtime Wind Phase", Float) = 0.0

        [Header(Lightning Scattering)]
        _LightningFlashIntensity ("Lightning Flash Intensity", Range(0.0, 4.0)) = 0.0
        _LightningWorldDir ("Lightning World Direction", Vector) = (0.4, 0.5, 0.7, 0.0)
        _LightningColor ("Lightning Scatter Color", Color) = (0.68, 0.86, 1.0, 1.0)
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Background"
            "RenderType" = "Background"
            "PreviewType" = "Skybox"
            "RenderPipeline" = "UniversalPipeline"
        }
        Cull Off
        ZWrite Off

        Pass
        {
            Name "ScorchedPanoramicStormNightPass"

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 rayDirWS   : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            TEXTURE2D(_CloudDetailTex);
            SAMPLER(sampler_CloudDetailTex);

            CBUFFER_START(UnityPerMaterial)
                half4 _Tint;
                float _Exposure;
                float _CloudWindPhase;
                float _LightningFlashIntensity;
                float4 _LightningWorldDir;
                half4 _LightningColor;
            CBUFFER_END

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = posInputs.positionCS;
                output.rayDirWS = input.positionOS.xyz;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float3 dir = normalize(input.rayDirWS);
                float azimuth = atan2(dir.z, dir.x);
                float u = azimuth * 0.15915494 + 0.5 + (_CloudWindPhase * 0.015);
                float v = asin(clamp(dir.y, -0.9995, 0.9995)) * 0.31830988 + 0.5;

                half3 skyCol = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, float2(u, v)).rgb * _Tint.rgb * _Exposure;

                // Subtle moving overhead storm layer so clouds breathe slowly in the gale
                float2 domeUV = dir.xz / (abs(dir.y) + 0.35);
                half detailSample = SAMPLE_TEXTURE2D(_CloudDetailTex, sampler_CloudDetailTex, domeUV * 0.35 + float2(_CloudWindPhase * 0.008, _CloudWindPhase * 0.004)).r;
                float cloudWeight = smoothstep(0.02, 0.35, dir.y);
                skyCol *= lerp(1.0, 0.85 + 0.30 * detailSample, cloudWeight);

                // Cloud lightning sheet scatter concentrated around active lightning bolt vector
                if (_LightningFlashIntensity > 0.001)
                {
                    float3 lDir = length(_LightningWorldDir.xyz) > 0.001 ? normalize(_LightningWorldDir.xyz) : float3(0.4, 0.5, 0.7);
                    float directionalGlow = pow(saturate(dot(dir, lDir) * 0.5 + 0.5), 4.0);
                    float cloudBreakGlow = saturate(dot(skyCol, half3(1.0, 1.0, 1.0)) * 2.4) + 0.28;
                    float upFade = smoothstep(-0.05, 0.18, dir.y);
                    skyCol += _LightningColor.rgb * (_LightningFlashIntensity * (0.28 + 1.55 * directionalGlow) * cloudBreakGlow * upFade);
                }

                return half4(skyCol, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
