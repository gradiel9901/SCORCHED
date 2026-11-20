Shader "Scorched/Environment/ExtractionPadConduit"
{
    Properties
    {
        [MainTexture] _MainTex ("Deck Albedo (RGB)", 2D) = "gray" {}
        _BaseColor ("Base Metal / Concrete Tint", Color) = (0.72, 0.72, 0.72, 1.0)
        _Metallic ("Metallic", Range(0.0, 1.0)) = 0.45
        _Smoothness ("Smoothness", Range(0.0, 1.0)) = 0.42

        [Header(Emissive Conduit Circuit)]
        [HDR] _ConduitColor ("Conduit Amber/Cyan Glow", Color) = (1.0, 0.52, 0.10, 1.0)
        [HDR] _PulseSecondaryColor ("Secondary Beacon Cyan", Color) = (0.18, 0.92, 0.88, 1.0)
        _ScrollSpeed ("Conduit Scroll Speed", Range(-4.0, 4.0)) = 0.85
        _PulseFrequency ("Pulse Frequency", Range(0.2, 8.0)) = 2.2
        _ConduitWidth ("Ring Band Sharpness", Range(1.0, 20.0)) = 7.5
        _GlowIntensity ("Glow Intensity", Range(0.2, 10.0)) = 2.6
        _DeliveryBoost ("Delivery Burst Boost", Range(0.0, 5.0)) = 0.0
        _StateGlowScale ("Pad State Glow Scale (Closed/Open/CD)", Range(0.0, 3.0)) = 1.0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "Geometry"
            "RenderPipeline" = "UniversalPipeline"
        }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile _ _LIGHT_LAYERS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float3 posWS      : TEXCOORD1;
                float3 normalWS   : TEXCOORD2;
                float fogCoord    : TEXCOORD3;
            };

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4 _BaseColor;
                float _Metallic;
                float _Smoothness;
                half4 _ConduitColor;
                half4 _PulseSecondaryColor;
                float _ScrollSpeed;
                float _PulseFrequency;
                float _ConduitWidth;
                float _GlowIntensity;
                float _DeliveryBoost;
                float _StateGlowScale;
            CBUFFER_END

            Varyings vert(Attributes input)
            {
                Varyings o;
                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS.xyz);
                o.positionCS = posInputs.positionCS;
                o.posWS = posInputs.positionWS;
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                o.uv = TRANSFORM_TEX(input.uv, _MainTex);
                o.fogCoord = ComputeFogFactor(posInputs.positionCS.z);
                return o;
            }

            half4 frag(Varyings input) : SV_Target
            {
                half4 albedoTex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv);
                half3 baseAlbedo = albedoTex.rgb * _BaseColor.rgb;

                // Basic directional URP lighting so pad matches desert environment sunlight + shadows
                InputData lightingInput = (InputData)0;
                lightingInput.positionWS = input.posWS;
                lightingInput.normalWS = normalize(input.normalWS);
                lightingInput.viewDirectionWS = GetWorldSpaceNormalizeViewDir(input.posWS);
                lightingInput.fogCoord = input.fogCoord;

                SurfaceData surface = (SurfaceData)0;
                surface.albedo = baseAlbedo;
                surface.metallic = _Metallic;
                surface.smoothness = _Smoothness;
                surface.occlusion = 1.0h;
                surface.alpha = 1.0h;

                // Radial & UV scrolling emissive conduit energy pattern
                float2 centeredUV = input.uv * 2.0 - 1.0;
                float radial = length(centeredUV);
                float angle = atan2(centeredUV.y, centeredUV.x);

                // Extract bright warm/cyan conduit channels already painted on deck texture + procedural sweep
                float texGlowMask = saturate((max(albedoTex.r, albedoTex.b) - albedoTex.g * 0.45) * 1.4);
                float ringWave = pow(saturate(sin(radial * 14.0 - _Time.y * _ScrollSpeed * 3.0) * 0.5 + 0.5), _ConduitWidth);
                float spokeWave = saturate(cos(angle * 6.0) * 0.5 + 0.5) * step(0.18, radial) * step(radial, 0.94);
                float outerRimGlow = smoothstep(0.82, 0.92, radial) * (1.0 - smoothstep(0.95, 1.0, radial));

                float pulse = 0.72 + 0.28 * sin(_Time.y * _PulseFrequency);
                float emissiveMask = saturate(texGlowMask * (0.65 + 0.6 * ringWave) + outerRimGlow * (0.75 + 0.5 * ringWave) + spokeWave * ringWave * 0.45);

                float cyanBlend = saturate(sin(_Time.y * 1.3 + radial * 4.0) * 0.5 + 0.5);
                half3 activeGlowColor = lerp(_ConduitColor.rgb, _PulseSecondaryColor.rgb, cyanBlend * 0.45 + _DeliveryBoost * 0.15);

                surface.emission = activeGlowColor * emissiveMask * (_GlowIntensity * _StateGlowScale + _DeliveryBoost * 2.2) * pulse;

                half4 finalCol = UniversalFragmentPBR(lightingInput, surface);
                finalCol.rgb = MixFog(finalCol.rgb, input.fogCoord);
                return finalCol;
            }
            ENDHLSL
        }
    }
    FallBack "Universal Render Pipeline/Lit"
}

