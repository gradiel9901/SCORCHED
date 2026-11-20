Shader "Scorched/Cosmetics/GhostRiderSkull"
{
    Properties
    {
        _BaseColor ("Bone Tint", Color) = (0.86, 0.78, 0.66, 1)
        _BaseMap ("Charred Bone Albedo", 2D) = "white" {}
        _BumpMap ("Bone Fracture Normal", 2D) = "bump" {}
        _TriplanarScale ("Bone Detail Scale", Float) = 6.5
        _BumpScale ("Normal Strength", Range(0.0, 2.5)) = 1.45
        _CharColor ("Scorched Soot Tint", Color) = (0.04, 0.03, 0.03, 1)
        _EmberColor ("Hellfire Fissure Color", Color) = (4.2, 1.05, 0.10, 1)
        _CrackGlow ("Molten Crack Intensity", Range(0.0, 4.0)) = 1.45
        _FlickerSpeed ("Hellfire Flicker Speed", Float) = 5.2
        _Metallic ("Metallic", Range(0.0, 1.0)) = 0.06
        _Smoothness ("Bone Smoothness", Range(0.0, 1.0)) = 0.56
        _FresnelRimColor ("Heat Rim Glow", Color) = (1.85, 0.42, 0.06, 1)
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
                float2 uv         : TEXCOORD0;
                float4 color      : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 positionOS : TEXCOORD1;
                float3 normalOS   : TEXCOORD2;
                float3 normalWS   : TEXCOORD3;
                float4 vcol       : COLOR;
                float  fogFactor  : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                float4 _BaseMap_ST;
                float _TriplanarScale;
                half _BumpScale;
                half4 _CharColor;
                half4 _EmberColor;
                float _CrackGlow;
                float _FlickerSpeed;
                half _Metallic;
                half _Smoothness;
                half4 _FresnelRimColor;
            CBUFFER_END

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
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

            half3 SampleTriplanarAlbedo(float3 posOS, float3 blendW)
            {
                float3 sc = posOS * _TriplanarScale;
                half3 cx = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, sc.zy).rgb;
                half3 cy = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, sc.xz).rgb;
                half3 cz = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, sc.xy).rgb;
                return cx * blendW.x + cy * blendW.y + cz * blendW.z;
            }

            float3 SampleTriplanarWorldNormal(float3 posOS, float3 nOS, float3 nWS, float3 blendW)
            {
                float3 sc = posOS * _TriplanarScale;
                half3 tx = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, sc.zy), _BumpScale);
                half3 ty = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, sc.xz), _BumpScale);
                half3 tz = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, sc.xy), _BumpScale);

                // UDN-style object-space normal perturbation converted to world space
                float3 nx = float3(0, tx.y, tx.x);
                float3 ny = float3(ty.x, 0, ty.y);
                float3 nz = float3(tz.x, tz.y, 0);
                float3 perturbedOS = normalize(nOS + nx * blendW.x + ny * blendW.y + nz * blendW.z);
                return normalize(TransformObjectToWorldNormal(perturbedOS));
            }

            Varyings Vert(Attributes IN)
            {
                Varyings OUT = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.positionOS = IN.positionOS.xyz;
                OUT.normalOS = normalize(IN.normalOS);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.vcol = IN.color;
                OUT.fogFactor = ComputeFogFactor(OUT.positionCS.z);
                return OUT;
            }

            half4 Frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                float3 nOS = normalize(IN.normalOS);
                float3 blendW = pow(abs(nOS), 4.0);
                blendW /= max(dot(blendW, float3(1.0, 1.0, 1.0)), 1e-4);

                half3 albedoSample = SampleTriplanarAlbedo(IN.positionOS, blendW);
                float3 finalN = SampleTriplanarWorldNormal(IN.positionOS, nOS, normalize(IN.normalWS), blendW);

                // Vertex channels baked during high-res SDF sculpt:
                // R = Cavity/Soot AO (0 = deep sockets/nasal hollow/inter-dental gaps, 1 = raised bone/teeth)
                // G = Hellfire fissure/socket heat mask (1 = deep orbit ember/crown magma)
                // B = Enamel/Tooth mask (1 = teeth enamel, 0 = bone/soot)
                float boneAO = saturate(IN.vcol.r);
                float heatMask = saturate(IN.vcol.g);
                float toothMask = saturate(IN.vcol.b);

                // Micro-pitted bone grain + razor-thin scorched magma fractures
                float grain = Noise2D(IN.positionOS.xy * 75.0 + IN.positionOS.zy * 52.0);
                float t = _Time.y * _FlickerSpeed;
                float vein1 = Noise2D(IN.positionOS.xy * 46.0 + float2(0.0, -t * 0.08));
                float vein2 = Noise2D(IN.positionOS.zy * 54.0 + float2(t * 0.06, -t * 0.11));
                float crackLine = smoothstep(0.84, 0.96, 1.0 - abs(vein1 - vein2) * 14.0);
                float pulse = 0.82 + 0.18 * sin(t + IN.positionOS.y * 16.0 + vein1 * 4.0);

                half3 rawBone = albedoSample * _BaseColor.rgb * lerp(0.86, 1.14, grain);
                half3 ivoryTooth = half3(0.94, 0.88, 0.74) * lerp(0.92, 1.08, grain);
                half3 boneTone = lerp(rawBone, ivoryTooth, toothMask);
                half3 scorched = lerp(_CharColor.rgb, boneTone, smoothstep(0.06, 0.64, boneAO));

                float3 viewDir = GetWorldSpaceNormalizeViewDir(IN.positionWS);
                float ndotv = saturate(dot(finalN, viewDir));
                float fresnel = pow(1.0 - ndotv, 3.6);

                // Keep fractures crisp & localized to sockets, crown, and fine cracks so bone anatomy pops
                float crackIntensity = crackLine * (1.0 - toothMask) * (0.18 + 0.82 * saturate(IN.positionOS.y * 4.2));
                float totalEmber = saturate(heatMask * 1.15 + crackIntensity * 0.42) * pulse;
                half3 emission = _EmberColor.rgb * (totalEmber * _CrackGlow) + _FresnelRimColor.rgb * (fresnel * 0.28 * pulse);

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
                surfaceData.albedo = scorched;
                surfaceData.metallic = lerp(_Metallic, 0.02h, toothMask);
                surfaceData.smoothness = lerp(0.14h, lerp(_Smoothness, 0.78h, toothMask), boneAO);
                surfaceData.normalTS = float3(0, 0, 1);
                surfaceData.emission = emission;
                surfaceData.occlusion = lerp(0.28h, 1.0h, boneAO);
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
