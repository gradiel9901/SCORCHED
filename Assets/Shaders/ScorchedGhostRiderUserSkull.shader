Shader "Scorched/Cosmetics/GhostRiderUserSkull"
{
    Properties
    {
        _MainTex ("Skull Albedo", 2D) = "white" {}
        _BumpMap ("Skull Normal", 2D) = "bump" {}
        _RoughnessMap ("Skull Roughness", 2D) = "gray" {}
        _BaseColor ("Scorched Bone Tint", Color) = (0.48, 0.42, 0.38, 1)
        _SootDarkness ("Char Contrast", Range(0.2, 2.5)) = 1.45
        _BumpScale ("Normal Strength", Range(0.0, 2.5)) = 1.35
        _SmoothnessScale ("Specular Sheen", Range(0.1, 1.5)) = 0.85
        _EmberColor ("Hellfire Glow Color", Color) = (4.8, 1.35, 0.14, 1)
        _CoreHeatColor ("White-Hot Jaw/Throat Color", Color) = (6.5, 3.2, 0.45, 1)
        _RimHeat ("Backlit Flame Rim Intensity", Range(0.0, 4.0)) = 2.15
        _JawGlow ("Jaw & Cracks Furnace Glow", Range(0.0, 4.0)) = 2.40
        _FlickerSpeed ("Hellfire Flicker Speed", Float) = 6.2
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "Geometry"
            "RenderPipeline" = "UniversalPipeline"
        }
        LOD 250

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
                float3 positionOS : TEXCOORD2;
                float3 normalWS   : TEXCOORD3;
                float4 tangentWS  : TEXCOORD4;
                float  fogFactor  : TEXCOORD5;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
            TEXTURE2D(_RoughnessMap); SAMPLER(sampler_RoughnessMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4 _BaseColor;
                float _SootDarkness;
                half _BumpScale;
                float _SmoothnessScale;
                half4 _EmberColor;
                half4 _CoreHeatColor;
                float _RimHeat;
                float _JawGlow;
                float _FlickerSpeed;
            CBUFFER_END

            float Hash21(float2 p)
            {
                p = frac(p * float2(127.1, 311.7));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float Noise2D(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = Hash21(i);
                float b = Hash21(i + float2(1.0, 0.0));
                float c = Hash21(i + float2(0.0, 1.0));
                float d = Hash21(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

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
                OUT.positionOS = IN.positionOS.xyz;
                OUT.normalWS = nrmInputs.normalWS;
                OUT.tangentWS = float4(nrmInputs.tangentWS, IN.tangentOS.w);
                OUT.uv = TRANSFORM_TEX(IN.uv, _MainTex);
                OUT.fogFactor = ComputeFogFactor(OUT.positionCS.z);
                return OUT;
            }

            half4 Frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                half4 albedoTex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, IN.uv);
                half3 tangentNrm = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, IN.uv), _BumpScale);
                half roughSample = SAMPLE_TEXTURE2D(_RoughnessMap, sampler_RoughnessMap, IN.uv).r;

                float3 tWS = normalize(IN.tangentWS.xyz);
                float3 nWS = normalize(IN.normalWS);
                float3 bWS = cross(nWS, tWS) * IN.tangentWS.w;
                float3 finalN = normalize(tWS * tangentNrm.x + bWS * tangentNrm.y + nWS * tangentNrm.z);

                // Dark scorched charcoal contrast matching blackened Ghost Rider bone
                half3 scorchedAlbedo = pow(max(albedoTex.rgb, 0.001h), _SootDarkness) * _BaseColor.rgb;
                // Darken temples/back crown further where flames roast the bone (NOTE: HLSL smoothstep requires edge0 < edge1!)
                float rearScorch = 1.0 - smoothstep(-0.04, 0.05, IN.positionOS.z);
                scorchedAlbedo *= lerp(1.0h, 0.35h, rearScorch * 0.85h);

                float3 viewDir = GetWorldSpaceNormalizeViewDir(IN.positionWS);
                float ndotv = saturate(dot(finalN, viewDir));
                float fresnel = pow(1.0 - ndotv, 2.75);

                float t = _Time.y * _FlickerSpeed;
                float flicker = 0.82 + 0.18 * sin(t + IN.positionOS.y * 22.0 + IN.positionOS.x * 18.0);

                // Blazing cracks along jaw + inner oral/throat cavity ONLY (keeps outer teeth & chin bone crisp dark!)
                float innerMouthGlow = (1.0 - smoothstep(-0.075, -0.025, IN.positionOS.y)) * (1.0 - smoothstep(0.032, 0.068, IN.positionOS.z));
                float vein1 = Noise2D(IN.positionOS.xy * 58.0 + float2(0, -t * 0.08));
                float vein2 = Noise2D(IN.positionOS.zy * 64.0 + float2(t * 0.06, -t * 0.12));
                float fineCracks = smoothstep(0.88, 0.97, 1.0 - abs(vein1 - vein2) * 16.0);
                float jawCracks = fineCracks * (1.0 - smoothstep(-0.08, 0.01, IN.positionOS.y));

                // Pitch-black orbital cavity with subtle deep ember reflection at very back
                float orbitDist = length(float2(abs(IN.positionOS.x) - 0.028, IN.positionOS.y - 0.010));
                float orbitWallHeat = (1.0 - smoothstep(0.008, 0.022, orbitDist)) * (1.0 - smoothstep(0.038, 0.056, IN.positionOS.z));

                // Flame backlit rim along crown, temples, cheekbones, and jawline
                float rimMask = fresnel * smoothstep(-0.09, 0.08, IN.positionOS.y);

                half3 emission =
                    _EmberColor.rgb * (rimMask * _RimHeat * flicker + orbitWallHeat * 0.30) +
                    _CoreHeatColor.rgb * ((innerMouthGlow * 0.45 + jawCracks * 0.85) * _JawGlow * flicker);

                InputData inputData = (InputData)0;
                inputData.positionWS = IN.positionWS;
                inputData.positionCS = IN.positionCS;
                inputData.normalWS = finalN;
                inputData.viewDirectionWS = viewDir;
                inputData.shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                inputData.fogCoord = InitializeInputDataFog(float4(IN.positionWS, 1.0), IN.fogFactor);
                inputData.bakedGI = SampleSH(finalN);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(IN.positionCS);

                SurfaceData surfaceData = (SurfaceData)0;
                surfaceData.albedo = scorchedAlbedo;
                surfaceData.metallic = 0.12h;
                surfaceData.smoothness = saturate((1.0h - roughSample) * _SmoothnessScale);
                surfaceData.normalTS = float3(0, 0, 1);
                surfaceData.emission = emission;
                surfaceData.occlusion = 1.0h;
                surfaceData.alpha = 1.0h;

                half4 col = UniversalFragmentPBR(inputData, surfaceData);
                col.rgb = MixFog(col.rgb, IN.fogFactor);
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

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/ShadowCasterPass.hlsl"
            ENDHLSL
        }
    }
}
