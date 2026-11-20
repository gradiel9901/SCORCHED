Shader "Scorched/LootHighlightOverlay"
{
    Properties
    {
        [HDR] _HighlightColor ("Highlight Color", Color) = (1.0, 0.72, 0.18, 1.0)
        _FresnelPower ("Rim Fresnel Power", Range(0.5, 6.0)) = 2.0
        _FresnelIntensity ("Rim Intensity", Range(0.0, 4.0)) = 1.65
        _FillOpacity ("Base Tint Opacity", Range(0.0, 0.5)) = 0.08
        _PulseSpeed ("Pulse Speed", Range(0.0, 8.0)) = 2.6
        _ExtrudeAmount ("Normal Extrude", Range(0.0, 0.02)) = 0.0035
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent+20"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "LootHighlightOverlay"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Back
            Offset -2, -2

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _HighlightColor;
                float _FresnelPower;
                float _FresnelIntensity;
                float _FillOpacity;
                float _PulseSpeed;
                float _ExtrudeAmount;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);

                float3 posOS = IN.positionOS.xyz + normalize(IN.normalOS) * _ExtrudeAmount;
                VertexPositionInputs posInputs = GetVertexPositionInputs(posOS);
                OUT.positionHCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);

                float3 N = normalize(IN.normalWS);
                float3 V = normalize(GetWorldSpaceViewDir(IN.positionWS));

                float fresnel = pow(saturate(1.0 - abs(dot(N, V))), _FresnelPower);
                float pulse = 0.78 + 0.22 * sin(_Time.y * _PulseSpeed + IN.positionWS.y * 3.5);

                half alpha = saturate((fresnel * _FresnelIntensity + _FillOpacity) * pulse) * _HighlightColor.a;
                half3 rgb = _HighlightColor.rgb * (0.85 + 0.55 * fresnel) * pulse;

                return half4(rgb, alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}

