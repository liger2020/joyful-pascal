Shader "JoyfulPascal/AnimeRoomBackdrop"
{
    Properties
    {
        _MainTex ("Room Illustration", 2D) = "white" {}
        _TintColor ("Mood Tint", Color) = (1, 1, 1, 1)
        _Exposure ("Exposure", Range(0.3, 1.5)) = 0.95
        _VignetteColor ("Vignette Color", Color) = (0.04, 0.05, 0.10, 1)
        _VignetteStrength ("Vignette Strength", Range(0.0, 0.8)) = 0.22
        _WindowGlowTint ("Window Glow Tint", Color) = (0.72, 0.86, 1.0, 1)
        _WindowGlowIntensity ("Window Glow Intensity", Range(0.0, 0.5)) = 0.08
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "Geometry-50"
            "RenderPipeline" = "UniversalPipeline"
        }

        Pass
        {
            Name "ForwardLit"
            Cull Off
            ZWrite On

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4 _TintColor;
                half _Exposure;
                half4 _VignetteColor;
                half _VignetteStrength;
                half4 _WindowGlowTint;
                half _WindowGlowIntensity;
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
                output.uv = TRANSFORM_TEX(input.uv, _MainTex);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                half4 texCol = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv);
                half3 col = texCol.rgb * _TintColor.rgb * _Exposure;

                // Soft atmospheric glow centered around the left academy window
                float2 winDelta = input.uv - float2(0.19, 0.62);
                half winMask = saturate(1.0h - (half)length(winDelta * float2(1.4, 1.0)) * 1.9h);
                col += _WindowGlowTint.rgb * (_WindowGlowIntensity * winMask * winMask);

                // Subtle edge vignette keeping visual focus on Miyuki in the center
                float2 centered = (input.uv - 0.5) * float2(1.75, 1.35);
                half vig = saturate(dot(centered, centered) * _VignetteStrength);
                col = lerp(col, _VignetteColor.rgb, vig);

                return half4(col, 1.0h);
            }
            ENDHLSL
        }
    }
    Fallback "Universal Render Pipeline/Unlit"
}
