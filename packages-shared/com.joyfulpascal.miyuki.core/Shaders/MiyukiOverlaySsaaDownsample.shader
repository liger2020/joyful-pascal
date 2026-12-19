Shader "JoyfulPascal/OverlaySsaaDownsample"
{
    Properties
    {
        _MainTex ("Source HDR Texture", 2D) = "black" {}
        _PremultiplyOutput ("Premultiply Output", Float) = 1.0
        _OverlayColorParams ("Overlay Color Params", Vector) = (0, 1, 1, 0)
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
        }

        Cull Off
        ZWrite Off
        ZTest Always
        Blend One OneMinusSrcAlpha
        ColorMask RGBA

        Pass
        {
            Name "OverlaySsaaDownsample"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            TEXTURE2D(_MiyukiOverlaySsaaTex);
            SAMPLER(sampler_MiyukiOverlaySsaaTex);
            float4 _MiyukiOverlaySsaaTex_TexelSize;
            float4 _MainTex_TexelSize;
            float _UseGlobalOverlaySsaaTex;
            float _PremultiplyOutput;
            float4 _OverlayColorParams;

            struct Attributes
            {
                uint vertexID : SV_VertexID;
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                if (_UseGlobalOverlaySsaaTex > 0.5)
                {
                    output.positionCS = GetFullScreenTriangleVertexPosition(input.vertexID);
                    output.uv = GetFullScreenTriangleTexCoord(input.vertexID);
                    return output;
                }
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                return output;
            }

            half4 SampleOverlayTap(float2 uv)
            {
                if (_UseGlobalOverlaySsaaTex > 0.5)
                {
                    return SAMPLE_TEXTURE2D(_MiyukiOverlaySsaaTex, sampler_MiyukiOverlaySsaaTex, uv);
                }
                return SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float4 texelSize = _UseGlobalOverlaySsaaTex > 0.5 ? _MiyukiOverlaySsaaTex_TexelSize : _MainTex_TexelSize;
                float2 off = texelSize.xy * 0.5;

                half4 s0 = SampleOverlayTap(input.uv + float2(-off.x, -off.y));
                half4 s1 = SampleOverlayTap(input.uv + float2( off.x, -off.y));
                half4 s2 = SampleOverlayTap(input.uv + float2(-off.x,  off.y));
                half4 s3 = SampleOverlayTap(input.uv + float2( off.x,  off.y));

                half a0 = saturate(s0.a);
                half a1 = saturate(s1.a);
                half a2 = saturate(s2.a);
                half a3 = saturate(s3.a);

                half avgA = (a0 + a1 + a2 + a3) * 0.25h;
                if (avgA <= 0.0005h)
                {
                    return half4(0.0h, 0.0h, 0.0h, 0.0h);
                }

                // Alpha-weighted linear HDR accumulation prevents dark background fringe bleeding
                float3 premulHdr =
                    max(0.0, s0.rgb) * a0 +
                    max(0.0, s1.rgb) * a1 +
                    max(0.0, s2.rgb) * a2 +
                    max(0.0, s3.rgb) * a3;
                float3 straightHdr = premulHdr / max((float)(a0 + a1 + a2 + a3), 1e-4);

                // Match opaque URP ColorAdjustments (exposure/LogC contrast/saturation) + NeutralTonemap
                float postExposureMul = exp2(_OverlayColorParams.x);
                float contrastScale = _OverlayColorParams.y > 0.01 ? _OverlayColorParams.y : 1.0;
                float saturationScale = _OverlayColorParams.z > 0.01 ? _OverlayColorParams.z : 1.0;

                float3 graded = straightHdr * postExposureMul;
                float3 colorLog = LinearToLogC(max(graded, 0.0));
                colorLog = (colorLog - 0.4135884) * contrastScale + 0.4135884;
                graded = max(LogCToLinear(colorLog), 0.0);
                float luma = Luminance(graded);
                graded = max(luma.xxx + saturationScale * (graded - luma.xxx), 0.0);

                float3 tonemapped = saturate(NeutralTonemap(graded));

                // Premultiply in sRGB space and invert sRGB gamma before GPU sRGB target write
                // so semi-transparent pixels/sheer edges match sRGB premultiplication without milky gamma lifting.
                half3 outRgb = (half3)tonemapped;
                if (_PremultiplyOutput > 0.5)
                {
                    float3 srgbPremul = LinearToSRGB(tonemapped) * (float)avgA;
                    outRgb = (half3)SRGBToLinear(srgbPremul);
                }
                return half4(outRgb, avgA);
            }
            ENDHLSL
        }
    }
}
