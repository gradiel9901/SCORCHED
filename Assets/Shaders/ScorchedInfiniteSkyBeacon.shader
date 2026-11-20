Shader "Scorched/VFX/InfiniteSkyBeacon"
{
    Properties
    {
        [Header(Minecraft Style Endless Atmospheric Beacon)]
        [HDR] _CoreColor ("Core White Hot Color", Color) = (1.0, 1.0, 1.0, 1.0)
        [HDR] _AuraColor ("Outer Plasma Color Cyan Amber", Color) = (0.22, 0.95, 1.0, 1.0)
        [HDR] _SecondaryColor ("Helix Energy Color Solar Amber", Color) = (1.0, 0.72, 0.18, 1.0)
        _Intensity ("HDR Brightness Multiplier", Range(0.5, 12.0)) = 4.2
        _AlphaMultiplier ("Opacity Multiplier", Range(0.05, 1.0)) = 0.72

        [Header(Edge Softening and Volumetric Falloff)]
        _EdgeSoftness ("Fresnel Edge Softness", Range(0.5, 8.0)) = 2.4
        _HelixMix ("Outer Aura Blend", Range(0.0, 1.0)) = 0.25

        [Header(Upward Scrolling Energy Bands)]
        _BandFrequency ("Energy Band Spatial Frequency", Range(0.02, 1.0)) = 0.15
        _ScrollSpeed ("Upward Scroll Speed", Range(0.1, 10.0)) = 2.5
        _HelixTwist ("Helix Spiral Frequency", Range(0.0, 1.0)) = 0.22
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent+120"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "InfiniteBeaconPass"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha One
            ZWrite Off
            Cull Off
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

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
                float3 posOS      : TEXCOORD1;
                float3 normalWS   : TEXCOORD2;
                float3 viewDirWS  : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _CoreColor;
                half4 _AuraColor;
                half4 _SecondaryColor;
                float _Intensity;
                float _AlphaMultiplier;
                float _EdgeSoftness;
                float _HelixMix;
                float _BandFrequency;
                float _ScrollSpeed;
                float _HelixTwist;
            CBUFFER_END

            Varyings vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = posInputs.positionCS;
                output.uv = input.uv;
                output.posOS = input.positionOS.xyz;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.viewDirWS = GetWorldSpaceViewDir(posInputs.positionWS);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);

                float3 nWS = normalize(input.normalWS);
                float3 vWS = normalize(input.viewDirWS);

                // Smooth Fresnel silhouette so cylinder sides dissolve volumetrically with zero sharp edges
                float ndotv = abs(dot(nWS, vWS));
                float fresnel = pow(saturate(ndotv), _EdgeSoftness);

                // Smoothly anchor at base emitter (Y: 0 -> 1.2m) and stretch cleanly to 2500m zenith
                float baseFade = smoothstep(0.0, 1.2, input.posOS.y);
                float skyFade = 1.0 - smoothstep(2250.0, 2500.0, input.posOS.y);

                // Dual-octave upward scrolling Minecraft-style plasma rings + helical ribbon
                float primaryBand = frac(input.posOS.y * _BandFrequency - _Time.y * _ScrollSpeed);
                float ringPulse = sin(primaryBand * 6.2831853) * 0.5 + 0.5;
                ringPulse = pow(ringPulse, 1.8);

                float secondaryBand = frac(input.posOS.y * (_BandFrequency * 0.37) - _Time.y * (_ScrollSpeed * 0.65));
                float slowWave = 0.65 + 0.35 * sin(secondaryBand * 6.2831853);

                float angle = input.uv.x * 6.2831853;
                float helixWave = sin(angle * 2.0 + input.posOS.y * _HelixTwist - _Time.y * (_ScrollSpeed * 1.4)) * 0.5 + 0.5;
                helixWave = pow(helixWave, 3.0);

                // Combine white-hot inner core with blazing cyan/amber plasma aura
                half3 plasmaCol = lerp(_AuraColor.rgb, _SecondaryColor.rgb, helixWave * 0.55);
                half3 beaconCol = lerp(_CoreColor.rgb, plasmaCol, _HelixMix);

                float bandBrightness = (0.62 + 0.38 * ringPulse + 0.35 * helixWave) * slowWave;
                float alpha = saturate(fresnel * baseFade * skyFade * bandBrightness * _AlphaMultiplier);

                half3 hdrRgb = beaconCol * _Intensity * (0.75 + 0.45 * ringPulse);
                return half4(hdrRgb, alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
