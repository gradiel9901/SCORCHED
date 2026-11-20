Shader "Scorched/Environment/ScorchedHyperRealisticFlood"
{
    Properties
    {
        [Header(Water Depth and Absorption)]
        _ShallowColor ("Shallow Shoreline Color", Color) = (0.165, 0.208, 0.173, 0.88)
        _DeepColor ("Deep Floodwater Color", Color) = (0.031, 0.063, 0.078, 0.98)
        _DepthAbsorption ("Depth Absorption Density", Range(0.1, 4.0)) = 1.45

        [Header(Dual Normal Waves and Ripples)]
        _NormalMapA ("Water Normal A", 2D) = "bump" {}
        _NormalMapB ("Water Normal B", 2D) = "bump" {}
        _NormalStrength ("Normal Strength", Range(0.0, 2.0)) = 0.85
        _NormalScaleA ("Normal A Tiling", Float) = 0.09
        _NormalScaleB ("Normal B Tiling", Float) = 0.21

        [Header(Raindrop Impact Ripples)]
        _RainRippleMap ("Rain Ripple Mask", 2D) = "black" {}
        _RainIntensity ("Rain Intensity (0-1)", Range(0.0, 1.0)) = 0.0
        _RainRippleScale ("Rain Ripple Tiling", Float) = 0.35

        [Header(Shoreline and Churning Foam)]
        _FoamMap ("Churning Foam Texture", 2D) = "black" {}
        _BowWakeFoamMap ("Player Bow Wake Foam Map", 2D) = "black" {}
        _FoamColor ("Foam Color", Color) = (0.76, 0.80, 0.78, 1.0)
        _FoamDepth ("Shoreline Foam Depth (m)", Range(0.05, 2.0)) = 0.55
        _FoamScale ("Foam World Tiling", Float) = 0.16
        _FoamIntensity ("Foam Contrast", Range(0.0, 3.0)) = 1.4
        _WakeIntensity ("Player Wake Intensity", Range(0.0, 3.0)) = 1.65

        [Header(Refraction and Fresnel Reflections)]
        _RefractionStrength ("Screen Refraction Strength", Range(0.0, 0.08)) = 0.025
        _SkyReflectColor ("Base Night Sky Reflect Color", Color) = (0.10, 0.16, 0.22, 1.0)
        _FresnelPower ("Fresnel Power", Range(1.0, 8.0)) = 5.0
        _SpecularPower ("Specular Gloss", Range(8.0, 256.0)) = 96.0
        _SpecularIntensity ("Moon Specular Intensity", Range(0.0, 4.0)) = 1.15

        [Header(GPU Gerstner Storm Waves)]
        _WindDirection ("Wind Direction (XY -> XZ)", Vector) = (0.85, 0.52, 0.0, 0.0)
        _WaveAmplitude ("Gerstner Wave Amplitude", Range(0.0, 0.5)) = 0.055
        _WaveFrequency ("Wave Frequency", Float) = 0.45
        _WaveSpeed ("Wave Speed", Float) = 1.6

        [Header(Storm Lightning Reflection)]
        _LightningFlashIntensity ("Lightning Flash Intensity", Range(0.0, 3.0)) = 0.0
        _LightningColor ("Lightning Reflection Color", Color) = (0.68, 0.86, 1.0, 1.0)
        _LightningWorldDir ("Lightning World Direction", Vector) = (0.3, 0.8, 0.4, 0.0)
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "RenderType" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }
        LOD 250
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off

        Pass
        {
            Name "ScorchedHyperRealisticFloodPass"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float4 screenPos  : TEXCOORD1;
                float3 gerstnerN  : TEXCOORD2;
                float  waveCrest  : TEXCOORD3;
                float  fogFactor  : TEXCOORD4;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            TEXTURE2D(_NormalMapA);
            SAMPLER(sampler_NormalMapA);
            TEXTURE2D(_NormalMapB);
            SAMPLER(sampler_NormalMapB);
            TEXTURE2D(_RainRippleMap);
            SAMPLER(sampler_RainRippleMap);
            TEXTURE2D(_FoamMap);
            SAMPLER(sampler_FoamMap);
            TEXTURE2D(_BowWakeFoamMap);
            SAMPLER(sampler_BowWakeFoamMap);

            // Global 8-player interactive flood wading uniform arrays (driven by FloodWaterInteractor.cs)
            int _ActivePlayerCount;
            float4 _PlayerWaterStates[8]; // xy = worldXZ, z = floodSurfaceY, w = normalizedMoveSpeed
            float4 _PlayerVelocities[8];  // xy = normMoveDirXZ, z = speedMps, w = submersionDepthM

            CBUFFER_START(UnityPerMaterial)
                half4 _ShallowColor;
                half4 _DeepColor;
                float _DepthAbsorption;

                float4 _NormalMapA_ST;
                float4 _NormalMapB_ST;
                float _NormalStrength;
                float _NormalScaleA;
                float _NormalScaleB;

                float _RainIntensity;
                float _RainRippleScale;

                half4 _FoamColor;
                float _FoamDepth;
                float _FoamScale;
                float _FoamIntensity;
                float _WakeIntensity;

                float _RefractionStrength;
                half4 _SkyReflectColor;
                float _FresnelPower;
                float _SpecularPower;
                float _SpecularIntensity;

                float4 _WindDirection;
                float _WaveAmplitude;
                float _WaveFrequency;
                float _WaveSpeed;

                float _LightningFlashIntensity;
                half4 _LightningColor;
                float4 _LightningWorldDir;
            CBUFFER_END

            void AccumulateGerstner(
                float3 worldPos,
                float2 dir,
                float freq,
                float amp,
                float speed,
                inout float3 offset,
                inout float3 normAccum)
            {
                float2 d = normalize(dir);
                float phase = dot(d, worldPos.xz) * freq + _Time.y * speed;
                float s = sin(phase);
                float c = cos(phase);
                float steepness = 0.42;

                offset.x += d.x * (amp * steepness * c);
                offset.z += d.y * (amp * steepness * c);
                offset.y += amp * s;

                float dF = amp * freq * c;
                normAccum.x -= d.x * dF;
                normAccum.z -= d.y * dF;
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float3 worldPos = TransformObjectToWorld(input.positionOS.xyz);
                float2 wind = length(_WindDirection.xy) > 0.001 ? normalize(_WindDirection.xy) : float2(0.85, 0.52);

                float3 offset = float3(0, 0, 0);
                float3 gNormal = float3(0, 1, 0);

                if (_WaveAmplitude > 0.0001)
                {
                    float amp = _WaveAmplitude;
                    AccumulateGerstner(worldPos, wind, _WaveFrequency, amp * 0.55, _WaveSpeed, offset, gNormal);
                    float2 crossDirA = float2(-wind.y * 0.45 + wind.x * 0.89, wind.x * 0.45 + wind.y * 0.89);
                    AccumulateGerstner(worldPos, crossDirA, _WaveFrequency * 1.65, amp * 0.30, _WaveSpeed * 1.25, offset, gNormal);
                    float2 crossDirB = float2(wind.x * 0.72 + wind.y * 0.69, -wind.x * 0.69 + wind.y * 0.72);
                    AccumulateGerstner(worldPos, crossDirB, _WaveFrequency * 2.4, amp * 0.15, _WaveSpeed * 1.55, offset, gNormal);
                }

                // Player-reactive displacement ripple around wading survivors
                int playerCount = min(_ActivePlayerCount, 8);
                [loop]
                for (int p = 0; p < playerCount; p++)
                {
                    if (_PlayerVelocities[p].w > 0.05)
                    {
                        float2 toVert = worldPos.xz - _PlayerWaterStates[p].xy;
                        float distSq = dot(toVert, toVert);
                        if (distSq < 9.0)
                        {
                            float dist = sqrt(max(0.0001, distSq));
                            float wakeEnergy = saturate(_PlayerWaterStates[p].w * 0.85 + 0.20) * saturate(_PlayerVelocities[p].w * 3.0);
                            float wPhase = dist * 10.5 - _Time.y * 7.5;
                            float damp = exp(-dist * 1.25);
                            offset.y += sin(wPhase) * damp * wakeEnergy * 0.028;
                        }
                    }
                }

                worldPos += offset;
                output.positionWS = worldPos;
                output.positionCS = TransformWorldToHClip(worldPos);
                output.screenPos = ComputeScreenPos(output.positionCS);
                output.gerstnerN = normalize(gNormal);
                output.waveCrest = saturate(offset.y / max(0.01, _WaveAmplitude));
                output.fogFactor = ComputeFogFactor(output.positionCS.z);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float2 screenUV = input.screenPos.xy / max(0.0001, input.screenPos.w);
                float2 wind = length(_WindDirection.xy) > 0.001 ? normalize(_WindDirection.xy) : float2(0.85, 0.52);
                float2 orthoWind = float2(-wind.y, wind.x);

                // Dual-octave normal scrolling
                float2 uvA = input.positionWS.xz * _NormalScaleA + wind * (_Time.y * 0.055 * _WaveSpeed);
                float2 uvB = input.positionWS.xz * _NormalScaleB + (wind * 0.6 + orthoWind * 0.5) * (_Time.y * 0.08 * _WaveSpeed);
                half3 nA = UnpackNormalScale(SAMPLE_TEXTURE2D(_NormalMapA, sampler_NormalMapA, uvA), _NormalStrength);
                half3 nB = UnpackNormalScale(SAMPLE_TEXTURE2D(_NormalMapB, sampler_NormalMapB, uvB), _NormalStrength * 0.75);

                half3 detailN = normalize(half3(nA.xy + nB.xy, 1.0));

                // Animated raindrop ripple rings perturbed into normal
                if (_RainIntensity > 0.01)
                {
                    float tPhase = frac(_Time.y * 0.85);
                    float2 ripUV1 = input.positionWS.xz * _RainRippleScale + float2(floor(_Time.y * 0.85) * 0.37, 0.13);
                    float2 ripUV2 = input.positionWS.xz * (_RainRippleScale * 1.37) + float2(0.41, floor(_Time.y * 1.15) * 0.29);
                    half r1 = SAMPLE_TEXTURE2D(_RainRippleMap, sampler_RainRippleMap, ripUV1).r;
                    half r2 = SAMPLE_TEXTURE2D(_RainRippleMap, sampler_RainRippleMap, ripUV2).r;
                    half rippleWave = (r1 * sin(tPhase * 3.14159) + r2 * 0.7) * _RainIntensity;
                    detailN.xy += float2(ddx(rippleWave), ddy(rippleWave)) * 6.0;
                    detailN = normalize(detailN);
                }

                // Player-reactive concentric ripples & trailing Kelvin bow-wake foam
                float playerWakeFoam = 0.0;
                int playerCount = min(_ActivePlayerCount, 8);
                [loop]
                for (int p = 0; p < playerCount; p++)
                {
                    float subDepth = _PlayerVelocities[p].w;
                    if (subDepth <= 0.04) continue;

                    float2 toFrag = input.positionWS.xz - _PlayerWaterStates[p].xy;
                    float distSq = dot(toFrag, toFrag);
                    if (distSq > 20.25) continue; // > 4.5m cutoff

                    float dist = sqrt(max(0.0001, distSq));
                    float speedNorm = saturate(_PlayerWaterStates[p].w);
                    float subMask = saturate(subDepth * 3.0);

                    // 1. Concentric wading ripples around submerged legs (2.8m radius)
                    if (dist < 2.8)
                    {
                        float2 radialDir = toFrag / dist;
                        float ringWave = cos(dist * 14.5 - _Time.y * 8.2) * exp(-dist * 1.35);
                        float ringAmp = (0.25 + speedNorm * 0.95) * subMask;
                        detailN.xy += radialDir * (ringWave * ringAmp * 0.52);

                        // Inner ankle disturbance ring
                        float ringFoam = exp(-abs(dist - 0.36) * 8.0) * (0.28 + speedNorm * 0.60) * subMask;
                        playerWakeFoam += ringFoam;
                    }

                    // 2. Directional trailing Kelvin V-wake using Nano Banana tex_player_bow_wake_foam
                    if (speedNorm > 0.06)
                    {
                        float2 fwd = length(_PlayerVelocities[p].xy) > 0.001 ? normalize(_PlayerVelocities[p].xy) : float2(0.0, 1.0);
                        float2 right = float2(-fwd.y, fwd.x);
                        float alongFwd = dot(toFrag, fwd);
                        float across = dot(toFrag, right);

                        float bowU = (across / 2.2) + 0.5;
                        float bowV = 1.0 - ((-alongFwd + 0.35) / 3.8);
                        if (bowU > 0.01 && bowU < 0.99 && bowV > 0.01 && bowV < 0.99)
                        {
                            half wakeSample = SAMPLE_TEXTURE2D_LOD(_BowWakeFoamMap, sampler_BowWakeFoamMap, float2(bowU, bowV), 0).r;
                            float wakeMask = wakeSample * speedNorm * subMask * _WakeIntensity;
                            playerWakeFoam += wakeMask;
                        }
                    }
                }
                detailN = normalize(detailN);

                // World-space perturbed water normal
                half3 worldNormal = normalize(half3(
                    input.gerstnerN.x + detailN.x * 0.85,
                    input.gerstnerN.y,
                    input.gerstnerN.z + detailN.y * 0.85));

                // Depth absorption & Beer-Lambert murky floodwater tint
                float rawDepth = SampleSceneDepth(screenUV);
                float sceneEyeDepth = LinearEyeDepth(rawDepth, _ZBufferParams);
                float surfaceEyeDepth = input.screenPos.w;
                float waterDepth = max(0.0, sceneEyeDepth - surfaceEyeDepth);

                float absorption = exp(-waterDepth * _DepthAbsorption);
                float turbidMix = 1.0 - absorption;

                // Animated organic foam & rushing muddy current streaks
                float2 foamUV1 = input.positionWS.xz * _FoamScale + wind * (_Time.y * 0.14);
                float2 foamUV2 = input.positionWS.xz * (_FoamScale * 0.62) - orthoWind * (_Time.y * 0.07) + float2(_Time.y * 0.05, 0.0);
                half foamA = SAMPLE_TEXTURE2D(_FoamMap, sampler_FoamMap, foamUV1).r;
                half foamB = SAMPLE_TEXTURE2D(_FoamMap, sampler_FoamMap, foamUV2).r;
                half organicFoam = saturate((foamA * 0.62 + foamB * 0.58) * _FoamIntensity);

                float currentStreak = saturate(foamA * 0.65 + foamB * 0.45);
                half3 shallowMud = _ShallowColor.rgb * lerp(0.88, 1.25, currentStreak);
                half3 deepTorrent = _DeepColor.rgb * lerp(0.92, 1.38, currentStreak * 0.75);
                half3 bodyColor = lerp(deepTorrent, shallowMud, absorption);

                // Fresnel storm-sky & lightning reflection (natural alpha transparency lets shallow seabed show through)
                float3 viewDirWS = normalize(_WorldSpaceCameraPos.xyz - input.positionWS);
                if (dot(worldNormal, viewDirWS) < 0.0) worldNormal = -worldNormal;
                float ndv = saturate(dot(worldNormal, viewDirWS));
                float fresnel = 0.04 + 0.96 * pow(1.0 - ndv, _FresnelPower);

                Light mainLight = GetMainLight();
                float3 lightDir = normalize(mainLight.direction);
                float3 halfVec = normalize(lightDir + viewDirWS);
                float spec = pow(saturate(dot(worldNormal, halfVec)), _SpecularPower) * _SpecularIntensity;
                float broadGlint = pow(saturate(dot(worldNormal, halfVec)), 14.0) * 0.22;
                half3 skyGrad = lerp(_SkyReflectColor.rgb * 0.78, _SkyReflectColor.rgb * 1.32, saturate(worldNormal.y * 0.5 + 0.5));
                half3 reflectColor = skyGrad + mainLight.color * (spec + broadGlint);

                if (_LightningFlashIntensity > 0.001)
                {
                    float3 lDir = length(_LightningWorldDir.xyz) > 0.001 ? normalize(_LightningWorldDir.xyz) : float3(0.3, 0.8, 0.4);
                    float3 lHalf = normalize(lDir + viewDirWS);
                    float lSpec = pow(saturate(dot(worldNormal, lHalf)), 28.0);
                    reflectColor += _LightningColor.rgb * (_LightningFlashIntensity * (0.45 + lSpec * 2.2));
                }

                half3 litWater = lerp(bodyColor, reflectColor, saturate(fresnel * 0.72 + 0.10));

                // Soft noise-perturbed shoreline foam (eliminates 1-pixel staircase seams)
                float noisyDepth = waterDepth + (organicFoam - 0.42) * 0.22;
                float edgeSoftAlpha = smoothstep(0.0, 0.22, waterDepth + (foamA - 0.35) * 0.08);
                float shoreMask = (1.0 - smoothstep(0.06, max(0.24, _FoamDepth), max(0.0, noisyDepth))) * smoothstep(0.005, 0.08, waterDepth);

                float crestFoam = smoothstep(0.35, 0.92, input.waveCrest) * 0.55;
                float runoffFoam = smoothstep(0.62, 0.95, organicFoam) * 0.20;
                float foamFactor = saturate((shoreMask * (0.28 + organicFoam * 0.92)) + (crestFoam * (0.45 + organicFoam * 0.75)) + runoffFoam + playerWakeFoam);

                half3 finalRGB = lerp(litWater, _FoamColor.rgb, foamFactor * 0.84);
                finalRGB = MixFog(finalRGB, input.fogFactor);

                float alpha = saturate((lerp(_ShallowColor.a * 0.78, _DeepColor.a, turbidMix) + foamFactor * 0.30) * edgeSoftAlpha);
                return half4(finalRGB, alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
