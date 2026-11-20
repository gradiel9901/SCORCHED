Shader "Scorched/Sky/ScorchedStormNightSkybox"
{
    Properties
    {
        [Header(Night Typhoon Cloud Layers)]
        _CloudAlbedoTex ("Storm Clouds Albedo", 2D) = "gray" {}
        _CloudNormalTex ("Storm Clouds Normal", 2D) = "bump" {}
        _StarsHazeTex ("Night Moon Haze Backdrop", 2D) = "black" {}

        _ZenithColor ("Night Zenith Color", Color) = (0.024, 0.040, 0.065, 1.0)
        _HorizonColor ("Storm Horizon Color", Color) = (0.055, 0.086, 0.118, 1.0)
        _CloudTint ("Cloud Underbelly Tint", Color) = (0.14, 0.18, 0.24, 1.0)
        _MoonColor ("Cold Moonlight Rim", Color) = (0.55, 0.72, 0.92, 1.0)
        _MoonDirection ("Moon World Direction", Vector) = (-0.45, 0.65, 0.60, 0.0)

        [Header(Parallax Wind Drift)]
        _WindDirection ("Wind Direction (XZ)", Vector) = (0.85, 0.0, 0.52, 0.0)
        _CloudWindPhase ("Runtime Wind Phase", Float) = 0.0
        _CloudTiling ("Cloud Dome Scale", Float) = 0.52
        _CloudContrast ("Cloud Density Contrast", Range(0.5, 2.5)) = 1.25

        [Header(Lightning Illumination)]
        _LightningFlashIntensity ("Lightning Flash Intensity", Range(0.0, 3.0)) = 0.0
        _LightningWorldDir ("Lightning World Direction", Vector) = (0.35, 0.55, 0.75, 0.0)
        _LightningColor ("Lightning Scatter Color", Color) = (0.62, 0.84, 1.0, 1.0)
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
            Name "ScorchedStormNightSkyboxPass"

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

            TEXTURE2D(_CloudAlbedoTex);
            SAMPLER(sampler_CloudAlbedoTex);
            TEXTURE2D(_CloudNormalTex);
            SAMPLER(sampler_CloudNormalTex);
            TEXTURE2D(_StarsHazeTex);
            SAMPLER(sampler_StarsHazeTex);

            CBUFFER_START(UnityPerMaterial)
                half4 _ZenithColor;
                half4 _HorizonColor;
                half4 _CloudTint;
                half4 _MoonColor;
                float4 _MoonDirection;

                float4 _WindDirection;
                float _CloudWindPhase;
                float _CloudTiling;
                float _CloudContrast;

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
                float elev = saturate(dir.y);
                half3 skyBase = lerp(_HorizonColor.rgb, _ZenithColor.rgb, pow(elev, 0.55));

                // Hemisphere dome UVs with parallax drift along wind vector
                float2 domeProj = dir.xz / (abs(dir.y) + 0.28);
                float2 wind = length(_WindDirection.xz) > 0.001 ? normalize(_WindDirection.xz) : float2(0.85, 0.52);

                float2 starUV = domeProj * 0.45 + float2(0.12, 0.07);
                half3 stars = SAMPLE_TEXTURE2D(_StarsHazeTex, sampler_StarsHazeTex, starUV).rgb * smoothstep(0.08, 0.55, elev);
                skyBase += stars * 0.28;

                float2 cloudUV1 = domeProj * _CloudTiling + wind * (_CloudWindPhase * 0.0035);
                float2 cloudUV2 = domeProj * (_CloudTiling * 1.85) + (wind * 0.8 + float2(-wind.y, wind.x) * 0.4) * (_CloudWindPhase * 0.0055);

                half3 cTex1 = SAMPLE_TEXTURE2D(_CloudAlbedoTex, sampler_CloudAlbedoTex, cloudUV1).rgb;
                half3 cTex2 = SAMPLE_TEXTURE2D(_CloudAlbedoTex, sampler_CloudAlbedoTex, cloudUV2).rgb;
                half3 cloudN = UnpackNormalScale(SAMPLE_TEXTURE2D(_CloudNormalTex, sampler_CloudNormalTex, cloudUV1), 1.0);

                half cloudDensity = saturate(dot(cTex1 * 0.65 + cTex2 * 0.35, half3(0.33, 0.33, 0.34)) * _CloudContrast);

                // Cold silver moonlight rim on upper cloud ledges
                float3 moonDir = normalize(_MoonDirection.xyz);
                float moonRim = pow(saturate(dot(dir, moonDir)), 6.0);
                float3 pseudoWorldNormal = normalize(float3(cloudN.x, max(0.15, abs(cloudN.z)), cloudN.y));
                float moonNormalDot = saturate(dot(pseudoWorldNormal, moonDir));

                half3 litClouds = _CloudTint.rgb * (0.45 + 0.85 * cloudDensity)
                                + _MoonColor.rgb * (moonNormalDot * 0.24 + moonRim * 0.32 * (1.1 - cloudDensity * 0.5));

                // Internal storm-cloud sheet lightning scattering during active Flooding Events
                if (_LightningFlashIntensity > 0.001)
                {
                    float3 lDir = length(_LightningWorldDir.xyz) > 0.001 ? normalize(_LightningWorldDir.xyz) : float3(0.35, 0.55, 0.75);
                    float angularProximity = pow(saturate(dot(dir, lDir) * 0.5 + 0.5), 3.0);
                    float edgeScatter = saturate(1.25 - cloudDensity * 0.7) * (0.45 + 0.55 * saturate(dot(pseudoWorldNormal, lDir)));
                    litClouds += _LightningColor.rgb * (_LightningFlashIntensity * (angularProximity * 1.45 + edgeScatter * 0.75));
                }

                float horizonFade = smoothstep(-0.04, 0.22, dir.y);
                half3 finalSky = lerp(_HorizonColor.rgb * 0.85, lerp(skyBase, litClouds, saturate(0.55 + cloudDensity * 0.42)), horizonFade);
                return half4(finalSky, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
