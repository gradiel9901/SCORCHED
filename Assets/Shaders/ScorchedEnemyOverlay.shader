Shader "Scorched/VFX/EnemyHighlightOverlay"
{
    Properties
    {
        [HDR] _OverlayColor ("Enemy Overlay Color", Color) = (1.6, 0.14, 0.12, 1.0)
        _FresnelPower ("Fresnel Rim Power", Range(0.5, 6.0)) = 2.1
        _RimIntensity ("Rim Brightness", Range(0.2, 4.0)) = 1.85
        _FillAlpha ("Inner Body Tint Alpha", Range(0.0, 0.6)) = 0.16
        _PulseSpeed ("Subtle Pulse Speed", Range(0.0, 8.0)) = 2.4
        _NormalExpand ("Silhouette Expand (m)", Range(0.0, 0.015)) = 0.003
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent+50"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        ZTest LEqual
        Cull Back
        Offset -1, -1

        Pass
        {
            Name "EnemyOverlayForward"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 positionWS  : TEXCOORD0;
                float3 normalWS    : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _OverlayColor;
                half _FresnelPower;
                half _RimIntensity;
                half _FillAlpha;
                half _PulseSpeed;
                half _NormalExpand;
            CBUFFER_END

            Varyings Vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                float3 expandedOS = IN.positionOS.xyz + normalize(IN.normalOS) * (float)_NormalExpand;
                VertexPositionInputs posInputs = GetVertexPositionInputs(expandedOS);
                VertexNormalInputs normInputs = GetVertexNormalInputs(IN.normalOS);

                OUT.positionHCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS = normInputs.normalWS;
                return OUT;
            }

            half4 Frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                float3 N = normalize(IN.normalWS);
                float3 V = normalize(GetWorldSpaceViewDir(IN.positionWS));

                float fresnel = pow(saturate(1.0 - saturate(dot(N, V))), (float)_FresnelPower);
                float pulse = 1.0 + 0.12 * sin(_Time.y * (float)_PulseSpeed);

                float alpha = saturate((float)_FillAlpha + fresnel * 0.85) * (float)_OverlayColor.a;
                half3 rgb = _OverlayColor.rgb * (half)((0.45 + fresnel * (float)_RimIntensity) * pulse);
                return half4(rgb, (half)alpha);
            }
            ENDHLSL
        }
    }
}
