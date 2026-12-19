Shader "JoyfulPascal/MiyukiKawaseBlur"
{
    Properties
    {
        _KawaseOffset ("Kawase Offset", Float) = 1.25
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        Cull Off
        ZWrite Off
        ZTest Always

        Pass
        {
            Name "DualKawaseDownsample"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragDownsample

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            float _KawaseOffset;

            half4 FragDownsample(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord.xy;
                float2 halfPixel = _BlitTexture_TexelSize.xy * 0.5 * max(_KawaseOffset, 0.5);

                half4 sum = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv) * 4.0h;
                sum += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv - halfPixel);
                sum += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + halfPixel);
                sum += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + float2( halfPixel.x, -halfPixel.y));
                sum += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + float2(-halfPixel.x,  halfPixel.y));

                half4 res = sum * 0.125h;
                return half4(max(res.rgb, 0.0h), 1.0h);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DualKawaseUpsample"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragUpsample

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            float _KawaseOffset;

            half4 FragUpsample(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord.xy;
                float2 halfPixel = _BlitTexture_TexelSize.xy * 0.5 * max(_KawaseOffset, 0.5);

                half4 sum = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + float2(-halfPixel.x * 2.0, 0.0));
                sum += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + float2(-halfPixel.x,  halfPixel.y)) * 2.0h;
                sum += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + float2(0.0,  halfPixel.y * 2.0));
                sum += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + float2( halfPixel.x,  halfPixel.y)) * 2.0h;
                sum += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + float2( halfPixel.x * 2.0, 0.0));
                sum += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + float2( halfPixel.x, -halfPixel.y)) * 2.0h;
                sum += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + float2(0.0, -halfPixel.y * 2.0));
                sum += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + float2(-halfPixel.x, -halfPixel.y)) * 2.0h;

                half4 res = sum / 12.0h;
                return half4(max(res.rgb, 0.0h), 1.0h);
            }
            ENDHLSL
        }
    }
}
