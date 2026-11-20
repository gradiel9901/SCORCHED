Shader "Scorched/IndustrialArchitecture"
{
    Properties
    {
        _BaseColor ("Base Color Tint", Color) = (0.85, 0.84, 0.82, 1)
        _BaseMap ("Albedo (RGB)", 2D) = "white" {}
        [Normal] _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Strength", Range(0.0, 2.5)) = 1.15
        _MaskMap ("Mask Map (R:Metallic, G:AO, B:Wear, A:Smoothness)", 2D) = "white" {}
        _Metallic ("Metallic Multiplier", Range(0.0, 1.0)) = 1.0
        _Smoothness ("Smoothness Multiplier", Range(0.0, 1.0)) = 0.72
        _OcclusionStrength ("AO Strength", Range(0.0, 1.0)) = 0.85

        [Header(World Triplanar and Weathering)]
        _UseTriplanar ("Use World Triplanar (1=Yes, 0=UV)", Range(0, 1)) = 0.65
        _TriplanarScale ("Triplanar Tiling (per meter)", Range(0.1, 4.0)) = 0.55
        _TriplanarSharpness ("Triplanar Blend Sharpness", Range(1.0, 8.0)) = 4.0
        _EdgeWearColor ("Rust / Grime Tint", Color) = (0.28, 0.16, 0.10, 1)
        _RustAmount ("Grime & Edge Wear", Range(0.0, 1.0)) = 0.28
        _VertexAOStrength ("Baked Junction Vertex AO", Range(0.0, 1.0)) = 0.65
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Geometry"
        }
        LOD 200

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            Cull Back
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ EVALUATE_SH_MIXED EVALUATE_SH_VERTEX
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile _ _LIGHT_LAYERS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 uv         : TEXCOORD0;
                float4 color      : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS  : SV_POSITION;
                float2 uv          : TEXCOORD0;
                float3 positionWS  : TEXCOORD1;
                float3 normalWS    : TEXCOORD2;
                float4 tangentWS   : TEXCOORD3;
                float4 color       : COLOR;
                float  fogFactor   : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            TEXTURE2D(_BaseMap);  SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap);  SAMPLER(sampler_BumpMap);
            TEXTURE2D(_MaskMap);  SAMPLER(sampler_MaskMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float4 _BaseMap_ST;
                float  _BumpScale;
                float  _Metallic;
                float  _Smoothness;
                float  _OcclusionStrength;
                float  _UseTriplanar;
                float  _TriplanarScale;
                float  _TriplanarSharpness;
                float4 _EdgeWearColor;
                float  _RustAmount;
                float  _VertexAOStrength;
            CBUFFER_END

            Varyings Vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);

                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs nrmInputs = GetVertexNormalInputs(IN.normalOS, IN.tangentOS);

                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS = NormalizeNormalPerVertex(nrmInputs.normalWS);
                OUT.tangentWS = float4(nrmInputs.tangentWS, IN.tangentOS.w);
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.color = IN.color;
                OUT.fogFactor = ComputeFogFactor(posInputs.positionCS.z);
                return OUT;
            }

            float3 BlendTriplanarWeights(float3 nrmWS, float sharpness)
            {
                float3 w = pow(max(abs(nrmWS), 1e-4), sharpness);
                return w / (w.x + w.y + w.z);
            }

            float3 SampleTriplanarNormalWS(float3 posWS, float3 nrmWS, float scale, float3 weights, float bumpScale)
            {
                float2 uvX = posWS.zy * scale;
                float2 uvY = posWS.xz * scale;
                float2 uvZ = posWS.xy * scale;

                float3 tX = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, uvX), bumpScale);
                float3 tY = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, uvY), bumpScale);
                float3 tZ = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, uvZ), bumpScale);

                // UDN-style world normal swizzle per projection plane
                float3 nX = float3(tX.z * sign(nrmWS.x), tX.y, tX.x);
                float3 nY = float3(tY.x, tY.z * sign(nrmWS.y), tY.y);
                float3 nZ = float3(tZ.x, tZ.y, tZ.z * sign(nrmWS.z));

                return normalize(nX * weights.x + nY * weights.y + nZ * weights.z);
            }

            half4 Frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);

                float3 nrmWS = normalize(IN.normalWS);
                float3 triW = BlendTriplanarWeights(nrmWS, _TriplanarSharpness);

                float2 uvX = IN.positionWS.zy * _TriplanarScale;
                float2 uvY = IN.positionWS.xz * _TriplanarScale;
                float2 uvZ = IN.positionWS.xy * _TriplanarScale;

                // UV sample
                half4 albUV  = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv);
                half4 mskUV  = SAMPLE_TEXTURE2D(_MaskMap, sampler_MaskMap, IN.uv);
                float3 tsNrm = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, IN.uv), _BumpScale);

                float3 bitangentWS = cross(nrmWS, IN.tangentWS.xyz) * IN.tangentWS.w;
                float3x3 tbn = float3x3(normalize(IN.tangentWS.xyz), normalize(bitangentWS), nrmWS);
                float3 uvWorldNrm = normalize(mul(tsNrm, tbn));

                // Triplanar sample
                half4 albTri = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uvX) * triW.x
                             + SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uvY) * triW.y
                             + SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uvZ) * triW.z;
                half4 mskTri = SAMPLE_TEXTURE2D(_MaskMap, sampler_MaskMap, uvX) * triW.x
                             + SAMPLE_TEXTURE2D(_MaskMap, sampler_MaskMap, uvY) * triW.y
                             + SAMPLE_TEXTURE2D(_MaskMap, sampler_MaskMap, uvZ) * triW.z;
                float3 triWorldNrm = SampleTriplanarNormalWS(IN.positionWS, nrmWS, _TriplanarScale, triW, _BumpScale);

                half4 albedoSample = lerp(albUV, albTri, _UseTriplanar);
                half4 maskSample   = lerp(mskUV, mskTri, _UseTriplanar);
                float3 finalNrmWS  = normalize(lerp(uvWorldNrm, triWorldNrm, _UseTriplanar));

                // Macro grime/rust variation over world XZ + baked corner/junction vertex AO
                float macroNoise = frac(sin(dot(floor(IN.positionWS.xz * 2.5), float2(12.9898, 78.233))) * 43758.5453);
                float wearFactor = saturate(maskSample.b * _RustAmount + (1.0 - IN.color.r) * 0.45 * _RustAmount + macroNoise * 0.08 * _RustAmount);
                float3 albedo = lerp(albedoSample.rgb * _BaseColor.rgb, _EdgeWearColor.rgb, wearFactor * 0.65);

                float vertexAO = lerp(1.0, saturate(IN.color.r), _VertexAOStrength);
                float texAO = lerp(1.0, maskSample.g, _OcclusionStrength);
                float combinedAO = vertexAO * texAO;

                InputData inputData = (InputData)0;
                inputData.positionWS = IN.positionWS;
                inputData.positionCS = IN.positionCS;
                inputData.normalWS = finalNrmWS;
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(IN.positionWS);
                inputData.shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                inputData.fogCoord = InitializeInputDataFog(float4(IN.positionWS, 1.0), IN.fogFactor);
                inputData.bakedGI = SampleSH(finalNrmWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(IN.positionCS);

                SurfaceData surfaceData = (SurfaceData)0;
                surfaceData.albedo = albedo;
                surfaceData.metallic = saturate(maskSample.r * _Metallic * (1.0 - wearFactor * 0.55));
                surfaceData.smoothness = saturate(maskSample.a * _Smoothness * (1.0 - wearFactor * 0.40));
                surfaceData.normalTS = float3(0, 0, 1);
                surfaceData.occlusion = combinedAO;
                surfaceData.alpha = 1.0;

                half4 color = UniversalFragmentPBR(inputData, surfaceData);
                color.rgb = MixFog(color.rgb, inputData.fogCoord);
                return color;
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma vertex ShadowPassVertex
            #pragma fragment ShadowPassFragment
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/ShadowCasterPass.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R
            Cull Back

            HLSLPROGRAM
            #pragma vertex DepthOnlyVertex
            #pragma fragment DepthOnlyFragment
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/DepthOnlyPass.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }

            ZWrite On
            Cull Back

            HLSLPROGRAM
            #pragma vertex DepthNormalsVertex
            #pragma fragment DepthNormalsFragment
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/DepthNormalsPass.hlsl"
            ENDHLSL
        }
    }
    FallBack "Universal Render Pipeline/Lit"
}
