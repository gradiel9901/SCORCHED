Shader "Scorched/VFX/VolumetricFlashlight"
{
    Properties
    {
        [Header(Optical Beam Color)]
        [HDR] _BeamColor ("Core Beam Color", Color) = (1.0, 0.945, 0.855, 1.0)
        [HDR] _OuterColor ("Outer Scatter Tint", Color) = (0.76, 0.88, 1.0, 1.0)
        _Intensity ("Volumetric Intensity", Range(0.0, 4.0)) = 0.58

        [Header(Silhouette and Axial Attenuation)]
        _FresnelPower ("Silhouette Edge Softness", Range(0.5, 8.0)) = 1.85
        _AxialStartFade ("Emitter Fade In (UV Y)", Range(0.01, 0.45)) = 0.08
        _AxialEndPower ("Distance Attenuation Power", Range(0.5, 4.0)) = 1.35
        _BeamClipFrac ("Active Clip Fraction", Range(0.05, 1.0)) = 1.0

        [Header(Near Camera Eye Protection)]
        _NearFadeStart ("Camera Fade Start (m)", Range(0.0, 2.0)) = 0.20
        _NearFadeEnd ("Camera Fade End (m)", Range(0.2, 4.0)) = 0.85
        _DepthSoftness ("Scene Depth Soft Fade", Range(0.1, 6.0)) = 1.45

        [Header(Volumetric Dust and Air Haze)]
        _DustTex ("Dust Noise Texture", 2D) = "gray" {}
        _DustScale ("Dust Tiling", Vector) = (1.8, 3.2, 0.14, 0.22)
        _DustContrast ("Dust Modulation Strength", Range(0.0, 1.0)) = 0.48
        _SmokeDensity ("Environmental Haze Boost", Range(0.5, 3.0)) = 1.0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent+85"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "VolumetricFlashlightPass"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha One
            ZWrite Off
            Cull Back
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float3 posWS      : TEXCOORD1;
                float3 normalWS   : TEXCOORD2;
                float4 screenPos  : TEXCOORD3;
                float  eyeDepth   : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            TEXTURE2D(_DustTex);
            SAMPLER(sampler_DustTex);

            CBUFFER_START(UnityPerMaterial)
                half4 _BeamColor;
                half4 _OuterColor;
                float _Intensity;
                float _FresnelPower;
                float _AxialStartFade;
                float _AxialEndPower;
                float _BeamClipFrac;
                float _NearFadeStart;
                float _NearFadeEnd;
                float _DepthSoftness;
                float4 _DustTex_ST;
                float4 _DustScale;
                float _DustContrast;
                float _SmokeDensity;
            CBUFFER_END

            Varyings vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = posInputs.positionCS;
                output.posWS = posInputs.positionWS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.uv = input.uv;
                output.screenPos = ComputeScreenPos(posInputs.positionCS);
                output.eyeDepth = -posInputs.positionVS.z;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);

                float axial = saturate(input.uv.y);
                float clipLimit = max(0.05, _BeamClipFrac);

                float3 nWS = normalize(input.normalWS);
                float3 toCamWS = _WorldSpaceCameraPos - input.posWS;
                float camDist = length(toCamWS);
                float3 vWS = toCamWS / max(camDist, 0.0001);

                // Smooth silhouette fade so outer edges of the cone dissolve invisibly
                float ndotv = abs(dot(nWS, vWS));
                float silhouette = pow(saturate(ndotv), _FresnelPower);

                // Smooth emitter fade-in, exponential distance attenuation, and obstacle soft clip
                float startRamp = smoothstep(0.0, _AxialStartFade, axial);
                float tailRamp = pow(saturate(1.0 - axial), _AxialEndPower);
                float clipSoft = 1.0 - smoothstep(max(0.0, clipLimit - 0.16), clipLimit, axial);
                float axialAtten = startRamp * tailRamp * clipSoft;

                // Protect first-person camera from bright glare near the bezel
                float nearCamFade = smoothstep(_NearFadeStart, _NearFadeEnd, camDist);

                // Scene depth soft intersection fade so cone dissolves smoothly into brick walls/floors
                float2 screenUV = input.screenPos.xy / max(input.screenPos.w, 0.0001);
                float rawSceneDepth = SampleSceneDepth(screenUV);
                float sceneEyeDepth = LinearEyeDepth(rawSceneDepth, _ZBufferParams);
                float depthDelta = sceneEyeDepth - input.eyeDepth;
                float depthFade = saturate(depthDelta * _DepthSoftness);

                // Two scrolling dust-mote layers inside the cone
                float t = _Time.y;
                float2 uvA = input.uv * _DustScale.xy + float2(t * _DustScale.z, -t * _DustScale.w);
                float2 uvB = input.uv * (_DustScale.xy * 1.73) + float2(-t * _DustScale.z * 0.65, -t * _DustScale.w * 1.35);
                float dustA = SAMPLE_TEXTURE2D(_DustTex, sampler_DustTex, uvA).r;
                float dustB = SAMPLE_TEXTURE2D(_DustTex, sampler_DustTex, uvB).r;
                float dustCombined = dustA * 0.6 + dustB * 0.4;
                float dustMod = lerp(1.0, 0.48 + dustCombined * 1.25, _DustContrast);

                // Blend hot emitter core tint into cooler atmospheric scatter downstream
                half3 tint = lerp(_BeamColor.rgb, _OuterColor.rgb, saturate(axial * 0.72));
                float alpha = silhouette * axialAtten * nearCamFade * depthFade * dustMod * _Intensity * _SmokeDensity * 0.52;
                alpha = saturate(alpha);

                // Linear additive with SrcAlpha One (avoid squaring alpha!)
                return half4(tint, alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
