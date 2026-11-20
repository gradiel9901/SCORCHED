Shader "Scorched/VFX/CustomEmberParticle"
{
    Properties
    {
        [HDR] _Color ("Tint Color", Color) = (1.0, 0.56, 0.16, 1.0)
        _CoreIntensity ("Core Hotness", Range(0.0, 8.0)) = 3.2
        _FalloffPower ("Radial Softness", Range(1.0, 8.0)) = 2.8
        _FlareStrength ("Micro Star Flare", Range(0.0, 1.0)) = 0.25
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
            "PreviewType" = "Plane"
        }

        Blend SrcAlpha One
        ZWrite Off
        Cull Off

        Pass
        {
            Name "CustomEmberForward"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4 color       : COLOR;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                half4 color        : COLOR;
                float2 uv          : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _CoreIntensity;
                half _FalloffPower;
                half _FlareStrength;
            CBUFFER_END

            Varyings Vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.color = IN.color;
                OUT.uv = IN.uv;
                return OUT;
            }

            half4 Frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                float2 centered = (IN.uv - float2(0.5, 0.5)) * 2.0;
                float dist = length(centered);

                // Smooth circular mask guaranteed to hit 0 before quad edges (dist >= 1.0)
                float circleMask = saturate(1.0 - smoothstep(0.0, 0.96, dist));
                float softGlow = pow(circleMask, (float)_FalloffPower);
                float hotCore = pow(saturate(1.0 - smoothstep(0.0, 0.38, dist)), 2.4) * (float)_CoreIntensity;

                // Subtle organic spark flare contained strictly inside circleMask
                float crossX = exp(-abs(centered.x) * 9.0) * exp(-abs(centered.y) * 2.2);
                float crossY = exp(-abs(centered.y) * 9.0) * exp(-abs(centered.x) * 2.2);
                float flare = (crossX + crossY) * circleMask * (float)_FlareStrength;

                half4 tinted = IN.color * _Color;
                float energy = softGlow + hotCore + flare;
                half alpha = saturate((half)(circleMask * (softGlow * 0.9 + hotCore * 0.25)) * tinted.a);
                half3 rgb = tinted.rgb * (half)energy;
                return half4(rgb, alpha);
            }
            ENDHLSL
        }
    }
}
