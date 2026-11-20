Shader "Scorched/MenuParticle"
{
    Properties
    {
        [HDR] _Color ("Tint Color", Color) = (1.0, 0.58, 0.16, 1.0)
        _CoreIntensity ("Core Hotness", Range(0.0, 8.0)) = 2.4
        _FalloffPower ("Radial Softness", Range(0.5, 6.0)) = 2.2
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
            Name "MenuParticleForward"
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

                float dist = length(IN.uv - float2(0.5, 0.5)) * 2.0;
                float radialMask = 1.0 - smoothstep(0.0, 1.0, dist);
                float softGlow = pow(saturate(radialMask), (float)_FalloffPower);
                float hotCore = pow(saturate(1.0 - smoothstep(0.0, 0.45, dist)), 2.2) * (float)_CoreIntensity;

                half4 tinted = IN.color * _Color;
                half alpha = saturate((half)(softGlow * 0.92 + hotCore * 0.25) * tinted.a);
                half3 rgb = tinted.rgb * (half)(softGlow + hotCore);
                return half4(rgb, alpha);
            }
            ENDHLSL
        }
    }
}
