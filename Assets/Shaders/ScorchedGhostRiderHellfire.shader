Shader "Scorched/Cosmetics/GhostRiderHellfire"
{
    Properties
    {
        _CoreColor ("White-Hot Core", Color) = (5.0, 3.6, 1.4, 1)
        _MidColor ("Blazing Hellfire Orange", Color) = (3.8, 0.95, 0.08, 1)
        _OuterColor ("Deep Crimson Tip", Color) = (1.6, 0.14, 0.02, 1)
        _FlameSpeed ("Flame Rise Speed", Float) = 3.2
        _Turbulence ("Turbulence Scale", Float) = 5.5
        _SwayAmplitude ("Vertex Flame Sway", Range(0.0, 0.12)) = 0.028
        _AlphaScale ("Opacity", Range(0.0, 2.0)) = 1.25
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent+15"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }
        LOD 200

        Pass
        {
            Name "HellfireForward"
            Tags { "LightMode" = "UniversalForward" }

            Cull Off
            ZWrite Off
            Blend SrcAlpha One

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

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
                float2 uv         : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS   : TEXCOORD2;
                float4 vcol       : COLOR;
                float  fogFactor  : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _CoreColor;
                half4 _MidColor;
                half4 _OuterColor;
                float _FlameSpeed;
                float _Turbulence;
                float _SwayAmplitude;
                float _AlphaScale;
            CBUFFER_END

            float Hash21(float2 p)
            {
                p = frac(p * float2(127.1, 311.7));
                p += dot(p, p + 34.5);
                return frac(p.x * p.y);
            }

            float Noise2D(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(
                    lerp(Hash21(i), Hash21(i + float2(1, 0)), f.x),
                    lerp(Hash21(i + float2(0, 1)), Hash21(i + float2(1, 1)), f.x),
                    f.y);
            }

            float FBM(float2 p)
            {
                float v = 0.0;
                float a = 0.5;
                for (int i = 0; i < 4; i++)
                {
                    v += a * Noise2D(p);
                    p = p * 2.07 + float2(13.1, 7.7);
                    a *= 0.5;
                }
                return v;
            }

            Varyings Vert(Attributes IN)
            {
                Varyings OUT = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                float3 posOS = IN.positionOS.xyz;
                float h = saturate(IN.uv.y);
                float t = _Time.y * _FlameSpeed;

                // Animated wind/flicker curl stronger toward flame tips (uv.y -> 1)
                float swayX = sin(t * 2.3 + posOS.y * 28.0 + posOS.z * 19.0) * _SwayAmplitude * h * h;
                float swayZ = cos(t * 2.7 + posOS.y * 24.0 + posOS.x * 21.0) * _SwayAmplitude * h * h;
                posOS.x += swayX;
                posOS.z += swayZ;
                posOS.y += sin(t * 3.1 + posOS.x * 35.0) * (_SwayAmplitude * 0.45) * h;

                VertexPositionInputs posInputs = GetVertexPositionInputs(posOS);
                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.uv = IN.uv;
                OUT.vcol = IN.color;
                OUT.fogFactor = ComputeFogFactor(OUT.positionCS.z);
                return OUT;
            }

            half4 Frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                float t = _Time.y * _FlameSpeed;
                float2 uv = IN.uv;

                // Two-layer upward-licking FBM fire turbulence
                float f1 = FBM(float2(uv.x * _Turbulence, uv.y * _Turbulence * 0.85 - t));
                float f2 = FBM(float2(uv.x * _Turbulence * 1.7 + 3.2, uv.y * _Turbulence * 1.4 - t * 1.35));
                float fireNoise = f1 * 0.62 + f2 * 0.38;

                // Flame shape: hot at base (uv.y = 0), tapered jagged tongues toward tip (uv.y = 1)
                float verticalFade = pow(1.0 - saturate(uv.y), 1.35);
                float baseMask = smoothstep(0.0, 0.14, uv.y) * verticalFade;
                float lick = smoothstep(0.26, 0.68, fireNoise + verticalFade * 0.48);

                // Soft edge fade along side normals so flame cards never show harsh silhouettes
                float3 viewDir = GetWorldSpaceNormalizeViewDir(IN.positionWS);
                float edgeSoft = lerp(0.55, 1.0, abs(dot(normalize(IN.normalWS), viewDir)));

                float alpha = saturate(lick * baseMask * edgeSoft * _AlphaScale * IN.vcol.a);
                if (alpha < 0.01) discard;

                float heat = saturate(fireNoise * 0.65 + verticalFade * 0.75);
                half3 rgb = lerp(_OuterColor.rgb, _MidColor.rgb, smoothstep(0.18, 0.58, heat));
                rgb = lerp(rgb, _CoreColor.rgb, smoothstep(0.58, 0.92, heat));

                rgb = MixFog(rgb, IN.fogFactor);
                return half4(rgb, alpha);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
