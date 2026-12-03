Shader "JoyfulPascal/SoftRadialQuad"
{
    Properties
    {
        _Color ("Tint Color", Color) = (1, 0.95, 0.85, 0.25)
        _Mode ("Mode (0=Radial Disc, 1=Light Shaft)", Float) = 0
        _Falloff ("Edge Falloff Power", Range(0.5, 6.0)) = 2.0
        _ShimmerSpeed ("Shimmer Speed", Range(0.0, 4.0)) = 0.7
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent-5"
            "RenderPipeline" = "UniversalPipeline"
        }

        Pass
        {
            Name "SoftRadialQuad"
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float _Mode;
                float _Falloff;
                float _ShimmerSpeed;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionHCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                half alpha = 0.0h;
                if (_Mode < 0.5)
                {
                    // Soft elliptical radial disc (contact shadow or floor light pool)
                    float2 d = (input.uv - 0.5) * 2.0;
                    float dist = saturate(length(d));
                    alpha = pow(saturate(1.0h - (half)dist), (half)_Falloff);
                }
                else
                {
                    // Volumetric window light shaft: bright near top-left, soft feather along edges & bottom
                    float across = abs(input.uv.x - 0.5) * 2.0;
                    half sideFade = pow(saturate(1.0h - (half)across), 2.2h);
                    half lengthFade = pow(saturate((half)input.uv.y), 1.35h) * smoothstep(1.0h, 0.82h, (half)input.uv.y);
                    half shimmer = 0.90h + 0.10h * (half)sin(input.uv.x * 11.0 + _Time.y * _ShimmerSpeed);
                    alpha = sideFade * lengthFade * shimmer;
                }

                return half4(_Color.rgb, _Color.a * alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
