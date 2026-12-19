Shader "JoyfulPascal/AnimeStudioBackdrop"
{
    Properties
    {
        _CenterColor ("Center Spotlight Color", Color) = (0.137, 0.192, 0.322, 1)
        _MidColor ("Mid Gradient Color", Color) = (0.067, 0.094, 0.161, 1)
        _OuterColor ("Outer Vignette Color", Color) = (0.031, 0.047, 0.082, 1)
        _AccentGlowColor ("Accent Rim Glow", Color) = (0.431, 0.906, 0.718, 0.06)
        _SpotlightCenter ("Spotlight Viewport Center", Vector) = (0.5, 0.56, 0, 0)
        _SpotlightRadius ("Spotlight Radius", Range(0.2, 1.5)) = 0.62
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
            Name "StudioRadialBackdrop"
            Cull Off
            ZWrite On

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _CenterColor;
                half4 _MidColor;
                half4 _OuterColor;
                half4 _AccentGlowColor;
                float4 _SpotlightCenter;
                float _SpotlightRadius;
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
                float4 screenPos : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionHCS = TransformObjectToHClip(input.positionOS.xyz);
                output.screenPos = ComputeScreenPos(output.positionHCS);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float2 screenUV = input.screenPos.xy / max(0.0001, input.screenPos.w);
                float aspect = _ScreenParams.x / max(1.0, _ScreenParams.y);
                float2 delta = screenUV - _SpotlightCenter.xy;
                delta.x *= min(1.35, max(0.75, aspect * 0.72));
                float dist = length(delta) / max(0.08, _SpotlightRadius);

                half tMid = saturate((half)dist * 1.15h);
                half tOuter = saturate(((half)dist - 0.52h) * 1.45h);

                half3 col = lerp(_CenterColor.rgb, _MidColor.rgb, smoothstep(0.0h, 1.0h, tMid));
                col = lerp(col, _OuterColor.rgb, smoothstep(0.0h, 1.0h, tOuter));

                // Subtle mint/accent halo behind Miyuki's upper-body silhouette
                half halo = exp(-(half)(dist * dist) * 5.2h) * _AccentGlowColor.a;
                col += _AccentGlowColor.rgb * halo;

                // Subtle screen-space dither to prevent gradient banding
                float dither = frac(sin(dot(input.positionHCS.xy, float2(12.9898, 78.233))) * 43758.5453) - 0.5;
                col += (half)(dither * (1.0 / 255.0));

                return half4(col, 1.0h);
            }
            ENDHLSL
        }
    }
    Fallback "Universal Render Pipeline/Unlit"
}
