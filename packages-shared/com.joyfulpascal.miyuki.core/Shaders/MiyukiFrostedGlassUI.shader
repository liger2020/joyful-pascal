Shader "JoyfulPascal/FrostedGlassUI"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1, 1, 1, 1)
        _FrostTint ("Frost Tint", Color) = (0.075, 0.115, 0.205, 0.64)
        _BorderColor ("Specular Border Color", Color) = (0.78, 0.90, 1.0, 0.34)
        _HighlightColor ("Top Sheen Color", Color) = (1.0, 1.0, 1.0, 0.06)
        _BlurRadius ("Blur Radius (px)", Range(0.0, 12.0)) = 5.5
        _CornerRadius ("Corner Radius (px)", Float) = 16.0
        _BorderThickness ("Border Thickness (px)", Float) = 1.15
        _RectSize ("Rect Size (px)", Vector) = (320, 120, 0, 0)
        _NoiseGrain ("Frost Grain", Range(0.0, 0.08)) = 0.012

        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15

        [Toggle(UNITY_UI_ALPHACLIP)] _UseUIAlphaClip ("Use Alpha Clip", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
            "PreviewType" = "Plane"
            "CanUseSpriteAtlas" = "True"
            "RenderPipeline" = "UniversalPipeline"
        }

        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            Name "FrostedGlassUI"

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #pragma multi_compile_local _ UNITY_UI_ALPHACLIP

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            TEXTURE2D_X(_MiyukiBlurredSceneTex);
            SAMPLER(sampler_MiyukiBlurredSceneTex);
            float4 _MiyukiBlurredSceneTex_TexelSize;
            float _MiyukiBlurredSceneTexAvailable;

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4 _Color;
                half4 _FrostTint;
                half4 _BorderColor;
                half4 _HighlightColor;
                float _BlurRadius;
                float _CornerRadius;
                float _BorderThickness;
                float4 _RectSize;
                float _NoiseGrain;
                float4 _ClipRect;
                float4 _TextureSampleAdd;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                float2 localPos : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.localPos = input.positionOS.xy;
                output.positionHCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = TRANSFORM_TEX(input.uv, _MainTex);
                output.color = input.color * _Color;
                return output;
            }

            half Hash12(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return (half)frac((p3.x + p3.y) * p3.z);
            }

            half4 frag(Varyings input) : SV_Target
            {
                half4 spriteSample = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv) + (half4)_TextureSampleAdd;

                // Rounded SDF in pixel units when _RectSize is populated (> 1px)
                half shapeAlpha = spriteSample.a;
                half borderMask = 0.0h;

                if (_RectSize.x > 1.0 && _RectSize.y > 1.0)
                {
                    float2 halfSize = _RectSize.xy * 0.5;
                    float2 p = (input.uv - 0.5) * _RectSize.xy;
                    float r = clamp(_CornerRadius, 0.0, min(halfSize.x, halfSize.y) - 0.5);
                    float2 q = abs(p) - (halfSize - r);
                    float sdf = length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - r;

                    shapeAlpha = (half)saturate(0.5 - sdf);
                    half outerEdge = (half)saturate(0.5 - sdf);
                    half innerEdge = (half)saturate(0.5 + sdf + max(_BorderThickness, 0.75));
                    borderMask = min(outerEdge, innerEdge);
                }

                // Sample 2-Pass Dual-Kawase blurred scene texture (1/4 -> 1/8 -> 1/4) when available,
                // eliminating 9-tap double-vision hologram ghosting behind frosted modals.
                float2 screenUV = GetNormalizedScreenSpaceUV(input.positionHCS);
                half3 sceneCol;
                if (_MiyukiBlurredSceneTexAvailable > 0.5 && _MiyukiBlurredSceneTex_TexelSize.z > 1.0)
                {
                    float2 uvBlur = UnityStereoTransformScreenSpaceTex(saturate(screenUV));
                    float2 blurTexel = _MiyukiBlurredSceneTex_TexelSize.xy * saturate(_BlurRadius * 0.14);
                    sceneCol  = SAMPLE_TEXTURE2D_X(_MiyukiBlurredSceneTex, sampler_MiyukiBlurredSceneTex, saturate(uvBlur + float2( blurTexel.x,  blurTexel.y))).rgb * 0.25h;
                    sceneCol += SAMPLE_TEXTURE2D_X(_MiyukiBlurredSceneTex, sampler_MiyukiBlurredSceneTex, saturate(uvBlur + float2(-blurTexel.x,  blurTexel.y))).rgb * 0.25h;
                    sceneCol += SAMPLE_TEXTURE2D_X(_MiyukiBlurredSceneTex, sampler_MiyukiBlurredSceneTex, saturate(uvBlur + float2( blurTexel.x, -blurTexel.y))).rgb * 0.25h;
                    sceneCol += SAMPLE_TEXTURE2D_X(_MiyukiBlurredSceneTex, sampler_MiyukiBlurredSceneTex, saturate(uvBlur + float2(-blurTexel.x, -blurTexel.y))).rgb * 0.25h;
                }
                else
                {
                    sceneCol = SampleSceneColor(saturate(screenUV));
                }

                // Subtle frost micro-grain + top-left inner specular sheen
                half grain = (Hash12(input.positionHCS.xy) - 0.5h) * (half)_NoiseGrain;
                half topSheen = pow((half)saturate(input.uv.y), 2.8h) * _HighlightColor.a;
                half cornerGlow = (half)saturate(input.uv.y * 0.75 + (1.0 - input.uv.x) * 0.25);

                half3 tintRgb = _FrostTint.rgb * input.color.rgb;
                half3 glassRgb = lerp(sceneCol, tintRgb, saturate(_FrostTint.a));
                glassRgb += _HighlightColor.rgb * topSheen + grain;

                half3 specularBorder = _BorderColor.rgb * (0.72h + 0.45h * cornerGlow);
                glassRgb = lerp(glassRgb, specularBorder, borderMask * _BorderColor.a);

                half finalAlpha = shapeAlpha * input.color.a;

                #ifdef UNITY_UI_CLIP_RECT
                float2 inside = step(_ClipRect.xy, input.localPos) * step(input.localPos, _ClipRect.zw);
                finalAlpha *= (half)(inside.x * inside.y);
                #endif

                #ifdef UNITY_UI_ALPHACLIP
                clip(finalAlpha - 0.001h);
                #endif

                return half4(glassRgb, finalAlpha);
            }
            ENDHLSL
        }
    }
    Fallback "UI/Default"
}
