Shader "Scorched/Environment/ScorchedFloodCollapse"
{
    Properties
    {
        _BaseColor ("Base Color", Color) = (0.36, 0.38, 0.40, 1)
        _BaseMap ("Albedo / Debris Atlas", 2D) = "white" {}
        _CrackNormalMap ("Structural Fracture Normal", 2D) = "bump" {}
        _CrackIntensity ("Fracture Progression (0-1)", Range(0.0, 1.0)) = 0.0
        _WaterlogLevel ("Waterlogged Wetness (0-1)", Range(0.0, 1.0)) = 0.0
        _FractureSeamColor ("Flood Seepage Seam Color", Color) = (0.16, 0.42, 0.56, 1)
        _Smoothness ("Wet Gloss Smoothness", Range(0.0, 1.0)) = 0.65
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "Geometry"
            "RenderPipeline" = "UniversalPipeline"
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
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS   : TEXCOORD2;
                float4 tangentWS  : TEXCOORD3;
                float  fogFactor  : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            TEXTURE2D(_BaseMap);        SAMPLER(sampler_BaseMap);
            TEXTURE2D(_CrackNormalMap); SAMPLER(sampler_CrackNormalMap);

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                float4 _BaseMap_ST;
                float _CrackIntensity;
                float _WaterlogLevel;
                half4 _FractureSeamColor;
                half _Smoothness;
            CBUFFER_END

            Varyings Vert(Attributes IN)
            {
                Varyings OUT = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs nrmInputs = GetVertexNormalInputs(IN.normalOS, IN.tangentOS);

                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS = nrmInputs.normalWS;
                OUT.tangentWS = float4(nrmInputs.tangentWS, IN.tangentOS.w);
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.fogFactor = ComputeFogFactor(OUT.positionCS.z);
                return OUT;
            }

            half4 Frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                half4 albedoTex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv);
                float2 worldCrackUV = IN.positionWS.xy * 0.28 + IN.positionWS.zy * 0.28;
                half3 crackNrm = UnpackNormalScale(
                    SAMPLE_TEXTURE2D(_CrackNormalMap, sampler_CrackNormalMap, worldCrackUV),
                    lerp(0.25, 2.2, _CrackIntensity));

                float crackMask = saturate(length(crackNrm.xy) * 1.45 * _CrackIntensity);
                half wetDarken = lerp(1.0, 0.48, saturate(_WaterlogLevel));

                half3 baseRgb = albedoTex.rgb * _BaseColor.rgb * wetDarken;
                baseRgb = lerp(baseRgb, baseRgb * 0.22 + _FractureSeamColor.rgb * 0.55, crackMask);

                float3 tWS = normalize(IN.tangentWS.xyz);
                float3 nWS = normalize(IN.normalWS);
                float3 bWS = cross(nWS, tWS) * IN.tangentWS.w;
                float3 finalN = normalize(tWS * crackNrm.x + bWS * crackNrm.y + nWS * crackNrm.z);

                InputData inputData = (InputData)0;
                inputData.positionWS = IN.positionWS;
                inputData.positionCS = IN.positionCS;
                inputData.normalWS = finalN;
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(IN.positionWS);
                inputData.shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                inputData.fogCoord = InitializeInputDataFog(float4(IN.positionWS, 1.0), IN.fogFactor);
                inputData.bakedGI = SampleSH(finalN);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(IN.positionCS);

                SurfaceData surfaceData = (SurfaceData)0;
                surfaceData.albedo = baseRgb;
                surfaceData.metallic = 0.08;
                surfaceData.smoothness = saturate(lerp(0.22, _Smoothness, saturate(_WaterlogLevel + crackMask * 0.5)));
                surfaceData.normalTS = float3(0, 0, 1);
                surfaceData.occlusion = lerp(1.0, 0.35, crackMask);
                surfaceData.alpha = 1.0;

                half4 col = UniversalFragmentPBR(inputData, surfaceData);
                col.rgb = MixFog(col.rgb, inputData.fogCoord);
                return col;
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
    }
    FallBack "Universal Render Pipeline/Lit"
}
