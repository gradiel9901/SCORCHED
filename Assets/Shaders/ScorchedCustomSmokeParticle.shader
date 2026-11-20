Shader "Scorched/VFX/CustomSmokeParticle"
{
    Properties
    {
        [HDR] _Color ("Tint Color", Color) = (1.0, 1.0, 1.0, 0.85)
        _Softness ("Edge Softness", Range(0.5, 4.0)) = 1.65
        _NoiseScale ("Wisp Noise Scale", Range(1.0, 10.0)) = 3.6
        _NoiseStrength ("Wisp Contrast", Range(0.0, 1.0)) = 0.42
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

        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off

        Pass
        {
            Name "CustomSmokeForward"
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
                half _Softness;
                half _NoiseScale;
                half _NoiseStrength;
            CBUFFER_END

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float ValueNoise(float2 p)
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

            float FbmSmoke(float2 p)
            {
                float v = 0.0;
                float amp = 0.55;
                for (int i = 0; i < 3; i++)
                {
                    v += amp * ValueNoise(p);
                    p = p * 2.07 + float2(13.1, 7.7);
                    amp *= 0.5;
                }
                return v;
            }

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

                // Radial falloff reaching zero before quad border (zero box artifacts)
                float radial = pow(saturate(1.0 - smoothstep(0.05, 0.96, dist)), (float)_Softness);
                float wisp = FbmSmoke(IN.uv * (float)_NoiseScale + float2(0.0, -_Time.y * 0.25));
                float density = radial * lerp(1.0, wisp * 1.35, (float)_NoiseStrength);

                half4 tinted = IN.color * _Color;
                half alpha = saturate((half)density * tinted.a);
                return half4(tinted.rgb, alpha);
            }
            ENDHLSL
        }
    }
}
