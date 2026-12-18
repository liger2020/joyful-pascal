Shader "JoyfulPascal/PanoramicSkybox"
{
    Properties
    {
        [NoScaleOffset] _MainTex ("Primary HDRI Cubemap", CUBE) = "black" {}
        [NoScaleOffset] _SecondTex ("Secondary HDRI Cubemap", CUBE) = "black" {}
        _Blend ("Crossfade Blend", Range(0, 1)) = 0
        _Tint ("Tint Color", Color) = (1, 1, 1, 1)
        _Exposure ("Exposure", Range(0.1, 4.0)) = 1.0
        _Rotation ("Rotation Degrees", Range(0, 360)) = 0
        _StarTwinkle ("Star Twinkle Amount", Range(0, 1)) = 0.0
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Background"
            "RenderType" = "Background"
            "PreviewType" = "Skybox"
            "RenderPipeline" = "UniversalPipeline"
        }
        Cull Off
        ZWrite Off

        Pass
        {
            Name "PanoramicSkybox"

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURECUBE(_MainTex);
            SAMPLER(sampler_MainTex);
            TEXTURECUBE(_SecondTex);
            SAMPLER(sampler_SecondTex);

            CBUFFER_START(UnityPerMaterial)
                half4 _Tint;
                half _Blend;
                half _Exposure;
                float _Rotation;
                half _StarTwinkle;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 dirWS : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float2 DirToEquirectUV(float3 dir)
            {
                float3 n = normalize(dir);
                float phi = atan2(n.z, n.x);
                float theta = asin(clamp(n.y, -1.0, 1.0));
                return float2(phi / (2.0 * PI) + 0.5, theta / PI + 0.5);
            }

            Varyings Vert(Attributes input)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float rad = radians(_Rotation);
                float s, c;
                sincos(rad, s, c);
                float3 p = input.positionOS.xyz;
                float3 rotated = float3(p.x * c - p.z * s, p.y, p.x * s + p.z * c);

                o.dirWS = rotated;
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                return o;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float3 d = normalize(input.dirWS);

                half3 c0 = SAMPLE_TEXTURECUBE(_MainTex, sampler_MainTex, d).rgb;
                half3 c1 = _Blend > 0.001h ? SAMPLE_TEXTURECUBE(_SecondTex, sampler_SecondTex, d).rgb : c0;
                half3 col = lerp(c0, c1, _Blend) * _Tint.rgb * _Exposure;

                if (_StarTwinkle > 0.01h && d.y > 0.08)
                {
                    float2 uv = DirToEquirectUV(d);
                    float2 starGrid = floor(uv * float2(320.0, 160.0));
                    float h = frac(sin(dot(starGrid, float2(127.1, 311.7))) * 43758.5453);
                    if (h > 0.992)
                    {
                        float tw = 0.65 + 0.35 * sin(_Time.y * (2.0 + h * 5.0) + h * 60.0);
                        col += half3(0.85h, 0.92h, 1.0h) * (half)(tw * (float)_StarTwinkle * smoothstep(0.08, 0.35, d.y));
                    }
                }

                return half4(col, 1.0h);
            }
            ENDHLSL
        }
    }
}
