Shader "JoyfulPascal/ContactShadow"
{
    Properties
    {
        _Color ("Shadow Color", Color) = (0.04, 0.05, 0.11, 0.48)
        _Softness ("Edge Softness", Range(1.0, 6.0)) = 3.2
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent-10"
            "RenderType" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Cull Off
        ZWrite Off
        ZTest LEqual
        // Alpha-safe multiplicative darkening: RGB multiplies destination floor naturally while DstAlpha stays intact
        Blend DstColor Zero, Zero One

        Pass
        {
            Name "ContactShadowQuad"

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _Softness;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                o.uv = input.uv;
                return o;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 centered = input.uv * 2.0 - 1.0;
                float r2 = dot(centered, centered);
                if (r2 >= 1.0)
                {
                    return half4(1.0h, 1.0h, 1.0h, 1.0h);
                }

                float falloff = exp(-r2 * (float)_Softness) * saturate(1.0 - r2);
                half alpha = saturate((half)falloff * _Color.a);
                half3 mult = lerp(half3(1.0h, 1.0h, 1.0h), _Color.rgb, alpha);
                return half4(mult, 1.0h);
            }
            ENDHLSL
        }
    }
}
