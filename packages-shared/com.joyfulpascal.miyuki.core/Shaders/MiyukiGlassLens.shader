Shader "JoyfulPascal/MiyukiGlassLens"
{
    Properties
    {
        _Color ("Base Tint", Color) = (0.88, 0.97, 1.0, 0.06)
        _RimColor ("Glass Fresnel Tint", Color) = (0.78, 0.95, 1.0, 0.24)
        _RimPower ("Fresnel Power", Range(1, 10)) = 4.0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent+4"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "UniversalForward"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half4 _RimColor;
                half _RimPower;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 viewDirWS : TEXCOORD2;
                float fogCoord : TEXCOORD3;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes input)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS.xyz);
                o.pos = posInputs.positionCS;
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                o.viewDirWS = GetWorldSpaceViewDir(posInputs.positionWS);
                o.uv = input.uv;
                o.fogCoord = ComputeFogFactor(posInputs.positionCS.z);
                return o;
            }

            half4 frag(Varyings input, FRONT_FACE_TYPE facing : FRONT_FACE_SEMANTIC) : SV_Target
            {
                float3 N = normalize(input.normalWS) * IS_FRONT_VFACE(facing, 1.0h, -1.0h);
                float3 V = normalize(input.viewDirWS);
                half fresnel = pow(saturate(1.0h - saturate(dot(N, V))), _RimPower);
                // Subtle diagonal anime lens reflection streak
                half streak = smoothstep(0.92h, 0.99h, 1.0h - abs((input.uv.x - 0.35h) * 0.7h + (input.uv.y - 0.65h) * 0.7h));
                half3 col = lerp(_Color.rgb, _RimColor.rgb, saturate(fresnel * 0.7h + streak * 0.5h));
                half alpha = saturate(_Color.a + fresnel * _RimColor.a * 0.45h + streak * 0.16h);
                col = MixFog(col, input.fogCoord);
                return half4(col, alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
