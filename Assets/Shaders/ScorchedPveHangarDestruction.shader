Shader "Scorched/Environment/PveHangarDestruction"
{
    Properties
    {
        _BaseColor ("Base Color", Color) = (0.45, 0.47, 0.50, 1)
        _BaseMap ("Albedo", 2D) = "white" {}
        _FractureProgress ("Fracture Progress (0-1)", Range(0.0, 1.0)) = 0.0
        _CollapseCutout ("Structural Tear Cutout (0-1)", Range(0.0, 1.0)) = 0.0
        _BuckleAmplitude ("Buckle Warp Amplitude", Range(0.0, 2.0)) = 0.35
        _CharTint ("Charred Soot Tint", Color) = (0.09, 0.08, 0.08, 1)
        _EmberEdgeColor ("Hot Fracture Seam Color", Color) = (2.8, 0.85, 0.14, 1)
        _CrackScale ("Fracture Cell Scale", Float) = 1.65
        _Smoothness ("Wet Scorched Smoothness", Range(0.0, 1.0)) = 0.55
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "TransparentCutout"
            "Queue" = "AlphaTest"
            "RenderPipeline" = "UniversalPipeline"
        }
        LOD 200

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            Cull Off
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
                float  fogFactor  : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                float4 _BaseMap_ST;
                float _FractureProgress;
                float _CollapseCutout;
                float _BuckleAmplitude;
                half4 _CharTint;
                half4 _EmberEdgeColor;
                float _CrackScale;
                half _Smoothness;
            CBUFFER_END

            float2 Hash22(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * float3(0.1031, 0.1030, 0.0973));
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.xx + p3.yz) * p3.zy);
            }

            // Procedural Voronoi edge distance for jagged steel/concrete fracture lines (no external noise texture dependency)
            void VoronoiCrack(float2 p, out float cellId, out float edgeDist)
            {
                float2 n = floor(p);
                float2 f = frac(p);

                float md = 8.0;
                float2 mr = 0.0;
                float2 mg = 0.0;

                [unroll]
                for (int j = -1; j <= 1; j++)
                {
                    [unroll]
                    for (int i = -1; i <= 1; i++)
                    {
                        float2 g = float2((float)i, (float)j);
                        float2 o = Hash22(n + g);
                        float2 r = g + o - f;
                        float d = dot(r, r);
                        if (d < md)
                        {
                            md = d;
                            mr = r;
                            mg = g;
                        }
                    }
                }

                cellId = frac(sin(dot(n + mg, float2(127.1, 311.7))) * 43758.5453);

                md = 8.0;
                [unroll]
                for (int j2 = -1; j2 <= 1; j2++)
                {
                    [unroll]
                    for (int i2 = -1; i2 <= 1; i2++)
                    {
                        float2 g = mg + float2((float)i2, (float)j2);
                        float2 o = Hash22(n + g);
                        float2 r = g + o - f;
                        if (dot(mr - r, mr - r) > 0.00001)
                        {
                            md = min(md, dot(0.5 * (mr + r), normalize(r - mr)));
                        }
                    }
                }
                edgeDist = md;
            }

            Varyings Vert(Attributes IN)
            {
                Varyings OUT = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                float3 posOS = IN.positionOS.xyz;
                float3 preWS = TransformObjectToWorld(posOS);

                // Structural stress buckling & jagged panel warp during collapse
                float frac01 = saturate(_FractureProgress);
                float warpSeed = sin(preWS.x * 0.72 + preWS.z * 0.58) * cos(preWS.y * 1.15 - preWS.x * 0.41);
                float3 buckleDir = normalize(float3(warpSeed, -1.65, cos(preWS.z * 0.85))) * _BuckleAmplitude * frac01 * frac01;
                float jitter = sin(preWS.x * 3.1 + preWS.y * 4.3 + preWS.z * 2.7) * 0.09 * frac01;
                posOS += TransformWorldToObjectDir(buckleDir + IN.normalOS * jitter);

                VertexPositionInputs posInputs = GetVertexPositionInputs(posOS);
                VertexNormalInputs nrmInputs = GetVertexNormalInputs(IN.normalOS, IN.tangentOS);

                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS = nrmInputs.normalWS;
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.fogFactor = ComputeFogFactor(OUT.positionCS.z);
                return OUT;
            }

            half4 Frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                float2 triUV = (IN.positionWS.xy + IN.positionWS.zy * 0.73) * _CrackScale;
                float cellId, edgeDist;
                VoronoiCrack(triUV, cellId, edgeDist);

                float frac01 = saturate(_FractureProgress);
                float cut01 = saturate(_CollapseCutout);

                // Jagged tear cutout: progressive shattered holes starting along stress seams
                float breakThreshold = cellId * 0.65 + edgeDist * 0.55;
                float holeAlpha = breakThreshold - (cut01 * 1.05);
                clip(holeAlpha);

                // Crack line & glowing fractured edge
                float crackWidth = lerp(0.02, 0.16, frac01);
                float crackMask = 1.0 - smoothstep(0.0, crackWidth, edgeDist);
                float tearEdge = 1.0 - smoothstep(0.0, 0.085, holeAlpha);

                half4 albedoTex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv);
                half3 litRgb = albedoTex.rgb * _BaseColor.rgb;
                half3 charred = lerp(litRgb, litRgb * 0.32 + _CharTint.rgb * 0.68, saturate(frac01 * 0.88 + crackMask * 0.5));
                half3 emberGlow = _EmberEdgeColor.rgb * saturate(tearEdge * cut01 * 1.4 + crackMask * frac01 * 0.65);

                float3 nWS = normalize(IN.normalWS);
                InputData inputData = (InputData)0;
                inputData.positionWS = IN.positionWS;
                inputData.positionCS = IN.positionCS;
                inputData.normalWS = nWS;
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(IN.positionWS);
                inputData.shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                inputData.fogCoord = InitializeInputDataFog(float4(IN.positionWS, 1.0), IN.fogFactor);
                inputData.bakedGI = SampleSH(nWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(IN.positionCS);

                SurfaceData surfaceData = (SurfaceData)0;
                surfaceData.albedo = charred;
                surfaceData.metallic = 0.28;
                surfaceData.smoothness = lerp(0.25, _Smoothness, frac01);
                surfaceData.normalTS = float3(0, 0, 1);
                surfaceData.emission = emberGlow;
                surfaceData.occlusion = lerp(1.0, 0.25, crackMask);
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
            Cull Off

            HLSLPROGRAM
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            struct ShadowAttr
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct ShadowVar
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                float4 _BaseMap_ST;
                float _FractureProgress;
                float _CollapseCutout;
                float _BuckleAmplitude;
                half4 _CharTint;
                half4 _EmberEdgeColor;
                float _CrackScale;
                half _Smoothness;
            CBUFFER_END

            float Hash12(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            ShadowVar ShadowVert(ShadowAttr IN)
            {
                ShadowVar OUT = (ShadowVar)0;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                float3 posWS = TransformObjectToWorld(IN.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.positionWS = posWS;
                OUT.positionCS = TransformWorldToHClip(ApplyShadowBias(posWS, normalWS, _MainLightPosition.xyz));
                return OUT;
            }

            half4 ShadowFrag(ShadowVar IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                if (_CollapseCutout > 0.001)
                {
                    float n = Hash12(floor((IN.positionWS.xy + IN.positionWS.zy * 0.73) * _CrackScale));
                    clip(n - (_CollapseCutout * 0.95));
                }
                return 0;
            }
            ENDHLSL
        }
    }
    FallBack "Universal Render Pipeline/Lit"
}
